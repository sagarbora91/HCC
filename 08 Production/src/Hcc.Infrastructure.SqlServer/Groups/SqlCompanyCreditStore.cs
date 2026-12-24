using System.Data;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Domain.Billing;
using Hcc.Domain.Money;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Groups;

/// <summary>
/// SQL adapter of company credit (migration 3500, DEC-076). Reads the company's exposure facts in one batch and writes only grp.company_payment.
/// Live stays = Held / Confirmed / InHouse reservations with <c>company_id</c> = the company, except members (block pickups or attached) of an open
/// group master billed to a company account. DEC-335: those members come back as <see cref="CompanyMemberRow"/> — the master carries the share the
/// routing sends it (the master's company), the rest of the stay is owed by the member's own company account, if it has one.
/// </summary>
public sealed class SqlCompanyCreditStore(SqlConnectionFactory connections) : ICompanyCreditStore
{
    private static SqlCommandTransaction Sql(ICommandTransaction tx) =>
        tx as SqlCommandTransaction ?? throw new InvalidOperationException("The company credit SQL store needs the SQL command transaction.");

    private static void P(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        p.Value = value ?? DBNull.Value;
    }

    private static string? S(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetString(i);

    private static DateOnly D(SqlDataReader rd, int i) => DateOnly.FromDateTime(rd.GetDateTime(i));

    private const string FactsSql = """
        SET NOCOUNT ON;
        SELECT business_date FROM inv.property WHERE property_id = @p;
        -- F8E-R8 (F8-INT L1): the invoice number of the receipt's own folio (the company folio of a split stay) for the P2-B statement.
        SELECT rc.receipt_id, r.reservation_id, r.public_no, rc.business_date, rc.amount_paise,
               (SELECT TOP (1) i.invoice_no FROM ivc.invoice i WHERE i.source_kind = 'folio' AND i.source_id = rc.folio_id ORDER BY i.invoice_id)
          FROM pay.receipt rc JOIN bill.folio f ON f.folio_id = rc.folio_id JOIN inv.reservation r ON r.reservation_id = f.reservation_id
         WHERE rc.company_id = @c AND rc.kind = 'company-credit' AND r.property_id = @p
         ORDER BY rc.receipt_id;
        SELECT cp.payment_id, cp.business_date, cp.tender, cp.reference, cp.invoice_no, cp.amount_paise, cp.principal_id, cp.recorded_utc, cp.tds_paise
          FROM grp.company_payment cp JOIN grp.company_account a ON a.company_id = cp.company_id
         WHERE cp.company_id = @c AND a.property_id = @p
         ORDER BY cp.payment_id;
        -- F8-SF-DOMAIN · D7 per company folio (SF-CONTRACT §7.2, migration 4350): a stay with a live company folio counts ONLY that folio
        -- (and only for the company it names); its other folios never count. folio_id NULL = the whole stay, exactly as before F8.
        -- Agreed unposted nights count for the company folio only while room is routed to it (bill.folio_route, highest seq).
        -- SF2B-TWOCO (owner 2 Dec 2026, SFQ-14, migration 4957): a stay may have one live company folio PER COMPANY, so `cf` is THIS company's own folio
        -- (payer_company_id = @c); a stay whose live company folios all name other companies adds nothing to @c; a stay with no live company folio counts whole.
        -- DEC-335: group_id NOT NULL = a member of an open company-billed group master (folio_id NULL, every folio of the stay); the other columns are read for members only.
        DECLARE @s TABLE(reservation_id BIGINT PRIMARY KEY, folio_id BIGINT NULL, room_routed BIT NOT NULL, group_id BIGINT NULL, to_guest BIT NOT NULL DEFAULT 0,
                         room_primary BIT NOT NULL DEFAULT 1, room_cap BIGINT NULL, extras_primary BIT NOT NULL DEFAULT 1);
        INSERT @s(reservation_id, folio_id, room_routed)
          SELECT r.reservation_id, cf.folio_id,
                 CASE WHEN cf.folio_id IS NULL THEN 1
                      WHEN (SELECT TOP (1) fr.folio_id FROM bill.folio_route fr WHERE fr.reservation_id = r.reservation_id AND fr.category = 'room' ORDER BY fr.seq DESC) = cf.folio_id THEN 1
                      ELSE 0 END
            FROM inv.reservation r
            OUTER APPLY (SELECT TOP (1) f.folio_id FROM bill.folio f
                          WHERE f.reservation_id = r.reservation_id AND f.payer_kind = 'company' AND f.payer_company_id = @c AND f.removed_utc IS NULL) cf
           WHERE r.property_id = @p AND r.status IN ('Held', 'Confirmed', 'InHouse')
             AND (cf.folio_id IS NOT NULL
                  OR (r.company_id = @c
                      AND NOT EXISTS (SELECT 1 FROM bill.folio o WHERE o.reservation_id = r.reservation_id AND o.payer_kind = 'company' AND o.removed_utc IS NULL)
                      AND NOT EXISTS (SELECT 1 FROM grp.group_account g
                                       WHERE g.company_id IS NOT NULL AND g.property_id = @p AND g.status = 'Open'
                                         AND ((g.group_block_id IS NOT NULL AND g.group_block_id = r.group_block_id)
                                              OR EXISTS (SELECT 1 FROM grp.member m WHERE m.group_id = g.group_id AND m.reservation_id = r.reservation_id)))));
        -- DEC-335: live members of open group masters billed to a company: those of @c's masters, and members billed to @c themselves (their own share). A member
        -- already in @s holds a company folio of @c (counted as that folio). room_primary / extras_primary: the split-folio route of the category is folio A (only folio A reaches a master).
        INSERT @s(reservation_id, folio_id, room_routed, group_id, to_guest, room_primary, room_cap, extras_primary)
          SELECT r.reservation_id, NULL, 1, g.group_id,
                 CASE WHEN r.company_id = @c AND NOT EXISTS (SELECT 1 FROM bill.folio o WHERE o.reservation_id = r.reservation_id AND o.payer_kind = 'company' AND o.removed_utc IS NULL) THEN 1 ELSE 0 END,
                 CASE WHEN ISNULL(rf.folio_seq, 1) = 1 THEN 1 ELSE 0 END, CASE WHEN rf.folio_seq > 1 THEN rf.night_cap_paise END,
                 CASE WHEN ISNULL(ef.folio_seq, 1) = 1 THEN 1 ELSE 0 END
            FROM grp.group_account g
            JOIN inv.reservation r ON r.property_id = g.property_id
                 AND ((g.group_block_id IS NOT NULL AND r.group_block_id = g.group_block_id)
                      OR EXISTS (SELECT 1 FROM grp.member m WHERE m.group_id = g.group_id AND m.reservation_id = r.reservation_id))
            OUTER APPLY (SELECT TOP (1) f.folio_seq, f.night_cap_paise FROM bill.folio_route fr JOIN bill.folio f ON f.folio_id = fr.folio_id
                          WHERE fr.reservation_id = r.reservation_id AND fr.category = 'room' ORDER BY fr.seq DESC) rf
            OUTER APPLY (SELECT TOP (1) f.folio_seq FROM bill.folio_route fr JOIN bill.folio f ON f.folio_id = fr.folio_id
                          WHERE fr.reservation_id = r.reservation_id AND fr.category = 'extras' ORDER BY fr.seq DESC) ef
           WHERE g.property_id = @p AND g.status = 'Open' AND g.company_id IS NOT NULL AND r.status IN ('Held', 'Confirmed', 'InHouse')
             AND (g.company_id = @c OR (r.company_id = @c AND NOT EXISTS (SELECT 1 FROM bill.folio o WHERE o.reservation_id = r.reservation_id AND o.payer_kind = 'company' AND o.removed_utc IS NULL)))
             AND NOT EXISTS (SELECT 1 FROM @s x WHERE x.reservation_id = r.reservation_id);
        SELECT r.reservation_id, r.public_no, r.guest_name, r.status,
               ISNULL((SELECT SUM(CASE rc.kind WHEN 'payment' THEN rc.amount_paise WHEN 'refund' THEN -rc.amount_paise ELSE 0 END)
                         FROM pay.receipt rc JOIN bill.folio f ON f.folio_id = rc.folio_id
                        WHERE f.reservation_id = r.reservation_id AND (s.folio_id IS NULL OR f.folio_id = s.folio_id)), 0),
               ISNULL((SELECT SUM(rc.amount_paise)
                         FROM pay.receipt rc JOIN bill.folio f ON f.folio_id = rc.folio_id
                        WHERE f.reservation_id = r.reservation_id AND rc.kind = 'company-credit' AND (s.folio_id IS NULL OR f.folio_id = s.folio_id)), 0)
          FROM @s s JOIN inv.reservation r ON r.reservation_id = s.reservation_id
         WHERE s.group_id IS NULL
         ORDER BY r.public_no;
        SELECT f.reservation_id, c.charge_id, c.kind, c.service_date, c.label, c.amount_paise, c.tax_bps, c.tax_paise, c.reverses_charge_id
          FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id
          JOIN @s s ON s.reservation_id = f.reservation_id AND s.group_id IS NULL AND (s.folio_id IS NULL OR f.folio_id = s.folio_id)
         ORDER BY c.charge_id;
        -- SF2B-CAP (owner 2 Dec 2026, SFQ-2, migration 4964): an unposted night puts min(rate, the folio's per-night cap) on the company folio, GST at the slab of the FULL night (tax_bps); the guest's share is never company exposure
        SELECT n.reservation_id, n.night, CASE WHEN cfo.night_cap_paise IS NOT NULL AND cfo.night_cap_paise < n.rate_paise THEN cfo.night_cap_paise ELSE n.rate_paise END, n.tax_bps
          FROM inv.reservation_night n JOIN @s s ON s.reservation_id = n.reservation_id AND s.room_routed = 1
          LEFT JOIN bill.folio cfo ON cfo.folio_id = s.folio_id
         -- F8-INT: on a split stay a night already posted on ANY folio (e.g. on A before room was routed to the company folio) is not an
         -- unposted night of the company folio (no double count; single-folio stays unchanged: folio_id NULL).
         WHERE (s.folio_id IS NULL
            OR NOT EXISTS (SELECT 1 FROM bill.charge x JOIN bill.folio xf ON xf.folio_id = x.folio_id
                            WHERE xf.reservation_id = n.reservation_id AND x.kind = 'room' AND x.service_date = n.night))
           -- D31-3 (fix round 9): a night that will post FREE (the LAST complimentary record whose from-date has come is 'set': the rule of the night posting, InForceRecordAsync) adds no room money to any folio
           AND ISNULL((SELECT TOP (1) cs.kind FROM gst.stay_complimentary cs WHERE cs.reservation_id = n.reservation_id AND cs.from_date <= n.night ORDER BY cs.record_id DESC), '') <> 'set'
         ORDER BY n.reservation_id, n.night;
        -- F8-SF-DOMAIN end
        -- SF2B-ESTIMATE (meals20 audit finding 3): the meal-plan line of every night not yet posted, for THIS company folio only: a SEPARATE plan (MAP, AP) while the folio holds `extras`,
        -- a BUNDLED plan (CP) while it holds `room` (routes = highest seq, as above). Nights with a room line on any folio (DEC-335: also a reversed one, as the prototype), or with a plan line already posted (bill.meal_plan_night), are
        -- not unposted. TN2 (inventory note 4): a single-folio company stay (folio_id NULL, the whole stay counts) takes the plan lines of every unposted night too, wherever the routes point. The price is the dated one (PostMealPlanNights); guests = max(1, adults + children). The GST is taken by the application layer (food rate / room slab of rate + add-on).
        SELECT n.reservation_id, n.night, ISNULL(pp.amount_paise, 0), CASE WHEN r.adults + r.children < 1 THEN 1 ELSE r.adults + r.children END,
               CASE WHEN m.gst_treatment = 'bundled' AND fz.is_free = 0 THEN 1 ELSE 0 END, n.rate_paise -- D31-3: on a FREE night even a bundled plan posts as its own food line (the restaurant slab), on the extras route
          FROM @s s
          JOIN inv.reservation r ON r.reservation_id = s.reservation_id
          JOIN inv.reservation_night n ON n.reservation_id = s.reservation_id
          JOIN bill.reservation_meal_plan rm ON rm.reservation_id = s.reservation_id
          JOIN bill.meal_plan m ON m.meal_plan_id = rm.meal_plan_id
          CROSS APPLY (SELECT TOP (1) p.amount_paise FROM bill.meal_plan_price p WHERE p.meal_plan_id = m.meal_plan_id AND p.effective_from <= n.night ORDER BY p.effective_from DESC) pp
          CROSS APPLY (SELECT CASE WHEN ISNULL((SELECT TOP (1) cs.kind FROM gst.stay_complimentary cs WHERE cs.reservation_id = n.reservation_id AND cs.from_date <= n.night ORDER BY cs.record_id DESC), '') = 'set' THEN 1 ELSE 0 END AS is_free) fz
         WHERE r.status <> 'Departed' AND pp.amount_paise > 0
           AND NOT EXISTS (SELECT 1 FROM bill.meal_plan_night mn WHERE mn.reservation_id = n.reservation_id AND mn.service_date = n.night)
           AND (
                -- (a) an unposted night: no room line on any folio; the plan line goes where the route of its category points. DEC-335 (tn2 finding 5): a night reversed and not
                -- re-posted brings no plan either (PlanNightCandidatesAsync never posts one without a live room line)
                (NOT EXISTS (SELECT 1 FROM bill.charge x JOIN bill.folio xf ON xf.folio_id = x.folio_id
                              WHERE xf.reservation_id = n.reservation_id AND x.kind = 'room' AND x.service_date = n.night)
                 AND (s.folio_id IS NULL OR (SELECT TOP (1) fr.folio_id FROM bill.folio_route fr WHERE fr.reservation_id = s.reservation_id AND fr.category = CASE WHEN m.gst_treatment = 'bundled' AND fz.is_free = 0 THEN 'room' ELSE 'extras' END
                       ORDER BY fr.seq DESC) = s.folio_id))
                -- (b) a night POSTED but not yet given its plan line (by hand with PostRoomNight, or a close interrupted between the night step and the plan step): exactly what
                -- PlanNightCandidatesAsync will still post (in house, the business date, first room row of the date not before the plan was chosen). A separate plan lands on the
                -- extras route's folio, a bundled plan on the folio of the live room line; the night's own tax is already posted (it is not in the agreed nights above).
                OR (r.status = 'InHouse' AND n.night = (SELECT pr.business_date FROM inv.property pr WHERE pr.property_id = r.property_id)
                    AND EXISTS (SELECT 1 FROM bill.charge c JOIN bill.folio cf ON cf.folio_id = c.folio_id
                                 WHERE cf.reservation_id = n.reservation_id AND c.kind = 'room' AND c.service_date = n.night AND c.reverses_charge_id IS NULL
                                   AND c.posted_utc >= rm.updated_utc AND NOT EXISTS (SELECT 1 FROM bill.charge y WHERE y.reverses_charge_id = c.charge_id)
                                   AND (s.folio_id IS NULL
                                        OR (m.gst_treatment = 'bundled' AND fz.is_free = 0 AND cf.folio_id = s.folio_id)
                                        OR ((m.gst_treatment <> 'bundled' OR fz.is_free = 1) AND (SELECT TOP (1) fr.folio_id FROM bill.folio_route fr WHERE fr.reservation_id = s.reservation_id AND fr.category = 'extras'
                                                                               ORDER BY fr.seq DESC) = s.folio_id)))
                    AND NOT EXISTS (SELECT 1 FROM bill.charge e JOIN bill.folio ef ON ef.folio_id = e.folio_id
                                     WHERE ef.reservation_id = n.reservation_id AND e.kind = 'room' AND e.service_date = n.night AND e.reverses_charge_id IS NULL AND e.posted_utc < rm.updated_utc)))
         ORDER BY n.reservation_id, n.night;
        -- /SF2B-ESTIMATE
        SELECT g.group_id FROM grp.group_account g WHERE g.company_id = @c AND g.property_id = @p AND g.status = 'Open' ORDER BY g.group_id;
        SELECT reservation_id, group_id, to_guest, room_primary, room_cap, extras_primary FROM @s WHERE group_id IS NOT NULL ORDER BY reservation_id;
        """;

    public async Task<CompanyCreditFacts> LoadAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default)
    {
        if (tx is not null)
        {
            await using var cmd = Sql(tx).Command(FactsSql);
            return await ReadFactsAsync(cmd, propertyId, companyId, ct).ConfigureAwait(false);
        }

        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var c2 = connections.Command(FactsSql, conn);
        return await ReadFactsAsync(c2, propertyId, companyId, ct).ConfigureAwait(false);
    }

    private static async Task<CompanyCreditFacts> ReadFactsAsync(SqlCommand cmd, int propertyId, long companyId, CancellationToken ct)
    {
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@c", SqlDbType.BigInt, companyId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var businessDate = await rd.ReadAsync(ct).ConfigureAwait(false) ? D(rd, 0) : DateOnly.MinValue;
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var credits = new List<CompanyCreditReceiptRow>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            credits.Add(new CompanyCreditReceiptRow(rd.GetInt64(0), rd.GetInt64(1), rd.GetString(2), D(rd, 3), new Paise(rd.GetInt64(4)), S(rd, 5)));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var payments = new List<CompanyPaymentRow>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            payments.Add(new CompanyPaymentRow(rd.GetInt64(0), D(rd, 1), rd.GetString(2), rd.GetString(3), S(rd, 4), new Paise(rd.GetInt64(5)), rd.GetInt32(6),
                DateTime.SpecifyKind(rd.GetDateTime(7), DateTimeKind.Utc), new Paise(rd.GetInt64(8))));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var heads = new List<(long Id, string No, string Guest, string Status, Paise Paid, Paise Credit)>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            heads.Add((rd.GetInt64(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), new Paise(rd.GetInt64(4)), new Paise(rd.GetInt64(5))));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var lines = new List<(long ReservationId, PostedLine Line)>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            lines.Add((rd.GetInt64(0), new PostedLine(rd.GetInt64(1), BillingCodes.ParseChargeKind(rd.GetString(2)), D(rd, 3), rd.GetString(4), new Paise(rd.GetInt64(5)),
                rd.GetInt32(6), new Paise(rd.GetInt64(7)), rd.IsDBNull(8) ? null : rd.GetInt64(8))));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var nights = new List<(long ReservationId, DateOnly Night, Paise Rate, int Bps)>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            nights.Add((rd.GetInt64(0), D(rd, 1), new Paise(rd.GetInt64(2)), rd.GetInt32(3)));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var plans = new List<(long ReservationId, CompanyPlanNight Row)>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            plans.Add((rd.GetInt64(0), new CompanyPlanNight(D(rd, 1), rd.GetInt64(2), Convert.ToInt32(rd.GetValue(3), System.Globalization.CultureInfo.InvariantCulture), rd.GetInt32(4) == 1, rd.GetInt64(5))));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var groups = new List<long>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) groups.Add(rd.GetInt64(0));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var members = new List<CompanyMemberRow>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = rd.GetInt64(0);
            members.Add(new CompanyMemberRow(id, rd.GetInt64(1), rd.GetBoolean(2), rd.GetBoolean(3), rd.IsDBNull(4) ? null : new Paise(rd.GetInt64(4)), rd.GetBoolean(5),
                nights.Where(n => n.ReservationId == id).Select(n => (n.Night, n.Rate, n.Bps)).ToList(), plans.Where(p => p.ReservationId == id).Select(p => p.Row).ToList()));
        }
        var stays = heads.Select(h => new CompanyStayRow(h.Id, h.No, h.Guest, h.Status, lines.Where(l => l.ReservationId == h.Id).Select(l => l.Line).ToList(), h.Paid, h.Credit,
            nights.Where(n => n.ReservationId == h.Id).Select(n => (n.Night, n.Rate, n.Bps)).ToList(),
            plans.Where(p => p.ReservationId == h.Id).Select(p => p.Row).ToList())).ToList();
        return new CompanyCreditFacts(businessDate, credits, payments, stays, groups, members);
    }

    public async Task<(long GroupId, long CompanyId)?> BlockCompanyAsync(ICommandTransaction tx, int propertyId, long groupBlockId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("SELECT group_id, company_id FROM grp.group_account WHERE property_id = @p AND group_block_id = @b AND status = 'Open' AND company_id IS NOT NULL;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@b", SqlDbType.BigInt, groupBlockId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? (rd.GetInt64(0), rd.GetInt64(1)) : null;
    }

    // FIX10 + DEC-335: every company whose FactsSql figure above can hold this reservation: the payers of its live company folios; without one, its own company (member of a
    // master or not: a member's own share counts there); and the company of every open group master it belongs to (the master share). Rows come in company-id order (the lock order);
    // a company may appear twice (folio and master) and WatchAsync judges it once. A company that is both the member's own and the master's is listed once, as "group".
    private const string BilledSql = """
        DECLARE @ids TABLE(reservation_id BIGINT PRIMARY KEY);
        INSERT @ids(reservation_id) SELECT DISTINCT CAST(value AS BIGINT) FROM STRING_SPLIT(@r, ',');
        DECLARE @g TABLE(reservation_id BIGINT NOT NULL, group_id BIGINT NOT NULL, company_id BIGINT NOT NULL);
        INSERT @g(reservation_id, group_id, company_id)
          SELECT r.reservation_id, g.group_id, g.company_id FROM @ids i JOIN inv.reservation r ON r.reservation_id = i.reservation_id
            JOIN grp.group_account g ON g.property_id = r.property_id
           WHERE g.property_id = @p AND g.status = 'Open' AND g.company_id IS NOT NULL
             AND ((g.group_block_id IS NOT NULL AND g.group_block_id = r.group_block_id)
                  OR EXISTS (SELECT 1 FROM grp.member m WHERE m.group_id = g.group_id AND m.reservation_id = r.reservation_id));
        SELECT company_id, kind, subject_id FROM (
            SELECT f.payer_company_id AS company_id, 'stay' AS kind, f.reservation_id AS subject_id
              FROM @ids i JOIN inv.reservation r ON r.reservation_id = i.reservation_id JOIN bill.folio f ON f.reservation_id = r.reservation_id
             WHERE r.property_id = @p AND f.payer_kind = 'company' AND f.removed_utc IS NULL AND f.payer_company_id IS NOT NULL
            UNION
            SELECT r.company_id, 'stay', r.reservation_id FROM @ids i JOIN inv.reservation r ON r.reservation_id = i.reservation_id
             WHERE r.property_id = @p AND r.company_id IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM bill.folio o WHERE o.reservation_id = r.reservation_id AND o.payer_kind = 'company' AND o.removed_utc IS NULL)
               AND NOT EXISTS (SELECT 1 FROM @g x WHERE x.reservation_id = r.reservation_id AND x.company_id = r.company_id)
            UNION
            SELECT company_id, 'group', group_id FROM @g
        ) t ORDER BY company_id, kind DESC, subject_id;
        """;

    public Task<IReadOnlyList<BilledCompany>> BilledAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default)
        => BilledManyAsync(tx, propertyId, [reservationId], ct);

    public async Task<IReadOnlyList<BilledCompany>> BilledManyAsync(ICommandTransaction tx, int propertyId, IReadOnlyCollection<long> reservationIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reservationIds);
        await using var cmd = Sql(tx).Command(BilledSql);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@r", SqlDbType.VarChar, string.Join(',', reservationIds));
        var rows = new List<BilledCompany>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) rows.Add(new BilledCompany(rd.GetInt64(0), rd.GetString(1), rd.GetInt64(2)));
        return rows;
    }

    public async Task<long> InsertPaymentAsync(ICommandTransaction tx, NewCompanyPayment payment, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(payment);
        await using var cmd = Sql(tx).Command("""
            INSERT grp.company_payment(company_id, business_date, tender, reference, invoice_no, amount_paise, principal_id, recorded_utc, tds_paise)
            OUTPUT INSERTED.payment_id VALUES (@c, @d, @t, @r, @i, @a, @u, @utc, @tds);
            """);
        P(cmd, "@c", SqlDbType.BigInt, payment.CompanyId);
        P(cmd, "@d", SqlDbType.Date, payment.BusinessDate.ToDateTime(TimeOnly.MinValue));
        P(cmd, "@t", SqlDbType.VarChar, payment.Tender, 16);
        P(cmd, "@r", SqlDbType.NVarChar, payment.Reference, 120);
        P(cmd, "@i", SqlDbType.VarChar, payment.InvoiceNo, 16);
        P(cmd, "@a", SqlDbType.BigInt, payment.Amount.EnsureReceiptAmount().Value);
        P(cmd, "@u", SqlDbType.Int, payment.PrincipalId);
        P(cmd, "@utc", SqlDbType.DateTime2, payment.RecordedUtc);
        P(cmd, "@tds", SqlDbType.BigInt, payment.Tds.Value); // ACC-2 tds (migration 4242)
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }
}

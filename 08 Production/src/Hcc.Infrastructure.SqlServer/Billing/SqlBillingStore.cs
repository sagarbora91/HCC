using System.Data;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Domain.Payments;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Sql;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Billing;

/// <summary>
/// SQL Server implementation of <see cref="IBillingStore"/> (migration 0400 + the 0002 tables). Locks: UPDLOCK on the folio row
/// (all folio writers serialize), UPDLOCK + HOLDLOCK on the parent receipt for refunds (spike T06/C3) and on the room-night
/// business key (spike T07), UPDLOCK on the till row for every cash step. No insert-and-catch inside a transaction (§4 rule 8).
/// </summary>
public sealed class SqlBillingStore(SqlConnectionFactory connections) : IBillingStore
{
    private const string FolioColumns = """
        f.folio_id, r.property_id, r.reservation_id, r.status, r.arrival, r.departure, p.business_date, f.row_ver,
        CASE WHEN f.payer_kind = 'company' THEN f.payer_company_id
             WHEN EXISTS (SELECT 1 FROM bill.folio cf WHERE cf.reservation_id = f.reservation_id AND cf.folio_id <> f.folio_id
                           AND cf.payer_kind = 'company' AND cf.removed_utc IS NULL) THEN NULL
             ELSE r.company_id END
        """;
    // F8-INT (SF-CONTRACT §3 receipts, §7): the company of a folio = its payer company on a company folio; NULL on the other folios of a stay
    // that has a live company folio (company credit only on the company folio); otherwise the reservation's company account, as before.
    private const string LineColumns = "charge_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, reverses_charge_id, adjusts_charge_id, night_rest_of_charge_id, "
        + "CASE WHEN EXISTS (SELECT 1 FROM bill.charge_round_off ro WHERE ro.charge_id IN (charge.charge_id, charge.reverses_charge_id)) THEN 1 ELSE 0 END"; // 4991: round_off; SF2B-MEALS20: adjusts_charge_id (4961); SF2B-CAP: night_rest_of_charge_id (4964)
    private const string ReceiptColumns = "receipt_id, kind, method, amount_paise, business_date, refund_of, reference";
    private const string ApprovalColumns = """
        approval_id, property_id, action, folio_id, shift_id, target_kind, target_id, amount_paise, target_version, expected_paise, counted_paise,
        reason, status, requested_by, decided_by, expires_utc, result_id, row_ver
        """;
    private const string ShiftSelect = """
        SELECT s.shift_id, s.till_id, t.property_id, s.business_date, s.status, s.opening_float_paise, s.expected_paise, s.counted_paise,
               s.submitted_by, s.approval_id, s.row_ver
        FROM pay.shift s {0} JOIN pay.till t ON t.till_id = s.till_id
        """;

    private static SqlCommandTransaction Sql(ICommandTransaction tx) =>
        tx as SqlCommandTransaction ?? throw new InvalidOperationException("The billing store needs a SQL command transaction.");

    private static SqlCommand Cmd(ICommandTransaction tx, string sql) => Sql(tx).Command(sql);

    // ── folio ──

    public async Task<long> EnsureFolioAsync(ICommandTransaction tx, long reservationId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, """
            DECLARE @f BIGINT = (SELECT folio_id FROM bill.folio WITH (UPDLOCK, HOLDLOCK) WHERE reservation_id = @r AND folio_seq = 1); -- F8-SF-SERVER: the primary folio
            IF @f IS NULL
            BEGIN
              INSERT bill.folio(reservation_id) VALUES (@r);
              SET @f = SCOPE_IDENTITY();
            END
            SELECT @f;
            """);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = reservationId;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    public async Task<long?> FolioIdForReservationAsync(ICommandTransaction tx, long reservationId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT folio_id FROM bill.folio WHERE reservation_id = @r AND folio_seq = 1;" /* F8-SF-SERVER: primary */);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = reservationId;
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as long?;
    }

    /// <summary>F8-FIX: every folio of the reservation in seq order (split stay: A–D; the cancel guard sums them all).</summary>
    public async Task<IReadOnlyList<long>> FolioIdsForReservationAsync(ICommandTransaction tx, long reservationId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT folio_id FROM bill.folio WHERE reservation_id = @r ORDER BY folio_seq;");
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = reservationId;
        var ids = new List<long>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) ids.Add(rd.GetInt64(0));
        return ids;
    }

    public async Task<(long ReservationId, long FolioId)?> StayFolioAsync(ICommandTransaction tx, int propertyId, long stayId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT reservation_id, folio_id FROM gst.stay WHERE stay_id = @s AND property_id = @p;");
        cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = stayId;
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? (rd.GetInt64(0), rd.GetInt64(1)) : null;
    }

    public async Task<Paise?> ReservationNightlyRateAsync(ICommandTransaction tx, long reservationId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT nightly_rate_paise FROM inv.reservation WHERE reservation_id = @r;");
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = reservationId;
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is long v ? new Paise(v) : null;
    }

    public async Task<FolioHeader?> LockFolioAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, $"""
            SELECT {FolioColumns}
            FROM bill.folio f WITH (UPDLOCK, HOLDLOCK)
            JOIN inv.reservation r ON r.reservation_id = f.reservation_id
            JOIN inv.property p ON p.property_id = r.property_id
            WHERE f.folio_id = @f;
            """);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        return await ReadFolioHeaderAsync(cmd, ct).ConfigureAwait(false);
    }

    public async Task<string> TouchFolioAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "UPDATE bill.folio SET change_seq = change_seq + 1 OUTPUT INSERTED.row_ver WHERE folio_id = @f;");
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as byte[] ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
        return SqlValues.RowVersionToWire(v);
    }

    public async Task<IReadOnlyList<PostedLine>> LinesAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, $"SELECT {LineColumns} FROM bill.charge WHERE folio_id = @f ORDER BY charge_id;");
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        return await ReadListAsync(cmd, ReadLine, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PostedReceipt>> ReceiptsAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, $"SELECT {ReceiptColumns} FROM pay.receipt WHERE folio_id = @f ORDER BY receipt_id;");
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        return await ReadListAsync(cmd, r => ReadReceipt(r, 0), ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RecentReceipt>> RecentReceiptsAsync(ICommandTransaction tx, long folioId, DateTime sinceUtc, CancellationToken ct)
    {
        // AF-PAY08: uses IX_receipt_folio (folio_id); a folio has few receipts, the time filter is applied on that small set.
        await using var cmd = Cmd(tx, "SELECT receipt_id, kind, method, amount_paise, recorded_utc FROM pay.receipt WHERE folio_id = @f AND recorded_utc >= @s ORDER BY recorded_utc DESC, receipt_id DESC;");
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        cmd.Parameters.Add("@s", SqlDbType.DateTime2).Value = sinceUtc;
        return await ReadListAsync(cmd, rd => new RecentReceipt(rd.GetInt64(0), FolioTotals.ParseKind(rd.GetString(1)), rd.GetString(2), SqlValues.ReadPaise(rd, 3),
            DateTime.SpecifyKind(rd.GetDateTime(4), DateTimeKind.Utc)), ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ApprovalRow>> ApprovalsForFolioAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, $"SELECT {ApprovalColumns} FROM bill.approval WHERE folio_id = @f ORDER BY approval_id;");
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        return await ReadListAsync(cmd, ReadApproval, ct).ConfigureAwait(false);
    }

    public async Task<PostedLine?> FindRoomNightAsync(ICommandTransaction tx, long folioId, DateOnly serviceDate, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, $"""
            SELECT {LineColumns} FROM bill.charge WITH (UPDLOCK, HOLDLOCK)
            WHERE folio_id IN (SELECT y.folio_id FROM bill.folio y WHERE y.reservation_id = (SELECT x.reservation_id FROM bill.folio x WHERE x.folio_id = @f)) -- F8-INT: a night is one line on ANY folio of the stay
              AND service_date = @d AND kind = 'room' AND reverses_charge_id IS NULL AND reversed_by_charge_id IS NULL
              AND night_rest_of_charge_id IS NULL; -- SF2B-CAP: a capped night is a pair; the night is its cap line (the rest line is not a night)
            """);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        cmd.Parameters.Add("@d", SqlDbType.Date).Value = serviceDate;
        return (await ReadListAsync(cmd, ReadLine, ct).ConfigureAwait(false)).SingleOrDefault();
    }

    public async Task<(PostedLine Line, long FolioId)?> FindNightPartnerAsync(ICommandTransaction tx, long chargeId, CancellationToken ct) // SF2B-CAP (4964)
    {
        await using var cmd = Cmd(tx, $"""
            SELECT {LineColumns}, folio_id FROM bill.charge WITH (UPDLOCK, HOLDLOCK)
             WHERE (night_rest_of_charge_id = @c OR charge_id = (SELECT x.night_rest_of_charge_id FROM bill.charge x WHERE x.charge_id = @c))
               AND reverses_charge_id IS NULL AND reversed_by_charge_id IS NULL AND charge_id <> @c;
            """);
        cmd.Parameters.Add("@c", SqlDbType.BigInt).Value = chargeId;
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? (ReadLine(rd), rd.GetInt64(11)) : null;
    }

    // SF2B-INV (SFQ-8 with SFQ-5): charges of this folio that were moved away (original on the source folio, its reversal), in the command transaction
    /// <summary>SF2B-MEALS20 (SFQ-20): true when the folio's reservation has more than one live folio.</summary>
    public async Task<bool> IsSplitStayAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, """
            SELECT CASE WHEN (SELECT COUNT(*) FROM bill.folio x WHERE x.reservation_id = f.reservation_id AND x.removed_utc IS NULL) > 1 THEN 1 ELSE 0 END
              FROM bill.folio f WHERE f.folio_id = @f;
            """);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0, System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    public async Task<IReadOnlySet<long>> MovedAwayChargeIdsAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, """
            SELECT c.charge_id FROM bill.charge c
             WHERE c.folio_id = @f AND EXISTS (SELECT 1 FROM bill.charge_move m WHERE m.original_charge_id = c.charge_id OR m.reversal_charge_id = c.charge_id);
            """);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        var set = new HashSet<long>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) set.Add(rd.GetInt64(0));
        return set;
    }

    // SF3-A1: the same moves, read inside the command transaction (invoice print text: "Moved to / from folio X")
    public async Task<IReadOnlyList<ChargeMoveLink>> ChargeMovesAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, """
            SELECT m.original_charge_id, m.reversal_charge_id, m.new_charge_id, CHAR(64 + ff.folio_seq), CHAR(64 + tf.folio_seq), m.approved_by, u.display_name
              FROM bill.charge_move m JOIN bill.folio ff ON ff.folio_id = m.from_folio_id JOIN bill.folio tf ON tf.folio_id = m.to_folio_id
              LEFT JOIN plat.app_user u ON u.user_id = m.approved_by
             WHERE m.from_folio_id = @f OR m.to_folio_id = @f
             ORDER BY m.move_id;
            """);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        var list = new List<ChargeMoveLink>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new ChargeMoveLink(rd.GetInt64(0), rd.GetInt64(1), rd.GetInt64(2), rd.GetString(3), rd.GetString(4), rd.GetInt32(5), rd.IsDBNull(6) ? null : rd.GetString(6)));
        return list;
    }

    // SF2B-MOVE (SFQ-5): the moves that start or end on a folio, for the folio read (statement, sync)
    public async Task<IReadOnlyList<ChargeMoveLink>> ChargeMovesAsync(long folioId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("""
            SELECT m.original_charge_id, m.reversal_charge_id, m.new_charge_id, CHAR(64 + ff.folio_seq), CHAR(64 + tf.folio_seq), m.approved_by, u.display_name
              FROM bill.charge_move m JOIN bill.folio ff ON ff.folio_id = m.from_folio_id JOIN bill.folio tf ON tf.folio_id = m.to_folio_id
              LEFT JOIN plat.app_user u ON u.user_id = m.approved_by
             WHERE m.from_folio_id = @f OR m.to_folio_id = @f
             ORDER BY m.move_id;
            """, conn);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        var list = new List<ChargeMoveLink>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new ChargeMoveLink(rd.GetInt64(0), rd.GetInt64(1), rd.GetInt64(2), rd.GetString(3), rd.GetString(4), rd.GetInt32(5), rd.IsDBNull(6) ? null : rd.GetString(6)));
        return list;
    }

    // SF2B-MOVE (SFQ-5): the target folio letter of each 'line-move' approval filed on a folio
    public async Task<IReadOnlyDictionary<long, (string Current, string EnteredAs)>> ReceiptMethodChangesAsync(long folioId, CancellationToken ct) // SF3-B1 (4972)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("""
            SELECT c.receipt_id, c.to_method, r.method
              FROM bill.receipt_method_change c JOIN pay.receipt r ON r.receipt_id = c.receipt_id
             WHERE c.folio_id = @f AND c.change_id = (SELECT MAX(z.change_id) FROM bill.receipt_method_change z WHERE z.receipt_id = c.receipt_id);
            """, conn);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        var map = new Dictionary<long, (string, string)>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) map[rd.GetInt64(0)] = (rd.GetString(1), rd.GetString(2));
        return map;
    }

    public async Task<IReadOnlyDictionary<long, string>> MoveRequestTargetsAsync(long folioId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("""
            SELECT r.approval_id, CHAR(64 + tf.folio_seq), r.also_charge_ids
              FROM bill.charge_move_request r JOIN bill.approval a ON a.approval_id = r.approval_id JOIN bill.folio tf ON tf.folio_id = r.to_folio_id
             WHERE a.folio_id = @f;
            """, conn);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        var map = new Dictionary<long, string>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
        {
            var tokens = rd.GetString(2).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var choice = tokens.FirstOrDefault(t => t is "free" or "charge"); // DEC-328: the choice rides in the list as a word
            map[rd.GetInt64(0)] = rd.GetString(1) + "|" + choice + "|" + string.Join(',', tokens.Where(t => t.All(char.IsAsciiDigit)));
        }

        return map;
    }

    public async Task<long> InsertChargeAsync(ICommandTransaction tx, NewCharge c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        var folioId = await SqlSplitFolioStore.ResolveChargeFolioAsync(Sql(tx), c, ct).ConfigureAwait(false); // F8-SF-SERVER: route on a split stay
        await using var cmd = Cmd(tx, """
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, reverses_charge_id, posted_utc, principal_id, approval_id, adjusts_charge_id, night_rest_of_charge_id)
            OUTPUT INSERTED.charge_id VALUES (@f, @k, @d, @l, @a, @b, @t, @rev, @u, @p, @apr, @adj, @nr);
            """);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        cmd.Parameters.Add("@k", SqlDbType.VarChar, 12).Value = BillingCodes.Code(c.Kind);
        cmd.Parameters.Add("@d", SqlDbType.Date).Value = c.ServiceDate;
        cmd.Parameters.Add("@l", SqlDbType.NVarChar, 200).Value = c.Label;
        cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = c.Amount.EnsureFieldRange().Value;
        cmd.Parameters.Add("@b", SqlDbType.Int).Value = c.TaxBps;
        cmd.Parameters.Add("@t", SqlDbType.BigInt).Value = c.Tax.Value;
        cmd.Parameters.Add("@rev", SqlDbType.BigInt).Value = (object?)c.ReversesChargeId ?? DBNull.Value;
        Utc(cmd, "@u", c.PostedUtc);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = c.PrincipalId;
        cmd.Parameters.Add("@apr", SqlDbType.BigInt).Value = (object?)c.ApprovalId ?? DBNull.Value;
        cmd.Parameters.Add("@adj", SqlDbType.BigInt).Value = (object?)c.AdjustsChargeId ?? DBNull.Value; // SF2B-MEALS20 (SFQ-20)
        cmd.Parameters.Add("@nr", SqlDbType.BigInt).Value = (object?)c.NightRestOfChargeId ?? DBNull.Value; // SF2B-CAP (SFQ-2)
        var id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        if (folioId != c.FolioId) // F8-INT: a charge routed to another folio of a split stay changes THAT folio: bump its version (DEC-041 binding of its approvals)
        {
            await using var touch = Cmd(tx, "UPDATE bill.folio SET change_seq = change_seq + 1 WHERE folio_id = @f;");
            touch.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
            await touch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        if (c.RoundOff) // 4991: the paper bill's round-off line carries its own mark
        {
            await using var roundOff = Cmd(tx, "INSERT bill.charge_round_off(charge_id) VALUES (@c);");
            roundOff.Parameters.Add("@c", SqlDbType.BigInt).Value = id;
            await roundOff.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        if (c.ReversesChargeId is { } original) // 4686: the original is marked reversed (the one update the append-only trigger allows)
        {
            await using var mark = Cmd(tx, "UPDATE bill.charge SET reversed_by_charge_id = @r WHERE charge_id = @o AND reversed_by_charge_id IS NULL;");
            mark.Parameters.Add("@r", SqlDbType.BigInt).Value = id;
            mark.Parameters.Add("@o", SqlDbType.BigInt).Value = original;
            await mark.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return id;
    }

    public async Task<(long FolioId, string Version)?> ChargeFolioAsync(ICommandTransaction tx, long chargeId, CancellationToken ct) // F8D-LOW (L6)
    {
        await using var cmd = Cmd(tx, "SELECT c.folio_id, f.row_ver FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE c.charge_id = @c;");
        cmd.Parameters.Add("@c", SqlDbType.BigInt).Value = chargeId;
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return (rd.GetInt64(0), SqlValues.RowVersionToWire((byte[])rd.GetValue(1)));
    }

    public async Task<long> InsertReceiptAsync(ICommandTransaction tx, NewReceipt r, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(r);
        await using var cmd = Cmd(tx, """
            INSERT pay.receipt(folio_id, kind, method, amount_paise, refund_of, business_date, till_id, shift_id, reference, principal_id, recorded_utc, approval_id, company_id)
            OUTPUT INSERTED.receipt_id VALUES (@f, @k, @m, @a, @ro, @d, @till, @shift, @ref, @p, @u, @apr, @co);
            """);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = r.FolioId;
        cmd.Parameters.Add("@k", SqlDbType.VarChar, 16).Value = FolioTotals.KindCode(r.Kind);
        cmd.Parameters.Add("@m", SqlDbType.NVarChar, 60).Value = r.Tender;
        cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = r.Amount.EnsureReceiptAmount().Value;
        cmd.Parameters.Add("@ro", SqlDbType.BigInt).Value = (object?)r.RefundOf ?? DBNull.Value;
        cmd.Parameters.Add("@d", SqlDbType.Date).Value = r.BusinessDate;
        cmd.Parameters.Add("@till", SqlDbType.Int).Value = (object?)r.TillId ?? DBNull.Value;
        cmd.Parameters.Add("@shift", SqlDbType.BigInt).Value = (object?)r.ShiftId ?? DBNull.Value;
        cmd.Parameters.Add("@ref", SqlDbType.NVarChar, 120).Value = r.Reference;
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = r.PrincipalId;
        Utc(cmd, "@u", r.RecordedUtc);
        cmd.Parameters.Add("@apr", SqlDbType.BigInt).Value = (object?)r.ApprovalId ?? DBNull.Value;
        cmd.Parameters.Add("@co", SqlDbType.BigInt).Value = (object?)r.CompanyId ?? DBNull.Value;
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    public async Task<ReceiptLock?> LockReceiptAsync(ICommandTransaction tx, long receiptId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, $"SELECT folio_id, {ReceiptColumns} FROM pay.receipt WITH (UPDLOCK, HOLDLOCK) WHERE receipt_id = @r;");
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = receiptId;
        return (await ReadListAsync(cmd, rd => new ReceiptLock(rd.GetInt64(0), ReadReceipt(rd, 1)), ct).ConfigureAwait(false)).SingleOrDefault();
    }

    public async Task<string?> CurrentReceiptMethodAsync(ICommandTransaction tx, long receiptId, CancellationToken ct) // SF3-B1 (4972)
    {
        await using var cmd = Cmd(tx, "SELECT TOP (1) to_method FROM bill.receipt_method_change WHERE receipt_id = @r ORDER BY change_id DESC;");
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = receiptId;
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
    }

    public async Task<Paise> RefundedAsync(ICommandTransaction tx, long receiptId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT ISNULL(SUM(amount_paise), 0) FROM pay.receipt WHERE refund_of = @r AND kind = 'refund';");
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = receiptId;
        return new Paise((long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!);
    }

    // ── approvals ──

    public async Task<(long ApprovalId, string Version)> InsertApprovalAsync(ICommandTransaction tx, NewApproval a, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        await using var cmd = Cmd(tx, """
            INSERT bill.approval(property_id, action, folio_id, shift_id, target_kind, target_id, amount_paise, target_version, expected_paise, counted_paise,
                                 reason, status, requested_by, requested_utc, expires_utc)
            OUTPUT INSERTED.approval_id, INSERTED.row_ver
            VALUES (@p, @act, @f, @s, @tk, @tid, @a, @tv, @e, @c, @r, 'Pending', @u, @ru, @eu);
            """);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = a.PropertyId;
        cmd.Parameters.Add("@act", SqlDbType.VarChar, 24).Value = BillingCodes.Code(a.Action); // SF3-C1: 4982 widened bill.approval.action to 24 (stay-complimentary has 18 characters)
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = (object?)a.FolioId ?? DBNull.Value;
        cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = (object?)a.ShiftId ?? DBNull.Value;
        cmd.Parameters.Add("@tk", SqlDbType.VarChar, 8).Value = a.TargetKind;
        cmd.Parameters.Add("@tid", SqlDbType.BigInt).Value = a.TargetId;
        cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = a.Amount.Value;
        cmd.Parameters.Add("@tv", SqlDbType.Binary, 8).Value = a.TargetVersion is null ? DBNull.Value : SqlValues.RowVersionFromWire(a.TargetVersion);
        cmd.Parameters.Add("@e", SqlDbType.BigInt).Value = (object?)a.Expected?.Value ?? DBNull.Value;
        cmd.Parameters.Add("@c", SqlDbType.BigInt).Value = (object?)a.Counted?.Value ?? DBNull.Value;
        cmd.Parameters.Add("@r", SqlDbType.NVarChar, 200).Value = a.Reason;
        cmd.Parameters.Add("@u", SqlDbType.Int).Value = a.RequestedBy;
        Utc(cmd, "@ru", a.RequestedUtc);
        Utc(cmd, "@eu", a.ExpiresUtc);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        await rd.ReadAsync(ct).ConfigureAwait(false);
        return (rd.GetInt64(0), SqlValues.RowVersionToWire((byte[])rd[1]));
    }

    public Task<ApprovalRow?> PeekApprovalAsync(ICommandTransaction tx, long approvalId, CancellationToken ct) => ApprovalAsync(tx, approvalId, "", ct);

    public Task<ApprovalRow?> LockApprovalAsync(ICommandTransaction tx, long approvalId, CancellationToken ct) => ApprovalAsync(tx, approvalId, "WITH (UPDLOCK)", ct);

    private static async Task<ApprovalRow?> ApprovalAsync(ICommandTransaction tx, long approvalId, string hint, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, $"SELECT {ApprovalColumns} FROM bill.approval {hint} WHERE approval_id = @a;");
        cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = approvalId;
        return (await ReadListAsync(cmd, ReadApproval, ct).ConfigureAwait(false)).SingleOrDefault();
    }

    public async Task<string> UpdateApprovalAsync(ICommandTransaction tx, long approvalId, string expectedVersion, ApprovalChange c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        await using var cmd = Cmd(tx, """
            UPDATE bill.approval SET status = @s,
              decided_by = COALESCE(@db, decided_by), decided_utc = COALESCE(@du, decided_utc), decision_reason = COALESCE(@dr, decision_reason),
              executed_by = COALESCE(@eb, executed_by), executed_utc = COALESCE(@eu, executed_utc), result_id = COALESCE(@rid, result_id)
            OUTPUT INSERTED.row_ver
            WHERE approval_id = @a AND row_ver = @v;
            """);
        cmd.Parameters.Add("@s", SqlDbType.VarChar, 10).Value = c.Status.ToString();
        cmd.Parameters.Add("@db", SqlDbType.Int).Value = (object?)c.DecidedBy ?? DBNull.Value;
        UtcOrNull(cmd, "@du", c.DecidedUtc);
        cmd.Parameters.Add("@dr", SqlDbType.NVarChar, 200).Value = string.IsNullOrEmpty(c.DecisionReason) ? DBNull.Value : c.DecisionReason;
        cmd.Parameters.Add("@eb", SqlDbType.Int).Value = (object?)c.ExecutedBy ?? DBNull.Value;
        UtcOrNull(cmd, "@eu", c.ExecutedUtc);
        cmd.Parameters.Add("@rid", SqlDbType.BigInt).Value = (object?)c.ResultId ?? DBNull.Value;
        cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = approvalId;
        cmd.Parameters.Add("@v", SqlDbType.Binary, 8).Value = SqlValues.RowVersionFromWire(expectedVersion);
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as byte[];
        SqlValues.EnsureVersionMatched(v is null ? 0 : 1, "The approval request");
        return SqlValues.RowVersionToWire(v!);
    }

    // ── property, tills, shifts ──

    public async Task<DateOnly?> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT business_date FROM inv.property WHERE property_id = @p;");
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is DateTime d ? DateOnly.FromDateTime(d) : null;
    }

    public async Task<bool> TillCodeExistsAsync(ICommandTransaction tx, int propertyId, string code, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT COUNT(*) FROM pay.till WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND code = @c;");
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        cmd.Parameters.Add("@c", SqlDbType.VarChar, 20).Value = code;
        return (int)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))! > 0;
    }

    public async Task<TillRow> InsertTillAsync(ICommandTransaction tx, int propertyId, string code, string name, int principalId, DateTime createdUtc, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, """
            INSERT pay.till(property_id, code, name, created_by, created_utc)
            OUTPUT INSERTED.till_id, INSERTED.property_id, INSERTED.code, INSERTED.name, INSERTED.row_ver
            VALUES (@p, @c, @n, @u, @t);
            """);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        cmd.Parameters.Add("@c", SqlDbType.VarChar, 20).Value = code;
        cmd.Parameters.Add("@n", SqlDbType.NVarChar, 100).Value = name;
        cmd.Parameters.Add("@u", SqlDbType.Int).Value = principalId;
        Utc(cmd, "@t", createdUtc);
        return (await ReadListAsync(cmd, ReadTill, ct).ConfigureAwait(false)).Single();
    }

    public async Task<TillRow?> LockTillAsync(ICommandTransaction tx, int tillId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "SELECT till_id, property_id, code, name, row_ver FROM pay.till WITH (UPDLOCK, HOLDLOCK) WHERE till_id = @t;");
        cmd.Parameters.Add("@t", SqlDbType.Int).Value = tillId;
        return (await ReadListAsync(cmd, ReadTill, ct).ConfigureAwait(false)).SingleOrDefault();
    }

    public async Task<ShiftRow?> ActiveShiftAsync(ICommandTransaction tx, int tillId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, string.Format(System.Globalization.CultureInfo.InvariantCulture, ShiftSelect, "") + " WHERE s.till_id = @t AND s.status IN ('Open','Submitted');");
        cmd.Parameters.Add("@t", SqlDbType.Int).Value = tillId;
        return (await ReadListAsync(cmd, ReadShift, ct).ConfigureAwait(false)).SingleOrDefault();
    }

    public async Task<ShiftRow?> LastClosedShiftAsync(ICommandTransaction tx, int tillId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, string.Format(System.Globalization.CultureInfo.InvariantCulture, ShiftSelect, "").Replace("SELECT s.", "SELECT TOP (1) s.", StringComparison.Ordinal)
            + " WHERE s.till_id = @t AND s.status = 'Closed' ORDER BY s.shift_id DESC;");
        cmd.Parameters.Add("@t", SqlDbType.Int).Value = tillId;
        return (await ReadListAsync(cmd, ReadShift, ct).ConfigureAwait(false)).SingleOrDefault();
    }

    public Task<ShiftRow?> PeekShiftAsync(ICommandTransaction tx, long shiftId, CancellationToken ct) => ShiftAsync(tx, shiftId, "", ct);

    public Task<ShiftRow?> LockShiftAsync(ICommandTransaction tx, long shiftId, CancellationToken ct) => ShiftAsync(tx, shiftId, "WITH (UPDLOCK)", ct);

    private static async Task<ShiftRow?> ShiftAsync(ICommandTransaction tx, long shiftId, string hint, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, string.Format(System.Globalization.CultureInfo.InvariantCulture, ShiftSelect, hint) + " WHERE s.shift_id = @s;");
        cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = shiftId;
        return (await ReadListAsync(cmd, ReadShift, ct).ConfigureAwait(false)).SingleOrDefault();
    }

    public async Task<ShiftRow> InsertShiftAsync(ICommandTransaction tx, int tillId, DateOnly businessDate, Paise openingFloat, long? previousShiftId, int principalId,
        DateTime openedUtc, CancellationToken ct)
    {
        long id;
        await using (var cmd = Cmd(tx, """
            INSERT pay.shift(till_id, business_date, status, opening_float_paise, previous_shift_id, opened_by, opened_utc)
            OUTPUT INSERTED.shift_id VALUES (@t, @d, 'Open', @f, @prev, @u, @o);
            """))
        {
            cmd.Parameters.Add("@t", SqlDbType.Int).Value = tillId;
            cmd.Parameters.Add("@d", SqlDbType.Date).Value = businessDate;
            cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = openingFloat.EnsureFieldRange().Value;
            cmd.Parameters.Add("@prev", SqlDbType.BigInt).Value = (object?)previousShiftId ?? DBNull.Value;
            cmd.Parameters.Add("@u", SqlDbType.Int).Value = principalId;
            Utc(cmd, "@o", openedUtc);
            id = (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        }

        return (await PeekShiftAsync(tx, id, ct).ConfigureAwait(false))!;
    }

    public async Task<ShiftRow> UpdateShiftAsync(ICommandTransaction tx, long shiftId, string expectedVersion, ShiftUpdate u, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(u);
        await using (var cmd = Cmd(tx, """
            UPDATE pay.shift SET status = @st, expected_paise = @e, counted_paise = @c,
              submitted_by = COALESCE(@sb, submitted_by), submitted_utc = COALESCE(@su, submitted_utc), difference_reason = COALESCE(@r, difference_reason),
              approval_id = @a, closed_by = @cb, closed_utc = @cu
            WHERE shift_id = @s AND row_ver = @v;
            """))
        {
            cmd.Parameters.Add("@st", SqlDbType.VarChar, 10).Value = u.Status;
            cmd.Parameters.Add("@e", SqlDbType.BigInt).Value = (object?)u.Expected?.Value ?? DBNull.Value;
            cmd.Parameters.Add("@c", SqlDbType.BigInt).Value = (object?)u.Counted?.Value ?? DBNull.Value;
            cmd.Parameters.Add("@sb", SqlDbType.Int).Value = (object?)u.SubmittedBy ?? DBNull.Value;
            UtcOrNull(cmd, "@su", u.SubmittedUtc);
            cmd.Parameters.Add("@r", SqlDbType.NVarChar, 200).Value = (object?)u.Reason ?? DBNull.Value;
            cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = (object?)u.ApprovalId ?? DBNull.Value;
            cmd.Parameters.Add("@cb", SqlDbType.Int).Value = (object?)u.ClosedBy ?? DBNull.Value;
            UtcOrNull(cmd, "@cu", u.ClosedUtc);
            cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = shiftId;
            cmd.Parameters.Add("@v", SqlDbType.Binary, 8).Value = SqlValues.RowVersionFromWire(expectedVersion);
            SqlValues.EnsureVersionMatched(await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false), "The shift");
        }

        return (await PeekShiftAsync(tx, shiftId, ct).ConfigureAwait(false))!;
    }

    public async Task SetShiftHandoverAsync(ICommandTransaction tx, long shiftId, Paise handoverCount, string? reason, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, "UPDATE pay.shift SET handover_counted_paise = @h, handover_reason = @r WHERE shift_id = @s;");
        cmd.Parameters.Add("@h", SqlDbType.BigInt).Value = handoverCount.EnsureFieldRange().Value;
        cmd.Parameters.Add("@r", SqlDbType.NVarChar, 200).Value = string.IsNullOrEmpty(reason) ? DBNull.Value : reason;
        cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = shiftId;
        if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1) throw new InvalidOperationException("Shift not found.");
    }

    public async Task<long> InsertMovementAsync(ICommandTransaction tx, NewMovement m, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(m);
        await using var cmd = Cmd(tx, """
            INSERT pay.cash_movement(shift_id, till_id, business_date, kind, source_type, source_id, amount_paise, label, reference, principal_id, recorded_utc)
            OUTPUT INSERTED.movement_id VALUES (@s, @t, @d, @k, @st, @sid, @a, @l, @r, @p, @u);
            """);
        cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = m.ShiftId;
        cmd.Parameters.Add("@t", SqlDbType.Int).Value = m.TillId;
        cmd.Parameters.Add("@d", SqlDbType.Date).Value = m.BusinessDate;
        cmd.Parameters.Add("@k", SqlDbType.VarChar, 16).Value = CashDrawer.Code(m.Kind);
        cmd.Parameters.Add("@st", SqlDbType.VarChar, 16).Value = m.SourceType;
        cmd.Parameters.Add("@sid", SqlDbType.BigInt).Value = m.SourceId;
        cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = m.Amount.Value;
        cmd.Parameters.Add("@l", SqlDbType.NVarChar, 200).Value = m.Label;
        cmd.Parameters.Add("@r", SqlDbType.NVarChar, 120).Value = m.Reference;
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = m.PrincipalId;
        Utc(cmd, "@u", m.RecordedUtc);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    public async Task<IReadOnlyList<MovementRow>> MovementsAsync(ICommandTransaction tx, long shiftId, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, MovementSql);
        cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = shiftId;
        return await ReadListAsync(cmd, ReadMovement, ct).ConfigureAwait(false);
    }

    private const string MovementSql = "SELECT movement_id, kind, source_type, source_id, amount_paise, label, reference, business_date FROM pay.cash_movement WHERE shift_id = @s ORDER BY movement_id;";

    public async Task InsertShiftCountAsync(ICommandTransaction tx, long shiftId, Paise expected, Paise counted, string? denominationsJson, string? reason,
        long? approvalId, int principalId, DateTime submittedUtc, CancellationToken ct)
    {
        await using var cmd = Cmd(tx, """
            INSERT pay.shift_count(shift_id, expected_paise, counted_paise, denominations, reason, approval_id, submitted_by, submitted_utc)
            VALUES (@s, @e, @c, @dn, @r, @a, @p, @u);
            """);
        cmd.Parameters.Add("@s", SqlDbType.BigInt).Value = shiftId;
        cmd.Parameters.Add("@e", SqlDbType.BigInt).Value = expected.Value;
        cmd.Parameters.Add("@c", SqlDbType.BigInt).Value = counted.Value;
        cmd.Parameters.Add("@dn", SqlDbType.NVarChar, 400).Value = (object?)denominationsJson ?? DBNull.Value;
        cmd.Parameters.Add("@r", SqlDbType.NVarChar, 200).Value = (object?)reason ?? DBNull.Value;
        cmd.Parameters.Add("@a", SqlDbType.BigInt).Value = (object?)approvalId ?? DBNull.Value;
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = principalId;
        Utc(cmd, "@u", submittedUtc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // ── queries ──

    public async Task<FolioSnapshot?> ReadFolioAsync(long folioId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        // One snapshot of header, lines, receipts and approvals (SNAPSHOT isolation is not enabled; a short serializable read keeps them consistent).
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        SqlCommand C(string sql)
        {
            var c = connections.Command(sql, conn, tx);
            c.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
            return c;
        }

        FolioHeader? header;
        await using (var h = C($"""
            SELECT {FolioColumns} FROM bill.folio f
            JOIN inv.reservation r ON r.reservation_id = f.reservation_id JOIN inv.property p ON p.property_id = r.property_id
            WHERE f.folio_id = @f;
            """))
            header = await ReadFolioHeaderAsync(h, ct).ConfigureAwait(false);
        if (header is null) return null;
        IReadOnlyList<PostedLine> lines;
        IReadOnlyList<PostedReceipt> receipts;
        IReadOnlyList<ApprovalRow> approvals;
        await using (var l = C($"SELECT {LineColumns} FROM bill.charge WHERE folio_id = @f ORDER BY charge_id;")) lines = await ReadListAsync(l, ReadLine, ct).ConfigureAwait(false);
        await using (var r = C($"SELECT {ReceiptColumns} FROM pay.receipt WHERE folio_id = @f ORDER BY receipt_id;")) receipts = await ReadListAsync(r, rd => ReadReceipt(rd, 0), ct).ConfigureAwait(false);
        await using (var a = C($"SELECT {ApprovalColumns} FROM bill.approval WHERE folio_id = @f ORDER BY approval_id;")) approvals = await ReadListAsync(a, ReadApproval, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new FolioSnapshot(header, lines, receipts, approvals);
    }

    public async Task<(ShiftRow Shift, IReadOnlyList<MovementRow> Movements)?> ReadShiftAsync(long shiftId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        ShiftRow? shift;
        await using (var s = connections.Command(string.Format(System.Globalization.CultureInfo.InvariantCulture, ShiftSelect, "") + " WHERE s.shift_id = @s;", conn, tx))
        {
            s.Parameters.Add("@s", SqlDbType.BigInt).Value = shiftId;
            shift = (await ReadListAsync(s, ReadShift, ct).ConfigureAwait(false)).SingleOrDefault();
        }

        if (shift is null) return null;
        await using var m = connections.Command(MovementSql, conn, tx);
        m.Parameters.Add("@s", SqlDbType.BigInt).Value = shiftId;
        var movements = await ReadListAsync(m, ReadMovement, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return (shift, movements);
    }

    public async Task<IReadOnlyList<PostedReceipt>> ReceiptsOnAsync(int propertyId, DateOnly businessDate, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT x.receipt_id, x.kind, x.method, x.amount_paise, x.business_date, x.refund_of, x.reference
            FROM pay.receipt x JOIN bill.folio f ON f.folio_id = x.folio_id JOIN inv.reservation r ON r.reservation_id = f.reservation_id
            WHERE r.property_id = @p AND x.business_date = @d ORDER BY x.receipt_id;
            """, conn);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        cmd.Parameters.Add("@d", SqlDbType.Date).Value = businessDate;
        return await ReadListAsync(cmd, rd => ReadReceipt(rd, 0), ct).ConfigureAwait(false);
    }

    // ── W4-3 sync reads ──

    public async Task<ReservationFolioRef?> FindReservationFolioAsync(int propertyId, long reservationId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT r.reservation_id, f.folio_id, s.stay_id, s.row_ver
            FROM inv.reservation r
            LEFT JOIN bill.folio f ON f.reservation_id = r.reservation_id AND f.folio_seq = 1
            LEFT JOIN gst.stay s ON s.reservation_id = r.reservation_id
            WHERE r.reservation_id = @r AND r.property_id = @p;
            """, conn);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = reservationId;
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return new ReservationFolioRef(rd.GetInt64(0), rd.IsDBNull(1) ? null : rd.GetInt64(1), rd.IsDBNull(2) ? null : rd.GetInt64(2),
            rd.IsDBNull(3) ? null : SqlValues.RowVersionToWire((byte[])rd[3]));
    }

    /// <summary>
    /// The cashier's folio list (D5): in-house stays, today's confirmed arrivals and today's departures. Wave D5 (leftover of
    /// A09-18): it used to be one <c>OR</c> over the whole of <c>inv.reservation</c> joined to the whole of <c>gst.stay</c> (two full
    /// scans that grow with every booking the hotel ever had). Each of the three groups is now found by its own index — the in-house
    /// filtered index <c>IX_reservation_inhouse</c>, the Confirmed filtered index <c>IX_reservation_confirmed</c> (3930) and
    /// <c>IX_stay_checked_out</c> (4030) — and the groups are disjoint by status, so <c>UNION ALL</c> keeps every row once. Same
    /// rows, same order (<c>DeskListQuerySqlTests</c>). Public for those tests, like <c>SqlHousekeepingReadStore.BoardSql</c>.
    /// </summary>
    public const string DeskFoliosSql = """
        DECLARE @bd DATE = (SELECT business_date FROM inv.property WHERE property_id = @p);
        SELECT @bd;
        SELECT r.reservation_id, r.public_no, r.status, r.guest_name, COALESCE(cur.room_id, r.room_id), COALESCE(cur.room_no, rm.room_no), t.code,
               r.arrival, r.departure, r.adults, r.children, r.source, r.nightly_rate_paise, s.stay_id, f.folio_id, r.company_name, r.company_gstin
        FROM (SELECT x.reservation_id FROM inv.reservation x WHERE x.property_id = @p AND x.status = 'InHouse'
              UNION ALL
              SELECT x.reservation_id FROM inv.reservation x WHERE x.property_id = @p AND x.status = 'Confirmed' AND x.arrival <= @bd AND x.departure > @bd
              UNION ALL
              SELECT x.reservation_id FROM gst.stay d JOIN inv.reservation x ON x.reservation_id = d.reservation_id
              WHERE d.checked_out_date = @bd AND x.property_id = @p AND x.status = 'Departed') k
          JOIN inv.reservation r ON r.reservation_id = k.reservation_id
          LEFT JOIN inv.room rm ON rm.room_id = r.room_id
          LEFT JOIN inv.room_type t ON t.room_type_id = r.room_type_id
          LEFT JOIN gst.stay s ON s.reservation_id = r.reservation_id
          LEFT JOIN bill.folio f ON f.reservation_id = r.reservation_id AND f.folio_seq = 1
          OUTER APPLY (SELECT TOP (1) sg.room_id, sr.room_no FROM gst.stay_segment sg JOIN inv.room sr ON sr.room_id = sg.room_id
                       WHERE sg.stay_id = s.stay_id AND sg.to_date IS NULL) cur
        ORDER BY COALESCE(cur.room_no, rm.room_no), r.reservation_id;
        """;

    public async Task<(DateOnly? BusinessDate, IReadOnlyList<DeskFolioRow> Rows)> ListDeskFoliosAsync(int propertyId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command(DeskFoliosSql, conn);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        DateOnly? date = null;
        if (await rd.ReadAsync(ct).ConfigureAwait(false) && !rd.IsDBNull(0)) date = DateOnly.FromDateTime(rd.GetDateTime(0));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        var rows = new List<DeskFolioRow>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            rows.Add(new DeskFolioRow(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.IsDBNull(4) ? null : rd.GetInt32(4), rd.IsDBNull(5) ? null : rd.GetString(5), rd.IsDBNull(6) ? null : rd.GetString(6),
                DateOnly.FromDateTime(rd.GetDateTime(7)), DateOnly.FromDateTime(rd.GetDateTime(8)), rd.GetByte(9), rd.GetByte(10), rd.GetString(11),
                rd.IsDBNull(12) ? null : rd.GetInt64(12), rd.IsDBNull(13) ? null : rd.GetInt64(13), rd.IsDBNull(14) ? null : rd.GetInt64(14),
                rd.IsDBNull(15) ? null : rd.GetString(15), rd.IsDBNull(16) ? null : rd.GetString(16)));
        return (date, rows);
    }

    public async Task<CashDeskRead> ReadCashDeskAsync(int propertyId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        DateOnly? date;
        await using (var d = connections.Command("SELECT business_date FROM inv.property WHERE property_id = @p;", conn, tx))
        {
            d.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
            date = await d.ExecuteScalarAsync(ct).ConfigureAwait(false) is DateTime dt ? DateOnly.FromDateTime(dt) : null;
        }

        IReadOnlyList<TillRow> tills;
        await using (var t = connections.Command("SELECT till_id, property_id, code, name, row_ver FROM pay.till WHERE property_id = @p ORDER BY till_id;", conn, tx))
        {
            t.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
            tills = await ReadListAsync(t, ReadTill, ct).ConfigureAwait(false);
        }

        async Task<CashDeskShiftRead?> ShiftAsync(int tillId, string where)
        {
            ShiftRow? shift;
            string? reason;
            int? closedBy;
            int openedBy;
            Paise? handover;
            string? handoverReason;
            await using (var s = connections.Command($"""
                SELECT TOP (1) s.shift_id, s.till_id, t.property_id, s.business_date, s.status, s.opening_float_paise, s.expected_paise, s.counted_paise,
                       s.submitted_by, s.approval_id, s.row_ver, s.difference_reason, s.closed_by, s.opened_by, s.handover_counted_paise, s.handover_reason
                FROM pay.shift s JOIN pay.till t ON t.till_id = s.till_id
                WHERE s.till_id = @t AND {where} ORDER BY s.shift_id DESC;
                """, conn, tx))
            {
                s.Parameters.Add("@t", SqlDbType.Int).Value = tillId;
                await using var rd = await s.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
                shift = ReadShift(rd);
                reason = rd.IsDBNull(11) ? null : rd.GetString(11);
                closedBy = rd.IsDBNull(12) ? null : rd.GetInt32(12);
                openedBy = rd.GetInt32(13);
                handover = rd.IsDBNull(14) ? null : SqlValues.ReadPaise(rd, 14);
                handoverReason = rd.IsDBNull(15) ? null : rd.GetString(15);
            }

            ApprovalRow? approval = null;
            if (shift.ApprovalId is { } aid)
            {
                await using var a = connections.Command($"SELECT {ApprovalColumns} FROM bill.approval WHERE approval_id = @a;", conn, tx);
                a.Parameters.Add("@a", SqlDbType.BigInt).Value = aid;
                approval = (await ReadListAsync(a, ReadApproval, ct).ConfigureAwait(false)).SingleOrDefault();
            }

            return new CashDeskShiftRead(shift, reason, closedBy, approval, openedBy, handover, handoverReason);
        }

        var list = new List<CashDeskTillRead>();
        foreach (var till in tills)
            list.Add(new CashDeskTillRead(till, await ShiftAsync(till.TillId, "s.status IN ('Open','Submitted')").ConfigureAwait(false),
                await ShiftAsync(till.TillId, "s.status = 'Closed'").ConfigureAwait(false)));
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new CashDeskRead(date, list);
    }

    // ── readers ──

    private static async Task<IReadOnlyList<T>> ReadListAsync<T>(SqlCommand cmd, Func<SqlDataReader, T> read, CancellationToken ct)
    {
        var list = new List<T>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(read(rd));
        return list;
    }

    private static async Task<FolioHeader?> ReadFolioHeaderAsync(SqlCommand cmd, CancellationToken ct)
        => (await ReadListAsync(cmd, rd => new FolioHeader(rd.GetInt64(0), rd.GetInt32(1), rd.GetInt64(2), rd.GetString(3), rd.GetFieldValue<DateOnly>(4),
            rd.GetFieldValue<DateOnly>(5), rd.GetFieldValue<DateOnly>(6), SqlValues.RowVersionToWire((byte[])rd[7]), rd.IsDBNull(8) ? null : rd.GetInt64(8)), ct)
            .ConfigureAwait(false)).SingleOrDefault();

    private static PostedLine ReadLine(SqlDataReader rd) => new(rd.GetInt64(0), BillingCodes.ParseChargeKind(rd.GetString(1)), rd.GetFieldValue<DateOnly>(2),
        rd.GetString(3), SqlValues.ReadPaise(rd, 4), rd.GetInt32(5), SqlValues.ReadPaise(rd, 6), rd.IsDBNull(7) ? null : rd.GetInt64(7), rd.IsDBNull(8) ? null : rd.GetInt64(8), rd.IsDBNull(9) ? null : rd.GetInt64(9), rd.GetInt32(10) == 1);

    private static PostedReceipt ReadReceipt(SqlDataReader rd, int o) => new(rd.GetInt64(o), FolioTotals.ParseKind(rd.GetString(o + 1)), rd.GetString(o + 2),
        SqlValues.ReadPaise(rd, o + 3), rd.GetFieldValue<DateOnly>(o + 4), rd.IsDBNull(o + 5) ? null : rd.GetInt64(o + 5), rd.GetString(o + 6));

    private static ApprovalRow ReadApproval(SqlDataReader rd) => new(rd.GetInt64(0), rd.GetInt32(1), BillingCodes.ParseAction(rd.GetString(2)),
        rd.IsDBNull(3) ? null : rd.GetInt64(3), rd.IsDBNull(4) ? null : rd.GetInt64(4), rd.GetString(5), rd.GetInt64(6), SqlValues.ReadPaise(rd, 7),
        rd.IsDBNull(8) ? null : SqlValues.RowVersionToWire((byte[])rd[8]), rd.IsDBNull(9) ? null : SqlValues.ReadPaise(rd, 9),
        rd.IsDBNull(10) ? null : SqlValues.ReadPaise(rd, 10), rd.GetString(11), BillingCodes.ParseStatus(rd.GetString(12)), rd.GetInt32(13),
        rd.IsDBNull(14) ? null : rd.GetInt32(14), DateTime.SpecifyKind(rd.GetDateTime(15), DateTimeKind.Utc), rd.IsDBNull(16) ? null : rd.GetInt64(16),
        SqlValues.RowVersionToWire((byte[])rd[17]));

    private static TillRow ReadTill(SqlDataReader rd) => new(rd.GetInt32(0), rd.GetInt32(1), rd.GetString(2), rd.GetString(3), SqlValues.RowVersionToWire((byte[])rd[4]));

    private static ShiftRow ReadShift(SqlDataReader rd) => new(rd.GetInt64(0), rd.GetInt32(1), rd.GetInt32(2), rd.GetFieldValue<DateOnly>(3), rd.GetString(4),
        SqlValues.ReadPaise(rd, 5), rd.IsDBNull(6) ? null : SqlValues.ReadPaise(rd, 6), rd.IsDBNull(7) ? null : SqlValues.ReadPaise(rd, 7),
        rd.IsDBNull(8) ? null : rd.GetInt32(8), rd.IsDBNull(9) ? null : rd.GetInt64(9), SqlValues.RowVersionToWire((byte[])rd[10]));

    private static MovementRow ReadMovement(SqlDataReader rd) => new(rd.GetInt64(0), CashDrawer.Parse(rd.GetString(1)), rd.GetString(2), rd.GetInt64(3),
        SqlValues.ReadPaise(rd, 4), rd.GetString(5), rd.GetString(6), rd.GetFieldValue<DateOnly>(7));

    private static void Utc(SqlCommand cmd, string name, DateTime value)
    {
        var p = cmd.Parameters.Add(name, SqlDbType.DateTime2);
        p.Scale = 3;
        p.Value = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value;
    }

    private static void UtcOrNull(SqlCommand cmd, string name, DateTime? value)
    {
        if (value is { } v) Utc(cmd, name, v);
        else cmd.Parameters.Add(name, SqlDbType.DateTime2).Value = DBNull.Value;
    }
}

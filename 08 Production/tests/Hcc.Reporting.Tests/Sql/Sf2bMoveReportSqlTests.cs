// [SF2B-MOVE] SFQ-5: a charge moved to another folio (reversal + identical line, linked in bill.charge_move) must not look like a correction or a void in any report that
// counts them, and must not be counted twice. Real SELECTs of the allowances / voids report and the room-service lines report on a disposable HccTest_* database; the
// rows are the ones the move command writes (original, reversal of the ORIGINAL's kind, identical new line), a plain correction and a plain void sit beside them as controls.
using Hcc.Application.Billing;
using Hcc.Application.Reporting.Rpt;
using Hcc.Reporting.Reports.MeasDaily;
using Hcc.Reporting.Reports.P2A;

namespace Hcc.Reporting.Tests.Sql;

[Trait("Category", "Sql")]
public sealed class Sf2bMoveReportSqlTests(ReportDatabase db) : IClassFixture<ReportDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static BoundParams Bound() => new(new Dictionary<string, string>(), new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 24));

    private async Task SeedAsync()
    {
        var p = db.PropertyId;
        var own = db.Users["OWN"];
        await db.ScalarAsync($"""
            DECLARE @p INT = {p};
            INSERT inv.reservation(property_id, public_no, guest_name, arrival, departure, status) VALUES (@p, 'MV-1', N'Move Guest', '2026-10-23', '2026-10-26', 'InHouse');
            DECLARE @r BIGINT = SCOPE_IDENTITY();
            INSERT bill.folio(reservation_id, folio_seq, payer_kind) VALUES (@r, 1, 'guest');
            DECLARE @fa BIGINT = SCOPE_IDENTITY();
            INSERT bill.folio(reservation_id, folio_seq, payer_kind, payer_name) VALUES (@r, 2, 'guest', N'Brother');
            DECLARE @fb BIGINT = SCOPE_IDENTITY();
            -- the move: original laundry (A) reversed (A) and posted again (B); a line-move approval; the link row
            INSERT bill.approval(property_id, action, folio_id, target_kind, target_id, amount_paise, target_version, reason, status, requested_by, decided_by, requested_utc, decided_utc, expires_utc, executed_by, executed_utc)
              VALUES (@p, 'line-move', @fa, 'charge', 0, 50000, NULL, N'Brother pays his laundry', 'Executed', {own}, NULL, '2026-10-24 08:00', '2026-10-24 08:00', '2026-10-25 08:00', {own}, '2026-10-24 08:00');
            DECLARE @ap BIGINT = SCOPE_IDENTITY();
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise) VALUES (@fa, 'service', '2026-10-24', N'Laundry', 50000, 1800, 9000);
            DECLARE @o BIGINT = SCOPE_IDENTITY();
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, reverses_charge_id, approval_id) VALUES (@fa, 'service', '2026-10-24', N'Moved to folio B · Laundry', -50000, 1800, -9000, @o, @ap);
            DECLARE @rv BIGINT = SCOPE_IDENTITY();
            UPDATE bill.charge SET reversed_by_charge_id = @rv WHERE charge_id = @o;
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise) VALUES (@fb, 'service', '2026-10-24', N'Laundry', 50000, 1800, 9000);
            DECLARE @n BIGINT = SCOPE_IDENTITY();
            INSERT bill.charge_move(property_id, reservation_id, original_charge_id, reversal_charge_id, new_charge_id, from_folio_id, to_folio_id, approval_id, reason, moved_by, approved_by, moved_utc)
              VALUES (@p, @r, @o, @rv, @n, @fa, @fb, @ap, N'Brother pays his laundry', {own}, {own}, '2026-10-24 08:00');
            -- a moved discount: original (A), reversal (A, kind discount, +), identical new discount (B)
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise) VALUES (@fa, 'discount', '2026-10-24', N'Discount · Loyalty', -20000, 1800, -3600);
            DECLARE @do BIGINT = SCOPE_IDENTITY();
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, reverses_charge_id, approval_id) VALUES (@fa, 'discount', '2026-10-24', N'Moved to folio B · Discount · Loyalty', 20000, 1800, 3600, @do, @ap);
            DECLARE @drv BIGINT = SCOPE_IDENTITY();
            UPDATE bill.charge SET reversed_by_charge_id = @drv WHERE charge_id = @do;
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise) VALUES (@fb, 'discount', '2026-10-24', N'Discount · Loyalty', -20000, 1800, -3600);
            DECLARE @dn BIGINT = SCOPE_IDENTITY();
            INSERT bill.charge_move(property_id, reservation_id, original_charge_id, reversal_charge_id, new_charge_id, from_folio_id, to_folio_id, approval_id, reason, moved_by, approved_by, moved_utc)
              VALUES (@p, @r, @do, @drv, @dn, @fa, @fb, @ap, N'Brother pays his laundry', {own}, {own}, '2026-10-24 08:00');
            -- controls: a plain void (a food line reversed by a correction) stays a void
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise) VALUES (@fa, 'service', '2026-10-24', N'Minibar', 5000, 500, 250);
            DECLARE @mb BIGINT = SCOPE_IDENTITY();
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, reverses_charge_id) VALUES (@fa, 'correction', '2026-10-24', N'Reversal · Minibar · posted twice', -5000, 500, -250, @mb);
            UPDATE bill.charge SET reversed_by_charge_id = SCOPE_IDENTITY() WHERE charge_id = @mb;
            SELECT 1;
            """);
    }

    [Fact]
    public async Task A_move_is_not_a_void_correction_or_second_discount_and_a_service_line_counts_once()
    {
        await SeedAsync();
        var caller = new Caller(db.PropertyId, db.Users["OWN"]);
        var allow = await new AllowancesVoidsReport(db.Platform).SelectAsync(caller, Bound(), Ct);
        var rows = allow.Rows.Where(x => x.Kind == ReportRowKind.Row).ToList();
        // the discount appears once (the original, which was a real allowance); the one real void (the minibar) is a void; the move writes no entry of its own
        Assert.Equal(1, rows.Count(r => (string)r.Cells["kind"]! == "discount"));
        Assert.Equal(1, rows.Count(r => (string)r.Cells["kind"]! == "void"));
        Assert.DoesNotContain(rows, r => Convert.ToString(r.Cells["reasonCode"], System.Globalization.CultureInfo.InvariantCulture)!.Contains("Moved to folio", StringComparison.Ordinal));
        Assert.Equal(2, rows.Count);

        // the room-service lines report lists the laundry once (the identical line on B), never the reversal; the voided minibar is gone
        var lines = await new ServiceLinesReport(db.Platform).SelectAsync(caller, Bound(), Ct);
        var items = lines.Rows.Where(x => x.Kind == ReportRowKind.Row).Select(r => (string)r.Cells["item"]!).ToList();
        Assert.Equal(1, items.Count(i => i == "Laundry"));
        Assert.DoesNotContain(items, i => i.StartsWith("Moved to folio", StringComparison.Ordinal));
        Assert.DoesNotContain("Minibar", items);
    }
}

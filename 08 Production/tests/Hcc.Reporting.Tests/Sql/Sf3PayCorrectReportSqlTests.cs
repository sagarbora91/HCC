// [SF3-B1] RPQ-3: the closing pack's receipts by method follow a corrected payment type. The rows are the ones the CorrectPaymentType command writes (the original receipt as entered
// and one bill.receipt_method_change record); the real SqlReportSource reads pay.receipt_books: Cash 5,000.00 on the receipt day, then on the APPROVAL day minus 5,000.00 on Cash and plus
// 5,000.00 on UPI. The sum over both rows of a method is what the closing summary shows. A second stay without a correction sits beside it as a control.
using Hcc.Infrastructure.SqlServer.Reporting;

namespace Hcc.Reporting.Tests.Sql;

[Trait("Category", "Sql")]
public sealed class Sf3PayCorrectReportSqlTests(ReportDatabase db) : IClassFixture<ReportDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_closing_pack_reads_the_receipt_at_its_entered_method_on_its_day_and_the_signed_pair_on_the_approval_day()
    {
        var p = db.PropertyId;
        var own = db.Users["OWN"];
        await db.ScalarAsync($"""
            DECLARE @p INT = {p};
            INSERT inv.reservation(property_id, public_no, guest_name, arrival, departure, status) VALUES (@p, 'PC-1', N'Pay Correct Guest', '2026-10-23', '2026-10-26', 'InHouse');
            DECLARE @r BIGINT = SCOPE_IDENTITY();
            INSERT bill.folio(reservation_id, folio_seq, payer_kind) VALUES (@r, 1, 'guest');
            DECLARE @f BIGINT = SCOPE_IDENTITY();
            INSERT pay.receipt(folio_id, kind, method, amount_paise, business_date, reference) VALUES (@f, 'payment', N'Cash', 500000, '2026-10-23', N'');
            DECLARE @c BIGINT = SCOPE_IDENTITY();
            INSERT pay.receipt(folio_id, kind, method, amount_paise, business_date, reference) VALUES (@f, 'payment', N'Card', 200000, '2026-10-23', N'CARD-1');
            INSERT bill.approval(property_id, action, folio_id, target_kind, target_id, amount_paise, target_version, reason, status, requested_by, decided_by, requested_utc, decided_utc, expires_utc, executed_by, executed_utc)
              VALUES (@p, 'payment-type', @f, 'receipt', @c, 500000, NULL, N'paid by UPI, entered as cash', 'Executed', {own}, NULL, '2026-10-24 08:00', '2026-10-24 08:00', '2026-10-25 08:00', {own}, '2026-10-24 08:00');
            DECLARE @a BIGINT = SCOPE_IDENTITY();
            INSERT bill.receipt_method_change(property_id, receipt_id, folio_id, kind, from_method, to_method, amount_paise, receipt_date, business_date, reason, reference, approval_id, requested_by, approved_by, requested_utc, approved_utc)
              VALUES (@p, @c, @f, 'payment', N'Cash', N'UPI', 500000, '2026-10-23', '2026-10-24', N'paid by UPI, entered as cash', N'UPI-REF-77', @a, {own}, {own}, '2026-10-24 08:00', '2026-10-24 08:00');
            -- control: a stay with a Cash receipt that is never corrected
            INSERT inv.reservation(property_id, public_no, guest_name, arrival, departure, status) VALUES (@p, 'PC-2', N'Control Guest', '2026-10-23', '2026-10-26', 'InHouse');
            DECLARE @r2 BIGINT = SCOPE_IDENTITY();
            INSERT bill.folio(reservation_id, folio_seq, payer_kind) VALUES (@r2, 1, 'guest');
            DECLARE @f2 BIGINT = SCOPE_IDENTITY();
            INSERT pay.receipt(folio_id, kind, method, amount_paise, business_date, reference) VALUES (@f2, 'payment', N'Cash', 30000, '2026-10-23', N'');
            SELECT 1;
            """);
        var data = await new SqlReportSource(db.Platform.Connections).LoadAsync(null, p, new DateOnly(2026, 10, 23), new DateOnly(2026, 10, 24), Ct);
        long Sum(string method, DateOnly day) => data.Receipts.Where(r => r.Tender == method && r.BusinessDate == day).Sum(r => r.Amount.Value);
        var d1 = new DateOnly(2026, 10, 23);
        var d2 = new DateOnly(2026, 10, 24);
        Assert.Equal((530_000L, 0L, 200_000L), (Sum("Cash", d1), Sum("UPI", d1), Sum("Card", d1))); // the receipt day stays as entered (500,000 + the control's 30,000)
        Assert.Equal((-500_000L, 500_000L, 0L), (Sum("Cash", d2), Sum("UPI", d2), Sum("Card", d2))); // the approval day: Cash minus 5,000.00, UPI plus 5,000.00
        Assert.Equal(730_000L, data.Receipts.Sum(r => r.Amount.Value)); // 7,000.00 + the control's 300.00: the total does not move
    }
}

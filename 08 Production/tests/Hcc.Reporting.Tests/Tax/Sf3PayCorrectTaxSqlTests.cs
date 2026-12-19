// [SF3-B1 fix round 1, audit finding 11] The invoice register's "paid in cash / by card or UPI" columns describe how the invoice was actually paid, so they read a receipt's method as CORRECTED up to the
// end of the reported range: a Rs 1,050.00 Cash receipt corrected to UPI on 2026-10-14 reads as card / UPI for a range that ends on or after that day; a range that ended BEFORE the approval
// (a day already closed) keeps the method as entered, so a closed range never moves. A second invoice without a correction sits beside it as the control.
using System.Globalization;
using Hcc.Application.Billing;
using Hcc.Application.Invoices;
using Hcc.Application.Reporting.Rpt;
using Hcc.Contracts;
using Hcc.Infrastructure.SqlServer.Invoices;
using Hcc.Reporting.Reports.Tax;
using Hcc.Reporting.Tests.Sql;

namespace Hcc.Reporting.Tests.Tax;

[Trait("Category", "Sql")]
public sealed class Sf3PayCorrectTaxSqlTests(ReportDatabase db) : IClassFixture<ReportDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static long L(ReportRow r, string k) => Convert.ToInt64(r.Cells[k], CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_register_reads_the_corrected_method_up_to_the_end_of_the_range_and_a_range_that_ended_before_the_approval_is_unchanged()
    {
        var p = db.PropertyId;
        var own = db.Users["OWN"];
        await db.ScalarAsync($"""
            DECLARE @p INT = {p};
            INSERT inv.reservation(property_id, public_no, guest_name, arrival, departure, status) VALUES (@p, 'PCT-1', N'Pay Correct Tax Guest', '2026-10-10', '2026-10-12', 'Departed'), (@p, 'PCT-2', N'Control Tax Guest', '2026-10-10', '2026-10-12', 'Departed');
            INSERT bill.folio(reservation_id) SELECT reservation_id FROM inv.reservation WHERE public_no IN ('PCT-1','PCT-2');
            DECLARE @f1 BIGINT = (SELECT f.folio_id FROM bill.folio f JOIN inv.reservation r ON r.reservation_id = f.reservation_id WHERE r.public_no = 'PCT-1'),
                    @f2 BIGINT = (SELECT f.folio_id FROM bill.folio f JOIN inv.reservation r ON r.reservation_id = f.reservation_id WHERE r.public_no = 'PCT-2');
            INSERT pay.receipt(folio_id, kind, method, amount_paise, business_date) VALUES (@f1, 'payment', 'Cash', 105000, '2026-10-12'), (@f2, 'payment', 'Cash', 105000, '2026-10-12');
            DECLARE @c BIGINT = (SELECT receipt_id FROM pay.receipt WHERE folio_id = @f1);
            INSERT ivc.series(property_id, fy_code, doc_type, prefix, last_seq, created_utc) VALUES (@p, '2627', 'INV', 'INV', 2, '2026-10-01');
            DECLARE @ph CHAR(15) = '27AAAAA0000A1Z5';
            INSERT ivc.invoice(property_id, doc_type, invoice_no, fy_code, seq, invoice_date, source_kind, source_id, source_ref, supply_type, buyer_name, buyer_gstin, place_of_supply, supplier_name,
                               supplier_gstin, supplier_state, inter_state, taxable_paise, cgst_paise, sgst_paise, igst_paise, total_paise, amount_words, issued_by, issued_utc, revision) VALUES
              (@p, 'INV', 'INV/2627/0000001', '2627', 1, '2026-10-12', 'folio', @f1, N'PCT-1', 'B2C', N'Pay Correct Tax Guest', NULL, '27', N'Test Hotel', @ph, '27', 0, 100000, 2500, 2500, 0, 105000, N'x', {own}, '2026-10-12', 1),
              (@p, 'INV', 'INV/2627/0000002', '2627', 2, '2026-10-12', 'folio', @f2, N'PCT-2', 'B2C', N'Control Tax Guest', NULL, '27', N'Test Hotel', @ph, '27', 0, 100000, 2500, 2500, 0, 105000, N'x', {own}, '2026-10-12', 1);
            DECLARE @i1 BIGINT = (SELECT invoice_id FROM ivc.invoice WHERE invoice_no = 'INV/2627/0000001'), @i2 BIGINT = (SELECT invoice_id FROM ivc.invoice WHERE invoice_no = 'INV/2627/0000002');
            INSERT ivc.invoice_line(invoice_id, line_no, kind, service_date, description, category, sac, taxable_paise, tax_bps, tax_paise, cgst_paise, sgst_paise, igst_paise) VALUES
              (@i1, 1, 'room', '2026-10-11', N'Room night', 'room', '996311', 100000, 500, 5000, 2500, 2500, 0), (@i2, 1, 'room', '2026-10-11', N'Room night', 'room', '996311', 100000, 500, 5000, 2500, 2500, 0);
            INSERT bill.approval(property_id, action, folio_id, target_kind, target_id, amount_paise, target_version, reason, status, requested_by, decided_by, requested_utc, decided_utc, expires_utc, executed_by, executed_utc)
              VALUES (@p, 'payment-type', @f1, 'receipt', @c, 105000, NULL, N'paid by UPI, entered as cash', 'Executed', {own}, NULL, '2026-10-14 08:00', '2026-10-14 08:00', '2026-10-15 08:00', {own}, '2026-10-14 08:00');
            DECLARE @a BIGINT = SCOPE_IDENTITY();
            INSERT bill.receipt_method_change(property_id, receipt_id, folio_id, kind, from_method, to_method, amount_paise, receipt_date, business_date, reason, reference, approval_id, requested_by, approved_by, requested_utc, approved_utc)
              VALUES (@p, @c, @f1, 'payment', N'Cash', N'UPI', 105000, '2026-10-12', '2026-10-14', N'paid by UPI, entered as cash', N'UPI-REF-5', @a, {own}, {own}, '2026-10-14 08:00', '2026-10-14 08:00');
            SELECT 1;
            """);
        var policy = new FakePolicy();
        policy.Grants["PERM-INV-001"] = ["OWN"];
        policy.Grants["PERM-ACC-001"] = ["OWN"];
        policy.Grants["PERM-ACC-013"] = ["OWN"];
        var store = new SqlInvoiceStore(db.Platform.Connections);
        var runner = Rig.Runner(policy, new InvoiceRegisterReport(store, db.Platform));
        async Task<(long Cash, long CardUpi)> Row(string invoiceNo, string to)
        {
            var r = await runner.RunAsync(new Caller(p, 1), InvoiceRegisterReport.Id, new Dictionary<string, string?> { ["from"] = "2026-10-01", ["to"] = to }, new RunOptions(All: true), Ct);
            var row = r.Rows.Single(x => x.Kind == ReportRowKind.Row && Convert.ToString(x.Cells["invoiceNo"], CultureInfo.InvariantCulture) == invoiceNo);
            return (L(row, "cash"), L(row, "cardUpi"));
        }

        // a range that ends after the approval day reads the corrected method (UPI); the invoice without a correction is the control (still Cash)
        Assert.Equal((0L, 105_000L), await Row("INV/2627/0000001", "2026-10-24"));
        Assert.Equal((105_000L, 0L), await Row("INV/2627/0000002", "2026-10-24"));
        // a range that ended BEFORE the approval (2026-10-13 < 2026-10-14) keeps the method as entered: a closed range does not move
        Assert.Equal((105_000L, 0L), await Row("INV/2627/0000001", "2026-10-13"));
    }
}

using Hcc.Reporting.Reports.P2B;

namespace Hcc.Reporting.Tests.P2B;

/// <summary>[SF3-B1] rpt.money.payment-corrections: same columns, same row order and the same figures as the prototype (03 Prototype/src/domain/reports/p2-c/payment-corrections.ts, tests/stream-sf3-paycorrect.mjs).
/// The golden row: Cash to UPI, Rs 5,000.00, requested by Reception, approved by the Manager. A correction of the same day sorts newest first; the total row adds the amounts.</summary>
public sealed class PaymentCorrectionsReportTests
{
    private static readonly DateOnly D = new(2026, 10, 24);
    private static readonly IReadOnlyDictionary<int, string> Names = new Dictionary<int, string> { [3] = "Meera", [2] = "Aarav" };

    private static PaymentCorrectionFact Fact(long id, DateOnly date, string from, string to, long amount) =>
        new(id, date, D.AddDays(-1), "T00001", "Fictional guest", from, to, amount, "paid by UPI, entered as cash", 3, 2, new DateTime(2026, 10, 24, 8, 30, 0, DateTimeKind.Utc));

    [Fact]
    public void Definition_is_the_money_report_of_the_catalogue_and_columns_are_the_prototypes()
    {
        var d = new PaymentCorrectionsReport(null!, null!).Definition;
        Assert.Equal(("rpt.money.payment-corrections", "Payment type corrections", "money", "P2", "built", true, "PERM-RPT-002"), (d.Id, d.Title, d.Area, d.Priority, d.Status, d.MoneyFlag, d.MoneyGate));
        Assert.Equal(["Date corrected", "Receipt date", "Stay / folio", "Guest", "Entered as", "Corrected to", "Amount", "Reason", "Requested by", "Approved by", "Approved at"], d.Columns.Select(c => c.Label));
        Assert.Equal(["date", "receiptDate", "stay", "guest", "from", "to", "amount", "reason", "by", "approvedBy", "approvedAt"], d.Columns.Select(c => c.Key));
    }

    [Fact]
    public void Golden_row_Cash_to_UPI_5000_and_a_total_row_newest_first_and_no_rows_means_no_total()
    {
        Assert.Empty(PaymentCorrectionsReport.Rows([], Names)); // positive control: nothing corrected, nothing listed, no total either
        var rows = PaymentCorrectionsReport.Rows([Fact(1, D, "Cash", "UPI", 500_000), Fact(2, D.AddDays(1), "Card", "Bank transfer", 20_000), Fact(3, D, "UPI", "Card", 1_000)], Names);
        Assert.Equal(4, rows.Count);
        Assert.Equal(["Bank transfer", "Card", "UPI"], rows.Take(3).Select(r => (string)r.Cells["to"]!)); // date, then change id, newest first
        var golden = rows.Single(r => (long)r.Cells["amount"]! == 500_000);
        Assert.Equal(("Cash", "UPI", "Meera", "Aarav", "2026-10-24 08:30"), ((string)golden.Cells["from"]!, (string)golden.Cells["to"]!, (string)golden.Cells["by"]!, (string)golden.Cells["approvedBy"]!, (string)golden.Cells["approvedAt"]!));
        Assert.Equal(521_000L, rows[^1].Cells["amount"]);
        Assert.Equal(Hcc.Application.Reporting.Rpt.ReportRowKind.Total, rows[^1].Kind);
    }
}

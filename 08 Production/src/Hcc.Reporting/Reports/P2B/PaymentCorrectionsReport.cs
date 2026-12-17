// SF3-B1 · rpt.money.payment-corrections (catalogue C7.WrongPaymentEntry), server twin of 03 Prototype/src/domain/reports/p2-c/payment-corrections.ts: every approved correction of a receipt's
// payment type (bill.receipt_method_change, 4972) by the business date it was approved (the books date). Same id, columns, parameters and figures as the prototype. Pure builder takes facts.
using System.Data;
using Hcc.Application.Access;
using Hcc.Application.Reporting.Rpt;
using Hcc.Reporting.Sql;
using Hcc.Application.Billing;
using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Reporting.Reports.Money;
using Microsoft.Data.SqlClient;
using static Hcc.Reporting.Reports.Money.MoneyRules;

namespace Hcc.Reporting.Reports.P2B;

/// <summary>One approved correction as the report shows it.</summary>
public sealed record PaymentCorrectionFact(long ChangeId, DateOnly Date, DateOnly ReceiptDate, string Stay, string Guest, string From, string To, long AmountPaise, string Reason, int RequestedBy, int ApprovedBy, DateTime ApprovedUtc);

public interface IPaymentCorrectionSource
{
    Task<IReadOnlyList<PaymentCorrectionFact>> CorrectionsAsync(int propertyId, DateOnly from, DateOnly to, CancellationToken ct = default);
}

public sealed class SqlPaymentCorrectionSource(SqlConnectionFactory connections) : IPaymentCorrectionSource
{
    public async Task<IReadOnlyList<PaymentCorrectionFact>> CorrectionsAsync(int propertyId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT c.change_id, c.business_date, c.receipt_date, r.public_no, fo.folio_seq, (SELECT COUNT(*) FROM bill.folio z WHERE z.reservation_id = r.reservation_id), r.guest_name,
                   c.from_method, c.to_method, c.amount_paise, c.reason, c.requested_by, c.approved_by, c.approved_utc
              FROM bill.receipt_method_change c JOIN bill.folio fo ON fo.folio_id = c.folio_id JOIN inv.reservation r ON r.reservation_id = fo.reservation_id
             WHERE c.property_id = @p AND c.business_date BETWEEN @from AND @to ORDER BY c.business_date DESC, c.change_id DESC;
            """, conn);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        cmd.Parameters.Add("@from", SqlDbType.Date).Value = from.ToDateTime(TimeOnly.MinValue);
        cmd.Parameters.Add("@to", SqlDbType.Date).Value = to.ToDateTime(TimeOnly.MinValue);
        var list = new List<PaymentCorrectionFact>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
        {
            var folios = rd.GetInt32(5);
            var stay = (rd.IsDBNull(3) ? string.Empty : rd.GetString(3)) + (folios > 1 ? " · folio " + FolioRouting.Letter(rd.GetInt32(4)) : string.Empty);
            list.Add(new PaymentCorrectionFact(rd.GetInt64(0), DateOnly.FromDateTime(rd.GetDateTime(1)), DateOnly.FromDateTime(rd.GetDateTime(2)), stay, rd.IsDBNull(6) ? string.Empty : rd.GetString(6),
                rd.GetString(7), rd.GetString(8), rd.GetInt64(9), rd.GetString(10), rd.GetInt32(11), rd.GetInt32(12), rd.GetDateTime(13)));
        }

        return list;
    }
}

// ── rpt.money.payment-corrections ──────────────────────────────────────────────────────────────
public sealed class PaymentCorrectionsReport(IMoneyReportSource money, IPaymentCorrectionSource source) : IReportSelector
{
    public const string Id = "rpt.money.payment-corrections";

    public static readonly IReadOnlyList<ReportColumn> Cols =
    [
        Dt("date", "Date corrected"), Dt("receiptDate", "Receipt date"), T("stay", "Stay / folio"), T("guest", "Guest", ReportMask.GuestName), T("from", "Entered as"), T("to", "Corrected to"),
        M("amount", "Amount"), T("reason", "Reason"), T("by", "Requested by"), T("approvedBy", "Approved by"), T("approvedAt", "Approved at"),
    ];

    public ReportDefinition Definition { get; } = new(Id, "Payment type corrections", "money", "P2", "built", true, "PERM-RPT-002", ["PERM-RPT-002"], [], "PERM-RPT-003", ReportDateClass.Business,
        [Range(ReportDateClass.Business), RangeTo(ReportDateClass.Business)], Cols,
        "Corrections by the business date they were approved (the books date); the original day\u2019s closing record is never edited. Entered as = the payment type before this correction, Corrected to = after it. The receipt row itself is kept as entered.",
        [ReportFormat.Screen, ReportFormat.Xlsx, ReportFormat.Pdf], ReportPhone.No);

    public static IReadOnlyList<ReportRow> Rows(IEnumerable<PaymentCorrectionFact> facts, IReadOnlyDictionary<int, string> names)
    {
        var list = facts.OrderByDescending(f => f.Date).ThenByDescending(f => f.ChangeId).ToList();
        var rows = list.Select(f => Row(ReportRowKind.Row, null, ("date", f.Date), ("receiptDate", f.ReceiptDate), ("stay", f.Stay), ("guest", f.Guest), ("from", f.From), ("to", f.To),
            ("amount", f.AmountPaise), ("reason", f.Reason), ("by", NameOf(names, f.RequestedBy)), ("approvedBy", NameOf(names, f.ApprovedBy)), ("approvedAt", f.ApprovedUtc.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)))).ToList();
        if (rows.Count > 0)
            rows.Add(Row(ReportRowKind.Total, null, ("date", "Total"), ("receiptDate", null), ("stay", null), ("guest", null), ("from", null), ("to", null), ("amount", list.Sum(f => f.AmountPaise)),
                ("reason", null), ("by", null), ("approvedBy", null), ("approvedAt", null)));
        return rows;
    }

    public async Task<ReportResult> SelectAsync(Caller caller, BoundParams parameters, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(parameters);
        var names = await money.NamesAsync(caller.PropertyId, ct).ConfigureAwait(false);
        var facts = await source.CorrectionsAsync(caller.PropertyId, parameters.From!.Value, parameters.To!.Value, ct).ConfigureAwait(false);
        return new ReportResult(Id, Definition.Title, parameters, Cols, Rows(facts, names), About(Definition, parameters));
    }
}

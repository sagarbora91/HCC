// PAP lane 5 · the three paper-bill reports (design note 4.2, DEC-326 / 327), server twins of 03 Prototype/src/domain/reports/tax/paper-reports.ts:
//  rpt.tax.paper-register  the manual bill book as entered (the AC-04 mirror): every paper invoice dated in the range, Pending ones too;
//  rpt.tax.paper-rounding  per rate slab, the paper figures against HCC's own and the round-off line of every paper invoice where they differ;
//  rpt.admin.paper-reentry the re-entry log (CC-03) of each outage that touches the range and the gap list of its numbers.
// (The design's id `rpt.ops.paper-reentry` becomes `rpt.admin.…`: the id pattern has no `ops` area.) Same ids, column keys, flags and words as the prototype.
using System.Data;
using System.Globalization;
using System.Text.Json;
using Hcc.Application.Billing;
using Hcc.Application.Invoices;
using Hcc.Application.Reporting.Rpt;
using Hcc.Domain.Errors;
using Hcc.Infrastructure.SqlServer;
using Microsoft.Data.SqlClient;
using static Hcc.Reporting.Reports.Tax.TaxSql;

namespace Hcc.Reporting.Reports.Tax;

internal sealed record PaperInvoiceLine(string No, DateOnly Date, string? Time, string Party, string? Gstin, long Taxable, long Cgst, long Sgst, long RoundOff, long Total, long HccTotal, string Status,
    string EnteredBy, string ConfirmedBy, IReadOnlyList<(int Bps, long Taxable, long Cgst, long Sgst)> PaperSlabs, IReadOnlyList<(int Bps, long Taxable, long Cgst, long Sgst)> HccSlabs,
    IReadOnlyList<(int Bps, long Taxable, long Cgst, long Sgst)> Variance, string? Reason);

internal static class PaperSql
{
    public const int MaxDays = 366;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Range(BoundParams p)
    {
        if (p.To!.Value.DayNumber - p.From!.Value.DayNumber + 1 > MaxDays) throw HccException.Validation("The range is longer than 366 days. Narrow the range.");
    }

    private static IReadOnlyList<(int, long, long, long)> Slabs(JsonElement? e)
    {
        var list = new List<(int, long, long, long)>();
        if (e is { ValueKind: JsonValueKind.Array } a)
            foreach (var x in a.EnumerateArray()) list.Add((x.GetProperty("bps").GetInt32(), x.GetProperty("taxable").GetInt64(), x.GetProperty("cgst").GetInt64(), x.GetProperty("sgst").GetInt64()));
        return list;
    }

    /// <summary>Every Pending or Confirmed paper invoice dated from…to, in number order.</summary>
    public static async Task<IReadOnlyList<PaperInvoiceLine>> InvoicesAsync(SqlPlatform platform, int propertyId, BoundParams p, string status, CancellationToken ct)
    {
        var list = new List<PaperInvoiceLine>();
        await using var conn = await platform.Connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqlCommand("""
            SELECT p.invoice_no, p.paper_date, p.paper_time, p.buyer_name, p.buyer_gstin, p.lines_json, p.hcc_json, p.variance_json, p.variance_reason, ISNULL(p.round_off_paise, 0), p.total_paise, p.status,
                   ISNULL(eu.display_name, N''), ISNULL(cu.display_name, N'')
              FROM ivc.paper_invoice p LEFT JOIN plat.app_user eu ON eu.user_id = p.entered_by LEFT JOIN plat.app_user cu ON cu.user_id = p.confirmed_by
             WHERE p.property_id = @p AND p.status IN ('Pending', 'Confirmed') AND (@s = 'all' OR p.status = @s) AND p.paper_date BETWEEN @f AND @t ORDER BY p.invoice_no;
            """, conn);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        cmd.Parameters.Add("@s", SqlDbType.VarChar, 10).Value = status;
        cmd.Parameters.Add("@f", SqlDbType.Date).Value = p.From!.Value.ToDateTime(TimeOnly.MinValue);
        cmd.Parameters.Add("@t", SqlDbType.Date).Value = p.To!.Value.ToDateTime(TimeOnly.MinValue);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
        {
            var lines = JsonSerializer.Deserialize<JsonElement>(rd.GetString(5), Json);
            long taxable = 0, cgst = 0, sgst = 0;
            var paper = new Dictionary<int, (long T, long C, long S)>();
            foreach (var l in lines.EnumerateArray())
            {
                var bps = l.GetProperty("bps").GetInt32();
                long t = l.GetProperty("taxable").GetInt64(), c = l.GetProperty("cgst").GetInt64(), s = l.GetProperty("sgst").GetInt64();
                taxable += t;
                cgst += c;
                sgst += s;
                var cur = paper.GetValueOrDefault(bps);
                paper[bps] = (cur.T + t, cur.C + c, cur.S + s);
            }

            var hcc = JsonSerializer.Deserialize<JsonElement>(rd.GetString(6), Json);
            list.Add(new PaperInvoiceLine(rd.GetString(0).Trim(), DateOnly.FromDateTime(rd.GetDateTime(1)), rd.IsDBNull(2) ? null : rd.GetString(2).Trim(), rd.GetString(3), rd.IsDBNull(4) ? null : rd.GetString(4).Trim(), taxable, cgst, sgst,
                rd.GetInt64(9), rd.GetInt64(10), hcc.GetProperty("total").GetInt64(), rd.GetString(11), rd.GetString(12), rd.GetString(13), paper.OrderBy(k => k.Key).Select(k => (k.Key, k.Value.T, k.Value.C, k.Value.S)).ToList(),
                Slabs(hcc.GetProperty("slabs")), Slabs(rd.IsDBNull(7) ? null : JsonSerializer.Deserialize<JsonElement>(rd.GetString(7), Json)), rd.IsDBNull(8) ? null : rd.GetString(8)));
        }

        return list;
    }
}

public sealed class PaperRegisterReport(SqlPlatform platform) : IReportSelector
{
    public const string Id = "rpt.tax.paper-register";

    public static readonly IReadOnlyList<ReportColumn> Columns =
    [
        T("no", "Paper invoice no"), D("date", "Paper date"), T("time", "Time"), T("party", "Guest or company", ReportMask.GuestName), T("gstin", "Buyer GSTIN"), M("taxable", "Taxable (paper)"), M("cgst", "CGST (paper)"),
        M("sgst", "SGST (paper)"), M("roundOff", "Round-off"), M("total", "Total (paper)"), M("hccTotal", "Total (HCC folio)"), T("status", "Status"), T("enteredBy", "Entered by"), T("confirmedBy", "Confirmed by"),
    ];

    public ReportDefinition Definition { get; } = new(Id, "Paper invoice register (manual bill book)", "tax", "P1", "built", true, "PERM-ACC-013", ["PERM-ACC-013"], [], "PERM-RPT-003", ReportDateClass.Business,
        [new("from", "From", "date", ReportDateClass.Business), new("to", "To", "date", ReportDateClass.Business), new("status", "Status", "enum", null, ["all", "Pending", "Confirmed"], "all")], Columns,
        "Paper invoices of the manual series (HPE/2627/M) by the date written on the paper, range up to 366 days. Figures are the paper's own as typed; the HCC folio total is shown beside them (the paper total is HCC's folio total rounded to the nearest rupee: at most 0.50 apart either way). Pending invoices are listed with their status and count in no register or return until a Manager or the Owner confirms them.",
        [ReportFormat.Screen, ReportFormat.Xlsx, ReportFormat.Pdf, ReportFormat.Csv], ReportPhone.No, false, []);

    public async Task<ReportResult> SelectAsync(Caller caller, BoundParams parameters, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(parameters);
        PaperSql.Range(parameters);
        var list = await PaperSql.InvoicesAsync(platform, caller.PropertyId, parameters, parameters.Values.GetValueOrDefault("status") ?? "all", ct).ConfigureAwait(false);
        var rows = new List<ReportRow>();
        foreach (var x in list)
            rows.Add(Row(ReportRowKind.Row, ("no", x.No), ("date", x.Date), ("time", x.Time), ("party", x.Party), ("gstin", x.Gstin ?? string.Empty), ("taxable", x.Taxable), ("cgst", x.Cgst), ("sgst", x.Sgst), ("roundOff", x.RoundOff),
                ("total", x.Total), ("hccTotal", x.HccTotal), ("status", x.Status), ("enteredBy", x.EnteredBy), ("confirmedBy", x.ConfirmedBy)));
        rows.Add(Row(ReportRowKind.Total, ("no", "Total"), ("taxable", list.Sum(x => x.Taxable)), ("cgst", list.Sum(x => x.Cgst)), ("sgst", list.Sum(x => x.Sgst)), ("roundOff", list.Sum(x => x.RoundOff)),
            ("total", list.Sum(x => x.Total)), ("hccTotal", list.Sum(x => x.HccTotal))));
        return new ReportResult(Id, Definition.Title, parameters, Columns, rows, About(Definition, parameters));
    }
}

public sealed class PaperRoundingReport(SqlPlatform platform) : IReportSelector
{
    public const string Id = "rpt.tax.paper-rounding";

    public static readonly IReadOnlyList<ReportColumn> Columns =
    [
        T("no", "Paper invoice no"), D("date", "Paper date"), P("rate", "GST rate"), M("paperTaxable", "Taxable (paper)"), M("hccTaxable", "Taxable (HCC)"), M("diffTaxable", "Taxable difference"),
        M("diffCgst", "CGST difference"), M("diffSgst", "SGST difference"), M("roundOff", "Round-off line"), T("reason", "Reason written"), T("status", "Status"),
    ];

    public ReportDefinition Definition { get; } = new(Id, "Paper invoice rounding report", "tax", "P1", "built", true, "PERM-ACC-013", ["PERM-ACC-013"], [], "PERM-RPT-003", ReportDateClass.Business,
        [new("from", "From", "date", ReportDateClass.Business), new("to", "To", "date", ReportDateClass.Business), new("status", "Status", "enum", null, ["all", "Pending", "Confirmed"], "all")], Columns,
        "One row per rate slab of each paper invoice dated in the range where the paper figures differ from HCC's own (per-line GST, half away from zero) or the paper carries a round-off line; difference = paper minus HCC. The paper total is HCC's folio total rounded to the nearest rupee (at most 0.50 apart either way); a rate slab whose taxable value, CGST or SGST differs from HCC's by more than 5 paise needs a written reason and is confirmed by the Owner only.",
        [ReportFormat.Screen, ReportFormat.Xlsx, ReportFormat.Pdf, ReportFormat.Csv], ReportPhone.No, false, []);

    public async Task<ReportResult> SelectAsync(Caller caller, BoundParams parameters, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(parameters);
        PaperSql.Range(parameters);
        var list = await PaperSql.InvoicesAsync(platform, caller.PropertyId, parameters, parameters.Values.GetValueOrDefault("status") ?? "all", ct).ConfigureAwait(false);
        var rows = new List<ReportRow>();
        foreach (var x in list)
        {
            if (!x.Variance.Any(v => v.Taxable != 0 || v.Cgst != 0 || v.Sgst != 0) && x.RoundOff == 0) continue;
            var slabs = x.Variance.Count > 0 ? x.Variance : [(0, 0L, 0L, 0L)];
            for (var i = 0; i < slabs.Count; i++)
            {
                var v = slabs[i];
                var h = x.HccSlabs.FirstOrDefault(z => z.Bps == v.Bps);
                rows.Add(Row(ReportRowKind.Row, ("no", x.No), ("date", x.Date), ("rate", v.Bps / 100.0), ("paperTaxable", h.Taxable + v.Taxable), ("hccTaxable", h.Taxable), ("diffTaxable", v.Taxable), ("diffCgst", v.Cgst),
                    ("diffSgst", v.Sgst), ("roundOff", i == 0 ? x.RoundOff : 0L), ("reason", i == 0 ? x.Reason : null), ("status", x.Status)));
            }
        }

        long Sum(string key) => rows.Sum(r => Convert.ToInt64(r.Cells[key], CultureInfo.InvariantCulture));
        rows.Add(Row(ReportRowKind.Total, ("no", "Total"), ("diffTaxable", Sum("diffTaxable")), ("diffCgst", Sum("diffCgst")), ("diffSgst", Sum("diffSgst")), ("roundOff", Sum("roundOff"))));
        return new ReportResult(Id, Definition.Title, parameters, Columns, rows, About(Definition, parameters));
    }
}

public sealed class PaperReentryReport(IPaperReentryStore store, PaperReentryService service) : IReportSelector
{
    public const string Id = "rpt.admin.paper-reentry";

    public static readonly IReadOnlyList<ReportColumn> Columns =
    [
        T("outage", "Outage (CC-01)"), T("type", "Document"), T("no", "Number"), D("date", "Paper date"), T("who", "Guest / room / note", ReportMask.GuestName), M("amount", "Amount"), T("status", "Status"),
    ];

    public ReportDefinition Definition { get; } = new(Id, "Paper re-entry log (CC-03) and number gaps", "admin", "P1", "built", true, "PERM-ACC-013", ["PERM-ACC-013"], [], "PERM-RPT-003", ReportDateClass.Business,
        [new("from", "From", "date", ReportDateClass.Business), new("to", "To", "date", ReportDateClass.Business)], Columns,
        "Every outage (CC-01) whose days touch the range, with the paper invoices, receipts and cancelled numbers it owns (a day two outages share belongs to the outage open when the paper was entered) and the numbers between its first and last that are neither entered nor cancelled (the gap list). This is the CC-03 re-entry log.",
        [ReportFormat.Screen, ReportFormat.Xlsx, ReportFormat.Pdf], ReportPhone.No, false, []);

    public async Task<ReportResult> SelectAsync(Caller caller, BoundParams parameters, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(parameters);
        PaperSql.Range(parameters);
        var from = parameters.From!.Value;
        var to = parameters.To!.Value;
        var bd = await store.BusinessDateAsync(caller.PropertyId, ct).ConfigureAwait(false);
        var rows = new List<ReportRow>();
        foreach (var o in (await store.AllAsync(caller.PropertyId, ct).ConfigureAwait(false)).OrderBy(x => x.Serial))
        {
            var end = o.RestoredDate ?? bd;
            if (o.StartDate > to || (end < from && o.Status != "Open")) continue;
            var label = $"CC-01 Sr. {o.Serial} · {o.Status}";
            rows.Add(Row(ReportRowKind.Row, ("outage", label), ("type", "Outage"), ("no", o.FirstInvoiceNo), ("date", o.StartDate), ("who", o.Cause), ("amount", null), ("status", o.Status)));
            var scope = await service.ScopeAsync(caller.PropertyId, o, ct).ConfigureAwait(false);
            foreach (var r in await store.LogAsync(caller.PropertyId, o.StartDate, end, scope, ct).ConfigureAwait(false))
                rows.Add(Row(ReportRowKind.Row, ("outage", label), ("type", r.Type), ("no", r.No), ("date", r.Date), ("who", r.Who), ("amount", r.AmountPaise), ("status", r.Status)));
            var (_, _, gaps) = await service.BlockersAsync(caller.PropertyId, o, bd, ct).ConfigureAwait(false);
            foreach (var g in gaps)
                rows.Add(Row(ReportRowKind.Row, ("outage", label), ("type", "Gap"), ("no", g), ("date", null), ("who", "neither entered nor marked cancelled"), ("amount", null), ("status", "Open item")));
        }

        return new ReportResult(Id, Definition.Title, parameters, Columns, rows, About(Definition, parameters));
    }
}

// F7-R1 · the renderers (RPT-ARCHITECTURE §4): one masked ReportResult in, a file out. A renderer never queries, re-totals or re-rounds.
using System.Globalization;
using System.Net;
using System.Text;
using Hcc.Application.Reporting.Rpt;
using Hcc.Domain.Text;
using Hcc.Infrastructure.SqlServer.Reporting;

namespace Hcc.Reporting;

public static class ReportFiles
{
    /// <summary><c>&lt;property code&gt;-&lt;report id&gt;-&lt;from&gt;-&lt;to&gt;.&lt;ext&gt;</c></summary>
    public static string FileName(string code, ReportResult r, string ext)
    {
        ArgumentNullException.ThrowIfNull(r);
        var v = r.Params.Values;
        var first = v.GetValueOrDefault("from") ?? v.GetValueOrDefault("month") ?? v.GetValueOrDefault("fy") ?? v.GetValueOrDefault("asOf");
        var parts = new[] { code, r.Id, first, v.GetValueOrDefault("to") }.Where(x => !string.IsNullOrEmpty(x));
        var name = string.Join('-', parts);
        return new string(name.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' ? ch : '_').ToArray()) + "." + ext;
    }
}

public sealed class XlsxRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Xlsx;

    public static object? Cell(ReportColumn c, object? v) => v switch
    {
        null => null,
        string s => s,
        DateOnly d => d,
        bool b => b ? "Yes" : "No",
        _ when c.Type == ReportColumnType.Money => new XlsxMoney(Convert.ToInt64(v, CultureInfo.InvariantCulture)),
        // F8-INT (rpt-p2-c finding): a fractional value in an Int column (half a leave day, 0.5) is written as a plain number (General format), not as text / money.
        decimal or double or float when c.Type == ReportColumnType.Int && Convert.ToDecimal(v, CultureInfo.InvariantCulture) is var iv && iv != decimal.Truncate(iv) => (double)iv,
        _ when c.Type == ReportColumnType.Percent => new XlsxPercent((double)(Convert.ToDecimal(v, CultureInfo.InvariantCulture) / 100m)), // F7-R4: decimal division, so 57.1 writes 0.571 (not 0.5710000000000001)
        _ => v,
    };

    public RenderedFile Render(ReportResult result, RenderContext context)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(context);
        var sheets = ReportRunner.Tables(result).Select(t => Charts.ChartBlocks.Decorate(t, new XlsxSheet(t.Title ?? result.Title, // F12-STUDY-PACK hook: native chart parts
            [t.Columns.Select(c => (object?)new XlsxBold(c.Label)).ToList(), .. t.Rows.Select(r => (IReadOnlyList<object?>)t.Columns.Select(c => Cell(c, r.Cells.GetValueOrDefault(c.Key))).ToList())],
            1, t.Columns.Select(c => c.Type == ReportColumnType.Text ? 26.0 : 16.0).ToList()))).ToList();
        var a = result.About;
        var about = new List<IReadOnlyList<object?>> { new object?[] { new XlsxBold("Item"), new XlsxBold("Value") }, new object?[] { "Report", $"{result.Title} · {result.Id}" }, new object?[] { "Property", context.PropertyName } };
        about.AddRange(result.Params.Values.Select(kv => (IReadOnlyList<object?>)new object?[] { kv.Key, kv.Value }));
        about.Add(new object?[] { "Date basis", a.DateBasis });
        about.Add(new object?[] { "Run at", CellText.RunAt(a.RunAt) });
        about.Add(new object?[] { "Run by", a.User });
        about.Add(new object?[] { "Provisional", a.Provisional ? "Yes — the day is not closed" : "No" });
        if (a.Legacy) about.Add(new object?[] { "Source", "Legacy data (old Lodge software)" });
        if (result.Removed is { Count: > 0 } rm) about.Add(new object?[] { "Money columns removed", string.Join(", ", rm) });
        sheets.Add(new XlsxSheet("About", about, 1, [28, 70]));
        return new RenderedFile(ReportFiles.FileName(context.PropertyCode, result, "xlsx"), OpenXmlExporter.Mime, OpenXmlExporter.Build(sheets));
    }
}

public sealed class CsvRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Csv;

    private static string Q(string t)
    {
        var s = CsvFormula.Neutralise(t);
        return s.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
    }

    public RenderedFile Render(ReportResult result, RenderContext context)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(context);
        var sb = new StringBuilder();
        foreach (var t in ReportRunner.Tables(result))
        {
            if (t.Title is { } title) sb.Append(Q(title)).Append("\r\n");
            sb.Append(string.Join(',', t.Columns.Select(c => Q(c.Label)))).Append("\r\n");
            foreach (var r in t.Rows)
                sb.Append(string.Join(',', t.Columns.Select(c =>
                {
                    var v = r.Cells.GetValueOrDefault(c.Key);
                    return Q(c.Type == ReportColumnType.Money && v is long or int ? (Convert.ToInt64(v, CultureInfo.InvariantCulture) / 100m).ToString("0.00", CultureInfo.InvariantCulture) : CellText.Of(c, v));
                }))).Append("\r\n");
            sb.Append("\r\n");
        }

        return new RenderedFile(ReportFiles.FileName(context.PropertyCode, result, "csv"), "text/csv; charset=utf-8", new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray());
    }
}

public sealed class PdfRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Pdf;

    public static IReadOnlyList<IReadOnlyList<MinimalPdfWriter.Op>> Layout(PrintModel m)
    {
        ArgumentNullException.ThrowIfNull(m);
        double w = m.Landscape ? MinimalPdfWriter.A4H : MinimalPdfWriter.A4W, h = m.Landscape ? MinimalPdfWriter.A4W : MinimalPdfWriter.A4H, x0 = MinimalPdfWriter.Margin, x1 = w - MinimalPdfWriter.Margin;
        var pages = new List<List<MinimalPdfWriter.Op>>();
        var ops = new List<MinimalPdfWriter.Op>();
        var y = h - MinimalPdfWriter.Margin;
        void NextPage()
        {
            pages.Add(ops);
            ops = [];
            y = h - MinimalPdfWriter.Margin;
        }

        ops.Add(new(x0, y, PdfColumns.OneLine(m.Header.Property), true, 10)); y -= 16;
        ops.Add(new(x0, y, PdfColumns.OneLine(m.Header.Title), true, 13)); y -= 14;
        ops.Add(new(x0, y, PdfColumns.OneLine(string.Join(" · ", m.Header.Params.Select(p => $"{p.Key}: {p.Value}"))), false, 8)); y -= 11;
        ops.Add(new(x0, y, PdfColumns.OneLine($"Run {CellText.RunAt(m.Header.RunAt)} by {m.Header.User}{(m.Provisional ? " · PROVISIONAL (day not closed)" : "")}"), false, 8)); y -= 16;

        // While every row is one line, the pages are the print model's. From the first table with a wrapped row or a second column block on,
        // the model's cuts no longer match the heights, so the rows flow and a page ends where the paper does.
        var flowing = false;
        foreach (var (t, cuts, startsPage) in Whole(m))
        {
            var avail = Charts.ChartBlocks.TableRight(t, x0, x1) - x0;
            var laid = PdfColumns.Blocks(t, avail).Select(block =>
            {
                var cols = block.Select(s => (Slot: s, Col: t.Columns[s.Index], Num: PdfColumns.IsNumber(t.Columns[s.Index]))).ToList();
                var rows = t.Rows.Select(r => cols.Select(c =>
                {
                    var text = PdfColumns.OneLine(CellText.Of(c.Col, r.Cells.GetValueOrDefault(c.Col.Key)));
                    return text.Length == 0 ? [] : c.Num ? [text] : PdfColumns.Wrap(text, c.Slot.Width - 2, r.Kind != ReportRowKind.Row);
                }).ToList()).ToList();
                var heights = rows.Select(r => 11.0 + MinimalPdfWriter.Leading * (r.Select(c => c.Count).Append(1).Max() - 1)).ToList();
                var head = cols.Select(c => PdfColumns.Wrap(c.Col.Label, c.Slot.Width - 2, true)).ToList();
                return (Cols: cols, Rows: rows, Heights: heights, Head: head, HeadLines: head.Select(l => l.Count).Append(1).Max());
            }).ToList();
            flowing |= laid.Count > 1 || laid.Any(b => b.Heights.Any(v => v > 11));
            if (!flowing && startsPage) NextPage();

            // room for a column header of this many lines and the first row under it
            bool Fits(double top, int headLines, double rowHeight) => top - (MinimalPdfWriter.Leading * (headLines - 1) + 13) - (rowHeight - 11) >= MinimalPdfWriter.Margin;
            if (t.Title is { } title)
            {
                if (!Fits(y - 13, laid[0].HeadLines, laid[0].Heights.Count > 0 ? laid[0].Heights[0] : 11)) NextPage(); // never a title alone at the foot
                ops.Add(new(x0, y, PdfColumns.OneLine(title), true, 10)); y -= 13;
            }

            for (var b = 0; b < laid.Count; b++)
            {
                var (cols, rows, heights, head, headLines) = laid[b];
                double X(PdfColumns.Slot s, bool num) => num ? x0 + s.Left + s.Width - 2 : x0 + s.Left;
                // a chart is drawn one mark per row at a fixed step, so the rows of a chart table share one height
                if (avail < x1 - x0 && heights.Count > 0) heights = heights.Select(_ => heights.Max()).ToList();

                var next = 0;
                do
                {
                    if (next < rows.Count && !Fits(y, headLines, heights[next])) NextPage();
                    for (var i = 0; i < cols.Count; i++)
                        ops.Add(new(X(cols[i].Slot, cols[i].Num), y, string.Join('\n', head[i]), true, 7, 0, cols[i].Num));
                    y -= MinimalPdfWriter.Leading * (headLines - 1) + 3; ops.Add(new(x0, y, null, RuleTo: x1)); y -= 10;

                    var end = next;
                    for (var yy = y; end < rows.Count && (end == next || (yy - (heights[end] - 11) >= MinimalPdfWriter.Margin && (flowing || !cuts.Contains(end)))); end++) yy -= heights[end];
                    if (end > next && b == 0) // F12-STUDY-PACK hook: a chart table draws its chart in the right half, once
                        ops.AddRange(Charts.ChartBlocks.PdfOps(t with { Rows = t.Rows.Skip(next).Take(end - next).ToList() }, x0, x1, y, heights[next]));
                    for (; next < end; next++)
                    {
                        for (var i = 0; i < cols.Count; i++)
                            if (rows[next][i].Count > 0)
                                ops.Add(new(X(cols[i].Slot, cols[i].Num), y, string.Join('\n', rows[next][i]), t.Rows[next].Kind != ReportRowKind.Row, 7, 0, cols[i].Num));
                        y -= heights[next];
                    }

                    if (next < rows.Count) NextPage();
                }
                while (next < rows.Count);

                y -= 8;
            }
        }

        pages.Add(ops);
        for (var i = 0; i < pages.Count; i++) pages[i].Add(new(x0, MinimalPdfWriter.Margin - 12, PdfColumns.OneLine($"{m.Basis} · Page {i + 1} of {pages.Count}"), false, 7));
        return pages;
    }

    /// <summary>The model's tables with their cut pieces joined again: the whole table, the row numbers at which the model starts a new page,
    /// and whether the table itself starts one.</summary>
    private static List<(PrintTable Table, HashSet<int> Cuts, bool StartsPage)> Whole(PrintModel m)
    {
        var tables = new List<(PrintTable Table, HashSet<int> Cuts, bool StartsPage)>();
        for (var pi = 0; pi < m.Pages.Count; pi++)
        {
            for (var ti = 0; ti < m.Pages[pi].Tables.Count; ti++)
            {
                var t = m.Pages[pi].Tables[ti];
                if (!t.Continued || tables.Count == 0) { tables.Add((t, [], pi > 0 && ti == 0)); continue; }
                var (whole, cuts, starts) = tables[^1];
                cuts.Add(whole.Rows.Count);
                tables[^1] = (whole with { Rows = [.. whole.Rows, .. t.Rows] }, cuts, starts);
            }
        }

        return tables;
    }

    public RenderedFile Render(ReportResult result, RenderContext context)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(context);
        var m = PrintModelBuilder.Build(result, context.PropertyName);
        return new RenderedFile(ReportFiles.FileName(context.PropertyCode, result, "pdf"), "application/pdf", MinimalPdfWriter.Write(Layout(m), m.Landscape, result.Title, result.About.RunAt));
    }
}

public sealed class PrintHtmlRenderer : IReportRenderer
{
    public ReportFormat Format => ReportFormat.Print;

    public RenderedFile Render(ReportResult result, RenderContext context)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(context);
        var m = PrintModelBuilder.Build(result, context.PropertyName);
        static string E(string t) => WebUtility.HtmlEncode(t);
        var sb = new StringBuilder($"<!doctype html><html lang=\"en\"><head><meta charset=\"UTF-8\"><title>{E(m.Header.Title)}</title><style>@page{{size:A4 {(m.Landscape ? "landscape" : "portrait")}}}.rpt-page{{break-after:page}}table{{border-collapse:collapse;width:100%;font-size:10pt}}th,td{{border-bottom:1px solid #999;padding:2px 4px;text-align:left}}.n{{text-align:right}}tr.total td,tr.subtotal td{{font-weight:bold}}</style></head><body>");
        for (var i = 0; i < m.Pages.Count; i++)
        {
            sb.Append("<section class=\"rpt-page\">");
            if (i == 0) sb.Append($"<header><div>{E(m.Header.Property)}</div><h2>{E(m.Header.Title)}</h2><div>{E(string.Join(" · ", m.Header.Params.Select(p => $"{p.Key}: {p.Value}")))}</div><div>Run {E(CellText.RunAt(m.Header.RunAt))} by {E(m.Header.User)}{(m.Provisional ? " · PROVISIONAL (day not closed)" : "")}</div></header>");
            foreach (var t in m.Pages[i].Tables)
            {
                if (t.Title is { } title) sb.Append($"<h3>{E(title)}</h3>");
                sb.Append("<table><thead><tr>").Append(string.Concat(t.Columns.Select(c => $"<th>{E(c.Label)}</th>"))).Append("</tr></thead><tbody>");
                foreach (var r in t.Rows)
                    sb.Append(r.Kind == ReportRowKind.Row ? "<tr>" : $"<tr class=\"{r.Kind.ToString().ToLowerInvariant()}\">")
                      .Append(string.Concat(t.Columns.Select(c => $"<td>{E(CellText.Of(c, r.Cells.GetValueOrDefault(c.Key)))}</td>"))).Append("</tr>");
                sb.Append("</tbody></table>");
            }

            sb.Append($"<footer>{E(m.Basis)} · Page {i + 1} of {m.Pages.Count}</footer></section>");
        }

        sb.Append("</body></html>");
        return new RenderedFile(ReportFiles.FileName(context.PropertyCode, result, "html"), "text/html; charset=utf-8", Encoding.UTF8.GetBytes(sb.ToString()));
    }
}

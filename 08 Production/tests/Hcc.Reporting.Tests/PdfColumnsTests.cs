// FIX11B audit: no text of a PDF table may run into its neighbour or off the page. Widths are measured with the Helvetica metrics the writer uses.
using Hcc.Application.Reporting.Rpt;

namespace Hcc.Reporting.Tests;

public sealed class PdfColumnsTests
{
    private static ReportColumn C(string key, string label, ReportColumnType type) => new(key, label, type, type == ReportColumnType.Money);

    private static ReportResult Result(string title, IReadOnlyList<ReportColumn> columns, IReadOnlyList<ReportRow> rows) =>
        new("rpt.study.pdf-test", title, new BoundParams(new Dictionary<string, string>()), columns, rows,
            new ReportAbout(new DateTimeOffset(2026, 10, 24, 4, 30, 0, TimeSpan.Zero), "Owner", "Test", false, false));

    // the 15 columns of rpt.study.revenue-monthly and the Halls columns of its FY summary, with amounts in lakhs and paise
    private static readonly (string Label, ReportColumnType Type)[] Monthly =
    [
        ("Month", ReportColumnType.Text), ("Data", ReportColumnType.Text), ("Bills", ReportColumnType.Int), ("Room", ReportColumnType.Money), ("F&B", ReportColumnType.Money),
        ("Other", ReportColumnType.Money), ("Discount", ReportColumnType.Money), ("Net billed", ReportColumnType.Money), ("GST", ReportColumnType.Money), ("Round-off", ReportColumnType.Money),
        ("Total billed", ReportColumnType.Money), ("Charged nights", ReportColumnType.Int), ("ADR", ReportColumnType.Money), ("Cash received", ReportColumnType.Money), ("Received % of billed", ReportColumnType.Percent),
    ];

    private static readonly (string Label, ReportColumnType Type)[] Summary =
    [
        ("FY", ReportColumnType.Text), ("Data", ReportColumnType.Text), ("Bills", ReportColumnType.Int), ("Net billed", ReportColumnType.Money), ("GST", ReportColumnType.Money),
        ("Round-off", ReportColumnType.Money), ("Total billed", ReportColumnType.Money), ("Halls bills", ReportColumnType.Int), ("Halls billed", ReportColumnType.Money),
        ("Total billed incl. halls", ReportColumnType.Money), ("Charged nights", ReportColumnType.Int), ("ADR", ReportColumnType.Money), ("Cash received", ReportColumnType.Money),
        ("Received % of billed", ReportColumnType.Percent), ("Note", ReportColumnType.Text),
    ];

    private static ReportResult Wide((string Label, ReportColumnType Type)[] shape, int rows)
    {
        var columns = shape.Select((s, i) => C("c" + i, s.Label, s.Type)).ToList();
        var data = Enumerable.Range(0, rows).Select(n => new ReportRow(n == rows - 1 ? ReportRowKind.Total : ReportRowKind.Row, columns.ToDictionary(c => c.Key, c => (object?)(c.Type switch
        {
            ReportColumnType.Money => 118388501L + n,
            ReportColumnType.Int => (object)1234L,
            ReportColumnType.Percent => 100.0,
            _ => c.Label == "Note" ? "Partial year, COVID window, legacy bills until October" : "Apr 2026 legacy",
        })))).ToList();
        return Result("Wide", columns, data);
    }

    /// <summary>Every pair of text runs on one baseline must be apart, and every run inside the margins.</summary>
    private static void AssertNothingCollides(IReadOnlyList<IReadOnlyList<MinimalPdfWriter.Op>> pages, bool landscape)
    {
        var right = (landscape ? MinimalPdfWriter.A4H : MinimalPdfWriter.A4W) - MinimalPdfWriter.Margin;
        foreach (var page in pages)
        {
            var boxes = page.Where(o => o.Text is not null && o.Size == 7 && o.Y > MinimalPdfWriter.Margin - 12).SelectMany(o => o.Text!.Split('\n').Select((text, l) =>
            {
                var w = MinimalPdfWriter.Width(text.TrimEnd(), o.Size, o.Bold);
                var left = o.RightAlign ? o.X - w : o.X;
                return (Y: o.Y - (MinimalPdfWriter.Leading * l), Left: left, Right: left + w, Text: text);
            })).ToList();
            foreach (var b in boxes)
            {
                Assert.True(b.Left >= MinimalPdfWriter.Margin - 0.01 && b.Right <= right + 0.01, $"'{b.Text}' leaves the page ({b.Left:0.#}..{b.Right:0.#})");
                Assert.True(b.Y >= MinimalPdfWriter.Margin - 0.01, $"'{b.Text}' is below the bottom margin");
            }

            foreach (var line in boxes.GroupBy(b => Math.Round(b.Y, 2)))
            {
                var row = line.OrderBy(b => b.Left).ToList();
                for (var i = 1; i < row.Count; i++)
                    Assert.True(row[i].Left >= row[i - 1].Right + 1, $"'{row[i - 1].Text}' runs into '{row[i].Text}' by {row[i - 1].Right - row[i].Left:0.#} pt");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Wide_money_tables_do_not_overlap_and_print_every_value_whole(bool summary)
    {
        var r = Wide(summary ? Summary : Monthly, 60);
        var model = PrintModelBuilder.Build(r, "Test Hotel");
        var pages = PdfRenderer.Layout(model);
        AssertNothingCollides(pages, model.Landscape);
        var texts = pages.SelectMany(p => p).Where(o => o.Text is not null).Select(o => o.Text!).ToList();
        Assert.Equal(60 * r.Columns.Count(c => c.Type == ReportColumnType.Money), texts.Count(t => t.StartsWith("₹11,83,885.", StringComparison.Ordinal) && t.Length == 13)); // every amount whole
        Assert.All(texts, t => Assert.DoesNotContain("…", t, StringComparison.Ordinal));
        Assert.All(pages.SelectMany(p => p).Where(o => o.Text is not null), o => Assert.True(o.Size >= 7));
        Assert.EndsWith($"Page {pages.Count} of {pages.Count}", pages[^1][^1].Text!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_long_text_wraps_inside_its_column_and_reads_back_whole_while_short_columns_stay_on_one_line()
    {
        const string Long = "Rooms not blocked on the business date (sellable room-nights over a range), counted the same way in every report that divides by it, with no estimate";
        var columns = new List<ReportColumn> { C("a", "Term", ReportColumnType.Text), C("b", "Meaning", ReportColumnType.Text), C("c", "Zero handling", ReportColumnType.Text), C("d", "Document", ReportColumnType.Text) };
        var r = Result("Words", columns, [new ReportRow(ReportRowKind.Row, new Dictionary<string, object?> { ["a"] = "Available room-nights", ["b"] = Long, ["c"] = "Shown as a dash when the divisor is zero", ["d"] = "XXXX7766 Tourist" })]);
        var model = PrintModelBuilder.Build(r, "Test Hotel");
        var pages = PdfRenderer.Layout(model);
        AssertNothingCollides(pages, model.Landscape);
        var cells = pages[0].Where(o => o.Text is not null).Select(o => o.Text!).ToList();
        Assert.Contains("\n", cells.Single(t => t.StartsWith("Rooms not", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("XXXX7766 Tourist", cells);
        var lines = PdfText.Extract(new PdfRenderer().Render(r, new RenderContext("HPE", "Test Hotel", ReportFormat.Pdf)).Bytes).Lines;
        Assert.Contains(Long, lines);
    }

    private static IReadOnlyList<MinimalPdfWriter.Op> Texts(IReadOnlyList<MinimalPdfWriter.Op> page) => page.Where(o => o.Text is not null).ToList();

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    [InlineData("\r")]
    public void A_line_break_typed_into_a_short_cell_header_or_title_prints_as_a_space_on_one_line(string nl)
    {
        var columns = new List<ReportColumn> { C("a", "Cash-out" + nl + "reason", ReportColumnType.Text), C("b", "Bills", ReportColumnType.Int) };
        var rows = new[] { "Paid late" + nl + "Called twice", "Next row" }.Select(t => new ReportRow(ReportRowKind.Row, new Dictionary<string, object?> { ["a"] = t, ["b"] = 1L })).ToList();
        var model = PrintModelBuilder.Build(Result("Cash" + nl + "outs", columns, rows), "Test Hotel");
        var texts = Texts(PdfRenderer.Layout(model)[0]).Select(o => o.Text!).ToList();
        Assert.All(texts, t => Assert.False(t.Contains('\n') || t.Contains('\r'), t));
        Assert.Contains("Paid late Called twice", texts);
        Assert.Contains("Cash-out reason", texts);
        Assert.Contains("Cash outs", texts);
    }

    [Fact]
    public void A_long_table_of_two_line_rows_fills_each_page_with_one_set_of_widths_and_every_row_once_in_order()
    {
        var columns = new List<ReportColumn> { C("id", "Row", ReportColumnType.Text), C("why", "Reason", ReportColumnType.Text) };
        columns.AddRange(Enumerable.Range(0, 8).Select(i => C("m" + i, "Amount " + i, ReportColumnType.Money)));
        var rows = Enumerable.Range(0, 100).Select(n => new ReportRow(ReportRowKind.Row, columns.ToDictionary(c => c.Key, c => (object?)(c.Key == "id" ? $"R{n:000}"
            : c.Key == "why" ? "The guest paid at the desk after the shift sheet was closed and the drawer was counted again by the night manager"
            : (object)118388565L)))).ToList();
        var model = PrintModelBuilder.Build(Result("Long", columns, rows), "Test Hotel");
        var pages = PdfRenderer.Layout(model);
        Assert.True(model.Landscape);
        AssertNothingCollides(pages, true);
        var ids = pages.Select(p => Texts(p).Where(o => o.Text!.Length == 4 && o.Text[0] == 'R' && char.IsDigit(o.Text[1])).Select(o => o.Text!).ToList()).ToList();
        Assert.Equal(Enumerable.Range(0, 100).Select(n => $"R{n:000}"), ids.SelectMany(x => x));
        Assert.Equal(2, Texts(pages[0]).First(o => o.Text!.StartsWith("The guest", StringComparison.Ordinal)).Text!.Split('\n').Length);
        Assert.All(ids.Take(ids.Count - 1), x => Assert.True(x.Count >= 24, $"only {x.Count} rows on a page"));
        Assert.True(pages.Count <= (100 / ids[1].Count) + 2);
        var heads = pages.Select(p => string.Join(' ', Texts(p).Where(o => o.Text!.StartsWith("Amount", StringComparison.Ordinal) || o.Text is "Row" or "Reason").Select(o => $"{o.Text}@{o.X:0.##}"))).ToList();
        Assert.Contains("Reason@", heads[0], StringComparison.Ordinal);
        Assert.All(heads, h => Assert.Equal(heads[0], h));
    }

    [Fact]
    public void A_long_table_that_fitted_keeps_the_pages_and_positions_of_the_print_model()
    {
        var columns = new List<ReportColumn> { C("a", "Row", ReportColumnType.Text), C("b", "Total billed", ReportColumnType.Money) };
        var rows = Enumerable.Range(0, 100).Select(n => new ReportRow(ReportRowKind.Row, new Dictionary<string, object?> { ["a"] = $"R{n:000}", ["b"] = 100L })).ToList();
        var model = PrintModelBuilder.Build(Result("Plain", columns, rows), "Test Hotel");
        var pages = PdfRenderer.Layout(model);
        Assert.Equal(model.Pages.Count, pages.Count);
        for (var i = 0; i < pages.Count; i++)
        {
            var cells = Texts(pages[i]).Where(o => o.X == MinimalPdfWriter.Margin && o.Text!.StartsWith('R') && o.Text.Length == 4).ToList();
            Assert.Equal(model.Pages[i].Tables[0].Rows.Count, cells.Count);
            if (i > 0) Assert.Equal(MinimalPdfWriter.A4H - MinimalPdfWriter.Margin - 13, cells[0].Y, 6); // header at the top of the page, then 13 points
        }
    }

    [Fact]
    public void No_columns_do_not_throw_and_a_title_never_ends_a_page()
    {
        var empty = Result("Nothing", [], [new ReportRow(ReportRowKind.Row, new Dictionary<string, object?>())]);
        Assert.Single(PdfRenderer.Layout(PrintModelBuilder.Build(empty, "Test Hotel")));

        var columns = new List<ReportColumn> { C("a", "Row", ReportColumnType.Text) };
        PrintTable Table(string title, int rows) => new(title, columns, Enumerable.Range(0, rows).Select(n => new ReportRow(ReportRowKind.Row, new Dictionary<string, object?> { ["a"] = "x" })).ToList());
        for (var first = 60; first <= 68; first++) // around the foot of a portrait page
        {
            var model = new PrintModel(false, new PrintHeader("H", "T", [], DateTimeOffset.UnixEpoch, "U"), [new PrintPage([Table("One", first), Table("Two", 3)])], "B", false);
            foreach (var page in PdfRenderer.Layout(model))
            {
                var texts = Texts(page).Select(o => o.Text!).ToList();
                if (texts.Contains("Two")) Assert.Equal("x", texts[texts.IndexOf("Two") + 2]); // title, column header, first row
            }
        }
    }

    [Fact]
    public void A_chart_table_split_into_two_blocks_draws_its_chart_once()
    {
        var columns = new List<ReportColumn> { C("chart.bar", "Label", ReportColumnType.Text) };
        columns.AddRange(Enumerable.Range(0, 12).Select(i => C("v" + i, "Value " + i, ReportColumnType.Money)));
        var row = new ReportRow(ReportRowKind.Row, columns.ToDictionary(c => c.Key, c => (object?)(c.Key == "chart.bar" ? "Apr 2026" : (object)118388565L)));
        var table = new PrintTable("Wide chart", columns, [row]);
        var model = new PrintModel(true, new PrintHeader("H", "T", [], DateTimeOffset.UnixEpoch, "U"), [new PrintPage([table])], "B", false);
        var page = PdfRenderer.Layout(model)[0];
        Assert.True(page.Count(o => o.Text == "Label") > 1, "the table is in blocks");
        Assert.Single(page, o => o.Raw is not null);
    }

    [Fact]
    public void A_table_that_fits_keeps_equal_columns_and_one_line_headers()
    {
        var columns = new List<ReportColumn> { C("a", "Month", ReportColumnType.Text), C("b", "Bills", ReportColumnType.Int), C("c", "Total billed", ReportColumnType.Money) };
        var r = Result("Narrow", columns, [new ReportRow(ReportRowKind.Row, new Dictionary<string, object?> { ["a"] = "Apr 2026", ["b"] = 12L, ["c"] = 118388565L })]);
        var heads = PdfRenderer.Layout(PrintModelBuilder.Build(r, "Test Hotel"))[0].Where(o => o.Text is "Month" or "Bills" or "Total billed").ToList();
        var cw = (MinimalPdfWriter.A4W - (2 * MinimalPdfWriter.Margin)) / 3;
        Assert.Equal(3, heads.Count);
        Assert.Single(heads.Select(o => o.Y).Distinct());
        Assert.Equal([MinimalPdfWriter.Margin, MinimalPdfWriter.Margin + (2 * cw) - 2, MinimalPdfWriter.Margin + (3 * cw) - 2], heads.Select(o => o.X));
    }

    [Fact]
    public void A_table_too_wide_for_one_line_continues_in_a_second_block_that_repeats_the_first_column()
    {
        var columns = Enumerable.Range(0, 30).Select(i => C("c" + i, i == 0 ? "Name" : $"Amount {i}", i == 0 ? ReportColumnType.Text : ReportColumnType.Money)).ToList();
        var row = new ReportRow(ReportRowKind.Row, columns.ToDictionary(c => c.Key, c => (object?)(c.Key == "c0" ? "Fictional guest" : (object)118388565L)));
        var model = PrintModelBuilder.Build(Result("Very wide", columns, [row]), "Test Hotel");
        var pages = PdfRenderer.Layout(model);
        AssertNothingCollides(pages, model.Landscape);
        var texts = pages.SelectMany(p => p).Select(o => o.Text).ToList();
        Assert.Equal(29, texts.Count(t => t == "₹11,83,885.65"));
        Assert.True(texts.Count(t => t == "Name") > 1);
    }
}

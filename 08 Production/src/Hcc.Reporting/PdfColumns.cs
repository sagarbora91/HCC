// FIX11B audit · PDF table columns. Equal columns are kept when every header and value fits them (the page looks as it always did);
// otherwise the widths follow the content, headers and text cells wrap, and a table too wide for one line continues in a second block
// that repeats its first column. Text is never made smaller and a number or date is never broken or cut.
using Hcc.Application.Reporting.Rpt;

namespace Hcc.Reporting;

internal static class PdfColumns
{
    /// <summary>One column of a block: its index in the table, its left edge from the table's left, and its width (points).</summary>
    internal sealed record Slot(int Index, double Left, double Width);

    private const double Size = 7, Gap = 4, WordCap = 160, TextCap = 260;

    /// <summary>A text on one line: a line break typed into a cell, header or title becomes a space (only the wrapping here makes new lines).</summary>
    public static string OneLine(string text) => text.ReplaceLineEndings(" ");

    public static bool IsNumber(ReportColumn c) => c.Type is ReportColumnType.Money or ReportColumnType.Int or ReportColumnType.Percent;

    /// <summary>The column blocks of a table in <paramref name="avail"/> points: one block unless even the narrowest widths do not fit.</summary>
    public static IReadOnlyList<IReadOnlyList<Slot>> Blocks(PrintTable t, double avail)
    {
        var n = t.Columns.Count;
        if (n == 0) return [[]];
        var min = new double[n];
        var want = new double[n];
        var equal = avail / n;
        var fits = true;
        for (var i = 0; i < n; i++)
        {
            var c = t.Columns[i];
            var label = OneLine(c.Label);
            var head = MinimalPdfWriter.Width(label, Size, true);
            double word = Words(label, true), full = 0;
            foreach (var r in t.Rows)
            {
                var text = OneLine(CellText.Of(c, r.Cells.GetValueOrDefault(c.Key)));
                if (text.Length == 0) continue;
                var bold = r.Kind != ReportRowKind.Row;
                var w = MinimalPdfWriter.Width(text, Size, bold);
                full = Math.Max(full, w);
                word = Math.Max(word, IsNumber(c) || c.Type == ReportColumnType.Date ? w : Math.Min(WordCap, Words(text, bold)));
            }

            fits &= Math.Max(head, full) <= equal - 2;
            min[i] = word + Gap;
            want[i] = Math.Max(min[i], Math.Min(Math.Max(head, full), IsNumber(c) ? double.MaxValue : TextCap) + Gap);
        }

        if (fits) return [Enumerable.Range(0, n).Select(i => new Slot(i, equal * i, equal)).ToList()];

        var blocks = new List<IReadOnlyList<Slot>>();
        var cur = new List<int>();
        var used = 0.0;
        for (var i = 0; i < n; i++)
        {
            if (cur.Count > 1 && used + min[i] > avail)
            {
                blocks.Add(Spread(cur, min, want, avail));
                cur = [0];
                used = min[0];
            }

            cur.Add(i);
            used += min[i];
        }

        blocks.Add(Spread(cur, min, want, avail));
        return blocks;
    }

    private static List<Slot> Spread(List<int> cols, double[] min, double[] want, double avail)
    {
        double hi = cols.Sum(i => want[i]), left = 0;
        // short of room, the widest columns give way first: every column gets what it wants up to one common level, never less than its minimum
        double low = 0, level = cols.Max(i => want[i]);
        for (var step = 0; step < 50 && hi > avail; step++)
        {
            var mid = (low + level) / 2;
            if (cols.Sum(i => Math.Clamp(mid, min[i], want[i])) > avail) level = mid;
            else low = mid;
        }

        var slots = new List<Slot>(cols.Count);
        foreach (var i in cols)
        {
            var w = hi <= avail ? want[i] * avail / hi : Math.Clamp(low, min[i], want[i]);
            slots.Add(new Slot(i, left, w));
            left += w;
        }

        return slots;
    }

    private static double Words(string text, bool bold) => text.Split(' ').Max(w => MinimalPdfWriter.Width(w, Size, bold));

    /// <summary>The lines of a header or text cell in <paramref name="width"/> points: broken at spaces, inside a word only when the word alone is wider.
    /// A line broken at a space keeps it, so the lines put together are the text again.</summary>
    public static IReadOnlyList<string> Wrap(string text, double width, bool bold)
    {
        text = OneLine(text);
        if (MinimalPdfWriter.Width(text, Size, bold) <= width) return [text];
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' '))
        {
            var joined = line.Length == 0 ? word : line + " " + word;
            if (MinimalPdfWriter.Width(joined, Size, bold) <= width) { line = joined; continue; }
            if (line.Length > 0) lines.Add(line + " ");
            line = word;
            while (line.Length > 1 && MinimalPdfWriter.Width(line, Size, bold) > width)
            {
                var cut = line.Length - 1;
                while (cut > 1 && MinimalPdfWriter.Width(line[..cut], Size, bold) > width) cut--;
                lines.Add(line[..cut]);
                line = line[cut..];
            }
        }

        if (line.Length > 0) lines.Add(line);
        return lines;
    }
}

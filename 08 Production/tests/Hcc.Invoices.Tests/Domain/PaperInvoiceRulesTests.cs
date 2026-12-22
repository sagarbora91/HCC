using System.Text.Json;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using R = Hcc.Domain.Invoices.PaperInvoiceRules;

namespace Hcc.Invoices.Tests.Domain;

/// <summary>
/// PAP lanes 1-2 · paper bills re-entry rules (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; DEC-326 / 327). No database. The GOLDEN case (fictional guest Meera Joshi, paper invoice HPE/2627/M0012,
/// Rs 7,510.00) is the file <c>Paper/pap-golden.json</c>, the same case the prototype test tests/stream-pap-lanes12.mjs computes and compares with this file.
/// Hand arithmetic: PAPER (Appendix A: per night taxable 3,333.33, CGST 83.33, SGST 83.33, times 2; the missing paisa is the round-off line):
///   rooms 700000 / 666666 / 16666 / 16666; food 21000 / 20000 / 500 / 500; laundry 30000 / 25424 / 2288 / 2288 (300.00 / 1.18 = 254.2373 -> 254.24, tax 45.76)
///   lines: gross 751000, taxable 712090, CGST 19454, SGST 19454; parts 750998 + round-off 2 = 751000.
/// HCC (per posted line, tax half away from zero, SGST half toward zero, CGST the odd paisa): each night net 333333, tax 16666.65 -> 16667 = CGST 8334 + SGST 8333; two nights CGST 16668, SGST 16666.
///   5 % slab (rooms + food): taxable 686666, CGST 17168, SGST 17166; 18 % slab: taxable 25424, tax 4576.32 -> 4576 = CGST 2288 + SGST 2288. Totals 712090 + 19456 + 19454 = 751000.
/// The only difference: the 5 % slab CGST, paper 17166 against HCC 17168 = -2 paise, inside the 5-paise band.
/// </summary>
public class PaperInvoiceRulesTests
{
    private sealed record Golden(string No, GoldenPaper Paper, List<GoldenFolioLine> Folio, GoldenExpected Expected);

    private sealed record GoldenPaper(List<GoldenLine> Lines, long RoundOff, long Total);

    private sealed record GoldenLine(string Desc, string Sac, int Qty, int Bps, long Gross, long Taxable, long Cgst, long Sgst);

    private sealed record GoldenFolioLine(long Net, int Bps);

    private sealed record GoldenSlab(int Bps, long Taxable, long Cgst, long Sgst);

    private sealed record GoldenHcc(long Taxable, long Cgst, long Sgst, long Total, List<GoldenSlab> Slabs);

    private sealed record GoldenExpected(GoldenHcc Hcc, List<GoldenSlab> Variance, bool OverBand);

    private static Golden Load() => JsonSerializer.Deserialize<Golden>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Paper", "pap-golden.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static List<R.PaperLine> Paper(Golden g) => g.Paper.Lines.Select(l => new R.PaperLine(l.Desc, l.Sac, l.Qty, l.Bps, l.Gross, l.Taxable, l.Cgst, l.Sgst)).ToList();

    private static R.Figures HccOf(Golden g) => R.HccFigures(g.Folio.Select(l => (l.Net, l.Bps)));

    private static string Reason(Action a) => Assert.Throws<HccException>(a).Details!["reason"].GetString()!;

    private static readonly DateOnly Day = new(2026, 11, 15);

    [Fact]
    public void Golden_twin_case_hcc_figures_variance_and_total()
    {
        var g = Load();
        var hcc = HccOf(g);
        Assert.Equal((g.Expected.Hcc.Taxable, g.Expected.Hcc.Cgst, g.Expected.Hcc.Sgst, g.Expected.Hcc.Total), (hcc.Taxable, hcc.Cgst, hcc.Sgst, hcc.Total));
        Assert.Equal(g.Expected.Hcc.Slabs.Select(s => (s.Bps, s.Taxable, s.Cgst, s.Sgst)), hcc.Slabs.Select(s => (s.Bps, s.Taxable, s.Cgst, s.Sgst)));
        Assert.Equal((712_090L, 19_456L, 19_454L, 751_000L), (hcc.Taxable, hcc.Cgst, hcc.Sgst, hcc.Total));
        var a = R.Assess(Paper(g), g.Paper.RoundOff, g.Paper.Total, hcc, null);
        Assert.False(a.IsOverBand);
        Assert.False(g.Expected.OverBand);
        Assert.Equal(g.Expected.Variance.Select(s => (s.Bps, s.Taxable, s.Cgst, s.Sgst)), a.VarianceList.Select(s => (s.Bps, s.Taxable, s.Cgst, s.Sgst)));
        Assert.Equal((500, 0L, -2L, 0L), (a.VarianceList[0].Bps, a.VarianceList[0].Taxable, a.VarianceList[0].Cgst, a.VarianceList[0].Sgst));
        Assert.Equal((712_090L, 19_454L, 19_454L), (a.Taxable, a.Cgst, a.Sgst));
        Assert.Equal(751_000L, a.Taxable + a.Cgst + a.Sgst + g.Paper.RoundOff);
    }

    [Fact]
    public void The_stored_snapshot_overload_gives_the_same_figures_as_the_recomputation()
    {
        var g = Load();
        var snap = R.HccFigures(g.Folio.Select(l =>
        {
            var x = Hcc.Domain.Tax.GstMath.SplitLine(new Hcc.Domain.Money.Paise(l.Net), l.Bps);
            return (l.Net, l.Bps, x.Cgst.Value, x.Sgst.Value);
        }));
        Assert.Equal(HccOf(g).Slabs.Select(s => (s.Bps, s.Taxable, s.Cgst, s.Sgst)), snap.Slabs.Select(s => (s.Bps, s.Taxable, s.Cgst, s.Sgst)));
        Assert.Equal(HccOf(g).Total, snap.Total);
    }

    [Fact]
    public void Golden_refusals_total_arithmetic_round_off_and_slab_variance()
    {
        var g = Load();
        var hcc = HccOf(g);
        var lines = Paper(g);
        // DEC-330: a paper total of 7,509.98 is not a whole rupee; with consistent lines that are not this folio the total check fires
        Assert.Equal(R.RoundOff, Reason(() => R.Assess(lines, 0, 750_998, hcc, null)));
        var shorter = lines.Select(l => l with { }).ToList();
        shorter[0] = shorter[0] with { Gross = 705_000, Taxable = 671_430, Cgst = 16_785, Sgst = 16_785 }; // lines add up to 7,560.00 (a whole rupee, parts = gross), the folio is 7,510.00
        var e = Assert.Throws<HccException>(() => R.Assess(shorter, 0, 756_000, hcc, null));
        Assert.Equal(R.TotalMismatch, e.Details!["reason"].GetString());
        Assert.Contains("7,510.00", e.Message, StringComparison.Ordinal);
        // DEC-330 round-off bound: at most 50 paise either way, whatever the number of slabs (14 paise is a rounding difference, it only makes the slab differ from the folio: over the band needs the Owner)
        var wide = lines.Select(l => l with { }).ToList();
        wide[0] = wide[0] with { Cgst = 16_666 - 6, Sgst = 16_666 - 6 };
        Assert.Equal(R.SlabVariance, Reason(() => R.Assess(wide, 14, 751_000, hcc, null)));
        wide[0] = wide[0] with { Cgst = 16_666 - 31, Sgst = 16_666 - 31 };
        Assert.Equal(R.RoundOff, Reason(() => R.Assess(wide, 64, 751_000, hcc, null)));
        // a slab beyond the band needs a reason, and then waits for the Owner
        var off = lines.Select(l => l with { }).ToList();
        off[1] = off[1] with { Cgst = 520, Sgst = 480 };
        Assert.Equal(R.SlabVariance, Reason(() => R.Assess(off, 2, 751_000, hcc, null)));
        Assert.Equal(R.SlabVariance, Reason(() => R.Assess(off, 2, 751_000, hcc, "short")));
        var ok = R.Assess(off, 2, 751_000, hcc, "cashier split the food tax unevenly");
        Assert.True(ok.IsOverBand);
        // lines
        Assert.Equal(R.Lines, Reason(() => R.Assess([], 0, 0, hcc, null)));
        Assert.Equal(R.Lines, Reason(() => R.Assess(Enumerable.Repeat(lines[0], 9).ToList(), 0, 0, hcc, null)));
        Assert.Equal(R.Lines, Reason(() => R.Assess([lines[0] with { Desc = " " }], 0, 0, hcc, null)));
    }

    [Fact]
    public void Number_pattern_prefix_year_and_digits()
    {
        Assert.Equal("HPE/2627/M0012", R.Format("HPE", Day, 12));
        Assert.Equal("HPE/2728/M0001", R.Format("HPE", new DateOnly(2027, 4, 1), 1));
        Assert.Equal("HPE/2627/M0012", R.Normalise(" hpe/2627/m0012 "));
        Assert.Equal(("2627", 12), R.Parse("HPE", "HPE/2627/M0012"));
        foreach (var bad in new[] { "", "M0012", "HPE/2627/0012", "HPE/2627/M012", "HPE/2627/M00123", "DEMO/2627/M0012", "HPE-2627-M0012", "HPE/2627/m0012" })
            Assert.Null(R.Parse("HPE", bad));
        Assert.Equal("2627", InvoiceNumbering.FyCode(Day));
        Assert.Equal("2026-27", R.FyLabel("2627"));
        Assert.True(R.Format("HPE", Day, 500).Length <= InvoiceNumbering.MaxLength);
        // the doc type code of the series
        Assert.Equal("MAN", InvoiceNumbering.Code(InvoiceDocType.ManualInvoice));
        Assert.Equal(InvoiceDocType.ManualInvoice, InvoiceNumbering.Parse("MAN"));
        Assert.Equal("Tax invoice", InvoiceNumbering.Label(InvoiceDocType.ManualInvoice));
    }

    [Fact]
    public void Reason_is_ten_to_two_hundred_characters()
    {
        Assert.Equal(R.Reason, Reason(() => R.CleanReason("short")));
        Assert.Equal(R.Reason, Reason(() => R.CleanReason(new string('x', 201))));
        Assert.Equal("number misread from the carbon", R.CleanReason("  number misread from the carbon  "));
    }

    [Fact]
    public void Variance_counts_a_slab_missing_on_one_side_as_zero_there()
    {
        var v = R.Variance([new R.Slab(500, 100, 3, 3)], [new R.Slab(1800, 50, 5, 5)]);
        Assert.Equal([(500, 100L, 3L, 3L), (1800, -50L, -5L, -5L)], v.Select(s => (s.Bps, s.Taxable, s.Cgst, s.Sgst)));
        Assert.True(R.OverBand(v));
        Assert.False(R.OverBand([new R.Slab(500, 5, -5, 0)]));
    }
}

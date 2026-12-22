using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using R = Hcc.Domain.Invoices.PaperInvoiceRules;

namespace Hcc.Invoices.Tests.Domain;

/// <summary>
/// FIX6 · DEC-330 (owner 22 Dec 2026, "Total must be rounded to the nearest whole rupee") and F4-4 (a GST rate that is not 0, 5, 12, 18 or 28 is refused). The same cases as the prototype's
/// sync-zz-pap-fix6.mjs. Fictional figures. Money = integer paise; every text is in rupees.
/// </summary>
public class Fix6PaperRulesTests
{
    // The folio: net 3,990.86 + CGST 99.77 + SGST 99.77 = 4,190.40 (not a whole rupee)
    private static R.Figures Folio(long net = 399_086, long half = 9_977) => new([new R.Slab(500, net, half, half)], net, half, half, net + 2 * half);

    private static R.PaperLine Line(long gross = 419_040, long net = 399_086, long half = 9_977, int bps = 500) => new("Room accommodation", "996311", 1, bps, gross, net, half, half);

    private static HccException Refused(Action a) => Assert.Throws<HccException>(a);

    private static string Reason(Action a) => Refused(a).Details!["reason"].GetString()!;

    [Fact]
    public void A_total_rounded_down_to_the_whole_rupee_is_accepted_and_the_round_off_line_is_minus_0_40()
    {
        // lines 4,190.40, total 4,190.00: round-off -0.40 (the parts 4,190.40 + round-off -0.40 = total)
        var a = R.Assess([Line()], -40, 419_000, Folio(), null);
        Assert.False(a.IsOverBand);
        Assert.Equal(419_000L, a.Taxable + a.Cgst + a.Sgst - 40);
    }

    [Fact]
    public void A_total_rounded_up_the_other_way_by_more_than_fifty_paise_is_refused_in_rupees()
    {
        // 4,191.00 is 0.60 above the lines: that is not the nearest rupee
        var e = Refused(() => R.Assess([Line()], 60, 419_100, Folio(), null));
        Assert.Equal(R.RoundOff, e.Details!["reason"].GetString());
        Assert.Contains("Total on the paper", e.Message, StringComparison.Ordinal);
        Assert.Contains("4,190.40", e.Message, StringComparison.Ordinal);
        Assert.Contains("4,191.00", e.Message, StringComparison.Ordinal);
        Assert.Contains("0.60", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("paise", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_total_with_paise_in_it_is_refused_naming_the_total_and_asking_for_whole_rupees()
    {
        var e = Refused(() => R.Assess([Line()], 0, 419_040, Folio(), null));
        Assert.Equal(R.RoundOff, e.Details!["reason"].GetString());
        Assert.StartsWith("Total on the paper: type a whole number of rupees", e.Message, StringComparison.Ordinal);
        Assert.Contains("4,190.00", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("paise", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Exactly_fifty_paise_may_round_up_or_down()
    {
        // lines 4,190.50
        var f = Folio(399_088, 9_981); // 3,990.88 + 99.81 + 99.81 = 4,190.50
        var line = Line(gross: 419_050, net: 399_088, half: 9_981);
        Assert.Equal(419_050L, f.Total);
        Assert.False(R.Assess([line], -50, 419_000, f, null).IsOverBand);   // down
        Assert.False(R.Assess([line], 50, 419_100, f, null).IsOverBand);    // up
        Assert.Equal(R.RoundOff, Reason(() => R.Assess([line], 51, 419_101, f, null))); // not whole
        Assert.Equal(R.RoundOff, Reason(() => R.Assess([line], -150, 418_900, f, null))); // a whole rupee, but 1.50 away
    }

    [Fact]
    public void The_typed_round_off_must_be_the_total_minus_the_parts()
    {
        Assert.Equal(R.Arith, Reason(() => R.Assess([Line()], -30, 419_000, Folio(), null)));
    }

    [Fact]
    public void The_total_agrees_with_the_folio_when_it_is_the_folio_rounded_to_a_rupee()
    {
        Assert.True(R.TotalAgrees(419_040, 419_000));
        Assert.True(R.TotalAgrees(419_050, 419_100));
        Assert.False(R.TotalAgrees(419_040, 419_100));
        // a paper bill of Rs 4,300.00 against a folio of 4,190.40: the lines are consistent with themselves but it is not this folio
        var line = Line(gross: 430_000, net: 409_524, half: 10_238);
        Assert.Equal(R.TotalMismatch, Reason(() => R.Assess([line], 0, 430_000, Folio(), null)));
    }

    [Fact]
    public void A_blank_or_unknown_GST_rate_is_refused_naming_the_line_and_the_field()
    {
        foreach (var bps in new[] { -1, 1235, 700, 2900, 250 })
        {
            var e = Refused(() => R.Assess([Line(bps: bps)], -40, 419_000, Folio(), null));
            Assert.Equal(R.Lines, e.Details!["reason"].GetString());
            Assert.Equal("Line 1, GST %: type one of the GST rates: 0, 5, 12, 18 or 28 (for example 5).", e.Message);
        }

        foreach (var bps in new[] { 0, 500, 1200, 1800, 2800 })
        {
            // a legal rate is never refused as a rate (it may fail later on the figures, which is another reason)
            var ok = Record.Exception(() => R.Assess([Line(bps: bps)], -40, 419_000, Folio(), "the rate differs from the folio"));
            Assert.True(ok is null || ok is HccException { Message: not null } h && !h.Message.StartsWith("Line 1, GST %", StringComparison.Ordinal));
        }
    }
}

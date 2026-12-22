using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using R = Hcc.Domain.Invoices.PaperInvoiceRules;

namespace Hcc.Invoices.Tests.Domain;

/// <summary>SRV1 gap A: every paper-bill refusal shows rupees (never raw paise) and a refusal on a line names the line and the field, as the prototype's readLines does (pap-apk29-FIX D29-2 / D29-4).</summary>
public class PaperRupeeMessagesTests
{
    private static readonly R.PaperLine Good = new("Room", "996311", 1, 500, 105_000, 100_000, 2_500, 2_500);

    private static R.Figures Hcc(long total) => new([new R.Slab(500, 100_000, 2_500, 2_500)], 100_000, 2_500, 2_500, total);

    private static HccException Refused(Action a) => Assert.Throws<HccException>(a);

    private static void AssertLine(R.PaperLine bad, string expected)
    {
        var e = Refused(() => R.Assess([Good, bad], 0, 210_000, Hcc(210_000), null));
        Assert.Equal(R.Lines, e.Details!["reason"].GetString());
        Assert.Equal(expected, e.Message);
    }

    [Fact]
    public void A_refusal_on_a_line_names_the_line_and_the_field_of_the_form()
    {
        AssertLine(Good with { Desc = " " }, "Line 2, Description: type what the line is for.");
        AssertLine(Good with { Qty = 0 }, "Line 2, Qty: type a whole number, 1 or more.");
        AssertLine(Good with { Bps = 2900 }, "Line 2, GST %: type one of the GST rates: 0, 5, 12, 18 or 28 (for example 5).");
        const string Why = ": type an amount in rupees, 0 or more, up to 10,00,000.";
        AssertLine(Good with { Gross = -1 }, "Line 2, Amount incl. GST" + Why);
        AssertLine(Good with { Taxable = 100_000_001 }, "Line 2, Taxable" + Why);
        AssertLine(Good with { Cgst = -5 }, "Line 2, CGST" + Why);
        AssertLine(Good with { Sgst = -5 }, "Line 2, SGST" + Why);
    }

    [Fact]
    public void The_total_and_the_round_off_limit_are_in_rupees()
    {
        var neg = Refused(() => R.Assess([Good], 0, -1, Hcc(105_000), null));
        Assert.Equal("Total on the paper: type the total of the bill in rupees.", neg.Message);
        // DEC-330: the total must be the lines rounded to the nearest whole rupee (at most 0.50 either way); the message is in rupees
        var e = Refused(() => R.Assess([Good], 100, 105_100, Hcc(105_000), null));
        Assert.Equal(R.RoundOff, e.Details!["reason"].GetString());
        Assert.Contains("the round-off would be 1.00, at most 0.50 either way", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("paise", e.Message, StringComparison.OrdinalIgnoreCase);
    }
}

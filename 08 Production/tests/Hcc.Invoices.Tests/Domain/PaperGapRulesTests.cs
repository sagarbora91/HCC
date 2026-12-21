using Hcc.Domain.Invoices;

namespace Hcc.Invoices.Tests.Domain;

/// <summary>PAP fix round 3 M1 (audit of lanes 5-6): an outage answers only for its own range. Fictional numbers; prefix INV, FY 2627.</summary>
public sealed class PaperGapRulesTests
{
    private static string No(int n) => $"INV/2627/M{n:D4}";

    private static IReadOnlyList<string> Gaps(string? first, int[] entered, int[] widening, int[] fillers) =>
        PaperReentryRules.GapList("INV", first, entered.Select(No), widening.Select(No), fillers.Select(No));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Case_A_numbers_entered_or_cancelled_under_an_earlier_outage_are_never_the_gaps_of_the_next(bool typedFirst)
    {
        // outage 1 cancelled M0001 and entered M0002-M0005; outage 2 owns M0006-M0007; the cancelled M0001 was marked inside outage 1's window, so it never widens outage 2
        Assert.Empty(Gaps(typedFirst ? No(6) : null, [6, 7], [], [1]));
        // outage 1 itself: its cancelled number is inside its own window and fills / widens its range
        Assert.Empty(Gaps(typedFirst ? No(1) : null, [2, 3, 4, 5], [1], [1]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Case_B_a_leaf_torn_and_cancelled_before_the_outage_opened_does_not_widen_its_range(bool typedFirst) =>
        Assert.Empty(Gaps(typedFirst ? No(12) : null, [12, 13], [], [50]));

    [Fact]
    public void A_real_gap_is_found_and_a_cancelled_number_inside_the_range_fills_it() =>
        Assert.Equal([No(14)], Gaps(No(12), [12, 15], [], [13]));

    [Fact]
    public void A_cancelled_number_marked_inside_the_window_widens_the_range_so_a_missing_number_before_it_is_a_gap() =>
        Assert.Equal([No(13)], Gaps(No(12), [12], [14], [14]));
}

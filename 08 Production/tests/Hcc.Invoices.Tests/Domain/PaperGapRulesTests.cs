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
    public void R2_a_torn_leaf_far_ahead_cancelled_inside_the_window_never_makes_the_unused_leaves_between_gaps() =>
        Assert.Empty(Gaps(No(12), [12, 13], [50], [50]));

    [Fact]
    public void R2_a_cancelled_number_above_the_last_entered_does_not_stretch_the_range_and_a_real_gap_below_it_still_shows() =>
        Assert.Equal([No(14)], Gaps(No(12), [12, 13, 15], [18], [18]));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void R2_an_outage_with_only_cancelled_numbers_has_no_range_and_can_close(bool typedFirst) =>
        Assert.Empty(Gaps(typedFirst ? No(20) : null, [], [20, 22], [20, 22]));

    [Fact]
    public void R1_a_number_entered_under_another_outage_or_none_fills_a_gap_inside_the_range_without_widening_it() =>
        Assert.Equal([No(14)], PaperReentryRules.GapList("INV", No(12), new[] { 12, 15 }.Select(No), [], new[] { 13, 40 }.Select(No)));

    [Fact]
    public void R1_a_cancelled_number_marked_below_the_lowest_entered_inside_the_window_still_widens_downwards() =>
        Assert.Equal([No(2), No(3)], Gaps(null, [4, 5], [1], [1]));
}

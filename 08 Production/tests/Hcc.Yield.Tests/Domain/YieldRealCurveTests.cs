using Hcc.Application.Configuration;
using Hcc.Application.Yield;
using Hcc.Domain.Configuration;
using Hcc.Domain.Yield;

namespace Hcc.Yield.Tests.Domain;

/// <summary>
/// SF3 lane B3 (MEAS owner answer 4): the switch yld.useRealCurve and the pure engine twin of the prototype's yldNight. The same literal figures are pinned in
/// 03 Prototype/tests/stream-sf3-yieldtest.mjs ("golden: simulated 35 % -> Rs 1,900, real curve 72 % -> Rs 2,200, +Rs 300 = +15.8 %").
/// Rules in the fixture: base Rs 2,000.00; &gt;= 70 % +1000 bps, &lt; 40 % -500 bps; guard -2000 / +3000 bps; round to Rs 1.
/// </summary>
public sealed class YieldRealCurveTests
{
    private const int Classic = 1;
    private static readonly DateOnly X = new(2026, 10, 31);

    private static YieldConfig Rules(int ceilBps = 3000, int upBps = 1000, IReadOnlyList<YieldOverrideDef>? overrides = null) => new(
        [], [], [0, 0, 0, 0, 0, 0, 0],
        [new YieldOccRule(1, ">=", 70, upBps), new YieldOccRule(2, "<", 40, -500)],
        new YieldGuard(-2000, ceilBps, 100), [], overrides ?? []);

    private static YieldInputs Inputs(IReadOnlyDictionary<DateOnly, int>? real) => new(new DateOnly(2026, 10, 24),
        [new YieldRoomType(Classic, "Classic", 200000)], [], new HashSet<TariffRow>(),
        new Dictionary<DateOnly, int> { [X] = 100 }, new Dictionary<DateOnly, int> { [X] = 0 }, new Dictionary<DateOnly, int> { [X] = 35 }, real);

    private static IReadOnlyDictionary<DateOnly, int> Real(int rooms) => new Dictionary<DateOnly, int> { [X] = rooms };

    [Fact]
    public void Switch_OFF_simulated_35_percent_suggests_Rs_1900()
    {
        var n = new YieldEngine(Rules(), Inputs(null)).Night(Classic, X);
        Assert.Equal(35, n.Occ.Pct);
        Assert.True(n.Occ.Simulated);
        Assert.Equal(190000, n.Suggested);
        Assert.Equal([-500], n.Steps.Select(s => s.Bps));
        Assert.Contains("(simulated forecast)", n.Steps[0].Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("real demand curve", n.Explain, StringComparison.Ordinal);
    }

    [Fact]
    public void Switch_ON_real_curve_72_percent_suggests_Rs_2200_a_rise_of_Rs_300_or_15_8_percent()
    {
        var off = new YieldEngine(Rules(), Inputs(null)).Night(Classic, X);
        var on = new YieldEngine(Rules(), Inputs(Real(72))).Night(Classic, X);
        Assert.Equal(72, on.Occ.Pct);
        Assert.False(on.Occ.Simulated);
        Assert.Equal(220000, on.Suggested);
        Assert.Equal([1000], on.Steps.Select(s => s.Bps));
        Assert.Contains("(real demand curve)", on.Steps[0].Detail, StringComparison.Ordinal);
        Assert.Contains("occupancy source: real demand curve", on.Explain, StringComparison.Ordinal);
        Assert.Equal(30000, on.Suggested - off.Suggested);
        Assert.Equal(158m, Math.Round((on.Suggested - off.Suggested) * 1000m / off.Suggested, MidpointRounding.AwayFromZero)); // +15.8 %
    }

    [Fact]
    public void Manual_override_Rs_2500_wins_in_both_modes()
    {
        var ov = new[] { new YieldOverrideDef(Classic, X, 250000, "Trade fair") };
        Assert.Equal(250000, new YieldEngine(Rules(overrides: ov), Inputs(null)).Night(Classic, X).Suggested);
        var on = new YieldEngine(Rules(overrides: ov), Inputs(Real(72))).Night(Classic, X);
        Assert.Equal(250000, on.Suggested);
        Assert.Contains("manual override", on.Explain, StringComparison.Ordinal);
    }

    [Fact]
    public void Guard_still_clamps_the_real_curve_ceiling_1000_real_plus_1500_applies_plus_1000_Rs_2200()
    {
        var n = new YieldEngine(Rules(ceilBps: 1000, upBps: 1500), Inputs(Real(72))).Night(Classic, X);
        Assert.Equal(1500, n.RawBps);
        Assert.Equal(1000, n.AppliedBps);
        Assert.Equal("ceiling", n.Clamped);
        Assert.Equal(220000, n.Suggested);
    }

    [Fact]
    public void A_night_the_curve_did_not_cover_keeps_the_simulated_forecast()
    {
        var other = new Dictionary<DateOnly, int> { [X.AddDays(1)] = 90 };
        var n = new YieldEngine(Rules(), Inputs(other)).Night(Classic, X);
        Assert.Equal(190000, n.Suggested);
        Assert.True(n.Occ.Simulated);
    }

    [Fact]
    public void On_the_books_still_floor_the_real_curve()
    {
        var inputs = Inputs(Real(10)) with { OnBooks = new Dictionary<DateOnly, int> { [X] = 80 } };
        var n = new YieldEngine(Rules(), inputs).Night(Classic, X);
        Assert.Equal(80, n.Occ.Pct);
        Assert.Equal(220000, n.Suggested);
    }

    [Fact]
    public void Rounding_edge_half_a_unit_rounds_up_and_a_rate_is_at_least_one_unit()
    {
        Assert.Equal(105100, YieldEngine.Round(105050, 100));
        Assert.Equal(105000, YieldEngine.Round(105049, 100));
        Assert.Equal(100, YieldEngine.Round(10, 100));
    }

    [Fact]
    public void Switch_is_an_Owner_only_boolean_that_defaults_OFF()
    {
        var def = MeasurementCatalogue.Definitions().Single(d => d.Key == YieldSettings.UseRealCurveKey);
        Assert.Equal("yld.useRealCurve", def.Key);
        Assert.Equal(SettingApprover.Owner, def.Approver);
        Assert.True(def.Money);
        Assert.False(def.Default.Flag);
    }
}

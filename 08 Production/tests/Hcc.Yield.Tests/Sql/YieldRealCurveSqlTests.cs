using Hcc.Application.Configuration;
using Hcc.Application.Commands;
using Hcc.Domain.Configuration;
using Hcc.Domain.Yield;
using Hcc.Infrastructure.SqlServer.Yield;
using Hcc.Reporting.Reports.MeasRevenue;

namespace Hcc.Yield.Tests.Sql;

/// <summary>SF3 lane B3: the switch yld.useRealCurve over the BASE fixture. OFF (default) = today's inputs and today's suggested rates, byte for byte; ON = the real curve.</summary>
[Trait("Category", "Sql")]
public sealed class YieldRealCurveSqlTests : YieldSqlTest
{
    private sealed class StubSettings(bool on) : ISettingsReader
    {
        public Task<ConfigValue> GetAsync(int propertyId, string key, DateOnly? on2 = null, CancellationToken ct = default) => Task.FromResult(ConfigValue.Of(key == "yld.useRealCurve" && on));

        public Task<ConfigValue> GetAsync(ICommandTransaction tx, int propertyId, string key, DateOnly? on2 = null, CancellationToken ct = default) => GetAsync(propertyId, key, on2, ct);
    }

    private SqlYieldStore Store(bool on) => new(F.Db.Platform.Connections, new SqlYieldRealCurve(F.Db.Platform, new StubSettings(on), F.Clock));

    private static string Fingerprint(YieldEngine e) => string.Join("\n", e.Calendar(e.Inputs.BusinessDate, 14).Select(n => $"{n.RoomType}|{n.Date:yyyy-MM-dd}|{n.Suggested}|{n.Explain}"));

    [Fact]
    public async Task Switch_OFF_loads_no_curve_and_every_suggested_rate_and_explanation_equals_the_store_without_a_port()
    {
        var plain = await F.Store.LoadInputsAsync(1, null, 14, F.Clock.GetUtcNow().UtcDateTime, null, Ct);
        var off = await Store(false).LoadInputsAsync(1, null, 14, F.Clock.GetUtcNow().UtcDateTime, null, Ct);
        Assert.Null(off.RealRooms);
        var cfg = await F.Store.LoadConfigAsync(1, null, Ct);
        Assert.Equal(Fingerprint(new YieldEngine(cfg, plain)), Fingerprint(new YieldEngine(cfg, off)));
        Assert.DoesNotContain("real demand curve", Fingerprint(new YieldEngine(cfg, off)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Switch_ON_loads_the_curve_for_every_night_and_the_engine_prices_from_it()
    {
        var now = F.Clock.GetUtcNow().UtcDateTime;
        var on = await Store(true).LoadInputsAsync(1, null, 14, now, null, Ct);
        Assert.NotNull(on.RealRooms);
        Assert.Equal(14, on.RealRooms!.Count);
        Assert.All(on.RealRooms, kv => Assert.InRange(kv.Value, 0, on.Sellable[kv.Key]));
        var cfg = await F.Store.LoadConfigAsync(1, null, Ct);
        var engineOn = new YieldEngine(cfg, on);
        var plain = new YieldEngine(cfg, await F.Store.LoadInputsAsync(1, null, 14, now, null, Ct));
        var nights = engineOn.Calendar(on.BusinessDate, 14);
        Assert.All(nights, n =>
        {
            Assert.False(n.Occ.Simulated);
            Assert.Contains("occupancy source: real demand curve", n.Explain, StringComparison.Ordinal);
            Assert.True(n.Occ.Pct >= (int)Math.Round(n.Occ.OnBooks * 100.0 / n.Occ.Sellable, MidpointRounding.AwayFromZero), "on the books still floor the curve");
        });
        // positive control: the curve is not today's simulated figure, so at least one night is priced differently
        Assert.NotEqual(Fingerprint(plain), Fingerprint(engineOn));
    }

    [Fact]
    public async Task The_switch_is_off_when_no_settings_reader_is_wired_or_the_value_is_not_a_boolean_true()
    {
        Assert.False(await SqlYieldRealCurve.SwitchOnAsync(null, 1, Ct));
        Assert.True(await SqlYieldRealCurve.SwitchOnAsync(new StubSettings(true), 1, Ct));
        Assert.False(await SqlYieldRealCurve.SwitchOnAsync(new StubSettings(false), 1, Ct));
    }
}

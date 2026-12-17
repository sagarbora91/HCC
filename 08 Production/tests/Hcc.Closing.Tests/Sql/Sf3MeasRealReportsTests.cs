using System.Globalization;
using System.Text.Json;
using Hcc.Application.Billing;
using Hcc.Application.Closing;
using Hcc.Application.Commands;
using Hcc.Application.Configuration;
using Hcc.Application.Reporting.Rpt;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Closing;
using Hcc.Contracts.Configuration;
using Hcc.Domain.Errors;
using Hcc.Reporting.Reports.MeasDaily;

namespace Hcc.Closing.Tests.Sql;

/// <summary>
/// SF3 lane A3 (smallfix), review point 1: the Owner's switch <c>meas.daily.blockClose</c> proved on the REAL registered daily-control selectors and real SQL data,
/// not on a fake exception source. (a) none of the eight selectors throws for the caller the close uses, on clean data and on data with a red row (a swallowed
/// error cannot hide); (b) a real red row (an in-house stay with an unpaid balance over the high-balance threshold) is listed by the preflight and refuses the close
/// with CLOSE_MEAS_EXCEPTIONS for the Manager and for the Owner with an override reason, with the switch ON; (c) the same data with the switch OFF lists nothing and
/// the close is not refused for it.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3MeasRealReportsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly D = Hotel.Day1;

    /// <summary>Sets the switch as the Owner; returns the setting's new version (the next change must send it).</summary>
    private static async Task<string?> SwitchAsync(Hotel h, bool on, string? version = null) =>
        (await h.Get<ConfigurationService>().SetSettingAsync(new CommandContext(h.PropertyId, h.Owner, "SetSetting", Hotel.Key()),
            new SetSettingRequest(CloseMeasurementSource.SwitchKey, JsonSerializer.SerializeToElement(on), ExpectedVersion: version), Ct)).Value.Version;

    private static async Task RedRowAsync(Hotel h)
    {
        var (_, _, folio) = await h.SeedInHouseAsync("101", "2026-10-24", "2026-10-26", 200000, Ct);
        await h.Billing.PostChargeAsync(h.As(h.Owner), Hotel.Key(), new PostChargeRequest(folio, "Laundry service", 650000), Ct); // Rs 6,500 unpaid: over the Rs 5,000 threshold
    }

    private static async Task<List<(string Id, int Rows)>> RunEachSelectorAsync(Hotel h)
    {
        var iso = D.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var p = new BoundParams(new Dictionary<string, string> { ["from"] = iso, ["to"] = iso, ["compare"] = "budget" }, D, D);
        var all = h.Get<IEnumerable<IReportSelector>>().ToList();
        var seen = new List<(string, int)>();
        foreach (var (id, _) in CloseMeasurementSource.Lines)
        {
            var selector = Assert.Single(all, r => r.Definition.Id == id); // the eight are registered
            var result = await selector.SelectAsync(new Caller(h.PropertyId, 0), p, Ct); // must not throw for the caller the close uses
            seen.Add((id, CloseMeasurementSource.ExceptionCount(result)));
        }

        return seen;
    }

    [Fact]
    public async Task None_of_the_eight_real_selectors_throws_for_the_closing_caller_on_clean_data_or_on_red_data()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        var clean = await RunEachSelectorAsync(h);
        Assert.Equal(8, clean.Count);
        // an empty hotel misses its occupancy target, so the Manager's flash is red by itself (that is the rule); every other daily-control report is quiet
        Assert.All(clean.Where(x => x.Id != "rpt.guests.manager-flash"), x => Assert.Equal(0, x.Rows));
        await RedRowAsync(h);
        var red = await RunEachSelectorAsync(h);
        Assert.Equal(1, red.Single(x => x.Id == "rpt.money.high-balance").Rows);
    }

    [Fact]
    public async Task Switch_on_with_a_real_red_row_lists_it_and_refuses_the_close_for_everyone_switch_off_does_not()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await RedRowAsync(h);

        // OFF (the default): nothing is listed
        var src = h.Get<ICloseMeasurementSource>();
        Assert.IsType<CloseMeasurementSource>(src);
        Assert.Empty(await src.OpenExceptionsAsync(h.PropertyId, D, Ct));
        Assert.DoesNotContain((await h.Closing.GetPreflightAsync(h.As(h.Owner), D, Ct)).Checks, c => c.Id == "meas");

        // ON: the real report's line is listed and the close is refused, the override passes nothing
        var version = await SwitchAsync(h, true);
        var open = await src.OpenExceptionsAsync(h.PropertyId, D, Ct);
        const string high = "High balance: stays over the limit or threshold (1 exception)";
        Assert.Contains(open, i => i.Label == high); // the real report's line for the real red row (the empty hotel's flash is red as well)
        var meas = Assert.Single((await h.Closing.GetPreflightAsync(h.As(h.Owner), D, Ct)).Checks, c => c.Id == "meas");
        Assert.True(meas.Blocking);
        Assert.Equal(open.Select(i => i.Label), meas.Items.Select(i => i.Label));
        foreach (var (who, reason) in new[] { (h.Manager, (string?)null), (h.Manager, "Closing past everything now"), (h.Owner, "Closing past everything now") })
        {
            var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => h.Closing.RunBusinessDayCloseAsync(h.As(who), Hotel.Key(), new RunBusinessDayCloseRequest(D, "run-" + Guid.NewGuid().ToString("N")[..12], reason), Ct));
            Assert.Equal("CLOSE_MEAS_EXCEPTIONS", ex.Details!["reason"].GetString());
            Assert.False(ex.Details["overridable"].GetBoolean());
        }

        // OFF again: not listed any more (the same data)
        await SwitchAsync(h, false, version);
        Assert.Empty(await src.OpenExceptionsAsync(h.PropertyId, D, Ct));
        Assert.DoesNotContain((await h.Closing.GetPreflightAsync(h.As(h.Owner), D, Ct)).Checks, c => c.Id == "meas");
    }
}

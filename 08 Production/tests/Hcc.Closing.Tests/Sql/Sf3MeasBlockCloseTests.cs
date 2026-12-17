using Hcc.Application.Access;
using Hcc.Application.Billing;
using Hcc.Application.Closing;
using Hcc.Application.Commands;
using Hcc.Application.Configuration;
using Hcc.Application.Reporting.Rpt;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Closing;
using Hcc.Domain.Closing;
using Hcc.Domain.Configuration;
using Hcc.Domain.Errors;
using Hcc.Reporting.Reports.MeasDaily;

namespace Hcc.Closing.Tests.Sql;

/// <summary>
/// SF3 lane A3 (smallfix): the Owner's switch <c>meas.daily.blockClose</c> (Master configuration › Measurement reports, default off) is read by Close day.
/// Twin of the prototype's tests/stream-sf3-smallfix.mjs. OFF: nothing changes, the exception reports are not even run. ON with an open exception of one of the eight
/// daily-control reports: the close is refused with CLOSE_MEAS_EXCEPTIONS (INVALID_TRANSITION + details.reason), the Owner / Manager override does NOT pass it.
/// A measurement that is switched off or cannot be read never blocks.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3MeasBlockCloseTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── the source: switch off / on, per-report skipping, unreadable reports ──
    private sealed class Settings(bool? flag) : ISettingsReader
    {
        public int Reads { get; private set; }

        public Task<ConfigValue> GetAsync(int propertyId, string key, DateOnly? on = null, CancellationToken ct = default)
        {
            Reads++;
            return Task.FromResult(flag is null ? ConfigValue.Of("x") : ConfigValue.Of(flag.Value));
        }

        public Task<ConfigValue> GetAsync(ICommandTransaction tx, int propertyId, string key, DateOnly? on = null, CancellationToken ct = default) => GetAsync(propertyId, key, on, ct);
    }

    private sealed class Gate(params string[] off) : IMeasurementGate
    {
        public Task<bool> IsOnAsync(int propertyId, string key, CancellationToken ct = default) => Task.FromResult(!off.Contains(key));

        public Task EnsureOnAsync(int propertyId, string key, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeReport(string id, string measKey, Func<ReportResult> result) : IReportSelector, IMeasuredReport
    {
        public int Runs { get; private set; }

        public string MeasKey => measKey;

        public ReportDefinition Definition { get; } = new(id, id, "guests", "P1", "MEAS", false, null, [], [], "PERM-RPT-003", ReportDateClass.Day, [], [], "test", [ReportFormat.Screen], ReportPhone.Yes);

        public Task<ReportResult> SelectAsync(Caller caller, BoundParams parameters, CancellationToken ct = default)
        {
            Runs++;
            return Task.FromResult(result());
        }
    }

    private static ReportResult Rows(string id, params string?[] exceptions) =>
        new(id, id, new BoundParams(new Dictionary<string, string>()), [], exceptions.Select(e => new ReportRow(ReportRowKind.Row, new Dictionary<string, object?> { ["exception"] = e })).ToList(),
            new ReportAbout(DateTimeOffset.MinValue, "", "test", false, false));

    private static List<FakeReport> Eight(Func<string, ReportResult> make) =>
        [.. CloseMeasurementSource.Lines.Select((l, i) => new FakeReport(l.ReportId, "meas.daily.k" + i, () => make(l.ReportId)))];

    private static readonly DateOnly D = new(2026, 10, 24);

    [Fact]
    public async Task Switch_off_blocks_nothing_and_does_not_even_run_the_reports()
    {
        var reports = Eight(id => Rows(id, "red"));
        foreach (var s in new bool?[] { false, null })
        {
            var src = new CloseMeasurementSource(reports, new Settings(s), new Gate());
            Assert.Empty(await src.OpenExceptionsAsync(1, D, Ct));
        }

        Assert.All(reports, r => Assert.Equal(0, r.Runs));
    }

    [Fact]
    public async Task Switch_on_lists_only_the_reports_with_exceptions_in_the_prototypes_words()
    {
        var reports = Eight(id => id == "rpt.money.high-balance" ? Rows(id, "Over the limit", "", "Over the threshold", null) : Rows(id, "", null));
        var open = await new CloseMeasurementSource(reports, new Settings(true), new Gate()).OpenExceptionsAsync(1, D, Ct);
        var item = Assert.Single(open);
        Assert.Equal("High balance: stays over the limit or threshold (2 exceptions)", item.Label);
        Assert.Equal("Cashier variance: over the limit or repeated (1 exception)",
            Assert.Single(await new CloseMeasurementSource(Eight(id => id == "rpt.money.cashier-variance" ? Rows(id, "x") : Rows(id)), new Settings(true), new Gate()).OpenExceptionsAsync(1, D, Ct)).Label);
    }

    [Fact]
    public async Task A_report_that_is_switched_off_is_skipped_and_one_that_throws_never_blocks()
    {
        var reports = Eight(id => Rows(id, "red"));
        var offKey = ((FakeReport)reports[3]).MeasKey;
        var open = await new CloseMeasurementSource(reports, new Settings(true), new Gate(offKey)).OpenExceptionsAsync(1, D, Ct);
        Assert.Equal(7, open.Count);
        Assert.Equal(0, reports[3].Runs);
        var broken = Eight(id => throw new InvalidOperationException("boom"));
        Assert.Empty(await new CloseMeasurementSource(broken, new Settings(true), new Gate()).OpenExceptionsAsync(1, D, Ct));
    }

    // ── the rules: a blocker that no override passes ──
    [Fact]
    public void The_measurement_check_blocks_in_the_preflight_and_is_never_overridable()
    {
        var data = new PreflightData(D, [], [], [], [], [], [], MeasIssues: [new PreflightItem("High balance: stays over the limit or threshold (1 exception)", "reports")]);
        var checks = CloseRules.Evaluate(data);
        var meas = Assert.Single(checks, c => c.Id == CloseRules.Meas);
        Assert.True(meas.Blocking);
        Assert.Contains(CloseRules.Meas, CloseRules.PreflightBlocking);
        Assert.DoesNotContain(CloseRules.Meas, CloseRules.Overridable);
        Assert.Equal("CLOSE_MEAS_EXCEPTIONS", CloseOverrideRules.ReasonCode(CloseRules.Meas));
        Assert.Single(CloseRules.Blockers(checks, null, overridden: true)); // the override passes nothing here
        Assert.False(Assert.Single(checks, c => c.Id == CloseRules.Meas).Items.Count == 0);
        Assert.DoesNotContain(CloseRules.Evaluate(data with { MeasIssues = null }), c => c.Id == CloseRules.Meas && c.Blocking);
    }

    // ── the service: the day close on SQL ──
    private sealed class FixedMeasurements(params string[] labels) : ICloseMeasurementSource
    {
        public Task<IReadOnlyList<PreflightItem>> OpenExceptionsAsync(int propertyId, DateOnly businessDate, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PreflightItem>>([.. labels.Select(l => new PreflightItem(l, "reports"))]);
    }

    /// <summary>Clean at the first look (the preflight step), red from the second (after the room nights): what the last look before the barrier is for.</summary>
    private sealed class TurnsRed : ICloseMeasurementSource
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<PreflightItem>> OpenExceptionsAsync(int propertyId, DateOnly businessDate, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PreflightItem>>(++Calls == 1 ? [] : [new PreflightItem("Manager's flash: KPIs more than 10 % below target (1 exception)", "reports")]);
    }

    private static ClosingService WithMeasurements(Hotel h, ICloseMeasurementSource source) =>
        new(h.Platform.Commands, h.Get<IClosingStore>(), h.Get<IReportSource>(), h.Get<IAccessPolicy>(), h.Billing, h.Get<ICloseStepObserver>(), h.Get<TimeProvider>(),
            signalSource: h.Get<ICloseSignalSource>(), measurements: source);

    private static Task<CommandResult<CloseRunResult>> CloseAsync(ClosingService svc, Hotel h, int who, string? overrideReason) =>
        svc.RunBusinessDayCloseAsync(h.As(who), Hotel.Key(), new RunBusinessDayCloseRequest(Hotel.Day1, "run-" + Guid.NewGuid().ToString("N")[..12], overrideReason), Ct);

    [Fact]
    public async Task Close_day_refuses_with_CLOSE_MEAS_EXCEPTIONS_and_no_override_passes_it_and_closes_when_nothing_is_open()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        var blocked = WithMeasurements(h, new FixedMeasurements("High balance: stays over the limit or threshold (1 exception)"));
        foreach (var (who, reason) in new[] { (h.Manager, (string?)null), (h.Owner, "Closing past everything now"), (h.Manager, "Closing past everything now") })
        {
            var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CloseAsync(blocked, h, who, reason));
            Assert.Equal("CLOSE_MEAS_EXCEPTIONS", ex.Details!["reason"].GetString());
            Assert.False(ex.Details["overridable"].GetBoolean());
            Assert.Contains("measurement exceptions", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(["meas"], ex.Details["blockers"].EnumerateArray().Select(b => b.GetProperty("id").GetString()!));
        }

        var view = await blocked.GetPreflightAsync(h.As(h.Owner), Hotel.Day1, Ct);
        Assert.Equal(["High balance: stays over the limit or threshold (1 exception)"], view.Checks.Single(c => c.Id == "meas").Items.Select(i => i.Label));

        // nothing open (or the switch off): the very same day closes
        var clear = WithMeasurements(h, new FixedMeasurements());
        Assert.Equal("Completed", (await CloseAsync(clear, h, h.Manager, null)).Value.Status);
    }

    [Fact]
    public async Task An_exception_that_appears_after_the_preflight_still_stops_the_close_before_the_barrier()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        var source = new TurnsRed();
        var svc = WithMeasurements(h, source);
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CloseAsync(svc, h, h.Owner, "Closing past everything now"));
        Assert.Equal("CLOSE_MEAS_EXCEPTIONS", ex.Details!["reason"].GetString());
        Assert.False(ex.Details["overridable"].GetBoolean());
        Assert.Equal(2, source.Calls); // the preflight step looked once, the last look before the barrier a second time
        // nothing closed: no barrier row, the business date has not moved
        Assert.Equal(0, Convert.ToInt32(await h.ScalarAsync("SELECT COUNT(*) FROM cls.business_day;", Ct), System.Globalization.CultureInfo.InvariantCulture));
    }
}

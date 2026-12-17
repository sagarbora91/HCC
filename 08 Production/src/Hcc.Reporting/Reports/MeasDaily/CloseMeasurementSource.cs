// SF3-SMALLFIX · server twin of the prototype's measBlockClose (03 Prototype/src/domain/reports/meas-daily/night-audit.ts): while the Owner's switch
// meas.daily.blockClose is ON, the day close waits for open exceptions of the eight daily-control reports (the same eight lines as the prototype's
// measNightAuditLines: flash, rate variance, room discrepancy, high balance, allowances and voids, no-show and cancellation, inventory, cashier variance).
// A report that is switched off (module / pack / item) is skipped; one that cannot be read never blocks (MEAS-CONTRACT §1.4: off never breaks the day close).
using System.Globalization;
using Hcc.Application.Billing;
using Hcc.Application.Closing;
using Hcc.Application.Configuration;
using Hcc.Application.Reporting.Rpt;
using Hcc.Contracts.Closing;
using Hcc.Domain.Configuration;

namespace Hcc.Reporting.Reports.MeasDaily;

public sealed class CloseMeasurementSource(IEnumerable<IReportSelector> reports, ISettingsReader settings, IMeasurementGate gate) : ICloseMeasurementSource
{
    /// <summary>The switch (Master configuration › Measurement reports, Owner only, default off).</summary>
    public const string SwitchKey = "meas.daily.blockClose";

    /// <summary>Report id → the line's words (the prototype's labels).</summary>
    public static readonly IReadOnlyList<(string ReportId, string Label)> Lines =
    [
        (ManagerFlashReport.Id, "Manager's flash: KPIs more than 10 % below target"),
        (RateVarianceReport.Id, "Rate variance: changes without a reason or below the floor"),
        (RoomDiscrepancyReport.Id, "Room discrepancy: mismatches older than 2 hours"),
        (HighBalanceReport.Id, "High balance: stays over the limit or threshold"),
        (AllowancesVoidsReport.Id, "Allowances and voids: entries without reason or approver"),
        (NoShowCancelReport.Id, "No-show and cancellation: waivers without an approver"),
        (InventoryExceptionsReport.Id, "Complimentary and out-of-order exceptions"),
        (CashierVarianceReport.Id, "Cashier variance: over the limit or repeated"),
    ];

    /// <summary>A report row is an exception when its trailing "exception" cell holds text.</summary>
    public static int ExceptionCount(ReportResult result) =>
        result.Rows.Count(r => r.Kind == ReportRowKind.Row && r.Cells.TryGetValue("exception", out var v) && v is string s && s.Trim().Length > 0);

    public static string Describe(string label, int n) => $"{label} ({n.ToString(CultureInfo.InvariantCulture)} exception{(n == 1 ? string.Empty : "s")})";

    public async Task<IReadOnlyList<PreflightItem>> OpenExceptionsAsync(int propertyId, DateOnly businessDate, CancellationToken ct = default)
    {
        ConfigValue on;
        try { on = await settings.GetAsync(propertyId, SwitchKey, null, ct).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { return []; } // the key is not registered here: the switch is off
        if (on.Kind != ConfigValueKind.Boolean || !on.Flag) return [];

        var iso = businessDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["from"] = iso, ["to"] = iso, ["compare"] = "budget" };
        var p = new BoundParams(values, businessDate, businessDate);
        var caller = new Caller(propertyId, 0); // the daily-control selectors read by property only (access is checked by the report runner, not here)
        var open = new List<PreflightItem>();
        foreach (var (id, label) in Lines)
        {
            var selector = reports.FirstOrDefault(r => r.Definition.Id == id);
            if (selector is null) continue;
            try
            {
                if (selector is IMeasuredReport m && !await gate.IsOnAsync(propertyId, m.MeasKey, ct).ConfigureAwait(false)) continue; // switched off: skipped, never failed
                var n = ExceptionCount(await selector.SelectAsync(caller, p, ct).ConfigureAwait(false));
                if (n > 0) open.Add(new PreflightItem(Describe(label, n), "reports"));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // a measurement that cannot be read never blocks the close
            }
        }

        return open;
    }
}

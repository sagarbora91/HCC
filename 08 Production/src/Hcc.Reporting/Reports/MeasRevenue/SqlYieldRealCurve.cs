// SF3-YIELDTEST · the real demand curve as the yield rules' occupancy source (switch yld.useRealCurve, default OFF). Server twin of the prototype's yldOccCurve.
using Hcc.Application.Configuration;
using Hcc.Application.Yield;
using Hcc.Domain.Yield;
using Hcc.Infrastructure.SqlServer;
using static Hcc.Reporting.Reports.MeasRevenue.MeasRevenueCommon;

namespace Hcc.Reporting.Reports.MeasRevenue;

/// <summary>
/// Reads the Master configuration switch <see cref="YieldSettings.UseRealCurveKey"/> (Owner-only, default false; an unreadable value counts as OFF) and, when it is ON,
/// forecasts every requested night with <see cref="MeasForecast.ForecastNight"/> from the reservations and the local events, as of the business date
/// (the same inputs as the demand calendar). It does not depend on the report switch <c>meas.rev.forecast</c>: this one switch is enough, as on the prototype.
/// It opens its own connections (reads only), so a yield command that loads its inputs inside a transaction is not held up by it.
/// </summary>
public sealed class SqlYieldRealCurve(SqlPlatform platform, ISettingsReader? settings, TimeProvider? clock = null) : IYieldRealCurve
{
    public static async Task<bool> SwitchOnAsync(ISettingsReader? reader, int propertyId, CancellationToken ct)
    {
        if (reader is null) return false;
        try { return (await reader.GetAsync(propertyId, YieldSettings.UseRealCurveKey, null, ct).ConfigureAwait(false)).Flag; }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }

    public async Task<IReadOnlyDictionary<DateOnly, int>?> RoomsAsync(int propertyId, DateOnly asOf, IReadOnlyDictionary<DateOnly, int> sellable, CancellationToken ct = default)
    {
        if (!await SwitchOnAsync(settings, propertyId, ct).ConfigureAwait(false)) return null;
        var cl = await MeasRevenueCommon.ClockAsync(platform, propertyId, ct).ConfigureAwait(false);
        var stays = await MeasRevenueData.StaysAsync(platform, propertyId, cl, NowUtc(clock), ct).ConfigureAwait(false);
        var events = await MeasRevenueData.EventsAsync(platform, propertyId, ct).ConfigureAwait(false);
        var fc = stays.Select(MeasRevenueData.ToFc).ToList();
        var fcEvents = events.Select(e => new MeasFcEvent(e.From, e.To, e.ImpactPct)).ToList();
        var counts = MeasForecast.NightCounts(fc);
        var result = new Dictionary<DateOnly, int>();
        foreach (var (night, rooms) in sellable)
            result[night] = rooms > 0 ? MeasForecast.ForecastNight(fc, rooms, asOf, night, fcEvents, null, counts).Rooms : 0;
        return result;
    }
}

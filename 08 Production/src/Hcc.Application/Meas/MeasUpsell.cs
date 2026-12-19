// SF3 B2 lcoupg · paid upgrade and late check-out posted at the ROOM's GST slab (owner 2 Dec 2026, MEAS answer 10; decision D-2: the fee amounts stay an empty master value,
// the user types the amount at posting). Pure rules + the port MeasCaptureService posts through. Prototype twin: 03 Prototype/src/domain/streams/turnaway.ts (mdUpsellNight,
// mdNightTariff, mdUpsellSlab, mdFeeDefault, the MD_NO_FEE_* words). The wording below is pinned equal to the prototype's by Hcc.Meas.Tests.
using Hcc.Application.Commands;
using Hcc.Application.Configuration;
using Hcc.Domain.Billing;
using Hcc.Domain.Configuration;

namespace Hcc.Application.Meas;

/// <summary>What a paid upgrade / late check-out line posted as.</summary>
public sealed record UpsellPosted(long ChargeId, long FolioId, int TaxBps, long TaxPaise, DateOnly Night, long TariffPaise, string Version);

/// <summary>Posts the paid upgrade / late check-out as a folio service line at the room slab, inside the caller's (MEAS capture) transaction. Implemented by the billing module.</summary>
public interface IMeasUpsellCharges
{
    Task<UpsellPosted> PostAsync(ICommandTransaction tx, long reservationId, string item, string label, long amountPaise, CancellationToken ct = default);
}

public static class MeasUpsellRules
{
    public const string ItemUpgrade = "UPG", ItemLate1 = "LCO1", ItemLate2 = "LCO2";

    /// <summary>Master configuration › Front desk (Owner only, DEC-058): default fee in paise BEFORE GST. EMPTY in every seed (D-2).</summary>
    public const string UpgFeeKey = "upg.fee.default", LcoFeeKey = "lco.fee.default";

    public const string NoFeeUpgrade = "Enter the upgrade charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.";
    public const string NoFeeLateCheckout = "Enter the late check-out charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.";
    public const string BadFeeUpgrade = "Enter the upgrade charge in paise.";
    public const string BadFeeLateCheckout = "Enter the late check-out charge in paise.";
    public const string PaidLateAlreadyPosted = "This stay already has a paid late check-out charge. A half-day charge would bill the same lateness twice.";
    public const string HalfDayAlreadyPosted = "This stay already has the late check-out half-day charge. A second late check-out charge would bill the same lateness twice.";

    /// <summary>The label LF A6 gives the check-out half-day line (DeskFieldService); a paid late check-out is refused while that line is on the stay.</summary>
    public const string HalfDayLabel = "Late check-out · half day";

    public static string FeeKey(string item) => item == ItemUpgrade ? UpgFeeKey : LcoFeeKey;

    public static ISettingsProvider Settings { get; } = new SettingsProvider("sf3-upsell-fee", ConfigGroupIds.FrontDesk,
    [
        new(UpgFeeKey, "Paid upgrade fee (default)", SettingType.Money)
        {
            Money = true, Min = 1, Max = 10_000_000, Unit = "₹ before GST", Effective = EffectiveMode.Immediate,
            Help = "Leave empty until the owner decides. When empty the desk types the amount at posting; when set it is offered as the amount. The GST is the room slab of the stay (5 % up to ₹7,500 a night, 18 % above), never 18 %.",
            Affects = "The amount offered on the Upgrade / late check-out form; lines already posted are unchanged.",
        },
        new(LcoFeeKey, "Late check-out fee (default)", SettingType.Money)
        {
            Money = true, Min = 1, Max = 10_000_000, Unit = "₹ before GST", Effective = EffectiveMode.Immediate,
            Help = "Leave empty until the owner decides. When empty the desk types the amount at posting; when set it is offered as the amount. The GST is the room slab of the stay, never 18 %.",
            Affects = "The amount offered on the Upgrade / late check-out form; lines already posted are unchanged.",
        },
    ]);

    /// <summary>The night a paid charge belongs to. Late check-out: the night actually departed = the earlier of the last planned night and the night before the business date (an early departure is not the planned last night), never before arrival.
    /// Upgrade: the current business night, clamped into the stay (a booking not yet arrived: its first night).</summary>
    public static DateOnly Night(string item, DateOnly businessDate, DateOnly arrival, DateOnly departure)
    {
        var last = departure.AddDays(-1);
        var lastNight = last < arrival ? arrival : last;
        if (item != ItemUpgrade)
        {
            var departed = businessDate.AddDays(-1);
            var n = departed < lastNight ? departed : lastNight;
            return n < arrival ? arrival : n;
        }

        var d = businessDate < arrival ? arrival : businessDate;
        return d > lastNight ? lastNight : d;
    }

    /// <summary>The slab the night itself was taxed at: the live room line(s) of that date over every folio (a capped pair carries the full-night slab on both lines, a bundled meal plan the composite slab, a re-posted night its new slab);
    /// the tariff is their sum. Null when the night is not posted.</summary>
    public static (long TariffPaise, int Bps)? NightSlab(IEnumerable<PostedLine> lines, DateOnly night)
    {
        var all = lines.ToList();
        var reversed = all.Where(l => l.ReversesChargeId is not null).Select(l => l.ReversesChargeId!.Value).ToHashSet();
        var live = all.Where(l => l.Kind == ChargeKind.Room && l.ServiceDate == night && l.ReversesChargeId is null && !reversed.Contains(l.ChargeId)).ToList();
        return live.Count == 0 ? null : (live.Sum(l => l.Amount.Value), live.OrderByDescending(l => l.Amount.Value).First().TaxBps);
    }

    /// <summary>The unit tariff of a night: the live room lines of that date summed over every folio of the stay (a capped night = company share + guest share = the whole night, SF2B-CAP); null when the night is not posted.</summary>
    public static long? NightTariff(IEnumerable<PostedLine> lines, DateOnly night)
    {
        var all = lines.ToList();
        var reversed = all.Where(l => l.ReversesChargeId is not null).Select(l => l.ReversesChargeId!.Value).ToHashSet();
        var live = all.Where(l => l.Kind == ChargeKind.Room && l.ServiceDate == night && l.ReversesChargeId is null && !reversed.Contains(l.ChargeId)).ToList();
        return live.Count == 0 ? null : live.Sum(l => l.Amount.Value);
    }

    /// <summary>The half-day line of LF A6 is on the stay and not reversed.</summary>
    public static bool HalfDayPosted(IEnumerable<PostedLine> lines)
    {
        var all = lines.ToList();
        var reversed = all.Where(l => l.ReversesChargeId is not null).Select(l => l.ReversesChargeId!.Value).ToHashSet();
        return all.Any(l => l.Kind == ChargeKind.Service && l.Label == HalfDayLabel && l.ReversesChargeId is null && !reversed.Contains(l.ChargeId));
    }
}

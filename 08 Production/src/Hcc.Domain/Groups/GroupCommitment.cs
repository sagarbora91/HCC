using Hcc.Domain.Billing;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Domain.Groups;

/// <summary><paramref name="Master"/> = what the group master will carry; <paramref name="Total"/> = the whole value of the unposted nights and plan lines.</summary>
public sealed record CommittedShares(Paise Master, Paise Total);

/// <summary>
/// DEC-335: a group member's agreed nights and meal-plan lines not posted yet, split as they will be billed when posted: a night is a room line, a
/// plan line is a service line (route <c>extras</c>, also for a bundled plan), each under the group's routing rules (<see cref="GroupRouting"/>, tax may
/// follow or go elsewhere). Only folio A reaches the master: with the room routed to another folio of a split stay the night adds nothing, except the
/// part above that folio's per-night cap, which lands on folio A (GST at the slab of the full night).
/// </summary>
public static class GroupCommitment
{
    public static CommittedShares Unposted(IReadOnlyCollection<RoutingRule> rules, long reservationId, IReadOnlyCollection<(DateOnly Night, Paise Rate, int Bps)> nights,
        IReadOnlyCollection<(DateOnly Night, Paise Net, Paise Tax, bool Bundled)> plans, bool roomOnPrimary, Paise? roomCap, bool extrasOnPrimary)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(nights);
        ArgumentNullException.ThrowIfNull(plans);
        var room = GroupRouting.ForLine(rules, reservationId, ChargeKind.Room);
        var extras = GroupRouting.ForLine(rules, reservationId, ChargeKind.Service);
        Paise master = Paise.Zero, total = Paise.Zero;
        foreach (var (_, rate, bps) in nights)
        {
            total += rate + GstMath.LineTax(rate, bps);
            var onPrimary = roomOnPrimary ? rate : roomCap is { } cap && cap < rate ? rate - cap : Paise.Zero;
            master += GroupRouting.Shares(onPrimary, GstMath.LineTax(onPrimary, bps), room).Master;
        }

        foreach (var (_, net, tax, bundled) in plans)
        {
            total += net + tax;
            if (bundled ? roomOnPrimary : extrasOnPrimary) master += GroupRouting.Shares(net, tax, extras).Master; // a bundled plan is posted on the folio of its night
        }

        return new CommittedShares(master, total);
    }
}

using Hcc.Application.Commands;
using Hcc.Application.Reservations;
using Hcc.Application.Stays;
using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;

namespace Hcc.Application.Billing;

/// <summary>
/// Wave 1 integration: P3's <see cref="IStayFolioPort"/> served by the billing module. Check-in creates (or finds) the
/// reservation's folio; checkout runs <see cref="BillingService.SettleForCheckoutAsync"/> in the CheckoutStay transaction, which
/// also executes an approved company credit (DEC-041) so the credit and the departure commit or roll back together.
/// The actor is the command's own context (session principal), never the request body.
/// </summary>
public sealed class BillingStayFolioPort(IBillingStore store, BillingService billing) : IStayFolioPort, ILateCheckoutPoster
{
    public Task PostAsync(ICommandTransaction tx, long folioId, DateOnly businessDate, long nightRatePaise, long amountPaise, string label, CancellationToken ct = default) =>
        billing.PostLateCheckoutAsync(tx, new Caller(tx.Context.PropertyId, tx.Context.PrincipalId), folioId, businessDate, nightRatePaise, amountPaise, label, ct); // LF A6

    public Task<long> EnsureFolioAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        return store.EnsureFolioAsync(tx, reservationId, ct);
    }

    public Task AssertCheckoutSettledAsync(ICommandTransaction tx, CheckoutFolioCheck check, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(check);
        var caller = new Caller(tx.Context.PropertyId, tx.Context.PrincipalId);
        return billing.SettleForCheckoutAsync(tx, caller, check.FolioId, check.Arrival, check.Departure, check.CompanyCreditApprovalId, ct, check.PaperBill);
    }
}

/// <summary>SF3-B2: the MEAS capture's paid upgrade / late check-out posts through billing (the actor is the command's own principal).</summary>
public sealed class BillingMeasUpsellCharges(BillingService billing) : Hcc.Application.Meas.IMeasUpsellCharges
{
    public Task<Hcc.Application.Meas.UpsellPosted> PostAsync(ICommandTransaction tx, long reservationId, string item, string label, long amountPaise, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        return billing.PostUpsellChargeAsync(tx, new Caller(tx.Context.PropertyId, tx.Context.PrincipalId), reservationId, item, label, amountPaise, ct);
    }
}

/// <summary>
/// Wave 1 integration: P4's <see cref="IStayNightSource"/>. Stay → reservation + folio from P3's <c>gst.stay</c>; the agreed
/// nightly rate from P2's <see cref="IAgreedNightRateSource"/> (<c>inv.reservation_night</c>, taken at booking or amend). A
/// reservation without night snapshots (loaded before P2) falls back to its booked nightly rate. The GST rate is not taken from
/// the booking-time estimate: billing resolves it at posting from the dated master on this price (DEC-069).
/// </summary>
public sealed class StayNightSource(IBillingStore store, IAgreedNightRateSource agreed) : IStayNightSource
{
    public async Task<StayNight> ResolveAsync(ICommandTransaction tx, int propertyId, long stayId, DateOnly serviceDate, CancellationToken ct)
    {
        var stay = await store.StayFolioAsync(tx, propertyId, stayId, ct).ConfigureAwait(false)
            ?? throw new HccException(HccErrorCode.NOT_FOUND, "Stay not found.");
        var night = await agreed.GetAsync(tx, propertyId, stay.ReservationId, serviceDate, ct).ConfigureAwait(false);
        if (night is not null) return new StayNight(stay.FolioId, new Paise(night.RatePaise));
        var rate = await store.ReservationNightlyRateAsync(tx, stay.ReservationId, ct).ConfigureAwait(false)
            ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, "This stay has no agreed rate for that night. Amend the reservation to price it.");
        return new StayNight(stay.FolioId, rate);
    }
}

/// <summary>
/// Wave 1 integration: the reservation cancel/no-show guard (prototype CANCEL) over the billing folio figures: net payments
/// (payments − refunds) or a held deposit block cancellation.
/// </summary>
public sealed class BillingReservationMoney(IBillingStore store) : IReservationMoneyCheck
{
    public async Task<bool> HasUnsettledMoneyAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default)
    {
        // F8-FIX: on a split stay money may sit on any folio (an advance paid on folio B before arrival): sum every folio of the reservation.
        // Any folio holding net payments or a deposit blocks the cancel. A single-folio stay reads its one folio exactly as before (I1).
        foreach (var f in await store.FolioIdsForReservationAsync(tx, reservationId, ct).ConfigureAwait(false))
        {
            var figures = FolioStatement.Compute(await store.LinesAsync(tx, f, ct).ConfigureAwait(false), await store.ReceiptsAsync(tx, f, ct).ConfigureAwait(false));
            if (figures.Paid != Paise.Zero || figures.Deposit != Paise.Zero) return true;
        }
        return false;
    }
}

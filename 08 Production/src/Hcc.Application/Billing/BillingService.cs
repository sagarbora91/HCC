using Hcc.Application.Access;
using Hcc.Application.Commands;
using Hcc.Application.Payments;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.MoneyMasters;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Domain.MoneyMasters;
using Hcc.Domain.Tax;

namespace Hcc.Application.Billing;

/// <summary>
/// Folio commands: PostRoomNight, PostCharge, RecordReceipt, RequestAdjustment, DecideApproval, ExecuteAdjustment (contracts §3).
/// Rules are ported from the prototype stream C handlers (<c>03 Prototype/src/services/mock/handlers/folio.ts</c>) with the
/// production changes the contracts require: DEC-031 refund execution by someone other than the requester, DEC-041 binding to
/// the folio version, refund remainder under a row lock on the parent receipt (spike C3), cash only into an open shift.
/// GST (DEC-069): every new line takes its rate from <see cref="IGstRateResolver"/> (room nights per unit per night on the charged
/// price; services by category; discounts follow the folio's room-night rate; reversals copy the original line). The rate is
/// stored on the charge (tax_bps / tax_paise snapshot) and, when <paramref name="gstSnapshots"/> is wired, the category, ITC flag
/// and CGST / SGST split go to <c>tax.charge_gst</c> in the same transaction.
/// DEC-077: while the Owner has reopened an earlier business day, a correction of a line dated that day posts on it, and PostCharge may
/// name it as the service date (<see cref="PostingDateAsync"/>); every other line still posts on the business date (adjustment-only).
/// Company credit (DEC-076, audit A03a-05): with <paramref name="credit"/> wired (production), a stay's balance goes on company credit only
/// when its booking is billed to a company account (<c>inv.reservation.company_id</c>) and fits that company's credit limit — checked at the
/// request, at the approval and again when it is executed at checkout; the receipt records the company (its receivable).
/// </summary>
public sealed class BillingService(ICommandRunner runner, IBillingStore store, IAccessPolicy policy, IStayNightSource stays,
    IGstRateResolver gst, TimeProvider clock, IGstChargeSnapshots? gstSnapshots = null, Closing.IBusinessDayGuard? days = null,
    ICashOutDecisions? cashOut = null, Groups.ICompanyCreditGuard? credit = null, MoneyMasters.IPaymentMethodSource? methods = null,
    IRoomNightBundle? bundles = null, Accounting.CashGuardService? cashGuard = null, ILfApprovalDecisions? lf = null,
    IGuestCreditReceivables? guestCredit = null, ISplitFolioStore? split = null, Reservations.IAgreedNightRateSource? agreed = null,
    Stays.ComplimentaryNightPosting? complimentary = null) // SF3-C1: the complimentary stay's night posting (DEC-266) // F8-INT: split = the stay's folios (receipt-folio rules, SF-CONTRACT §3)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static CommandContext Ctx(Caller c, string operation, string key) => new(c.PropertyId, c.PrincipalId, operation, key);

    // ── PostRoomNight ──

    public async Task<CommandResult<ChargeResult>> PostRoomNightAsync(Caller caller, string idempotencyKey, PostRoomNightRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, BillingPermissions.NightPost, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(Ctx(caller, "PostRoomNight", idempotencyKey), req, async (tx, ct2) =>
        {
            var night = await stays.ResolveAsync(tx, caller.PropertyId, req.StayId, req.ServiceDate, ct2).ConfigureAwait(false);
            var f = await RequireFolioAsync(tx, caller, night.FolioId, ct2).ConfigureAwait(false);
            if (f.ReservationStatus != "InHouse") throw Invalid("Check in before posting room nights.");
            if (req.ServiceDate < f.Arrival || req.ServiceDate >= f.Departure) throw Invalid("The service date is outside the stay.");
            if (req.ServiceDate > f.BusinessDate) throw HccException.Validation("A room night cannot be posted ahead of the business date.");
            if (req.ServiceDate < f.BusinessDate) throw Hcc.Domain.Closing.CloseRules.DayClosed(req.ServiceDate); // P6 late-write barrier: earlier dates are closed (DEC-042)

            var existing = await store.FindRoomNightAsync(tx, f.FolioId, req.ServiceDate, ct2).ConfigureAwait(false);
            if (existing is not null)
            {
                await tx.AuditAsync("ROOM_NIGHT_ALREADY_POSTED", Target("folio", f.FolioId), $"{existing.Label} · charge {existing.ChargeId} returned", ct2).ConfigureAwait(false);
                var on0 = await PostedOnAsync(tx, existing.ChargeId, f.FolioId, f.Version, ct2).ConfigureAwait(false); // F8D-LOW (L6): the folio the night is on
                return ToResult(on0.FolioId, existing, created: false, on0.Version);
            }

            var rate = night.Rate.EnsureFieldRange();
            if (rate < Paise.Zero) throw HccException.Validation("The nightly rate cannot be negative.");
            // SF3-C1 (DEC-266): a night covered by the stay's complimentary record posts Rs 0.00 / 0 % with its memo (the agreed rate), on folio A, BEFORE the bundle, the slab lookup and the cap cut
            if (complimentary is not null && await complimentary.TryPostNightAsync(tx, caller, f, req.ServiceDate, rate, Now, ct2).ConfigureAwait(false) is { } freeNight)
                return freeNight;
            // Per unit per night on the actual price; MA-11: a meal plan bundled with the room takes the slab of room + meals (composite supply,
            // illustrative - CA to confirm). The tax is still on the room amount; the plan line (PostMealPlanNights) uses the same slab.
            var bundled = bundles is null ? Paise.Zero : await bundles.BundledAddOnAsync(tx, f.FolioId, req.ServiceDate, ct2).ConfigureAwait(false);
            var g = await gst.RoomNightAsync(tx, caller.PropertyId, req.ServiceDate, rate + bundled, ct2).ConfigureAwait(false);
            // SF2B-CAP (owner 2 Dec 2026, SFQ-2): a company folio holding `room` may pay at most its per-night cap; the night is then TWO room lines in this one transaction:
            // the cap line on that folio and the rest line on folio A, both at the slab of the full night (tax per line, half away from zero; the pair's tax = the whole night's tax or nothing posts)
            var capInfo = split is null ? null : await split.NightCapAsync(tx, f.ReservationId, ct2).ConfigureAwait(false);
            var cut = SplitFolioRules.CutNight(rate.Value, capInfo?.CapPaise, g.Bps, (a, b) => GstMath.LineTax(new Paise(a), b).Value);
            if (cut is { } cutNight) return await PostCappedNightAsync(tx, caller, f, req.ServiceDate, g, capInfo!.Value, cutNight, ct2).ConfigureAwait(false);
            var line = new NewCharge(f.FolioId, ChargeKind.Room, req.ServiceDate, FolioStatement.RoomNightLabel(req.ServiceDate), rate, g.Bps,
                GstMath.LineTax(rate, g.Bps), null, null, caller.PrincipalId, Now);
            var id = await store.InsertChargeAsync(tx, line, ct2).ConfigureAwait(false);
            await RecordGstAsync(tx, id, g, line.Tax, ct2).ConfigureAwait(false);
            var version = await store.TouchFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            await tx.AuditAsync("ROOM_NIGHT_POSTED", Target("folio", f.FolioId), $"{line.Label} · {rate} + tax {line.Tax}", ct2).ConfigureAwait(false);
            await tx.PublishAsync("ChargePosted", f.FolioId, new { folioId = f.FolioId, chargeId = id, kind = "room", serviceDate = req.ServiceDate, amountPaise = rate.Value, taxPaise = line.Tax.Value }, ct2).ConfigureAwait(false);
            var on = await PostedOnAsync(tx, id, f.FolioId, version, ct2).ConfigureAwait(false); // F8D-LOW (L6): the routed folio, not the addressed one
            return new ChargeResult(id, on.FolioId, "room", req.ServiceDate, line.Label, rate.Value, line.TaxBps, line.Tax.Value, true, on.Version);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>SF2B-CAP: the two room lines of a capped night (cap line on the company folio, rest line on folio A), in the caller's transaction. Returns the cap line (the night).</summary>
    private async Task<ChargeResult> PostCappedNightAsync(ICommandTransaction tx, Caller caller, FolioHeader f, DateOnly date, GstRate g,
        (long CapFolioId, long CapPaise, long PrimaryFolioId) cap, (long CapAmount, long Remainder) cut, CancellationToken ct)
    {
        var label = FolioStatement.RoomNightLabel(date);
        var capLine = new NewCharge(cap.CapFolioId, ChargeKind.Room, date, label + " · company share", new Paise(cut.CapAmount), g.Bps, GstMath.LineTax(new Paise(cut.CapAmount), g.Bps), null, null, caller.PrincipalId, Now, ExplicitFolio: true);
        var capId = await store.InsertChargeAsync(tx, capLine, ct).ConfigureAwait(false);
        await RecordGstAsync(tx, capId, g, capLine.Tax, ct).ConfigureAwait(false);
        var restLine = new NewCharge(cap.PrimaryFolioId, ChargeKind.Room, date, label + " · guest share", new Paise(cut.Remainder), g.Bps, GstMath.LineTax(new Paise(cut.Remainder), g.Bps), null, null, caller.PrincipalId, Now,
            ExplicitFolio: true, NightRestOfChargeId: capId);
        var restId = await store.InsertChargeAsync(tx, restLine, ct).ConfigureAwait(false);
        await RecordGstAsync(tx, restId, g, restLine.Tax, ct).ConfigureAwait(false);
        var capVersion = await store.TouchFolioAsync(tx, cap.CapFolioId, ct).ConfigureAwait(false);
        await store.TouchFolioAsync(tx, cap.PrimaryFolioId, ct).ConfigureAwait(false);
        await tx.AuditAsync("ROOM_NIGHT_POSTED", Target("folio", cap.CapFolioId), $"{capLine.Label} · {capLine.Amount} + tax {capLine.Tax} · guest share {restLine.Amount} + tax {restLine.Tax} on folio A (cap {new Paise(cap.CapPaise)})", ct).ConfigureAwait(false);
        await tx.PublishAsync("ChargePosted", cap.CapFolioId, new { folioId = cap.CapFolioId, chargeId = capId, kind = "room", serviceDate = date, amountPaise = capLine.Amount.Value, taxPaise = capLine.Tax.Value }, ct).ConfigureAwait(false);
        await tx.PublishAsync("ChargePosted", cap.PrimaryFolioId, new { folioId = cap.PrimaryFolioId, chargeId = restId, kind = "room", serviceDate = date, amountPaise = restLine.Amount.Value, taxPaise = restLine.Tax.Value }, ct).ConfigureAwait(false);
        return new ChargeResult(capId, cap.CapFolioId, "room", date, capLine.Label, capLine.Amount.Value, capLine.TaxBps, capLine.Tax.Value, true, capVersion);
    }

    /// <summary>
    /// LF A6: the late check-out line, posted inside the caller's transaction. A service-kind line (a room-kind line is unique per night) dated the business
    /// date, at the room GST slab of the stay's night rate (DEC-069: the night rate decides the slab); <paramref name="amountPaise"/> is the half-day amount.
    /// </summary>
    public async Task PostLateCheckoutAsync(ICommandTransaction tx, Caller caller, long folioId, DateOnly businessDate, long nightRatePaise, long amountPaise, string label, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        var f = await RequireFolioAsync(tx, caller, folioId, ct).ConfigureAwait(false);
        var amount = new Paise(amountPaise).EnsureFieldRange();
        var g = await gst.RoomNightAsync(tx, caller.PropertyId, businessDate, new Paise(nightRatePaise), ct).ConfigureAwait(false);
        var line = new NewCharge(f.FolioId, ChargeKind.Service, businessDate, label, amount, g.Bps, GstMath.LineTax(amount, g.Bps), null, null, caller.PrincipalId, Now);
        var id = await store.InsertChargeAsync(tx, line, ct).ConfigureAwait(false);
        await RecordGstAsync(tx, id, g, line.Tax, ct).ConfigureAwait(false);
        await store.TouchFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        await tx.AuditAsync("LATE_CHECKOUT_POSTED", Target("folio", f.FolioId), $"{label} · {amount} + tax {line.Tax}", ct).ConfigureAwait(false);
        await tx.PublishAsync("ChargePosted", f.FolioId, new { folioId = f.FolioId, chargeId = id, kind = "service", serviceDate = businessDate, amountPaise = amount.Value, taxPaise = line.Tax.Value }, ct).ConfigureAwait(false);
    }

    // ── PostCharge (service) ──

    public async Task<CommandResult<ChargeResult>> PostChargeAsync(Caller caller, string idempotencyKey, PostChargeRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, BillingPermissions.ChargePost, ct: ct).ConfigureAwait(false);
        var label = BillingText.Required(req.Label, 200, "Describe the service.");
        var amount = Paise.FromWire(req.AmountPaise).EnsureReceiptAmount();
        var category = GstCategories.ForCharge(req.GstCategory, label);
        return await runner.RunAsync(Ctx(caller, "PostCharge", idempotencyKey), req, async (tx, ct2) =>
        {
            var f = await RequireFolioAsync(tx, caller, req.FolioId, ct2).ConfigureAwait(false);
            if (!f.IsOpen) throw Invalid("This folio is no longer open.");
            var date = await PostingDateAsync(tx, caller, f, req.ServiceDate, "a charge on that day", ct2).ConfigureAwait(false);
            var g = await gst.ChargeAsync(tx, caller.PropertyId, date, category, ct2).ConfigureAwait(false);
            var bps = g.Bps;
            var line = new NewCharge(f.FolioId, ChargeKind.Service, date, label, amount, bps, GstMath.LineTax(amount, bps), null, null, caller.PrincipalId, Now,
                req.ExplicitFolio); // F8-INT: ExplicitFolio = post on this folio exactly (SF-CONTRACT §3 CHARGE {folio}); otherwise routed as extras
            var d7 = await CompanyFolioPostingGuard.BeforeAsync(split, tx, caller.PropertyId, f.ReservationId, ct2).ConfigureAwait(false); // F8-FIX M2
            var id = await store.InsertChargeAsync(tx, line, ct2).ConfigureAwait(false);
            await CompanyFolioPostingGuard.AfterAsync(split, tx, caller.PropertyId, d7, ct2).ConfigureAwait(false); // F8-FIX M2: D7 on the company folio (SFQ-7)
            await RecordGstAsync(tx, id, g, line.Tax, ct2).ConfigureAwait(false);
            var version = await store.TouchFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            await tx.AuditAsync("CHARGE_POSTED", Target("folio", f.FolioId), $"{label} · {amount} + tax {line.Tax}" + (date != f.BusinessDate ? $" · on reopened day {date:yyyy-MM-dd} (DEC-077)" : ""), ct2).ConfigureAwait(false);
            await tx.PublishAsync("ChargePosted", f.FolioId, new { folioId = f.FolioId, chargeId = id, kind = "service", serviceDate = date, amountPaise = amount.Value, taxPaise = line.Tax.Value }, ct2).ConfigureAwait(false);
            var on = await PostedOnAsync(tx, id, f.FolioId, version, ct2).ConfigureAwait(false); // F8D-LOW (L6): the routed folio, not the addressed one
            return new ChargeResult(id, on.FolioId, "service", date, label, amount.Value, bps, line.Tax.Value, true, on.Version);
        }, ct).ConfigureAwait(false);
    }

    // ── SF3-B2 · paid upgrade / late check-out at the room's GST slab ──

    /// <summary>
    /// SF3-B2 (owner 2 Dec 2026, MEAS answer 10): the paid upgrade / late check-out as a folio SERVICE line in the caller's (MEAS capture) transaction. It is posted like PostCharge (billing permission,
    /// open stay, extras routing, the company-folio posting guard, GST snapshot) but its slab is the ROOM slab of the stay's night (<see cref="Meas.MeasUpsellRules.Night"/>, tariff = the live room lines of that
    /// night summed over all folios, a capped pair counting as the whole night) via the dated GST master, never the 18 % "other services" rate. CGST + SGST per line, half away from zero.
    /// </summary>
    public async Task<Meas.UpsellPosted> PostUpsellChargeAsync(ICommandTransaction tx, Caller caller, long reservationId, string item, string label, long amountPaise, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(caller);
        await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, BillingPermissions.ChargePost, ct: ct).ConfigureAwait(false);
        var amount = new Paise(amountPaise).EnsureReceiptAmount();
        var folioId = await store.EnsureFolioAsync(tx, reservationId, ct).ConfigureAwait(false);
        var f = await RequireFolioAsync(tx, caller, folioId, ct).ConfigureAwait(false);
        if (!f.IsOpen) throw Invalid("This folio is no longer open.");
        var lines = new List<PostedLine>();
        var folioIds = await store.FolioIdsForReservationAsync(tx, reservationId, ct).ConfigureAwait(false);
        foreach (var id in folioIds)
            lines.AddRange(await store.LinesAsync(tx, id, ct).ConfigureAwait(false));
        if (item != Meas.MeasUpsellRules.ItemUpgrade && Meas.MeasUpsellRules.HalfDayPosted(lines)) throw new HccException(HccErrorCode.INVALID_TRANSITION, Meas.MeasUpsellRules.HalfDayAlreadyPosted);
        var night = Meas.MeasUpsellRules.Night(item, f.BusinessDate, f.Arrival, f.Departure);
        // the slab is the one the night itself was taxed at (its live room line(s): a capped pair and a bundled meal plan carry the full-night / composite slab); a night not posted yet is priced as
        // PostRoomNightAsync would: the agreed rate of THAT night (the reservation's rate only when no per-night rate exists) plus the bundled add-on
        long tariff;
        GstRate g;
        // SF3-C1 (DEC-266, owner default 3): on a complimentary night (Rs 0, 0 %) the charge stays chargeable at the slab the night's AGREED rate (its memo) falls in, never at the free line's 0 %
        var freeTariff = complimentary is null ? null : await complimentary.MemoOfNightAsync(tx, folioIds, lines, night, ct).ConfigureAwait(false);
        if (freeTariff is { } memoTariff)
        {
            tariff = memoTariff;
            g = await gst.RoomNightAsync(tx, caller.PropertyId, night, new Paise(tariff), ct).ConfigureAwait(false);
            g = g with { Rule = $"Slab of the agreed rate of the complimentary night {night:yyyy-MM-dd}" };
        }
        else if (Meas.MeasUpsellRules.NightSlab(lines, night) is { } posted)
        {
            tariff = posted.TariffPaise;
            g = await gst.RoomNightAsync(tx, caller.PropertyId, night, new Paise(tariff), ct).ConfigureAwait(false);
            if (g.Bps != posted.Bps) g = g with { Bps = posted.Bps, Rule = $"Slab of the room line of the night {night:yyyy-MM-dd}" }; // the snapshot says why
        }
        else
        {
            var rate = (agreed is null ? null : (await agreed.GetAsync(tx, caller.PropertyId, reservationId, night, ct).ConfigureAwait(false))?.RatePaise)
                ?? (await store.ReservationNightlyRateAsync(tx, reservationId, ct).ConfigureAwait(false))?.Value
                ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, "This stay has no agreed rate for that night. Amend the reservation to price it.");
            // SF3-C1 fix S2: a free night's plan is a stand-alone food line (CatalogueCommands), so no bundled add-on raises the room slab of a free night
            var freeNight = complimentary is not null && await complimentary.IsFreeNightAsync(tx, reservationId, night, ct).ConfigureAwait(false);
            var bundled = bundles is null || freeNight ? Paise.Zero : await bundles.BundledAddOnAsync(tx, f.FolioId, night, ct).ConfigureAwait(false);
            tariff = rate;
            g = await gst.RoomNightAsync(tx, caller.PropertyId, night, new Paise(rate) + bundled, ct).ConfigureAwait(false);
        }

        var line = new NewCharge(f.FolioId, ChargeKind.Service, f.BusinessDate, label, amount, g.Bps, GstMath.LineTax(amount, g.Bps), null, null, caller.PrincipalId, Now);
        var d7 = await CompanyFolioPostingGuard.BeforeAsync(split, tx, caller.PropertyId, f.ReservationId, ct).ConfigureAwait(false);
        var chargeId = await store.InsertChargeAsync(tx, line, ct).ConfigureAwait(false);
        await CompanyFolioPostingGuard.AfterAsync(split, tx, caller.PropertyId, d7, ct).ConfigureAwait(false);
        await RecordGstAsync(tx, chargeId, g, line.Tax, ct).ConfigureAwait(false);
        var version = await store.TouchFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        await tx.AuditAsync("CHARGE_POSTED", Target("folio", f.FolioId), $"{label} · {amount} + tax {line.Tax} · room slab {g.Bps / 100m:0.##} % (night {night:yyyy-MM-dd}, tariff {new Paise(tariff)})", ct).ConfigureAwait(false);
        await tx.PublishAsync("ChargePosted", f.FolioId, new { folioId = f.FolioId, chargeId, kind = "service", serviceDate = f.BusinessDate, amountPaise = amount.Value, taxPaise = line.Tax.Value }, ct).ConfigureAwait(false);
        var on = await PostedOnAsync(tx, chargeId, f.FolioId, version, ct).ConfigureAwait(false);
        return new Meas.UpsellPosted(chargeId, on.FolioId, g.Bps, line.Tax.Value, night, tariff, on.Version);
    }

    // ── RecordReceipt ──

    public async Task<CommandResult<ReceiptResult>> RecordReceiptAsync(Caller caller, string idempotencyKey, RecordReceiptRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(req);
        var kind = req.Kind switch
        {
            "payment" => ReceiptKind.Payment,
            "deposit" => ReceiptKind.Deposit,
            "deposit-return" => ReceiptKind.DepositReturn,
            "refund" => throw Invalid("Refunds are not recorded directly. Request a refund on the original receipt; after approval, execute it."),
            _ => throw HccException.Validation("Receipt type must be payment, deposit or deposit-return."),
        };
        var permission = kind == ReceiptKind.Payment ? BillingPermissions.PaymentRecord : BillingPermissions.DepositRecord;
        await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, permission, AccessScopes.Any, ct: ct).ConfigureAwait(false);
        var amount = Paise.FromWire(req.AmountPaise).EnsureReceiptAmount();
        var reference = BillingText.Optional(req.Reference, 120);
        // MA-11: the method comes from the Payment methods master (mst.payment_method; defaults when the list is empty); a method that settles
        // to a till is drawer cash (open shift, pay.cash_movement), every other method is not.
        var methodList = await MethodsAsync(null, caller.PropertyId, ct).ConfigureAwait(false); // CU-PAY-B
        var method = PaymentMethodBook.Pick(methodList, req.Tender, MoneyMasterValues.FrontDesk, reference);
        var tender = method.Name;
        var cash = method.SettlesToTill;
        if (cash && req.TillId is null) throw HccException.Validation("Choose the till that receives the cash.");

        return await runner.RunAsync(Ctx(caller, "RecordReceipt", idempotencyKey), req, async (tx, ct2) =>
        {
            var folioId = req.FolioId;
            if (folioId <= 0)
            {
                // Advance before check-in (the folio normally opens at check-in): open the reservation's folio here, as the web deposit link does.
                if (req.ReservationId is not { } reservationId) throw HccException.Validation("Choose the booking (folio) the money is for.");
                var known = await store.FindReservationFolioAsync(caller.PropertyId, reservationId, ct2).ConfigureAwait(false) ?? throw NotFound("Booking not found.");
                folioId = known.FolioId ?? await store.EnsureFolioAsync(tx, reservationId, ct2).ConfigureAwait(false);
            }

            var f = await RequireFolioAsync(tx, caller, folioId, ct2).ConfigureAwait(false);
            await EnsureReceiptFolioAsync(tx, caller, f, req.Kind, tender, ct2).ConfigureAwait(false); // F8-INT
            if (kind is ReceiptKind.Payment or ReceiptKind.Deposit && !f.IsOpen)
            {
                // LF A2: a corrected bill (balance-due) is paid on the departed folio for exactly that balance (check-out left it at 0).
                var due = f.ReservationStatus == "Departed" && kind == ReceiptKind.Payment ? (await FiguresAsync(tx, f.FolioId, ct2).ConfigureAwait(false)).Balance : Paise.Zero;
                if (due <= Paise.Zero) throw Invalid("This booking is no longer open.");
                if (amount != due) throw HccException.Validation($"A departed stay's corrected bill is paid for exactly its balance ({due}).");
            }
            if (kind == ReceiptKind.DepositReturn)
            {
                var figures = await FiguresAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
                if (amount > figures.Deposit) throw HccException.Validation($"Return cannot exceed the deposit held ({figures.Deposit}).");
            }

            // AF-PAY08 (AF-DEC-1): an equal payment / deposit on this folio in the last 10 minutes needs an explicit confirmation (server clock, not the business date).
            string? duplicateNote = null;
            if (kind is ReceiptKind.Payment or ReceiptKind.Deposit)
            {
                var now = Now;
                var recent = await store.RecentReceiptsAsync(tx, f.FolioId, now - DuplicateReceiptGuard.Window, ct2).ConfigureAwait(false);
                var equal = DuplicateReceiptGuard.FindEqual(recent, kind, tender, amount, now, (a, b) => PaymentMethodBook.SameRow(methodList, a, b)); // CU-PAY-B: compare by master row, not label
                if (equal is not null)
                {
                    if (!req.ConfirmDuplicate) throw DuplicateReceiptGuard.Refusal(equal, kind == ReceiptKind.Payment ? "payment" : "deposit", now);
                    duplicateNote = $" · confirmed second payment (receipt {equal.ReceiptId.ToString(System.Globalization.CultureInfo.InvariantCulture)} {Math.Max(0, (int)Math.Floor((now - equal.RecordedUtc).TotalMinutes))} min earlier)";
                }
            }

            int? tillId = null;
            long? shiftId = null;
            if (cash)
            {
                var shift = await CashDesk.RequireOpenShiftAsync(store, tx, caller.PropertyId, req.TillId!.Value, f.BusinessDate, ct2).ConfigureAwait(false);
                await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, permission, new AccessScope(BillingPermissions.ShiftScope, shift.ShiftId), ct: ct2).ConfigureAwait(false);
                (tillId, shiftId) = (shift.TillId, shift.ShiftId);
                if (cashGuard is not null && kind is ReceiptKind.Payment or ReceiptKind.Deposit) // ACC-2 flows (contract §7, B9): >= Rs 2,00,000 cash for a booking / a day refused
                    await cashGuard.EnsureReceiptAsync(tx, caller.PropertyId, new Accounting.CashParty(Accounting.CashParty.Folio, f.FolioId), amount.Value, f.BusinessDate,
                        $"the guest (folio {f.FolioId.ToString(System.Globalization.CultureInfo.InvariantCulture)})", ct2).ConfigureAwait(false);
            }
            else if (req.TillId is { } t)
            {
                tillId = (await CashDesk.RequireTillAsync(store, tx, caller.PropertyId, t, ct2).ConfigureAwait(false)).TillId;
            }

            var receipt = new NewReceipt(f.FolioId, kind, tender, amount, null, f.BusinessDate, tillId, shiftId,
                cash && reference.Length == 0 ? tender : reference, null, caller.PrincipalId, Now);
            var id = await store.InsertReceiptAsync(tx, receipt, ct2).ConfigureAwait(false);
            if (shiftId is { } sid)
                await CashDesk.RecordReceiptMovementAsync(store, tx, sid, tillId!.Value, f.BusinessDate, kind, id, amount, f.FolioId, receipt.Reference, caller.PrincipalId, Now, ct2).ConfigureAwait(false);
            var version = await store.TouchFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            await tx.AuditAsync("RECEIPT_RECORDED", Target("folio", f.FolioId), $"{FolioTotals.KindCode(kind)} · {tender} · {amount} · receipt {id}" + (cash ? "" : " · manual entry, not verified") + duplicateNote, ct2).ConfigureAwait(false);
            await tx.PublishAsync("ReceiptRecorded", f.FolioId, new { folioId = f.FolioId, receiptId = id, kind = FolioTotals.KindCode(kind), tender, amountPaise = amount.Value, businessDate = f.BusinessDate }, ct2).ConfigureAwait(false);
            return new ReceiptResult(id, f.FolioId, FolioTotals.KindCode(kind), tender, amount.Value, f.BusinessDate, shiftId, null, version);
        }, ct).ConfigureAwait(false);
    }

    // ── RequestAdjustment ──

    public async Task<CommandResult<AdjustmentResult>> RequestAdjustmentAsync(Caller caller, string idempotencyKey, RequestAdjustmentRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(req);
        var action = BillingCodes.ParseAction(req.Action);
        if (action == AdjustmentAction.CashDifference) throw HccException.Validation("Cash differences are raised by submitting a shift count.");
        if (ApprovalRules.IsLfMoney(action)) throw HccException.Validation("Rate changes, bill corrections, guest credit and counter-bill voids have their own requests.");
        if (action is AdjustmentAction.CashBanking or AdjustmentAction.TillTransfer)
            throw HccException.Validation("Bank deposits and till transfers are raised by recording them on the cashier screen (DEC-073)."); // Wave B1
        var reason = BillingText.Required(req.Reason, 200, "A reason is required.");
        var amount = Paise.FromWire(req.AmountPaise).EnsureReceiptAmount();
        VersionToken.Validate(req.ExpectedVersion);
        var basePermission = action switch
        {
            AdjustmentAction.Discount => BillingPermissions.Discount,
            AdjustmentAction.Refund => BillingPermissions.RefundRequest,
            AdjustmentAction.Credit => BillingPermissions.Checkout,
            _ => BillingPermissions.Correction,
        };
        await RequireRequesterAsync(caller, basePermission, ct).ConfigureAwait(false);

        return await runner.RunAsync(Ctx(caller, "RequestAdjustment", idempotencyKey), req, async (tx, ct2) =>
        {
            var f = await RequireFolioAsync(tx, caller, req.FolioId, ct2).ConfigureAwait(false);
            EnsureVersion(f.Version, req.ExpectedVersion, "The folio");
            var lines = await store.LinesAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            var receipts = await store.ReceiptsAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            var approvals = await store.ApprovalsForFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            var figures = FolioStatement.Compute(lines, receipts);
            var now = Now;
            bool Pending(AdjustmentAction a, long? target = null) => approvals.Any(x => x.Action == a && (target is null || x.TargetId == target)
                && x.Status == ApprovalStatus.Pending && !ApprovalRules.IsExpired(x.Status, x.Action, x.ExpiresUtc, now));

            string targetKind;
            long targetId;
            switch (action)
            {
                case AdjustmentAction.Discount:
                {
                    if (!f.IsOpen) throw Invalid("This booking is no longer open.");
                    if (amount > figures.Net) throw HccException.Validation("Discount cannot exceed existing net charges.");
                    var named = LineAdjustmentRules.CheckDiscount(await store.IsSplitStayAsync(tx, f.FolioId, ct2).ConfigureAwait(false), lines, req.LineChargeId, amount); // SF2B-MEALS20 (SFQ-20): the named line, its cap, or the refusal of a mixed-rate folio
                    var withinLimit = await WithinLimitAsync(caller, BillingPermissions.Discount, amount, ct2).ConfigureAwait(false);
                    if (withinLimit)
                    {
                        var (chargeId, version) = await PostDiscountAsync(tx, caller, f, amount, "Discount · " + reason, null, named, ct2).ConfigureAwait(false);
                        await tx.AuditAsync("DISCOUNT_POSTED", Target("folio", f.FolioId), $"{amount} · {reason} · within limit", ct2).ConfigureAwait(false);
                        return new AdjustmentResult("Posted", null, null, chargeId, version);
                    }

                    if (Pending(AdjustmentAction.Discount)) throw Invalid("A discount request is already pending.");
                    (targetKind, targetId) = named is null ? ("folio", f.FolioId) : ("charge", named.ChargeId); // SF2B-MEALS20: a line-by-line discount names its charge as the approval's target
                    break;
                }

                case AdjustmentAction.Refund:
                {
                    if (req.TargetId is not { } rid) throw HccException.Validation("Select the original receipt to refund.");
                    var parent = await store.LockReceiptAsync(tx, rid, ct2).ConfigureAwait(false);
                    if (parent is null || parent.FolioId != f.FolioId) throw NotFound("Select the original receipt to refund.");
                    if (parent.Receipt.Kind != ReceiptKind.Payment)
                        throw Invalid("Only a payment / advance receipt can be refunded. Deposits are returned with a deposit return.");
                    var remainder = await RefundRemainderAsync(tx, parent.Receipt, approvals, exceptApprovalId: null, now, ct2).ConfigureAwait(false);
                    if (amount > remainder) throw HccException.Validation($"Refund cannot exceed the refundable remainder of receipt {rid} ({remainder}).");
                    if (f.ReservationStatus == "Departed" && amount > RefundRules.DepartedLimit(figures.Balance, OutstandingRefunds(approvals, null, now)))
                        throw Invalid("A settled departed stay requires a credit note before a refund.");
                    (targetKind, targetId) = ("receipt", rid);
                    break;
                }

                case AdjustmentAction.Credit:
                {
                    if (f.ReservationStatus != "InHouse") throw Invalid("This stay is not in house.");
                    if (figures.Balance <= Paise.Zero) throw Invalid("There is no outstanding balance to place on company credit.");
                    if (amount != figures.Balance) throw HccException.Validation($"Company credit must equal the current balance ({figures.Balance}).");
                    if (Pending(AdjustmentAction.Credit)) throw Invalid("A company-credit request is already pending.");
                    await EnsureCompanyCreditAsync(tx, caller, f, amount, ct2).ConfigureAwait(false);
                    (targetKind, targetId) = ("folio", f.FolioId);
                    break;
                }

                default:
                {
                    if (!f.IsOpen) throw Invalid("This booking is no longer open.");
                    if (req.TargetId is not { } cid) throw HccException.Validation("Select the posted line to correct.");
                    var line = lines.FirstOrDefault(l => l.ChargeId == cid) ?? throw NotFound("Select the posted line to correct.");
                    if (days is not null) await days.EnsureCashBookOpenAsync(tx, caller.PropertyId, line.ServiceDate, "a correction", ct2).ConfigureAwait(false); // P6 DEC-065
                    if (line.ReversesChargeId is not null) throw Invalid("A reversal line cannot itself be reversed.");
                    if (lines.Any(l => l.ReversesChargeId == cid) || Pending(AdjustmentAction.Correction, cid))
                        throw Invalid("This line is already reversed or has a correction pending.");
                    var abs = line.Amount < Paise.Zero ? -line.Amount : line.Amount;
                    if (amount != abs) throw HccException.Validation($"A correction reverses the whole line ({abs}).");
                    (targetKind, targetId) = ("charge", cid);
                    break;
                }
            }

            var (approvalId, approvalVersion) = await store.InsertApprovalAsync(tx, new NewApproval(caller.PropertyId, action, f.FolioId, null, targetKind, targetId,
                amount, f.Version, null, null, reason, caller.PrincipalId, now, now + ApprovalRules.TimeToLive), ct2).ConfigureAwait(false);
            await tx.AuditAsync("ADJUSTMENT_REQUESTED", Target("approval", approvalId), $"{BillingCodes.Code(action)} · {amount} · {targetKind} {targetId} · {reason}", ct2).ConfigureAwait(false);
            await tx.PublishAsync("ApprovalRequested", approvalId, new { approvalId, action = BillingCodes.Code(action), folioId = f.FolioId, amountPaise = amount.Value }, ct2).ConfigureAwait(false);
            return new AdjustmentResult("PendingApproval", approvalId, approvalVersion, null, f.Version);
        }, ct).ConfigureAwait(false);
    }

    // ── DecideApproval ──

    public async Task<CommandResult<ApprovalResult>> DecideApprovalAsync(Caller caller, string idempotencyKey, DecideApprovalRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(req);
        VersionToken.Validate(req.ExpectedVersion);
        var decisionReason = BillingText.Optional(req.Reason, 200);
        return await runner.RunAsync(Ctx(caller, "DecideApproval", idempotencyKey), req, async (tx, ct2) =>
        {
            var peek = await store.PeekApprovalAsync(tx, req.ApprovalId, ct2).ConfigureAwait(false);
            if (peek is null || peek.PropertyId != caller.PropertyId) throw NotFound("Approval request not found.");
            if (peek.Action == AdjustmentAction.CashDifference)
                return await CashDesk.DecideCashDifferenceAsync(store, policy, tx, caller, peek, req.Approve, decisionReason, req.ExpectedVersion, Now, ct2).ConfigureAwait(false);
            if (peek.Action is AdjustmentAction.CashBanking or AdjustmentAction.TillTransfer) // Wave B1, DEC-073: same decision as ConfirmCashBanking / AcceptTillTransfer
                return cashOut is null ? throw Invalid("Bank deposits and till transfers are decided on the cashier screen.")
                    : await cashOut.DecideAsync(tx, caller, peek, req.Approve, decisionReason, req.ExpectedVersion, ct2).ConfigureAwait(false);
            if (ApprovalRules.IsLfMoney(peek.Action)) // LF-money: rate change, bill correction, guest credit, counter-bill void
                return lf is null ? throw Invalid("This request is decided by its own module.")
                    : await lf.DecideAsync(tx, caller, peek, req.Approve, decisionReason, req.ExpectedVersion, ct2).ConfigureAwait(false);

            var f = await RequireFolioAsync(tx, caller, peek.FolioId!.Value, ct2).ConfigureAwait(false);
            var a = (await store.LockApprovalAsync(tx, req.ApprovalId, ct2).ConfigureAwait(false))!;
            EnsureVersion(a.Version, req.ExpectedVersion, "The approval request");
            var now = Now;
            var expired = ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now);
            if (a.Status != ApprovalStatus.Pending) throw Invalid("This request is no longer pending.");
            if (a.RequestedBy == caller.PrincipalId) throw Forbidden("You cannot decide your own request (PERM-SOD-001).");

            if (!req.Approve || expired)
            {
                if (req.Approve) throw Invalid("This request expired (24 hours). Dismiss it and request again.");
                await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, BillingPermissions.ApprovalDecide, ct: ct2).ConfigureAwait(false);
                var status = expired ? ApprovalStatus.Expired : ApprovalStatus.Rejected;
                var v = await store.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, new ApprovalChange(status, caller.PrincipalId, now, decisionReason, null, null, null), ct2).ConfigureAwait(false);
                await tx.AuditAsync("APPROVAL_DECIDED", Target("approval", a.ApprovalId), $"{BillingCodes.Code(a.Action)} · {a.Amount} · {status}" + (decisionReason.Length > 0 ? " · " + decisionReason : ""), ct2).ConfigureAwait(false);
                return new ApprovalResult(a.ApprovalId, BillingCodes.Code(a.Action), status.ToString(), a.Amount.Value, v, null, f.Version, null);
            }

            await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, BillingPermissions.ApprovalDecide, amountPaise: a.Amount.Value, ct: ct2).ConfigureAwait(false);
            if (a.Action == AdjustmentAction.Credit)
                await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, BillingPermissions.CompanyCreditAuthorise, amountPaise: a.Amount.Value, ct: ct2).ConfigureAwait(false);
            if (a.TargetVersion != f.Version) throw Stale("The folio changed after this request. Reject it and request again.");

            var lines = await store.LinesAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            var receipts = await store.ReceiptsAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            var figures = FolioStatement.Compute(lines, receipts);
            ApprovalChange change;
            var folioVersion = f.Version;
            switch (a.Action)
            {
                case AdjustmentAction.Discount:
                {
                    if (!f.IsOpen) throw Invalid("This booking is no longer open.");
                    if (a.Amount > figures.Net) throw HccException.Validation("Discount exceeds the current charges.");
                    var named = LineAdjustmentRules.CheckDiscount(await store.IsSplitStayAsync(tx, f.FolioId, ct2).ConfigureAwait(false), lines, a.TargetKind == "charge" ? a.TargetId : null, a.Amount); // SF2B-MEALS20 (SFQ-20): checked again at the approval
                    var (chargeId, version) = await PostDiscountAsync(tx, caller, f, a.Amount, "Approved discount · " + a.Reason, a.ApprovalId, named, ct2).ConfigureAwait(false);
                    folioVersion = version;
                    change = new ApprovalChange(ApprovalStatus.Executed, caller.PrincipalId, now, decisionReason, caller.PrincipalId, now, chargeId);
                    break;
                }

                case AdjustmentAction.Refund:
                {
                    var parent = await store.LockReceiptAsync(tx, a.TargetId, ct2).ConfigureAwait(false) ?? throw NotFound("The original receipt no longer exists.");
                    var approvals = await store.ApprovalsForFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
                    var remainder = await RefundRemainderAsync(tx, parent.Receipt, approvals, a.ApprovalId, now, ct2).ConfigureAwait(false);
                    if (a.Amount > remainder) throw HccException.Validation("Refund cannot exceed the refundable remainder of this receipt.");
                    change = new ApprovalChange(ApprovalStatus.Approved, caller.PrincipalId, now, decisionReason, null, null, null);
                    break;
                }

                case AdjustmentAction.Credit:
                {
                    if (f.ReservationStatus != "InHouse") throw Invalid("This stay is not in house.");
                    if (figures.Balance != a.Amount) throw Stale("The folio changed after this request. Reject it and request again.");
                    await EnsureCompanyCreditAsync(tx, caller, f, a.Amount, ct2).ConfigureAwait(false);
                    change = new ApprovalChange(ApprovalStatus.Approved, caller.PrincipalId, now, decisionReason, null, null, null);
                    break;
                }

                default:
                {
                    if (!f.IsOpen) throw Invalid("This booking is no longer open.");
                    var line = lines.FirstOrDefault(l => l.ChargeId == a.TargetId) ?? throw NotFound("The original line no longer exists.");
                    if (days is not null) await days.EnsureCashBookOpenAsync(tx, caller.PropertyId, line.ServiceDate, "posting this correction", ct2).ConfigureAwait(false); // P6 DEC-065
                    if (lines.Any(l => l.ReversesChargeId == line.ChargeId)) throw Invalid("This line is already reversed.");
                    var on = await ReversalDateAsync(tx, caller, f, line, ct2).ConfigureAwait(false); // DEC-077: the reopened day, else the business date
                    // SF2B-CAP audit 7: the other half of a capped night is reversed on ITS folio, so that folio gets the same guard (not invoiced) before anything is posted
                    var nightPartner = await store.FindNightPartnerAsync(tx, line.ChargeId, ct2).ConfigureAwait(false);
                    if (nightPartner is { } np && split is not null && (await split.FolioUseAsync(tx, np.FolioId, ct2).ConfigureAwait(false)).Invoiced)
                        throw SplitFolioRules.Refuse(HccErrorCode.INVALID_TRANSITION, SplitFolioRules.FolioInvoiced, "The other half of this room night is on a folio that is already invoiced. Raise a credit note instead."); // SF2B-FU: carries details.reason like the prototype
                    var reversal = new NewCharge(f.FolioId, ChargeKind.Correction, on, Clip($"Reversal · {line.Label} · {a.Reason}", 200), -line.Amount,
                        line.TaxBps, -line.Tax, line.ChargeId, a.ApprovalId, caller.PrincipalId, now);
                    var chargeId = await store.InsertChargeAsync(tx, reversal, ct2).ConfigureAwait(false);
                    await RecordReversalGstAsync(tx, line, chargeId, reversal.Tax, ct2).ConfigureAwait(false);
                    folioVersion = await store.TouchFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
                    // SF2B-CAP (owner 2 Dec 2026, SFQ-2): a capped night is one night: a correction of either line reverses BOTH in this one approval (never half a pair live)
                    if (nightPartner is { } pair)
                    {
                        var partnerReversal = new NewCharge(pair.FolioId, ChargeKind.Correction, on, Clip($"Reversal · {pair.Line.Label} · {a.Reason}", 200), -pair.Line.Amount,
                            pair.Line.TaxBps, -pair.Line.Tax, pair.Line.ChargeId, a.ApprovalId, caller.PrincipalId, now, ExplicitFolio: true);
                        var partnerId = await store.InsertChargeAsync(tx, partnerReversal, ct2).ConfigureAwait(false);
                        await RecordReversalGstAsync(tx, pair.Line, partnerId, partnerReversal.Tax, ct2).ConfigureAwait(false);
                        await store.TouchFolioAsync(tx, pair.FolioId, ct2).ConfigureAwait(false);
                    }
                    change = new ApprovalChange(ApprovalStatus.Executed, caller.PrincipalId, now, decisionReason, caller.PrincipalId, now, chargeId);
                    break;
                }
            }

            var newVersion = await store.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, change, ct2).ConfigureAwait(false);
            await tx.AuditAsync("APPROVAL_DECIDED", Target("approval", a.ApprovalId), $"{BillingCodes.Code(a.Action)} · {a.Amount} · approved" + (change.ResultId is { } r ? $" · posted {r}" : ""), ct2).ConfigureAwait(false);
            await tx.PublishAsync("ApprovalDecided", a.ApprovalId, new { approvalId = a.ApprovalId, action = BillingCodes.Code(a.Action), status = change.Status.ToString(), folioId = f.FolioId }, ct2).ConfigureAwait(false);
            return new ApprovalResult(a.ApprovalId, BillingCodes.Code(a.Action), change.Status.ToString(), a.Amount.Value, newVersion, change.ResultId, folioVersion, null);
        }, ct).ConfigureAwait(false);
    }

    // ── ExecuteAdjustment ──

    public async Task<CommandResult<ApprovalResult>> ExecuteAdjustmentAsync(Caller caller, string idempotencyKey, ExecuteAdjustmentRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(req);
        VersionToken.Validate(req.ExpectedVersion);
        return await runner.RunAsync(Ctx(caller, "ExecuteAdjustment", idempotencyKey), req, (tx, ct2) => ExecuteCoreAsync(tx, caller, req, checkVersion: true, ct2), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Checkout settlement inside the caller's (P3 CheckoutStay) command transaction: executes an approved company credit when
    /// one is named (DEC-041 binding: amount = balance, folio version unchanged since approval), then requires every agreed night
    /// [arrival, departure) posted, balance 0, deposit returned and no pending approval on the folio. Locks the folio row.
    /// </summary>
    public async Task SettleForCheckoutAsync(ICommandTransaction tx, Caller caller, long folioId, DateOnly arrival, DateOnly departure, long? companyCreditApprovalId, CancellationToken ct = default, bool paperBill = false)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(caller);
        var f = await RequireFolioAsync(tx, caller, folioId, ct).ConfigureAwait(false);
        if (companyCreditApprovalId is { } approvalId)
        {
            var peek = await store.PeekApprovalAsync(tx, approvalId, ct).ConfigureAwait(false);
            if (peek is null || peek.PropertyId != caller.PropertyId || peek.FolioId != f.FolioId) throw NotFound("Company credit approval not found for this folio.");
            if (peek.Action is not (AdjustmentAction.Credit or AdjustmentAction.GuestCredit)) throw Invalid("The approval named at checkout is not a company or guest credit.");
            await ExecuteCoreAsync(tx, caller, new ExecuteAdjustmentRequest(approvalId, peek.Version, null, null, null), checkVersion: false, ct).ConfigureAwait(false);
        }

        var lines = await store.LinesAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        var reversed = lines.Where(l => l.ReversesChargeId is not null).Select(l => l.ReversesChargeId!.Value).ToHashSet();
        var nights = lines.Where(l => l.Kind == ChargeKind.Room && l.ReversesChargeId is null && !reversed.Contains(l.ChargeId)).Select(l => l.ServiceDate).ToHashSet();
        for (var d = arrival; d < departure; d = d.AddDays(1))
            if (!nights.Contains(d)) throw Invalid("Post all agreed stay charges before checkout.");
        var figures = FolioStatement.Compute(lines, await store.ReceiptsAsync(tx, f.FolioId, ct).ConfigureAwait(false));
        // DEC-332 (owner 22 Dec 2026): a paper check-out (PaperBill) may leave up to the round-off limit (0.50) open: the guest paid the rounded paper total; the paper bill, when entered, posts the round-off line that clears it
        if (figures.Balance != Paise.Zero)
        {
            // DEC-334: only the round-off of a legal paper total may stay open, and the desk is told in rupees what to collect or refund
            if (!paperBill) throw Invalid("Settle the folio exactly before checkout. Refund any excess receipt.");
            if (!Hcc.Domain.Invoices.PaperInvoiceRules.CheckoutOpenOk(figures.Total.Value, figures.Balance.Value)) throw Invalid(Hcc.Domain.Invoices.PaperInvoiceRules.CheckoutOpenText(figures.Total.Value, figures.Balance.Value));
        }
        if (figures.Deposit != Paise.Zero) throw Invalid("Return the refundable deposit before checkout.");
        var now = Now;
        var approvals = await store.ApprovalsForFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        if (approvals.Any(a => a.Status == ApprovalStatus.Pending && !ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now)))
            throw Invalid("Decide the pending approval requests on this folio before checkout.");
    }

    // F8-SF-DOMAIN · checkout of a split stay (SF-CONTRACT §4 CHECKOUT, §5): settle EVERY live folio in one transaction. Per folio: the named
    // company / guest credit is executed (D7 re-checked by ExecuteCoreAsync on that folio's balance), its balance must be 0 and nothing pending;
    // the agreed nights are checked over all folios together (a night is one line on one folio); the deposit is held on A only (SFQ-12).
    // Returns the folios in seq order with their totals, so the caller (CheckoutStay) issues one tax invoice per folio whose total ≠ 0 in letter
    // order through the existing FolioInvoiceSource (SFQ-8: a ₹0 folio gets none). A single-folio stay keeps calling SettleForCheckoutAsync.
    public async Task<IReadOnlyList<(long FolioId, int Seq, Paise Total)>> SettleSplitForCheckoutAsync(ICommandTransaction tx, Caller caller,
        IReadOnlyList<(long FolioId, int Seq, long? CreditApprovalId)> folios, DateOnly arrival, DateOnly departure, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(folios);
        if (folios.Count == 0 || folios.All(x => x.Seq != FolioRouting.PrimarySeq)) throw Invalid("The stay's primary folio is missing.");
        var nights = new HashSet<DateOnly>();
        var totals = new List<(long, int, Paise)>();
        var now = Now;
        foreach (var (folioId, seq, approvalId) in folios.OrderBy(x => x.Seq))
        {
            var f = await RequireFolioAsync(tx, caller, folioId, ct).ConfigureAwait(false);
            if (approvalId is { } aid)
            {
                var peek = await store.PeekApprovalAsync(tx, aid, ct).ConfigureAwait(false);
                if (peek is null || peek.PropertyId != caller.PropertyId || peek.FolioId != f.FolioId) throw NotFound($"Credit approval not found for folio {FolioRouting.Letter(seq)}.");
                if (peek.Action is not (AdjustmentAction.Credit or AdjustmentAction.GuestCredit)) throw Invalid("The approval named at checkout is not a company or guest credit.");
                await ExecuteCoreAsync(tx, caller, new ExecuteAdjustmentRequest(aid, peek.Version, null, null, null), checkVersion: false, ct).ConfigureAwait(false);
            }
            var lines = await store.LinesAsync(tx, f.FolioId, ct).ConfigureAwait(false);
            var reversed = lines.Where(l => l.ReversesChargeId is not null).Select(l => l.ReversesChargeId!.Value).ToHashSet();
            foreach (var l in lines.Where(l => l.Kind == ChargeKind.Room && l.ReversesChargeId is null && !reversed.Contains(l.ChargeId))) nights.Add(l.ServiceDate);
            var figures = FolioStatement.Compute(lines, await store.ReceiptsAsync(tx, f.FolioId, ct).ConfigureAwait(false));
            if (figures.Balance != Paise.Zero) throw Invalid($"Settle folio {FolioRouting.Letter(seq)} exactly before checkout. Refund any excess receipt.");
            if (figures.Deposit != Paise.Zero) throw Invalid("Return the refundable deposit before checkout.");
            var approvals = await store.ApprovalsForFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false);
            if (approvals.Any(a => a.Status == ApprovalStatus.Pending && !ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now)))
                throw Invalid($"Decide the pending approval requests on folio {FolioRouting.Letter(seq)} before checkout.");
            totals.Add((f.FolioId, seq, figures.Total));
        }
        for (var d = arrival; d < departure; d = d.AddDays(1))
            if (!nights.Contains(d)) throw Invalid("Post all agreed stay charges before checkout.");
        return totals;
    }
    // F8-SF-DOMAIN end

    private async Task<ApprovalResult> ExecuteCoreAsync(ICommandTransaction tx, Caller caller, ExecuteAdjustmentRequest req, bool checkVersion, CancellationToken ct2)
    {
        var peek = await store.PeekApprovalAsync(tx, req.ApprovalId, ct2).ConfigureAwait(false);
        if (peek is null || peek.PropertyId != caller.PropertyId) throw NotFound("Approval request not found.");
        if (peek.Action is not (AdjustmentAction.Refund or AdjustmentAction.Credit or AdjustmentAction.GuestCredit))
            throw Invalid("Discounts and corrections are posted when they are approved; only refunds and company credit are executed separately.");
        var permission = peek.Action == AdjustmentAction.Refund ? BillingPermissions.RefundExecute : BillingPermissions.Checkout;
        await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, permission, AccessScopes.Any, ct: ct2).ConfigureAwait(false);

        var f = await RequireFolioAsync(tx, caller, peek.FolioId!.Value, ct2).ConfigureAwait(false);
        var a = (await store.LockApprovalAsync(tx, req.ApprovalId, ct2).ConfigureAwait(false))!;
        if (checkVersion) EnsureVersion(a.Version, req.ExpectedVersion, "The approval request");
        var now = Now;
        if (a.Status == ApprovalStatus.Executed) throw Invalid("This request has already been executed.");
        if (a.Status != ApprovalStatus.Approved) throw Invalid("Only an approved request can be executed.");
        if (ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now)) throw Invalid("This approval has expired. Request it again.");

        var receipts = await store.ReceiptsAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
        var lines = await store.LinesAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
        var figures = FolioStatement.Compute(lines, receipts);
        NewReceipt receipt;
        if (a.Action == AdjustmentAction.Refund)
        {
            if (a.RequestedBy == caller.PrincipalId)
                throw Forbidden("The person who requested a refund cannot also execute it (DEC-031).");
            var parent = await store.LockReceiptAsync(tx, a.TargetId, ct2).ConfigureAwait(false) ?? throw NotFound("The original receipt no longer exists.");
            var approvals = await store.ApprovalsForFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
            // Under the parent-receipt lock the physical remainder (captured − executed refunds) decides, first come first served
            // (spike C3). Requests and decisions also reserve outstanding approvals, so for any consistent state this equals the
            // prototype's check; it differs only for an over-committed state, where the prototype would refuse every execution.
            var remainder = await RefundRemainderAsync(tx, parent.Receipt, [], a.ApprovalId, now, ct2).ConfigureAwait(false);
            if (a.Amount > remainder) throw Invalid("Refund cannot exceed the refundable remainder of this receipt.");
            if (f.ReservationStatus == "Departed" && a.Amount > RefundRules.DepartedLimit(figures.Balance, OutstandingRefunds(approvals, a.ApprovalId, now)))
                throw Invalid("A settled departed stay requires a credit note before a refund.");
            var reference = BillingText.Optional(req.Reference, 120);
            if (reference.Length == 0) reference = $"Refund of receipt {parent.Receipt.ReceiptId}";
            // MA-11: a refund goes back by the original receipt's method even when it has been retired since; another method must be active.
            // AF2-PAYMETHODS: the original method named under its current (renamed) name or its code counts as the original too.
            // SF3-B1 (RPQ-3): "the original receipt's method" is the CURRENT one when its payment type was corrected.
            var methodList = await MethodsAsync(tx, caller.PropertyId, ct2).ConfigureAwait(false);
            var originalMethod = await store.CurrentReceiptMethodAsync(tx, parent.Receipt.ReceiptId, ct2).ConfigureAwait(false) ?? parent.Receipt.Tender;
            var method = PaymentMethodBook.Pick(methodList, req.Tender ?? originalMethod,
                MoneyMasterValues.FrontDesk, reference, allowRetired: req.Tender is null || string.Equals(req.Tender.Trim(), originalMethod, StringComparison.Ordinal)
                    || PaymentMethodBook.SameRow(methodList, req.Tender, originalMethod));
            var tender = method.Name;
            int? tillId = null;
            long? shiftId = null;
            if (method.SettlesToTill)
            {
                if (req.TillId is not { } t) throw HccException.Validation("Choose the till that pays out the cash.");
                var shift = await CashDesk.RequireOpenShiftAsync(store, tx, caller.PropertyId, t, f.BusinessDate, ct2).ConfigureAwait(false);
                await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, permission, new AccessScope(BillingPermissions.ShiftScope, shift.ShiftId), ct: ct2).ConfigureAwait(false);
                (tillId, shiftId) = (shift.TillId, shift.ShiftId);
            }

            receipt = new NewReceipt(f.FolioId, ReceiptKind.Refund, tender, a.Amount, parent.Receipt.ReceiptId, f.BusinessDate, tillId, shiftId, reference, a.ApprovalId, caller.PrincipalId, now);
        }
        else if (a.Action == AdjustmentAction.GuestCredit) // LF B2: the balance goes on the guest's own credit account (Udhaar receivable)
        {
            if (f.ReservationStatus != "InHouse") throw Invalid("This stay is not in house.");
            if (figures.Balance != a.Amount || a.TargetVersion != f.Version) throw Stale("The folio changed after this approval. Request guest credit again.");
            if (guestCredit is null) throw Invalid("Guest credit is not available.");
            await EnsureReceiptFolioAsync(tx, caller, f, "guest-credit", null, ct2).ConfigureAwait(false); // F8-FIX: split stay → folio A or an Udhaar folio only
            await guestCredit.EnsureWithinLimitAsync(tx, caller, f, a.Amount, ct2).ConfigureAwait(false);
            receipt = new NewReceipt(f.FolioId, ReceiptKind.GuestCredit, GuestCreditTender, a.Amount, null, f.BusinessDate, null, null,
                $"Guest credit · approval {a.ApprovalId}", a.ApprovalId, caller.PrincipalId, now);
        }
        else
        {
            if (f.ReservationStatus != "InHouse") throw Invalid("This stay is not in house.");
            if (figures.Balance != a.Amount || a.TargetVersion != f.Version) throw Stale("The folio changed after this approval. Request company credit again.");
            await EnsureCompanyCreditAsync(tx, caller, f, a.Amount, ct2).ConfigureAwait(false);
            receipt = new NewReceipt(f.FolioId, ReceiptKind.CompanyCredit, Tenders.CompanyCredit, a.Amount, null, f.BusinessDate, null, null,
                $"Company credit · approval {a.ApprovalId}", a.ApprovalId, caller.PrincipalId, now, f.CompanyId);
        }

        var receiptId = await store.InsertReceiptAsync(tx, receipt, ct2).ConfigureAwait(false);
        if (receipt.Kind == ReceiptKind.GuestCredit) await guestCredit!.RaiseAsync(tx, caller, f, a.Amount, receiptId, ct2).ConfigureAwait(false);
        if (receipt.ShiftId is { } sid)
            await CashDesk.RecordReceiptMovementAsync(store, tx, sid, receipt.TillId!.Value, f.BusinessDate, receipt.Kind, receiptId, receipt.Amount, f.FolioId, receipt.Reference, caller.PrincipalId, now, ct2).ConfigureAwait(false);
        var folioVersion = await store.TouchFolioAsync(tx, f.FolioId, ct2).ConfigureAwait(false);
        var newVersion = await store.UpdateApprovalAsync(tx, a.ApprovalId, a.Version,
            new ApprovalChange(ApprovalStatus.Executed, a.DecidedBy, null, null, caller.PrincipalId, now, receiptId), ct2).ConfigureAwait(false);
        await tx.AuditAsync("ADJUSTMENT_EXECUTED", Target("approval", a.ApprovalId), $"{BillingCodes.Code(a.Action)} · {a.Amount} · receipt {receiptId} · {receipt.Tender}", ct2).ConfigureAwait(false);
        await tx.PublishAsync("ReceiptRecorded", f.FolioId, new { folioId = f.FolioId, receiptId, kind = FolioTotals.KindCode(receipt.Kind), tender = receipt.Tender, amountPaise = a.Amount.Value, businessDate = f.BusinessDate }, ct2).ConfigureAwait(false);
        return new ApprovalResult(a.ApprovalId, BillingCodes.Code(a.Action), nameof(ApprovalStatus.Executed), a.Amount.Value, newVersion, receiptId, folioVersion, null);
    }

    /// <summary>LF B2: the tender name of a guest-credit receipt.</summary>
    public const string GuestCreditTender = "Guest credit";

    // ── helpers ──

    private async Task<IReadOnlyList<TenderMethod>?> MethodsAsync(ICommandTransaction? tx, int propertyId, CancellationToken ct) =>
        methods is null ? null : await methods.MethodsAsync(tx, propertyId, ct).ConfigureAwait(false);

    private async Task<FolioHeader> RequireFolioAsync(ICommandTransaction tx, Caller caller, long folioId, CancellationToken ct)
    {
        var f = await store.LockFolioAsync(tx, folioId, ct).ConfigureAwait(false);
        if (f is null || f.PropertyId != caller.PropertyId) throw NotFound("Folio not found.");
        return f;
    }

    /// <summary>
    /// DEC-077: the date a new line posts on. Without <paramref name="requested"/> (or when it is the business date) the business date.
    /// An earlier date must be the property's reopened business day — anything else is DAY_CLOSED (corrections post in the open day) —
    /// its cash book must not be locked (DEC-065, unchanged by the reopen) and the date must fall within the stay. A later date is refused.
    /// </summary>
    private async Task<DateOnly> PostingDateAsync(ICommandTransaction tx, Caller caller, FolioHeader f, DateOnly? requested, string what, CancellationToken ct)
    {
        if (requested is not { } d || d == f.BusinessDate) return f.BusinessDate;
        if (d > f.BusinessDate) throw HccException.Validation("A charge cannot be posted ahead of the business date.");
        if (days is null || !await days.IsReopenedAsync(tx, caller.PropertyId, d, ct).ConfigureAwait(false)) throw Hcc.Domain.Closing.CloseRules.DayClosed(d);
        await days.EnsureCashBookOpenAsync(tx, caller.PropertyId, d, what, ct).ConfigureAwait(false);
        if (d < f.Arrival || d > f.Departure) throw Invalid("The service date is outside the stay.");
        return d;
    }

    /// <summary>DEC-077: a reversal posts on the original line's date when that date is the reopened business day, else on the business date (adjustment-only, as before).</summary>
    private async Task<DateOnly> ReversalDateAsync(ICommandTransaction tx, Caller caller, FolioHeader f, PostedLine line, CancellationToken ct)
        => line.ServiceDate < f.BusinessDate && days is not null && await days.IsReopenedAsync(tx, caller.PropertyId, line.ServiceDate, ct).ConfigureAwait(false)
            ? line.ServiceDate : f.BusinessDate;

    /// <summary>
    /// DEC-076: with the company-credit guard wired, company credit needs a booking billed to a company account, and the amount must fit the
    /// company's remaining credit (everything else billed to it + this balance ≤ the limit; a limit of 0 = no credit). No override: the Owner
    /// raises the limit, or the guest pays.
    /// </summary>
    /// <summary>F8-INT · SF-CONTRACT §3 receipt table on a split stay (deposits / OTA credit on A, company credit on the company folio, guest credit on
    /// A or an Udhaar folio, no cash on a company folio). A single-folio stay is unchanged (its only folio is seq 1, payer guest).</summary>
    internal async Task<bool> EnsureReceiptFolioAsync(ICommandTransaction tx, Caller caller, FolioHeader f, string receiptKind, string? method, CancellationToken ct)
    {
        if (split is null) return false;
        var stay = await split.LockStayAsync(tx, caller.PropertyId, f.ReservationId, ct).ConfigureAwait(false);
        if (stay is null || !stay.Snapshot.IsSplit) return false;
        var me = stay.Snapshot.Folios.FirstOrDefault(x => x.FolioId == f.FolioId);
        if (me is null) return true;
        SplitFolioRules.EnsureReceiptFolio(stay.Snapshot, receiptKind, method, me.Seq);
        return true; // SF2B-TWOCO: true = the stay is split (the company-credit refusal then says "split folio")
    }

    private async Task EnsureCompanyCreditAsync(ICommandTransaction tx, Caller caller, FolioHeader f, Paise amount, CancellationToken ct)
    {
        var isSplit = await EnsureReceiptFolioAsync(tx, caller, f, "company-credit", null, ct).ConfigureAwait(false); // F8-INT: split stay → the company folio only (SF_COMPANY_FOLIO)
        if (credit is null) return;
        if (f.CompanyId is not { } companyId)
            throw Invalid("This booking is not billed to a company account. Link the booking to the company account before requesting company credit.");
        // SF2B-TWOCO (SFQ-14): on a split stay the exposure of this company already counts only ITS folio of the stay, and the refusal says "split folio" as the prototype does
        await Groups.CompanyCreditCheck.CreditAsync(credit, tx, caller.PropertyId, companyId, f.ReservationId, amount, ct, isSplit ? SplitFolioRules.CreditWhat : "stay on company credit").ConfigureAwait(false);
    }

    private async Task<FolioFigures> FiguresAsync(ICommandTransaction tx, long folioId, CancellationToken ct)
        => FolioStatement.Compute(await store.LinesAsync(tx, folioId, ct).ConfigureAwait(false), await store.ReceiptsAsync(tx, folioId, ct).ConfigureAwait(false));

    /// <summary>
    /// The requester must HOLD the permission; holding it with an amount limit ("L") or request-only ("R" cell, DEC-063) is exactly
    /// the case a request exists for, so APPROVAL_REQUIRED from the policy is accepted here and the command creates the approval
    /// request (a within-limit discount still posts directly, see <see cref="WithinLimitAsync"/>). FORBIDDEN (no grant, out of
    /// scope, explicit deny) still refuses.
    /// </summary>
    private async Task RequireRequesterAsync(Caller caller, string permission, CancellationToken ct)
    {
        try
        {
            await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, permission, ct: ct).ConfigureAwait(false);
        }
        catch (HccException ex) when (ex.Code == HccErrorCode.APPROVAL_REQUIRED)
        {
            // Limited or request-only holder: continue to the approval workflow.
        }
    }

    private async Task<bool> WithinLimitAsync(Caller caller, string permission, Paise amount, CancellationToken ct)
    {
        try
        {
            await policy.RequireAsync(caller.PropertyId, caller.PrincipalId, permission, amountPaise: amount.Value, ct: ct).ConfigureAwait(false);
            return true;
        }
        catch (HccException ex) when (ex.Code == HccErrorCode.APPROVAL_REQUIRED)
        {
            return false;
        }
    }

    private async Task<(long ChargeId, string Version)> PostDiscountAsync(ICommandTransaction tx, Caller caller, FolioHeader f, Paise amount, string label,
        long? approvalId, PostedLine? named, CancellationToken ct)
    {
        // A discount is a negative line posted before tax (DEC-039) that reduces the room supply: it takes the GST rate of that date's
        // room-night line, else the latest earlier one, else the folio's latest, else the room rule at the booked rate (prototype
        // gstForFolioAdjustment; apportionment across mixed-rate folios: CA to confirm).
        GstRate g;
        if (named is not null) // SF2B-MEALS20 (SFQ-20): a named line gives the discount that charge's own rate snapshot (category and ITC as that charge)
        {
            var snap = gstSnapshots is null ? null : await gstSnapshots.FindAsync(tx, named.ChargeId, ct).ConfigureAwait(false);
            g = new GstRate(named.TaxBps, snap?.Itc ?? false, snap?.Category ?? GstCategory.Other, "Follows the rate of the named line");
        }
        else g = await AdjustmentRateAsync(tx, caller, f, ct).ConfigureAwait(false);
        var bps = g.Bps;
        var line = new NewCharge(f.FolioId, ChargeKind.Discount, f.BusinessDate, Clip(label, 200), -amount, bps, GstMath.LineTax(-amount, bps), null, approvalId, caller.PrincipalId, Now,
            ExplicitFolio: true, AdjustsChargeId: named?.ChargeId); // F8-INT: a discount stays on the folio whose net capped it and whose rate it took (SF-CONTRACT §3 discount); SF2B-MEALS20: the link
        var id = await store.InsertChargeAsync(tx, line, ct).ConfigureAwait(false);
        await RecordGstAsync(tx, id, g, line.Tax, ct).ConfigureAwait(false);
        var version = await store.TouchFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        await tx.PublishAsync("ChargePosted", f.FolioId, new { folioId = f.FolioId, chargeId = id, kind = "discount", serviceDate = f.BusinessDate, amountPaise = line.Amount.Value, taxPaise = line.Tax.Value }, ct).ConfigureAwait(false);
        return (id, version);
    }

    private async Task<GstRate> AdjustmentRateAsync(ICommandTransaction tx, Caller caller, FolioHeader f, CancellationToken ct)
    {
        var lines = await store.LinesAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        var rooms = lines.Where(l => l.Kind == ChargeKind.Room && l.ReversesChargeId is null && !lines.Any(r => r.ReversesChargeId == l.ChargeId))
            .OrderBy(l => l.ServiceDate).ToList();
        var source = rooms.FirstOrDefault(l => l.ServiceDate == f.BusinessDate) ?? rooms.LastOrDefault(l => l.ServiceDate <= f.BusinessDate) ?? rooms.LastOrDefault();
        if (source is not null)
        {
            var snap = gstSnapshots is null ? null : await gstSnapshots.FindAsync(tx, source.ChargeId, ct).ConfigureAwait(false);
            return new GstRate(source.TaxBps, snap?.Itc ?? false, GstCategory.Room, "Follows the room-night rate");
        }

        // F8-INT (money review H2, prototype twin gstAdjustmentMixed): a folio of a split stay without room nights takes the one rate its lines
        // share; with mixed rates there is no single adjustment rate (CA apportionment, SFQ-20) and the discount is refused.
        // SF2B-MEALS20 (SFQ-20): the refusal is typed and tells the user to pick the line (a discount that names a line never gets here); the split test is a plain read (the folio is locked).
        if (await store.IsSplitStayAsync(tx, f.FolioId, ct).ConfigureAwait(false))
        {
            var rates = lines.Where(l => l.Kind is not ChargeKind.Correction && l.ReversesChargeId is null && !lines.Any(r => r.ReversesChargeId == l.ChargeId))
                .Select(l => l.TaxBps).Distinct().ToList();
            if (rates.Count > 1) throw LineAdjustmentRules.PickLineRefusal();
            if (rates.Count == 1) return new GstRate(rates[0], false, GstCategory.Other, "Follows the rate of the folio's lines");
        }

        var booked = await store.ReservationNightlyRateAsync(tx, f.ReservationId, ct).ConfigureAwait(false) ?? Paise.Zero;
        return await gst.RoomNightAsync(tx, caller.PropertyId, f.BusinessDate, booked, ct).ConfigureAwait(false);
    }

    private Task RecordGstAsync(ICommandTransaction tx, long chargeId, GstRate rate, Paise tax, CancellationToken ct)
    {
        if (gstSnapshots is null) return Task.CompletedTask;
        var split = GstMath.Split(tax);
        return gstSnapshots.RecordAsync(tx, new GstChargeSnapshot(chargeId, rate.Category, rate.Bps, rate.Itc, tax, split.Cgst, split.Sgst, rate.Rule), ct);
    }

    /// <summary>A reversal copies the original line's category / ITC and posts the negated tax (split per line).</summary>
    private async Task RecordReversalGstAsync(ICommandTransaction tx, PostedLine original, long reversalId, Paise tax, CancellationToken ct)
    {
        if (gstSnapshots is null) return;
        var o = await gstSnapshots.FindAsync(tx, original.ChargeId, ct).ConfigureAwait(false);
        var category = o?.Category ?? (original.Kind is ChargeKind.Room or ChargeKind.Discount ? GstCategory.Room : GstCategory.Other);
        var rule = "Reversal of charge " + original.ChargeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await RecordGstAsync(tx, reversalId, new GstRate(original.TaxBps, o?.Itc ?? false, category, rule), tax, ct).ConfigureAwait(false);
    }

    private async Task<Paise> RefundRemainderAsync(ICommandTransaction tx, PostedReceipt parent, IReadOnlyList<ApprovalRow> approvals, long? exceptApprovalId,
        DateTime now, CancellationToken ct)
    {
        var refunded = await store.RefundedAsync(tx, parent.ReceiptId, ct).ConfigureAwait(false);
        var outstanding = approvals.Where(x => x.Action == AdjustmentAction.Refund && x.TargetId == parent.ReceiptId && x.ApprovalId != exceptApprovalId
                && ApprovalRules.IsOutstanding(x.Status, x.Action, x.ExpiresUtc, now))
            .Aggregate(Paise.Zero, (s, x) => s + x.Amount);
        return RefundRules.Remainder(parent.Amount, refunded, outstanding);
    }

    private static Paise OutstandingRefunds(IReadOnlyList<ApprovalRow> approvals, long? exceptApprovalId, DateTime now)
        => approvals.Where(x => x.Action == AdjustmentAction.Refund && x.ApprovalId != exceptApprovalId && ApprovalRules.IsOutstanding(x.Status, x.Action, x.ExpiresUtc, now))
            .Aggregate(Paise.Zero, (s, x) => s + x.Amount);

    /// <summary>
    /// F8D-LOW (money review L6): the folio a posted charge is on and that folio's version. On a split stay the routing may have put the line on
    /// another folio than the one the caller addressed; <c>ChargeResult.FolioId</c> then names that folio (and its version), so the UI and sync
    /// can trust it. Unchanged (the addressed folio and its version) whenever the line is on the addressed folio.
    /// </summary>
    private async Task<(long FolioId, string Version)> PostedOnAsync(ICommandTransaction tx, long chargeId, long addressedFolioId, string addressedVersion, CancellationToken ct)
        => await store.ChargeFolioAsync(tx, chargeId, ct).ConfigureAwait(false) is { } p && p.FolioId != addressedFolioId ? p : (addressedFolioId, addressedVersion);

    private static ChargeResult ToResult(long folioId, PostedLine l, bool created, string version)
        => new(l.ChargeId, folioId, BillingCodes.Code(l.Kind), l.ServiceDate, l.Label, l.Amount.Value, l.TaxBps, l.Tax.Value, created, version);

    internal static void EnsureVersion(string current, string expected, string what)
    {
        if (!string.Equals(current, expected, StringComparison.Ordinal)) throw Stale($"{what} was changed by someone else. Reload and try again.");
    }

    internal static string Target(string kind, long id) => kind + ":" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

    internal static HccException Invalid(string message) => new(HccErrorCode.INVALID_TRANSITION, message);

    internal static HccException NotFound(string message) => new(HccErrorCode.NOT_FOUND, message);

    internal static HccException Forbidden(string message) => new(HccErrorCode.FORBIDDEN, message);

    internal static HccException Stale(string message) => new(HccErrorCode.STALE_VERSION, message);
}

/// <summary>Wire <c>expectedVersion</c> format check (8-byte rowversion, base64) so malformed tokens are VALIDATION, not STALE_VERSION.</summary>
public static class VersionToken
{
    public static void Validate(string? token)
    {
        var buffer = new byte[12];
        if (string.IsNullOrEmpty(token) || !Convert.TryFromBase64String(token, buffer, out var n) || n != 8)
            throw HccException.Validation("expectedVersion is not a valid version token.");
    }
}

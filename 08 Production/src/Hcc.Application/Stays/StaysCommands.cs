using System.Globalization;
using Hcc.Application.Access;
using Hcc.Application.Commands;
using Hcc.Application.GuestIds;
using Hcc.Contracts;
using Hcc.Contracts.Stays;
using Hcc.Domain.Dates;
using Hcc.Domain.Errors;
using Hcc.Domain.Housekeeping;
using Hcc.Domain.Stays;

namespace Hcc.Application.Stays;

/// <summary>
/// Stays use cases: RegisterGuest, CheckIn, CheckoutStay (contracts §3; WF-STAY-001, WF-CHECKOUT-001). Each command checks
/// its PERM id through <see cref="IAccessPolicy"/> before the transaction (so a replayed key is re-authorized, as in the
/// prototype), then runs in one <see cref="ICommandRunner"/> transaction with audit (+ outbox for checkout).
/// Guest ID details are never written to audit details or logs. DEC-068: a full ID number in the draft is sealed by
/// <paramref name="guestIds"/> (AES-GCM) in the same transaction and replaced by a keyed fingerprint in the idempotency hash;
/// without the service a number is refused (never stored in clear).
/// </summary>
public sealed class StaysCommands(ICommandRunner runner, IAccessPolicy policy, IStaysStore store, IStayFolioPort folios, TimeProvider clock,
    GuestIdService? guestIds = null, DeskFieldService? desk = null, IStaySplitCheckoutPort? split = null, IPaperCheckoutPort? paper = null) // F8-INT: split = split-folio checkout
{
    public const string OpRegisterGuest = "RegisterGuest";
    public const string OpCheckIn = "CheckIn";
    public const string OpCheckoutStay = "CheckoutStay";
    public const string OpSaveGuestProfile = "SaveGuestProfile";
    public const string OpPostLateCheckoutCharge = "PostLateCheckoutCharge"; // LF A6
    public const string OpSaveStayFormC = "SaveStayFormC"; // LF A5

    private static readonly string[] Registrable = [ReservationStatus.Held, ReservationStatus.Confirmed, ReservationStatus.InHouse];

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public async Task<CommandResult<RegisterGuestResult>> RegisterGuestAsync(CommandContext ctx, RegisterGuestRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        if (req.ReservationId <= 0) throw HccException.Validation("Select a reservation.");
        var expected = VersionToken.Parse(req.ExpectedVersion);
        var guestExpected = req.GuestExpectedVersion is null ? null : VersionToken.Parse(req.GuestExpectedVersion, "guestExpectedVersion");
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, StaysPermissions.GuestRegister, null, null, ct).ConfigureAwait(false);
        if (guestIds is null && (GuestIdService.HasNumber(req.Guest) || GuestIdService.HasPartyNumber(req.Guest)))
            throw HccException.NotConfigured("guest-id", "Full ID numbers cannot be stored: guest ID encryption is not configured on this server.");
        var hashed = guestIds?.HashablePayload(req) ?? req;

        return await runner.RunAsync(ctx with { Operation = OpRegisterGuest }, hashed, async (tx, c) =>
        {
            var res = await store.LockReservationAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            VersionToken.EnsureMatches(res.Version, expected, "This reservation");
            if (!Registrable.Contains(res.Status)) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This reservation can no longer be changed.");

            var linked = await store.RegisteredGuestAsync(tx, res.ReservationId, c).ConfigureAwait(false);
            long guestId;
            if (req.Guest is not null)
            {
                var draft = ToDraft(req.Guest);
                var errors = DeferPartyIdCheck(GuestRules.Validate(draft, registration: true, IstToday), req.GuestId ?? linked);
                if (errors.Count > 0) throw HccException.Validation(GuestRules.Summary(errors));
                var clean = GuestRules.Clean(draft);
                var target = req.GuestId ?? linked;
                if (target is { } existingId)
                {
                    var g = await store.LockGuestAsync(tx, ctx.PropertyId, existingId, c).ConfigureAwait(false)
                        ?? throw new HccException(HccErrorCode.NOT_FOUND, "Guest profile not found.");
                    if (guestExpected is null) throw HccException.Validation("guestExpectedVersion is required to change an existing guest profile.");
                    VersionToken.EnsureMatches(g.Version, guestExpected, "This guest profile");
                    if (guestIds is not null) clean = await guestIds.ApplyAsync(tx, ctx.PropertyId, g.GuestId, clean, g.Draft, c).ConfigureAwait(false);
                    clean = GuestIdService.CarryPartyIds(clean, g.Draft);
                    if (GuestRules.PartyIdMissing(clean.Party) is { } missingId) throw HccException.Validation(missingId);
                    await store.UpdateGuestAsync(tx, g.GuestId, guestExpected, clean, verified: true, c).ConfigureAwait(false);
                    if (guestIds is not null) await guestIds.ApplyPartyAsync(tx, ctx.PropertyId, g.GuestId, clean, c).ConfigureAwait(false);
                    guestId = g.GuestId;
                }
                else
                {
                    guestId = await store.InsertGuestAsync(tx, ctx.PropertyId, clean, verified: true, "manual", UtcNow, c).ConfigureAwait(false);
                    if (guestIds is not null) await guestIds.ApplyAsync(tx, ctx.PropertyId, guestId, clean, null, c).ConfigureAwait(false);
                    if (guestIds is not null) await guestIds.ApplyPartyAsync(tx, ctx.PropertyId, guestId, clean, c).ConfigureAwait(false);
                }
            }
            else
            {
                // Production has no auto-created demo profile (prototype REGISTER {id}): the linked profile must already be complete.
                var existing = req.GuestId ?? linked; // W4-1: "use existing profile" links the chosen guest without retyping its details
                if (existing is null) throw HccException.Validation("Enter the guest’s registration details.");
                var g = await store.LockGuestAsync(tx, ctx.PropertyId, existing.Value, c).ConfigureAwait(false)
                    ?? throw new HccException(HccErrorCode.NOT_FOUND, "Guest profile not found.");
                var errors = GuestRules.Validate(g.Draft, registration: true, IstToday);
                if (errors.Count > 0) throw HccException.Validation(GuestRules.Summary(errors));
                if (!g.Verified) await store.UpdateGuestAsync(tx, g.GuestId, g.Version, g.Draft, verified: true, c).ConfigureAwait(false);
                guestId = g.GuestId;
            }

            await store.UpsertRegistrationAsync(tx, res.ReservationId, guestId, ctx.PrincipalId, UtcNow, c).ConfigureAwait(false);
            // Audit carries ids only — never name, phone or ID details.
            await tx.AuditAsync("REGISTER", Target("reservation", res.ReservationId), $"guest {guestId} · registration verified", c).ConfigureAwait(false);
            var version = await store.GuestVersionAsync(tx, guestId, c).ConfigureAwait(false);
            return new RegisterGuestResult(res.ReservationId, guestId, VersionToken.ToWire(version), true);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// SaveGuestProfile (W4-1, prototype GUEST_SAVE without a booking): create or edit a profile. Registration rules (address + ID) apply when
    /// <c>Verified</c>; an edit keeps a verified profile verified while it still has an ID and an address (prototype upsert).
    /// </summary>
    public async Task<CommandResult<SaveGuestProfileResult>> SaveGuestProfileAsync(CommandContext ctx, SaveGuestProfileRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        if (req.Guest is null) throw HccException.Validation("Enter the guest details.");
        var guestExpected = req.GuestExpectedVersion is null ? null : VersionToken.Parse(req.GuestExpectedVersion, "guestExpectedVersion");
        if (req.GuestId is not null && guestExpected is null) throw HccException.Validation("guestExpectedVersion is required to change an existing guest profile.");
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, StaysPermissions.GuestRegister, null, null, ct).ConfigureAwait(false);
        if (guestIds is null && (GuestIdService.HasNumber(req.Guest) || GuestIdService.HasPartyNumber(req.Guest)))
            throw HccException.NotConfigured("guest-id", "Full ID numbers cannot be stored: guest ID encryption is not configured on this server.");
        var hashed = guestIds?.HashablePayload(req) ?? req;

        return await runner.RunAsync(ctx with { Operation = OpSaveGuestProfile }, hashed, async (tx, c) =>
        {
            var draft = ToDraft(req.Guest);
            var errors = DeferPartyIdCheck(GuestRules.Validate(draft, registration: req.Verified, IstToday), req.GuestId);
            if (errors.Count > 0) throw HccException.Validation(GuestRules.Summary(errors));
            var clean = GuestRules.Clean(draft);
            long guestId;
            bool verified, created;
            if (req.GuestId is { } existingId)
            {
                var g = await store.LockGuestAsync(tx, ctx.PropertyId, existingId, c).ConfigureAwait(false)
                    ?? throw new HccException(HccErrorCode.NOT_FOUND, "Guest profile not found.");
                VersionToken.EnsureMatches(g.Version, guestExpected!, "This guest profile");
                if (guestIds is not null) clean = await guestIds.ApplyAsync(tx, ctx.PropertyId, g.GuestId, clean, g.Draft, c).ConfigureAwait(false);
                clean = GuestIdService.CarryPartyIds(clean, g.Draft);
                if (req.Verified && GuestRules.PartyIdMissing(clean.Party) is { } missingId) throw HccException.Validation(missingId);
                verified = req.Verified || (g.Verified && !string.IsNullOrEmpty(clean.IdLast4) && !string.IsNullOrEmpty(clean.Address));
                await store.UpdateGuestAsync(tx, g.GuestId, guestExpected!, clean, verified, c).ConfigureAwait(false);
                if (guestIds is not null) await guestIds.ApplyPartyAsync(tx, ctx.PropertyId, g.GuestId, clean, c).ConfigureAwait(false);
                guestId = g.GuestId;
                created = false;
            }
            else
            {
                verified = req.Verified;
                guestId = await store.InsertGuestAsync(tx, ctx.PropertyId, clean, verified, "manual", UtcNow, c).ConfigureAwait(false);
                if (guestIds is not null) await guestIds.ApplyAsync(tx, ctx.PropertyId, guestId, clean, null, c).ConfigureAwait(false);
                if (guestIds is not null) await guestIds.ApplyPartyAsync(tx, ctx.PropertyId, guestId, clean, c).ConfigureAwait(false);
                created = true;
            }

            // Audit carries ids only — never name, phone or ID details.
            await tx.AuditAsync("SAVE_GUEST", Target("guest", guestId), $"guest {guestId} · profile {(created ? "created" : "updated")}{(verified ? " · verified" : "")}", c).ConfigureAwait(false);
            var version = await store.GuestVersionAsync(tx, guestId, c).ConfigureAwait(false);
            return new SaveGuestProfileResult(guestId, VersionToken.ToWire(version), verified, created);
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<CheckInResult>> CheckInAsync(CommandContext ctx, CheckInRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        if (req.ReservationId <= 0) throw HccException.Validation("Select a reservation.");
        var expected = VersionToken.Parse(req.ExpectedVersion);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, StaysPermissions.CheckIn, null, null, ct).ConfigureAwait(false);

        return await runner.RunAsync(ctx with { Operation = OpCheckIn }, req, async (tx, c) =>
        {
            var res = await store.LockReservationAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            VersionToken.EnsureMatches(res.Version, expected, "This reservation");
            var bd = await store.BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var guestId = await store.RegisteredGuestAsync(tx, res.ReservationId, c).ConfigureAwait(false);
            RoomRecord? room = null;
            var blocked = false;
            if (res.RoomId is { } roomId)
            {
                room = await store.LockRoomAsync(tx, ctx.PropertyId, roomId, c).ConfigureAwait(false);
                blocked = await store.RoomBlockedDuringAsync(tx, roomId, res.Arrival, res.Departure, c).ConfigureAwait(false);
            }

            StayRules.AssertCanCheckIn(new CheckInFacts(res.Status, res.Arrival, res.Departure, bd, guestId is not null,
                room?.Hk, blocked, room?.OccupyingStayId is not null, res.AllocationIntact));
            // DEC-193: every adult / senior in the registered party has their own ID on file (the photo is never required).
            var registered = await store.LockGuestAsync(tx, ctx.PropertyId, guestId!.Value, c).ConfigureAwait(false);
            if (GuestRules.PartyIdMissing(registered?.Draft.Party) is { } missing) throw HccException.Validation(missing);
            var deskPlan = desk is null ? null : await desk.PlanCheckInAsync(tx, ctx.PropertyId, res.ReservationId, guestId!.Value, res.Arrival, req, c).ConfigureAwait(false); // LF A3–A6

            var folioId = await folios.EnsureFolioAsync(tx, res.ReservationId, c).ConfigureAwait(false);
            await store.SetReservationStatusAsync(tx, res.ReservationId, res.Version, ReservationStatus.InHouse, c).ConfigureAwait(false);
            var (stayId, stayVersion) = await store.InsertStayAsync(tx, res, guestId!.Value, folioId, room!.RoomId, bd, ctx.PrincipalId, UtcNow, c).ConfigureAwait(false);
            if (desk is not null && deskPlan is not null) await desk.SaveCheckInAsync(tx, ctx.PropertyId, res.ReservationId, stayId, deskPlan, ctx.PrincipalId, UtcNow, c).ConfigureAwait(false);
            await tx.AuditAsync("CHECKIN", Target("stay", stayId),
                $"reservation {res.ReservationId} → room {room.RoomNo} · folio {folioId} · business date {StayDates.ToWire(bd)}", c).ConfigureAwait(false);
            return new CheckInResult(stayId, res.ReservationId, folioId, room.RoomId, room.RoomNo, StayDates.ToWire(bd), VersionToken.ToWire(stayVersion));
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<CheckoutStayResult>> CheckoutStayAsync(CommandContext ctx, CheckoutStayRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        if (req.StayId <= 0) throw HccException.Validation("Select a stay.");
        var expected = VersionToken.Parse(req.ExpectedVersion);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, StaysPermissions.CheckOut, null, null, ct).ConfigureAwait(false);

        return await runner.RunAsync(ctx with { Operation = OpCheckoutStay }, req, async (tx, c) =>
        {
            var stay = await store.LockStayAsync(tx, ctx.PropertyId, req.StayId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Stay not found.");
            StayRules.AssertCanCheckOut(stay.Status); // a second checkout (other key) → INVALID_TRANSITION
            VersionToken.EnsureMatches(stay.Version, expected, "This stay");
            var res = await store.LockReservationAsync(tx, ctx.PropertyId, stay.ReservationId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            var room = await store.LockRoomAsync(tx, ctx.PropertyId, stay.RoomId, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Room not found.");
            var bd = await store.BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);

            if (desk is not null && (req.Desk || req.LateCharge is not null)) await desk.EnsureLateDecisionAsync(tx, ctx, stay, req.LateCharge, req.LateReason, UtcNow, bd, c).ConfigureAwait(false); // LF A6: late check-out decision
            var check = new CheckoutFolioCheck(stay.FolioId, stay.ReservationId, stay.Arrival, stay.Departure, req.CompanyCreditApprovalId, req.PaperBill);
            // F8-INT: a split stay settles every folio (null = single folio: today's path, I1)
            var splitFolios = split is null ? null : await split.SettleSplitAsync(tx, check, req.CreditApprovalIds, c).ConfigureAwait(false);
            if (splitFolios is null) await folios.AssertCheckoutSettledAsync(tx, check, c).ConfigureAwait(false);
            // PAP FIX1 3: a split stay takes no paper number: refused before any folio is numbered (the transaction rolls back, nothing is settled or numbered)
            if (req.PaperBill && splitFolios is not null) throw Hcc.Domain.Invoices.PaperInvoiceRules.Refuse(HccErrorCode.INVALID_TRANSITION, Hcc.Domain.Invoices.PaperInvoiceRules.SplitV1, Hcc.Domain.Invoices.PaperInvoiceRules.SplitV1Text);

            var version = await store.CheckOutStayAsync(tx, stay.StayId, expected, bd, ctx.PrincipalId, UtcNow, c).ConfigureAwait(false);
            await store.SetReservationStatusAsync(tx, res.ReservationId, res.Version, ReservationStatus.Departed, c).ConfigureAwait(false);
            await store.SetRoomHkAsync(tx, room.RoomId, RoomHk.Dirty, c).ConfigureAwait(false);
            await tx.AuditAsync("CHECKOUT", Target("stay", stay.StayId),
                $"reservation {res.ReservationId} · departed; room {room.RoomNo} dirty · business date {StayDates.ToWire(bd)}", c).ConfigureAwait(false);
            var outboxId = await tx.PublishAsync(StaysEvents.StayDeparted, stay.StayId,
                new StayDepartedEvent(stay.StayId, res.ReservationId, ctx.PropertyId, room.RoomId, StayDates.ToWire(bd)), c).ConfigureAwait(false);
            // F8-INT: the folio invoices of a split stay in the same transaction, after Departed (FolioInvoiceSource needs a checked-out folio)
            var invoiceNos = splitFolios is null ? null : await split!.IssueFolioInvoicesAsync(tx, splitFolios, c).ConfigureAwait(false);
            // PAP FIX1 2: the stay is marked "needs a paper invoice" in the SAME transaction as the check-out, so the day close sees it whatever happens next
            if (req.PaperBill)
            {
                if (paper is null) throw new InvalidOperationException("Paper bills are not wired.");
                await paper.MarkNeededAsync(tx, ctx.PropertyId, stay.FolioId, bd, c).ConfigureAwait(false);
            }
            return new CheckoutStayResult(stay.StayId, res.ReservationId, room.RoomId, room.RoomNo, RoomHk.Dirty, StayDates.ToWire(bd), outboxId, VersionToken.ToWire(version), invoiceNos);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>LF A6: post (half-day) or waive the late check-out charge before CheckoutStay, so the folio can be settled first.</summary>
    public async Task<CommandResult<LateCheckoutChargeResult>> PostLateCheckoutChargeAsync(CommandContext ctx, LateCheckoutChargeRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        if (desk is null) throw new InvalidOperationException("Desk fields are not wired.");
        var expected = VersionToken.Parse(req.ExpectedVersion);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, StaysPermissions.CheckOut, null, null, ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpPostLateCheckoutCharge }, req, async (tx, c) =>
        {
            var stay = await store.LockStayAsync(tx, ctx.PropertyId, req.StayId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Stay not found.");
            StayRules.AssertCanCheckOut(stay.Status);
            VersionToken.EnsureMatches(stay.Version, expected, "This stay");
            var bd = await store.BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var (decision, amount) = await desk.PostLateAsync(tx, ctx, stay, (req.Charge ?? string.Empty).Trim(), req.Reason, UtcNow, bd, c).ConfigureAwait(false);
            return new LateCheckoutChargeResult(stay.StayId, decision, amount, VersionToken.ToWire(stay.Version));
        }, ct).ConfigureAwait(false);
    }

    /// <summary>LF A5: store or replace the Form C of an in-house stay.</summary>
    public async Task<CommandResult<LateCheckoutChargeResult>> SaveStayFormCAsync(CommandContext ctx, SaveStayFormCRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        if (desk is null) throw new InvalidOperationException("Desk fields are not wired.");
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, StaysPermissions.CheckIn, null, null, ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpSaveStayFormC }, req, async (tx, c) =>
        {
            var stay = await store.LockStayAsync(tx, ctx.PropertyId, req.StayId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Stay not found.");
            if (stay.Status != StayStatus.InHouse) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This stay is not in house.");
            var guestId = await store.RegisteredGuestAsync(tx, stay.ReservationId, c).ConfigureAwait(false) ?? throw HccException.Validation("Register the guest first.");
            await desk.SaveFormCAsync(tx, ctx.PropertyId, stay.StayId, stay.ReservationId, guestId, stay.Arrival, req.FormC, ctx.PrincipalId, UtcNow, c).ConfigureAwait(false);
            await tx.AuditAsync("STAY_FORM_C", Target("stay", stay.StayId), "Form C saved", c).ConfigureAwait(false); // never the visa or passport number
            return new LateCheckoutChargeResult(stay.StayId, "form-c", 0, VersionToken.ToWire(stay.Version));
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// DEC-193: on an edit of an existing profile the "ID missing for &lt;name&gt;" check waits until the stored member IDs are carried over
    /// (GuestIdService.CarryPartyIds): an edit that does not retype a member's number keeps it. New profiles are checked at once.
    /// </summary>
    private static IReadOnlyDictionary<string, string> DeferPartyIdCheck(IReadOnlyDictionary<string, string> errors, long? existingGuestId)
    {
        if (existingGuestId is null || !errors.TryGetValue("party", out var m) || !m.StartsWith("ID missing for ", StringComparison.Ordinal)) return errors;
        return errors.Where(e => e.Key != "party").ToDictionary(e => e.Key, e => e.Value);
    }

    internal static GuestDraft ToDraft(GuestDraftDto d) => new(d.Name, d.Phone, d.Email, d.Address, d.Nationality, d.IdType, d.IdLast4,
        d.Company, d.Gstin, d.Preferences, d.Notes, d.Party?.Select(p => new GuestPartyMember(p.Name, p.AgeBand, p.Relation, p.IdType, p.IdLast4, p.IdNumber)).ToList(), d.IdNumber, d.Dob);

    /// <summary>The hotel's calendar date now (IST, fixed +05:30) for the date-of-birth check.</summary>
    private DateOnly IstToday => DateOnly.FromDateTime(UtcNow.AddHours(5.5));

    private static string Target(string kind, long id) => kind + "-" + id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Guest reads with server-side field masks (RBAC §9; prototype <c>guestView</c>).</summary>
public sealed class StaysQueries(IAccessPolicy policy, IStaysReadStore reads)
{
    public async Task<GuestView> GetGuestAsync(int propertyId, int principalId, long guestId, CancellationToken ct = default)
    {
        await policy.RequireAsync(propertyId, principalId, StaysPermissions.GuestView, null, null, ct).ConfigureAwait(false);
        var g = await reads.GetGuestAsync(propertyId, guestId, ct).ConfigureAwait(false)
            ?? throw new HccException(HccErrorCode.NOT_FOUND, "Guest profile not found.");
        var idDetails = await policy.HasAsync(propertyId, principalId, StaysPermissions.GuestIdDetails, null, ct).ConfigureAwait(false);
        // Prototype guestAccess(): contact details follow the registration permission (cashier sees masked phone/email).
        var contact = await policy.HasAsync(propertyId, principalId, StaysPermissions.GuestRegister, null, ct).ConfigureAwait(false);
        return Mask(g, idDetails, contact);
    }

    /// <summary>GET /guests (W4-1): the property's profiles with the same masks as <see cref="GetGuestAsync"/>.</summary>
    public async Task<GuestListPage> ListGuestsAsync(int propertyId, int principalId, string? text, int page, int pageSize, CancellationToken ct = default)
    {
        await policy.RequireAsync(propertyId, principalId, StaysPermissions.GuestView, null, null, ct).ConfigureAwait(false);
        if (page < 1) throw HccException.Validation("page must be 1 or more.");
        if (pageSize is < 1 or > 500) throw HccException.Validation("pageSize must be between 1 and 500.");
        var t = text?.Trim();
        var (total, items) = await reads.ListGuestsAsync(propertyId, string.IsNullOrEmpty(t) ? null : t.Length > 100 ? t[..100] : t, page, pageSize, ct).ConfigureAwait(false);
        var idDetails = await policy.HasAsync(propertyId, principalId, StaysPermissions.GuestIdDetails, null, ct).ConfigureAwait(false);
        var contact = await policy.HasAsync(propertyId, principalId, StaysPermissions.GuestRegister, null, ct).ConfigureAwait(false);
        return new GuestListPage(total, page, pageSize, items.Select(g => Mask(g, idDetails, contact)).ToList());
    }

    // DEC-068: the view never carries the full number. ID-view holders see XXXX-XXXX-1234 and may call RevealGuestId (audited).

    public static GuestView Mask(GuestRecord g, bool idDetails, bool contact)
    {
        ArgumentNullException.ThrowIfNull(g);
        var d = g.Draft;
        return new GuestView(g.GuestId, d.Name ?? string.Empty,
            contact ? d.Phone ?? string.Empty : GuestRules.MaskPhone(d.Phone),
            contact ? d.Email : GuestRules.MaskEmail(d.Email),
            d.Address,
            d.Nationality ?? "Indian",
            idDetails ? d.IdType : GuestRules.Restricted,
            idDetails ? d.IdLast4 : GuestRules.Restricted,
            d.Company, d.Gstin,
            (d.Party ?? []).Select((p, i) => new GuestPartyDto(p.Name, p.AgeBand, p.Relation,
                idDetails ? p.IdType : GuestRules.Restricted, null, idDetails ? p.IdLast4 : GuestRules.Restricted,
                idDetails ? Domain.GuestIds.GuestIdRules.Mask(p.IdLast4) : GuestRules.Restricted, GuestRules.PartyIdRequired(p.AgeBand),
                g.PartyIdsOnFile?.Contains(i + 1) == true)).ToList(),
            g.Verified, !idDetails, VersionToken.ToWire(g.Version),
            idDetails ? Domain.GuestIds.GuestIdRules.Mask(d.IdLast4) : GuestRules.Restricted,
            g.IdOnFile, idDetails && g.IdOnFile, d.Preferences, d.Notes, g.Origin, contact ? d.Dob : null, g.LegacyGuestId);
    }
}

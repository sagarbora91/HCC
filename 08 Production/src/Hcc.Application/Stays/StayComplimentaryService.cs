using System.Globalization;
using Hcc.Application.Access;
using Hcc.Application.Billing;
using Hcc.Application.Closing;
using Hcc.Application.Commands;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Stays;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Domain.Stays;
using Hcc.Domain.Tax;
using Rules = Hcc.Domain.Stays.StayComplimentaryRules;

namespace Hcc.Application.Stays;

// SF3 compstay (DEC-266; owner 19 Dec 2026). "Make complimentary" / "Stop complimentary": a billing user asks, a Manager or the Owner approves (the PERM-APR-001 cell must allow, as lane B1's
// payment-type correction), with a written reason. The approval is the record (gst.stay_complimentary, append-only); the agreed rate is never changed. The open nights from the scope are re-posted
// in the same transaction: a reversal (kind correction, dated the business date) and ONE Rs 0 room line on folio A with a memo (set), or the reverse at the agreed rate with the night's GST slab and
// the cap cut (revoke). Nights on a closed business day are never touched. A caller who holds the approval right approves in the same step; anyone else files a 'stay-complimentary' approval that
// DecideApproval executes (this class is the ILfApprovalHandler). While a request is pending the stay posts at the normal rate. The words and codes are those of the prototype (comp-stay.ts).
/// <summary>MarkStayComplimentary, RevokeStayComplimentary and the decision of their 'stay-complimentary' approval.</summary>
public sealed class StayComplimentaryService(ICommandRunner runner, IAccessPolicy policy, IBillingStore billing, IStayComplimentaryStore store, ComplimentaryNightPosting posting,
    IGstRateResolver gst, TimeProvider clock, IGstChargeSnapshots? gstSnapshots = null, IBusinessDayGuard? days = null, Hcc.Application.Accounting.IAccountingDayHooks? dayHooks = null,
    Hcc.Application.Accounting.IYearLockGuard? years = null, ISplitFolioStore? split = null, Hcc.Application.Groups.ICompanyCreditGuard? credit = null) : ILfApprovalHandler
{
    public const string OpMark = "MarkStayComplimentary", OpRevoke = "RevokeStayComplimentary";

    public const string EventChanged = "StayComplimentaryChanged";

    public AdjustmentAction Action => AdjustmentAction.StayComplimentary;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    private static string Clip(string s) => s.Length <= 200 ? s : s[..200];

    /// <summary>Who may approve: only a full grant of PERM-APR-001 (Manager, Owner), asked with amount 0 so a Manager's discount limit does not apply (as lane B1's payment-type correction).</summary>
    private async Task<bool> ApprovesAsync(int propertyId, int principalId, CancellationToken ct)
    {
        try
        {
            await policy.RequireAsync(propertyId, principalId, BillingPermissions.ApprovalDecide, null, 0, ct).ConfigureAwait(false);
            return true;
        }
        catch (HccException e) when (e.Code is HccErrorCode.FORBIDDEN or HccErrorCode.APPROVAL_REQUIRED)
        {
            return false;
        }
    }

    /// <summary>What a change will do: the reservation, the direction, the first night, the nights it covers (open nights from there to departure) and their memo value.</summary>
    private sealed record Plan(CompReservationRow Res, FolioHeader Folio, string Direction, string Scope, string Reason, DateOnly From, DateOnly BusinessDate, IReadOnlyList<DateOnly> Nights, long MemoPaise);

    // ── Mark / revoke ──

    public Task<CommandResult<StayComplimentaryResult>> MarkAsync(CommandContext ctx, MarkStayComplimentaryRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        return ChangeAsync(ctx with { Operation = OpMark }, Rules.Set, req.ReservationId, req.Reason, req.Scope, ct);
    }

    public Task<CommandResult<StayComplimentaryResult>> RevokeAsync(CommandContext ctx, RevokeStayComplimentaryRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);
        return ChangeAsync(ctx with { Operation = OpRevoke }, Rules.Revoke, req.ReservationId, req.Reason, req.Scope, ct);
    }

    private async Task<CommandResult<StayComplimentaryResult>> ChangeAsync(CommandContext ctx, string direction, long reservationId, string? reasonRaw, string? scopeRaw, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.ChargePost, ct: ct).ConfigureAwait(false);
        // The decision right is a full PERM-APR-001 grant (Manager, Owner): holding it, the requester approves in the same step; Reception, Cashier and the rest only file the request.
        var approves = await ApprovesAsync(ctx.PropertyId, ctx.PrincipalId, ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx, new { reservationId, direction, reason = reasonRaw, scope = scopeRaw }, async (tx, c) =>
        {
            if (days is not null) await days.EnsureBusinessDayOpenAsync(tx, ctx.PropertyId, c).ConfigureAwait(false); // the current business day must be open
            var folioId = await billing.FolioIdForReservationAsync(tx, reservationId, c).ConfigureAwait(false) ?? await billing.EnsureFolioAsync(tx, reservationId, c).ConfigureAwait(false);
            var folio = await billing.LockFolioAsync(tx, folioId, c).ConfigureAwait(false);
            if (folio is null || folio.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            var plan = await PlanAsync(tx, ctx.PropertyId, folio, direction, scopeRaw, reasonRaw, null, true, c).ConfigureAwait(false);
            var now = Now;
            var amount = new Paise(Math.Max(1, plan.MemoPaise));
            var (approvalId, approvalVersion) = await billing.InsertApprovalAsync(tx, new NewApproval(ctx.PropertyId, AdjustmentAction.StayComplimentary, folio.FolioId, null, "folio", folio.FolioId,
                amount, folio.Version, null, null, plan.Reason, ctx.PrincipalId, now, now + ApprovalRules.TimeToLive), c).ConfigureAwait(false);
            await store.InsertRequestAsync(tx, approvalId, plan.Res.ReservationId, direction, plan.From, plan.Scope, c).ConfigureAwait(false);
            if (!approves)
            {
                await tx.AuditAsync("STAY_COMPLIMENTARY_REQUESTED", "reservation-" + N(plan.Res.ReservationId), $"{direction} from {plan.From:yyyy-MM-dd} · {plan.Nights.Count} night(s) · memo {new Paise(plan.MemoPaise)} · {plan.Reason}", c).ConfigureAwait(false);
                await tx.PublishAsync("ApprovalRequested", approvalId, new { approvalId, action = Rules.ActionCode, folioId = folio.FolioId, amountPaise = amount.Value }, c).ConfigureAwait(false);
                return new StayComplimentaryResult("PendingApproval", approvalId, null, plan.Nights.Count, plan.MemoPaise);
            }

            var applied = await ApplyAsync(tx, ctx.PropertyId, plan, approvalId, ctx.PrincipalId, now, ctx.PrincipalId, c).ConfigureAwait(false);
            // Same-step approval by the requester: the table forbids deciding one's own request (CK_approval_sod_decide), so decided_by stays empty and the change is recorded as executed by the
            // Manager / Owner (gst.stay_complimentary.approved_by = the caller; the audit line says so), as lane B1 does.
            await billing.UpdateApprovalAsync(tx, approvalId, approvalVersion, new ApprovalChange(ApprovalStatus.Executed, null, now, "Approved in the same step by the requester (Manager / Owner)", ctx.PrincipalId, now, applied.RecordId), c).ConfigureAwait(false);
            return new StayComplimentaryResult("Applied", approvalId, applied.RecordId, applied.Nights, applied.MemoPaise);
        }, ct).ConfigureAwait(false);
    }

    // ── Decision of a pending approval (DecideApproval → ILfApprovalHandler) ──

    public async Task<ApprovalResult> DecideAsync(ICommandTransaction tx, Caller caller, ApprovalRow peek, bool approve, string reason, string expectedVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(peek);
        var f = await billing.LockFolioAsync(tx, peek.FolioId!.Value, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
        var a = (await billing.LockApprovalAsync(tx, peek.ApprovalId, ct).ConfigureAwait(false))!;
        BillingService.EnsureVersion(a.Version, expectedVersion, "The approval request");
        var now = Now;
        var expired = ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now);
        if (a.Status != ApprovalStatus.Pending) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This request is no longer pending.");
        if (a.RequestedBy == caller.PrincipalId) throw new HccException(HccErrorCode.FORBIDDEN, "You cannot decide your own request (PERM-SOD-001).");
        // A full PERM-APR-001 grant only: a request-only grant or a denial does not decide
        if (!await ApprovesAsync(caller.PropertyId, caller.PrincipalId, ct).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.FORBIDDEN, Rules.Approver, Rules.ApproverText);
        if (!approve || expired)
        {
            if (approve) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This request expired (24 hours). Dismiss it and request again.");
            var status = expired ? ApprovalStatus.Expired : ApprovalStatus.Rejected;
            var v = await billing.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, new ApprovalChange(status, caller.PrincipalId, now, reason, null, null, null), ct).ConfigureAwait(false);
            await tx.AuditAsync("APPROVAL_DECIDED", "approval-" + N(a.ApprovalId), $"stay-complimentary · {status}" + (reason.Length > 0 ? " · " + reason : ""), ct).ConfigureAwait(false);
            return new ApprovalResult(a.ApprovalId, Rules.ActionCode, status.ToString(), a.Amount.Value, v, null, f.Version, null);
        }

        var req = await store.RequestAsync(tx, a.ApprovalId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "The complimentary request is missing.");
        var plan = await PlanAsync(tx, caller.PropertyId, f, req.Direction, req.Scope, a.Reason, a.ApprovalId, false, ct).ConfigureAwait(false); // every rule again
        var applied = await ApplyAsync(tx, caller.PropertyId, plan, a.ApprovalId, a.RequestedBy, a.ExpiresUtc - ApprovalRules.TimeToLive, caller.PrincipalId, ct).ConfigureAwait(false);
        var newVersion = await billing.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, new ApprovalChange(ApprovalStatus.Executed, caller.PrincipalId, now, reason, caller.PrincipalId, now, applied.RecordId), ct).ConfigureAwait(false);
        await tx.AuditAsync("APPROVAL_DECIDED", "approval-" + N(a.ApprovalId), $"stay-complimentary · approved · {req.Direction} · {applied.Nights} night(s)", ct).ConfigureAwait(false);
        await tx.PublishAsync("ApprovalDecided", a.ApprovalId, new { approvalId = a.ApprovalId, action = Rules.ActionCode, status = "Executed", folioId = f.FolioId }, ct).ConfigureAwait(false);
        var fv = (await billing.LockFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false))!.Version;
        return new ApprovalResult(a.ApprovalId, Rules.ActionCode, nameof(ApprovalStatus.Executed), a.Amount.Value, newVersion, applied.RecordId, fv, null);
    }

    // ── The plan: every rule of a change; runs at the request and again at the approval ──

    private async Task<Plan> PlanAsync(ICommandTransaction tx, int propertyId, FolioHeader folio, string direction, string? scopeRaw, string? reasonRaw, long? exceptApprovalId, bool request, CancellationToken c)
    {
        var reason = Rules.CleanReason(reasonRaw);
        var scope = Rules.CleanScope(scopeRaw);
        var res = await store.ReservationAsync(tx, propertyId, folio.ReservationId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
        if (res.Status is not ("Confirmed" or "InHouse")) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Status, Rules.StatusText);
        var inHouse = res.Status == "InHouse";
        var records = await store.RecordsAsync(tx, res.ReservationId, c).ConfigureAwait(false);
        var free = records.Count > 0 && records[^1].Kind == Rules.Set;
        if (direction == Rules.Set && free) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Already, Rules.AlreadyText);
        if (direction == Rules.Revoke && !free) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NotMarked, Rules.NotMarkedText);
        var now = Now;
        var approvals = await billing.ApprovalsForFolioAsync(tx, folio.FolioId, c).ConfigureAwait(false);
        if (request && approvals.Any(a => a.Action == AdjustmentAction.StayComplimentary && a.ApprovalId != exceptApprovalId && a.Status == ApprovalStatus.Pending
                && !ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now)))
            throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Pending, Rules.PendingText);
        if (await store.AnyFolioInvoicedAsync(tx, res.ReservationId, c).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Invoiced, Rules.InvoicedText);
        // The change is booked on the business date (the reversals): it must not sit in a locked accounting day / GST month / financial year.
        var bd = folio.BusinessDate;
        if (dayHooks is not null && await dayHooks.IsLockedAsync(tx, propertyId, bd, c).ConfigureAwait(false))
            throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.LockedPeriod, Rules.LockedPeriodText(bd, "accounting day or GST month"));
        if (years is not null && await years.LockedFyAsync(tx, propertyId, bd, c).ConfigureAwait(false) is { } fy)
            throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.LockedPeriod, Rules.LockedPeriodText(bd, "financial year " + fy));

        bool Closed(DateOnly d) => d < bd;
        var from = Rules.EffectiveFrom(inHouse, scope, bd, res.Arrival, res.Departure, Closed);
        // the nights this change covers: from the first night to departure, never a night before the business date
        var nights = new List<DateOnly>();
        for (var d = from < bd ? bd : from; d < res.Departure; d = d.AddDays(1)) if (d >= res.Arrival) nights.Add(d);
        if (inHouse && nights.Count == 0) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NoNights, Rules.NoNightsText);

        long memo;
        if (direction == Rules.Set)
        {
            // posted nights re-post at their posted value; the nights not posted yet are valued at the booked rate
            var posted = await PostedNightsAsync(tx, res.ReservationId, c).ConfigureAwait(false);
            var rate = res.RatePaise ?? 0;
            memo = nights.Sum(d => posted.TryGetValue(d, out var p) ? p.Total : rate);
        }
        else
        {
            var comp = await CompNightsAsync(tx, res.ReservationId, c).ConfigureAwait(false);
            memo = nights.Sum(d => comp.TryGetValue(d, out var m) ? m.Memo : 0);
        }

        return new Plan(res, folio, direction, scope, reason, from < bd ? bd : from, bd, nights, memo);
    }

    // ── Apply ──

    private sealed record Applied(long RecordId, int Nights, long MemoPaise);

    /// <summary>One live room night of the reservation across its folios: the line (the cap line of a pair), the folio it is on, its rest line (the guest's share of a capped night) and the night's value.</summary>
    private sealed record PostedNight(PostedLine Line, long FolioId, PostedLine? Rest, long RestFolioId, long Total);

    private async Task<IReadOnlyDictionary<DateOnly, PostedNight>> PostedNightsAsync(ICommandTransaction tx, long reservationId, CancellationToken c)
    {
        var folioIds = await billing.FolioIdsForReservationAsync(tx, reservationId, c).ConfigureAwait(false);
        var all = new List<(PostedLine Line, long Folio)>();
        foreach (var fid in folioIds) foreach (var l in await billing.LinesAsync(tx, fid, c).ConfigureAwait(false)) all.Add((l, fid));
        var reversed = all.Where(x => x.Line.ReversesChargeId is not null).Select(x => x.Line.ReversesChargeId!.Value).ToHashSet();
        var result = new Dictionary<DateOnly, PostedNight>();
        foreach (var (l, fid) in all.Where(x => x.Line.Kind == ChargeKind.Room && x.Line.ReversesChargeId is null && x.Line.NightRestOfChargeId is null && !reversed.Contains(x.Line.ChargeId)).OrderBy(x => x.Line.ChargeId))
        {
            var rest = all.FirstOrDefault(r => r.Line.NightRestOfChargeId == l.ChargeId && !reversed.Contains(r.Line.ChargeId));
            var restLine = rest.Line;
            result[l.ServiceDate] = new PostedNight(l, fid, restLine, rest.Line is null ? 0 : rest.Folio, l.Amount.Value + (restLine?.Amount.Value ?? 0));
        }
        return result;
    }

    /// <summary>The live complimentary nights (a Rs 0 room line with a memo row) by date.</summary>
    private async Task<IReadOnlyDictionary<DateOnly, (PostedLine Line, long Folio, long Memo)>> CompNightsAsync(ICommandTransaction tx, long reservationId, CancellationToken c)
    {
        var folioIds = await billing.FolioIdsForReservationAsync(tx, reservationId, c).ConfigureAwait(false);
        var memos = await store.MemosAsync(tx, folioIds, c).ConfigureAwait(false);
        var result = new Dictionary<DateOnly, (PostedLine, long, long)>();
        foreach (var fid in folioIds)
        {
            var lines = await billing.LinesAsync(tx, fid, c).ConfigureAwait(false);
            var reversed = lines.Where(x => x.ReversesChargeId is not null).Select(x => x.ReversesChargeId!.Value).ToHashSet();
            foreach (var l in lines.Where(x => x.Kind == ChargeKind.Room && x.ReversesChargeId is null && !reversed.Contains(x.ChargeId) && memos.ContainsKey(x.ChargeId)))
                result[l.ServiceDate] = (l, fid, memos[l.ChargeId]);
        }
        return result;
    }

    private async Task<Applied> ApplyAsync(ICommandTransaction tx, int propertyId, Plan p, long approvalId, int requestedBy, DateTime requestedUtc, int approvedBy, CancellationToken c)
    {
        var now = Now;
        // D7 (fix round 9, audit A): the company folio's exposure BEFORE the revoke record exists. Taken after the insert, "before" already counted the nights as charged (the record decides which nights are free), so
        // before = after and a revoke could take a company over its limit without a refusal. A set (making a stay free) can only lower the exposure and needs no watch.
        // Lock order: the stay, then EVERY company that carries it in company-id order, before d7 and the watches lock their own ones again (audit N4)
        if (p.Direction != Rules.Set && credit is not null)
        {
            if (split is not null) await split.LockStayAsync(tx, propertyId, p.Res.ReservationId, c).ConfigureAwait(false);
            foreach (var b in await credit.BilledAsync(tx, propertyId, p.Res.ReservationId, c).ConfigureAwait(false))
                await credit.LockAsync(tx, propertyId, b.CompanyId, c).ConfigureAwait(false);
        }

        var d7 = p.Direction == Rules.Set ? null : await CompanyFolioPostingGuard.BeforeAsync(split, tx, propertyId, p.Res.ReservationId, c).ConfigureAwait(false);
        // The same for every other company that carries the stay (its own company, the company of a group master it is a member of): taken ahead of the record. The company folios stay with d7.
        var watches = p.Direction != Rules.Set && credit is not null
            ? await Hcc.Application.Groups.CompanyCreditCheck.WatchAsync(credit, tx, propertyId, p.Res.ReservationId, d7?.Select(w => w.CompanyId).ToList(), c).ConfigureAwait(false)
            : [];

        var recordId = await store.InsertRecordAsync(tx, new NewCompRecord(propertyId, p.Res.StayId, p.Res.ReservationId, p.Direction, p.From, p.Reason, requestedBy, approvedBy, requestedUtc, now, approvalId,
            p.Direction == Rules.Set ? p.MemoPaise : null), c).ConfigureAwait(false);
        var touched = new HashSet<long>();
        var changed = 0;
        long memoTotal = 0;
        if (p.Direction == Rules.Set)
        {
            var posted = await PostedNightsAsync(tx, p.Res.ReservationId, c).ConfigureAwait(false);
            foreach (var night in p.Nights)
            {
                if (!posted.TryGetValue(night, out var n) || n.Line.Amount.Value <= 0) continue; // not posted yet: the night posts at 0 when its day closes (the posting seam)
                await ReverseAsync(tx, n.Line, n.FolioId, p.BusinessDate, approvalId, requestedBy, now, touched, c).ConfigureAwait(false);
                if (n.Rest is { } rest) await ReverseAsync(tx, rest, n.RestFolioId, p.BusinessDate, approvalId, requestedBy, now, touched, c).ConfigureAwait(false);
                var (chargeId, folioId) = await posting.PostAsync(tx, propertyId, p.Res.ReservationId, night, new Paise(n.Total), recordId, approvalId, requestedBy, now, c).ConfigureAwait(false);
                touched.Add(folioId);
                await tx.PublishAsync("ChargePosted", folioId, new { folioId, chargeId, kind = "room", serviceDate = night, amountPaise = 0L, taxPaise = 0L }, c).ConfigureAwait(false);
                memoTotal += n.Total;
                changed++;
            }
        }
        else
        {
            var comp = await CompNightsAsync(tx, p.Res.ReservationId, c).ConfigureAwait(false);
            var capNow = split is null ? null : await split.NightCapAsync(tx, p.Res.ReservationId, c).ConfigureAwait(false);
            var primary = await billing.FolioIdForReservationAsync(tx, p.Res.ReservationId, c).ConfigureAwait(false) ?? 0;
            foreach (var night in p.Nights)
            {
                if (!comp.TryGetValue(night, out var n)) continue;
                await ReverseAsync(tx, n.Line, n.Folio, p.BusinessDate, approvalId, requestedBy, now, touched, c).ConfigureAwait(false);
                var rate = new Paise(n.Memo);
                var g = await gst.RoomNightAsync(tx, propertyId, night, rate, c).ConfigureAwait(false);
                var cut = SplitFolioRules.CutNight(rate.Value, capNow?.CapPaise, g.Bps, (a, b) => GstMath.LineTax(new Paise(a), b).Value);
                if (cut is { } cn && capNow is { } cap)
                {
                    var capLine = new NewCharge(cap.CapFolioId, ChargeKind.Room, night, FolioStatement.RoomNightLabel(night) + " · company share", new Paise(cn.CapAmount), g.Bps, GstMath.LineTax(new Paise(cn.CapAmount), g.Bps), null, approvalId, requestedBy, now, ExplicitFolio: true);
                    var capId = await billing.InsertChargeAsync(tx, capLine, c).ConfigureAwait(false);
                    await SnapshotAsync(tx, capId, g, capLine.Tax, c).ConfigureAwait(false);
                    var restLine = new NewCharge(cap.PrimaryFolioId, ChargeKind.Room, night, FolioStatement.RoomNightLabel(night) + " · guest share", new Paise(cn.Remainder), g.Bps, GstMath.LineTax(new Paise(cn.Remainder), g.Bps), null, approvalId, requestedBy, now,
                        ExplicitFolio: true, NightRestOfChargeId: capId);
                    var restId = await billing.InsertChargeAsync(tx, restLine, c).ConfigureAwait(false);
                    await SnapshotAsync(tx, restId, g, restLine.Tax, c).ConfigureAwait(false);
                    touched.Add(cap.CapFolioId);
                    touched.Add(cap.PrimaryFolioId);
                    await tx.PublishAsync("ChargePosted", cap.CapFolioId, new { folioId = cap.CapFolioId, chargeId = capId, kind = "room", serviceDate = night, amountPaise = capLine.Amount.Value, taxPaise = capLine.Tax.Value }, c).ConfigureAwait(false);
                    await tx.PublishAsync("ChargePosted", cap.PrimaryFolioId, new { folioId = cap.PrimaryFolioId, chargeId = restId, kind = "room", serviceDate = night, amountPaise = restLine.Amount.Value, taxPaise = restLine.Tax.Value }, c).ConfigureAwait(false);
                }
                else
                {
                    var line = new NewCharge(primary, ChargeKind.Room, night, FolioStatement.RoomNightLabel(night), rate, g.Bps, GstMath.LineTax(rate, g.Bps), null, approvalId, requestedBy, now);
                    var id = await billing.InsertChargeAsync(tx, line, c).ConfigureAwait(false);
                    await SnapshotAsync(tx, id, g, line.Tax, c).ConfigureAwait(false);
                    touched.Add(primary);
                    await tx.PublishAsync("ChargePosted", primary, new { folioId = primary, chargeId = id, kind = "room", serviceDate = night, amountPaise = line.Amount.Value, taxPaise = line.Tax.Value }, c).ConfigureAwait(false);
                }
                memoTotal += n.Memo;
                changed++;
            }
            await CompanyFolioPostingGuard.AfterAsync(split, tx, propertyId, d7, c).ConfigureAwait(false); // D7: revoking onto a company folio over its limit is refused, no override
            if (watches.Count > 0) await Hcc.Application.Groups.CompanyCreditCheck.EnsureWatchedAsync(credit!, tx, watches, "booking", c).ConfigureAwait(false); // refused only when the revoke raises a company's exposure beyond its limit
        }

        foreach (var fid in touched) await billing.TouchFolioAsync(tx, fid, c).ConfigureAwait(false);
        await billing.TouchFolioAsync(tx, p.Folio.FolioId, c).ConfigureAwait(false); // the approval is bound to the folio version: any change invalidates the others (DEC-041)
        await tx.AuditAsync("STAY_COMPLIMENTARY", "reservation-" + N(p.Res.ReservationId),
            $"{p.Direction} from {p.From:yyyy-MM-dd} ({p.Scope}) · {changed} posted night(s) changed · memo {new Paise(p.Direction == Rules.Set ? p.MemoPaise : memoTotal)} · requested by {requestedBy}, approved by {approvedBy} · approval {N(approvalId)} · {p.Reason}", c).ConfigureAwait(false);
        await tx.PublishAsync(EventChanged, p.Res.ReservationId, new { reservationId = p.Res.ReservationId, recordId, direction = p.Direction, from = p.From, nights = changed, memoPaise = memoTotal, approvalId }, c).ConfigureAwait(false);
        return new Applied(recordId, p.Direction == Rules.Set ? p.Nights.Count : changed, p.Direction == Rules.Set ? p.MemoPaise : memoTotal);
    }

    private async Task ReverseAsync(ICommandTransaction tx, PostedLine original, long folioId, DateOnly businessDate, long approvalId, int by, DateTime now, ISet<long> touched, CancellationToken c)
    {
        var reversal = new NewCharge(folioId, ChargeKind.Correction, businessDate, Clip("Reversal · complimentary stay · " + original.Label), -original.Amount, original.TaxBps, -original.Tax, original.ChargeId, approvalId, by, now, ExplicitFolio: true);
        var reversalId = await billing.InsertChargeAsync(tx, reversal, c).ConfigureAwait(false);
        if (gstSnapshots is not null)
        {
            var o = await gstSnapshots.FindAsync(tx, original.ChargeId, c).ConfigureAwait(false);
            var s = GstMath.Split(reversal.Tax);
            await gstSnapshots.RecordAsync(tx, new GstChargeSnapshot(reversalId, o?.Category ?? GstCategory.Room, original.TaxBps, o?.Itc ?? false, reversal.Tax, s.Cgst, s.Sgst, "Reversal of charge " + N(original.ChargeId)), c).ConfigureAwait(false);
        }
        touched.Add(folioId);
        await tx.PublishAsync("ChargePosted", folioId, new { folioId, chargeId = reversalId, kind = "correction", serviceDate = businessDate, amountPaise = reversal.Amount.Value, taxPaise = reversal.Tax.Value }, c).ConfigureAwait(false);
    }

    private async Task SnapshotAsync(ICommandTransaction tx, long chargeId, GstRate g, Paise tax, CancellationToken c)
    {
        if (gstSnapshots is null) return;
        var s = GstMath.Split(tax);
        await gstSnapshots.RecordAsync(tx, new GstChargeSnapshot(chargeId, g.Category, g.Bps, g.Itc, tax, s.Cgst, s.Sgst, g.Rule), c).ConfigureAwait(false);
    }
}

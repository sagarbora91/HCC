using System.Globalization;
using Hcc.Application.Access;
using Hcc.Application.Commands;
using Hcc.Application.MoneyMasters;
using Hcc.Application.Payments;
using Hcc.Contracts.MoneyMasters;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.MoneyMasters;
using Hcc.Domain.Money;
using Hcc.Domain.Payments;
using Rules = Hcc.Domain.Billing.PaymentTypeCorrectionRules;

namespace Hcc.Application.Billing;

/// <summary>One approved correction (bill.receipt_method_change, 4972).</summary>
public sealed record NewReceiptMethodChange(int PropertyId, long ReceiptId, long FolioId, ReceiptKind Kind, string FromMethod, string ToMethod, Paise Amount, DateOnly ReceiptDate, DateOnly BusinessDate,
    string Reason, string? Reference, long ApprovalId, int RequestedBy, int ApprovedBy, DateTime RequestedUtc, DateTime ApprovedUtc, bool FromCash, bool ToCash, int? TillId, long? ShiftId, long? MovementId);

/// <summary>What a pending 'payment-type' approval will do (bill.receipt_method_change_request).</summary>
public sealed record ReceiptMethodChangeRequestRow(string ToMethod, string? Reference, int? TillId);

/// <summary>SF3-B1 store port (SqlReceiptMethodChangeStore): the append-only correction records and the request that waits for its approval.</summary>
public interface IReceiptMethodChangeStore
{
    /// <summary>The method the receipt reads as now: the <c>to</c> of its latest correction, else null (then its own method counts).</summary>
    Task<string?> CurrentMethodAsync(ICommandTransaction tx, long receiptId, CancellationToken ct);

    /// <summary>Refund receipts already paid against the receipt (kind 'refund', refund_of = receipt).</summary>
    /// <summary>The till that took the receipt (pay.receipt.till_id; null for a receipt of a non-cash method).</summary>
    Task<int?> ReceiptTillAsync(ICommandTransaction tx, long receiptId, CancellationToken ct);

    /// <summary>The folio of a receipt read WITHOUT a lock, so the caller can take the folio lock first (refund execution locks folio, approval, receipt in that order).</summary>
    Task<long?> ReceiptFolioAsync(ICommandTransaction tx, long receiptId, CancellationToken ct);

    Task<long> RefundedAsync(ICommandTransaction tx, long receiptId, CancellationToken ct);

    Task InsertRequestAsync(ICommandTransaction tx, long approvalId, string toMethod, string? reference, int? tillId, CancellationToken ct);

    Task<ReceiptMethodChangeRequestRow?> RequestAsync(ICommandTransaction tx, long approvalId, CancellationToken ct);

    Task<long> InsertChangeAsync(ICommandTransaction tx, NewReceiptMethodChange change, CancellationToken ct);
}

// SF3-B1 · "Correct payment type" (owner 2 Dec 2026, RPQ-3; DEC-312..314 proposed). The receipt row is never edited; the change is one append-only record. Reasons and words: PaymentTypeCorrectionRules
// (same as the prototype). A caller who holds PERM-APR-001 (Manager, Owner) approves in the same step; anyone else files a 'payment-type' approval that a Manager or the Owner decides through
// DecideApproval (this class is the ILfApprovalHandler). The books follow on the business date of the approval: the cash leg(s) are signed pay.cash_movement rows of the open shift, the
// accounting projection books one Journal (Dr new method · Cr old method) from the ReceiptMethodChanged event, and pay.receipt_books gives every method-by-day report the signed pair.
/// <summary>CorrectPaymentType and the decision of its 'payment-type' approval.</summary>
public sealed class PaymentTypeCorrectionService(ICommandRunner runner, IAccessPolicy policy, IBillingStore billing, IReceiptMethodChangeStore changes, TimeProvider clock,
    IPaymentMethodSource? methods = null, ISplitFolioStore? split = null, Closing.IBusinessDayGuard? days = null, Accounting.IAccountingDayHooks? dayHooks = null,
    Accounting.IYearLockGuard? years = null, Accounting.CashGuardService? cashGuard = null, Invoices.IPaperReentryStore? paper = null) : ILfApprovalHandler
{
    public const string Op = "CorrectPaymentType";

    public AdjustmentAction Action => AdjustmentAction.PaymentType;

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>Who may approve: only a full grant of PERM-APR-001 (Manager, Owner), as the prototype's 'approve' permission. A request-only grant or a denial does not; a limit on the grant (the Manager's Rs 1,000 for
    /// discounts) does not apply to a payment type, so it is asked with amount 0 (audit finding 2).</summary>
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

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    private sealed record Plan(PostedReceipt Receipt, long FolioId, string From, string To, TenderMethod ToRow, bool FromCash, bool ToCash, string Reason, string? Reference, int? TillId);

    /// <summary>Every rule of a correction; runs at the request and again at the approval (the stay may have changed since).</summary>
    private async Task<Plan> PlanAsync(ICommandTransaction tx, int propertyId, FolioHeader folio, PostedReceipt receipt, string? tender, string? reasonRaw, string? reference, int? tillId,
        long? exceptApprovalId, bool request, CancellationToken ct)
    {
        // PAP FIX1 S2: a receipt written on paper keeps the type written on the paper (no drawer leg can be made for cash the drawer never held)
        if (paper is not null && await paper.IsPaperReceiptAsync(tx, receipt.ReceiptId, ct).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Hcc.Domain.Invoices.PaperReentryRules.ReceiptCorrect, Hcc.Domain.Invoices.PaperReentryRules.ReceiptCorrectText);
        if (!Rules.HasPaymentType(receipt.Kind)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NotPayment, Rules.NotPaymentText);
        var reason = Rules.CleanReason(reasonRaw);
        var list = methods is null ? null : await methods.MethodsAsync(tx, propertyId, ct).ConfigureAwait(false);
        var row = PaymentMethodBook.Find(PaymentMethodBook.Effective(list), tender);
        if (row is null || !row.Active || !row.UsableAt(MoneyMasterValues.FrontDesk)) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.MethodUnknown, Rules.MethodUnknownText);
        var from = await changes.CurrentMethodAsync(tx, receipt.ReceiptId, ct).ConfigureAwait(false) ?? receipt.Tender;
        if (PaymentMethodBook.SameRow(list, from, row.Name)) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.SameMethod, Rules.SameMethodText(from));
        var reference2 = string.IsNullOrWhiteSpace(reference) ? null : BillingText.Optional(reference, 120);
        if (row.NeedsReference && reference2 is null) throw HccException.Validation(Rules.ReferenceText);
        var approvals = await billing.ApprovalsForFolioAsync(tx, folio.FolioId, ct).ConfigureAwait(false);
        var now = Now;
        if (await changes.RefundedAsync(tx, receipt.ReceiptId, ct).ConfigureAwait(false) > 0
            || approvals.Any(a => a.Action == AdjustmentAction.Refund && a.TargetId == receipt.ReceiptId && a.ApprovalId != exceptApprovalId && ApprovalRules.IsOutstanding(a.Status, a.Action, a.ExpiresUtc, now)))
            throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.HasRefund, Rules.HasRefundText);
        // the receipt's day and the approval day (the books date) must not be in a locked accounting day / GST month / financial year
        foreach (var d in new[] { receipt.BusinessDate, folio.BusinessDate }.Distinct())
        {
            if (dayHooks is not null && await dayHooks.IsLockedAsync(tx, propertyId, d, ct).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.LockedPeriod, Rules.LockedPeriodText(d, "accounting day or GST month", d != receipt.BusinessDate));
            if (years is not null && await years.LockedFyAsync(tx, propertyId, d, ct).ConfigureAwait(false) is { } fy) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.LockedPeriod, Rules.LockedPeriodText(d, "financial year " + fy, d != receipt.BusinessDate));
        }

        var fromCash = PaymentMethodBook.SettlesToTill(list, from);
        var toCash = row.SettlesToTill;
        if (toCash && split is not null)
        {
            var stay = await split.LockStayAsync(tx, propertyId, folio.ReservationId, ct).ConfigureAwait(false);
            if (stay?.Snapshot.Folios.FirstOrDefault(x => x.FolioId == folio.FolioId) is { PayerKind: "company" })
                throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.CompanyFolio, Rules.CompanyFolioText);
        }

        if (request && approvals.Any(a => a.Action == AdjustmentAction.PaymentType && a.TargetId == receipt.ReceiptId && a.Status == ApprovalStatus.Pending && !ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now)))
            throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Pending, Rules.PendingText);
        if (tillId is null && fromCash && !toCash) tillId = await changes.ReceiptTillAsync(tx, receipt.ReceiptId, ct).ConfigureAwait(false); // the drawer that took the cash gives it up
        if (request && fromCash != toCash)
        {
            // A drawer leg needs a till with an open shift. Refused at the request too, so that no request can sit pending that nobody can approve (audit finding 3); checked again at the approval (ApplyAsync).
            var legTill = tillId ?? throw HccException.Validation(Rules.TillText);
            await CashDesk.RequireOpenShiftAsync(billing, tx, propertyId, legTill, folio.BusinessDate, ct).ConfigureAwait(false);
        }
        return new Plan(receipt, folio.FolioId, from, row.Name, row, fromCash, toCash, reason, reference2, tillId);
    }

    /// <summary>Writes the record, the signed cash movement of a drawer leg and the accounting event. The folio is not touched: nothing on it changes.</summary>
    private async Task<long> ApplyAsync(ICommandTransaction tx, int propertyId, FolioHeader folio, Plan p, long approvalId, int requestedBy, DateTime requestedUtc, int approvedBy, CancellationToken ct)
    {
        var now = Now;
        int? tillId = null;
        long? shiftId = null, movementId = null;
        if (p.FromCash || p.ToCash)
        {
            if (p.FromCash && p.ToCash) { /* two drawer methods settle in the same cash: nothing moves in the drawer */ }
            else
            {
                tillId = p.TillId ?? throw HccException.Validation(Rules.TillText);
                var shift = await CashDesk.RequireOpenShiftAsync(billing, tx, propertyId, tillId.Value, folio.BusinessDate, ct).ConfigureAwait(false);
                (tillId, shiftId) = (shift.TillId, shift.ShiftId);
                if (p.ToCash && cashGuard is not null)
                    await cashGuard.EnsureReceiptAsync(tx, propertyId, new Accounting.CashParty(Accounting.CashParty.Folio, folio.FolioId), p.Receipt.Amount.Value, folio.BusinessDate,
                        $"the guest (folio {N(folio.FolioId)})", ct).ConfigureAwait(false);
            }
        }

        if (shiftId is { } sid)
        {
            // one signed movement of the open shift (kind payment / deposit, as the receipt's own): minus when the drawer loses the cash, plus when it gains it
            var signed = p.FromCash ? -p.Receipt.Amount : p.Receipt.Amount;
            movementId = await billing.InsertMovementAsync(tx, new NewMovement(sid, tillId!.Value, folio.BusinessDate, p.Receipt.Kind == ReceiptKind.Deposit ? CashMovementKind.Deposit : CashMovementKind.Payment,
                "receipt-method", approvalId, signed, $"Payment type corrected · {p.From} to {p.To} · receipt {N(p.Receipt.ReceiptId)}", BillingService.Clip(p.Reason, 120), approvedBy, now), ct).ConfigureAwait(false);
        }

        var bothCash = p.FromCash && p.ToCash;
        var changeId = await changes.InsertChangeAsync(tx, new NewReceiptMethodChange(propertyId, p.Receipt.ReceiptId, folio.FolioId, p.Receipt.Kind, p.From, p.To, p.Receipt.Amount, p.Receipt.BusinessDate, folio.BusinessDate,
            p.Reason, p.Reference, approvalId, requestedBy, approvedBy, requestedUtc, now, !bothCash && p.FromCash, !bothCash && p.ToCash, tillId, shiftId, movementId), ct).ConfigureAwait(false);

        await tx.AuditAsync("RECEIPT_METHOD_CORRECTED", "receipt-" + N(p.Receipt.ReceiptId),
            $"{FolioTotals.KindCode(p.Receipt.Kind)} · {p.Receipt.Amount} · {p.From} → {p.To} · approval {N(approvalId)} · requested by {requestedBy}, approved by {approvedBy} · {p.Reason}", ct).ConfigureAwait(false);
        await tx.PublishAsync("ReceiptMethodChanged", folio.FolioId, new
        {
            folioId = folio.FolioId, receiptId = p.Receipt.ReceiptId, changeId, kind = FolioTotals.KindCode(p.Receipt.Kind), from = p.From, to = p.To,
            amountPaise = p.Receipt.Amount.Value, businessDate = folio.BusinessDate,
        }, ct).ConfigureAwait(false);
        return changeId;
    }

    public async Task<CommandResult<CorrectPaymentTypeResult>> CorrectAsync(CommandContext ctx, CorrectPaymentTypeRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.PaymentRecord, AccessScopes.Any, ct: ct).ConfigureAwait(false);
        // The decision right is a full PERM-APR-001 grant (Manager, Owner): holding it, the requester approves in the same step; Reception, Cashier, a request-only role and the rest only file the request.
        var approves = await ApprovesAsync(ctx.PropertyId, ctx.PrincipalId, ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = Op }, req, async (tx, c) =>
        {
            if (days is not null) await days.EnsureBusinessDayOpenAsync(tx, ctx.PropertyId, c).ConfigureAwait(false); // the current business day must be open (the prototype's open())
            // Lock order as refund execution: the folio, then (the approval, then) the receipt (audit note 7: the two cannot deadlock).
            var folioId = await changes.ReceiptFolioAsync(tx, req.ReceiptId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Select the receipt whose payment type is wrong.");
            var folio = await billing.LockFolioAsync(tx, folioId, c).ConfigureAwait(false);
            if (folio is null || folio.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Select the receipt whose payment type is wrong.");
            var lockedReceipt = await billing.LockReceiptAsync(tx, req.ReceiptId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Select the receipt whose payment type is wrong.");
            var plan = await PlanAsync(tx, ctx.PropertyId, folio, lockedReceipt.Receipt, req.Tender, req.Reason, req.Reference, req.TillId, null, true, c).ConfigureAwait(false);
            var now = Now;
            var (approvalId, approvalVersion) = await billing.InsertApprovalAsync(tx, new NewApproval(ctx.PropertyId, AdjustmentAction.PaymentType, folio.FolioId, null, "receipt", plan.Receipt.ReceiptId,
                plan.Receipt.Amount, folio.Version, null, null, plan.Reason, ctx.PrincipalId, now, now + ApprovalRules.TimeToLive), c).ConfigureAwait(false);
            await changes.InsertRequestAsync(tx, approvalId, plan.To, plan.Reference, plan.TillId, c).ConfigureAwait(false);
            if (!approves)
            {
                await tx.AuditAsync("RECEIPT_METHOD_CORRECTION_REQUESTED", "approval-" + N(approvalId), $"receipt {N(plan.Receipt.ReceiptId)} {plan.Receipt.Amount} · {plan.From} → {plan.To} · {plan.Reason}", c).ConfigureAwait(false);
                await tx.PublishAsync("ApprovalRequested", approvalId, new { approvalId, action = Rules.ActionCode, folioId = folio.FolioId, amountPaise = plan.Receipt.Amount.Value }, c).ConfigureAwait(false);
                return new CorrectPaymentTypeResult("PendingApproval", approvalId, null);
            }

            var changeId = await ApplyAsync(tx, ctx.PropertyId, folio, plan, approvalId, ctx.PrincipalId, now, ctx.PrincipalId, c).ConfigureAwait(false);
            // Same-step approval by the requester: the table forbids deciding one's own request (CK_approval_sod_decide), so decided_by stays empty and the correction is recorded
            // as executed by the Manager / Owner (bill.receipt_method_change.approved_by = the caller; the audit line says so).
            await billing.UpdateApprovalAsync(tx, approvalId, approvalVersion, new ApprovalChange(ApprovalStatus.Executed, null, now, "Approved in the same step by the requester (Manager / Owner)", ctx.PrincipalId, now, changeId), c).ConfigureAwait(false);
            return new CorrectPaymentTypeResult("Corrected", approvalId, changeId);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Decides a pending 'payment-type' approval inside the DecideApproval transaction (<see cref="ILfApprovalDecisions"/>).</summary>
    public async Task<ApprovalResult> DecideAsync(ICommandTransaction tx, Caller caller, ApprovalRow peek, bool approve, string reason, string expectedVersion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(peek);
        // Lock order as refund execution and CorrectAsync: the folio, then the approval, then the receipt.
        var folioId = await changes.ReceiptFolioAsync(tx, peek.TargetId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "The original receipt no longer exists.");
        var f = await billing.LockFolioAsync(tx, folioId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
        var a = (await billing.LockApprovalAsync(tx, peek.ApprovalId, ct).ConfigureAwait(false))!;
        var lockedReceipt = await billing.LockReceiptAsync(tx, peek.TargetId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "The original receipt no longer exists.");
        BillingService.EnsureVersion(a.Version, expectedVersion, "The approval request");
        var now = Now;
        var expired = ApprovalRules.IsExpired(a.Status, a.Action, a.ExpiresUtc, now);
        if (a.Status != ApprovalStatus.Pending) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This request is no longer pending.");
        if (a.RequestedBy == caller.PrincipalId) throw new HccException(HccErrorCode.FORBIDDEN, "You cannot decide your own request (PERM-SOD-001).");
        // A full PERM-APR-001 grant only (see ApprovesAsync): a Manager's discount limit does not apply, a request-only grant or a denial does not decide
        if (!await ApprovesAsync(caller.PropertyId, caller.PrincipalId, ct).ConfigureAwait(false)) throw new HccException(HccErrorCode.FORBIDDEN, Rules.ApproverText);
        if (!approve || expired)
        {
            if (approve) throw new HccException(HccErrorCode.INVALID_TRANSITION, "This request expired (24 hours). Dismiss it and request again.");
            var status = expired ? ApprovalStatus.Expired : ApprovalStatus.Rejected;
            var v = await billing.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, new ApprovalChange(status, caller.PrincipalId, now, reason, null, null, null), ct).ConfigureAwait(false);
            await tx.AuditAsync("APPROVAL_DECIDED", "approval-" + N(a.ApprovalId), $"payment-type · {status}" + (reason.Length > 0 ? " · " + reason : ""), ct).ConfigureAwait(false);
            return new ApprovalResult(a.ApprovalId, Rules.ActionCode, status.ToString(), a.Amount.Value, v, null, f.Version, null);
        }

        var req = await changes.RequestAsync(tx, a.ApprovalId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "The correction request is missing.");
        var plan = await PlanAsync(tx, caller.PropertyId, f, lockedReceipt.Receipt, req.ToMethod, a.Reason, req.Reference, req.TillId, a.ApprovalId, false, ct).ConfigureAwait(false); // every rule again
        var requestedUtc = a.ExpiresUtc - ApprovalRules.TimeToLive;
        var changeId = await ApplyAsync(tx, caller.PropertyId, f, plan, a.ApprovalId, a.RequestedBy, requestedUtc, caller.PrincipalId, ct).ConfigureAwait(false);
        var newVersion = await billing.UpdateApprovalAsync(tx, a.ApprovalId, a.Version, new ApprovalChange(ApprovalStatus.Executed, caller.PrincipalId, now, reason, caller.PrincipalId, now, changeId), ct).ConfigureAwait(false);
        await tx.AuditAsync("APPROVAL_DECIDED", "approval-" + N(a.ApprovalId), $"payment-type · approved · receipt {N(plan.Receipt.ReceiptId)} {plan.From} → {plan.To}", ct).ConfigureAwait(false);
        await tx.PublishAsync("ApprovalDecided", a.ApprovalId, new { approvalId = a.ApprovalId, action = Rules.ActionCode, status = "Executed", folioId = f.FolioId }, ct).ConfigureAwait(false);
        return new ApprovalResult(a.ApprovalId, Rules.ActionCode, nameof(ApprovalStatus.Executed), a.Amount.Value, newVersion, changeId, f.Version, null);
    }
}

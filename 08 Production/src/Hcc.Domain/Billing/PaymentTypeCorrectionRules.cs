using Hcc.Contracts;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;

namespace Hcc.Domain.Billing;

/// <summary>
/// SF3 paycorrect (owner 2 Dec 2026, F8 answer RPQ-3; DEC-312…314 proposed): "Correct payment type". A receipt entered under the wrong payment method (Cash instead of UPI)
/// is corrected by a billing user's request that a Manager or the Owner approves, with a written reason. The receipt row is NEVER edited (pay.receipt stays as entered):
/// each correction is one append-only record (bill.receipt_method_change, 4972). Amount, folio and the stay's totals do not change. The books follow on the business date
/// of the APPROVAL (the original day's closing record is never edited): the view pay.receipt_books (4973) reads every receipt at its original method on its own day plus a pair of
/// signed rows on the approval day. The reason codes and words are those of the prototype (03 Prototype/src/domain/streams/payment-correction.ts); both sides pin them in tests.
/// </summary>
public static class PaymentTypeCorrectionRules
{
    public const string ActionCode = "payment-type";

    public const int MinReason = 10, MaxReason = 200;

    public const string Reason = "PC_REASON", SameMethod = "PC_SAME_METHOD", MethodUnknown = "PC_METHOD_UNKNOWN", NotPayment = "PC_NOT_PAYMENT", HasRefund = "PC_HAS_REFUND",
        LockedPeriod = "PC_LOCKED_PERIOD", Pending = "PC_PENDING", CompanyFolio = "SF_COMPANY_FOLIO";

    public const string ReasonText = "Give the reason for correcting the payment type (10 to 200 characters).";
    public const string NotPaymentText = "Only a payment or an advance receipt has a payment type that can be corrected. A refund, a deposit return and a credit receipt are not payment types.";
    public const string HasRefundText = "A refund has been paid or requested against this receipt, so its payment type is fixed.";
    public const string PendingText = "A correction of this receipt’s payment type is already waiting for approval.";
    public const string MethodUnknownText = "Choose an active payment type from the payment-method master.";
    public const string ApproverText = "A correction of a payment type is approved by a Manager or the Owner.";
    public const string CompanyFolioText = "A company folio is not paid in cash (DEC-076): use bank transfer, UPI or card.";
    public const string ReferenceText = "Enter the transaction reference for a non-cash payment.";
    public const string TillText = "Choose the till that takes the cash.";
    public const string ShiftClosedText = "The cash shift is closed. Open a cashier shift first.";

    public static string SameMethodText(string method) => $"The receipt is already recorded as {method}. Choose a different payment type.";

    /// <summary>The receipt's own day, or (approvalDay, when the receipt day is a different, open day) the day the correction would be booked on.</summary>
    public static string LockedPeriodText(DateOnly date, string what, bool approvalDay = false) => approvalDay
        ? $"The correction would be booked on {date:yyyy-MM-dd}, which is in a locked {what}. Unlock it first (Owner), then correct the payment type."
        : $"The receipt dated {date:yyyy-MM-dd} is in a locked {what}. Unlock it first (Owner), then correct the payment type.";

    public static HccException Refuse(HccErrorCode code, string reason, string message) => SplitFolioRules.Refuse(code, reason, message);

    /// <summary>Receipt kinds that carry a payment type: a payment (advance) and a deposit. A refund, a deposit return and any credit receipt do not.</summary>
    public static bool HasPaymentType(ReceiptKind kind) => kind is ReceiptKind.Payment or ReceiptKind.Deposit;

    public static string CleanReason(string? reason)
    {
        var r = (reason ?? string.Empty).Trim();
        if (r.Length < MinReason || r.Length > MaxReason) throw Refuse(HccErrorCode.VALIDATION, Reason, ReasonText);
        return r;
    }
}

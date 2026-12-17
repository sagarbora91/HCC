namespace Hcc.Contracts.Billing;

// SF3-B1 (owner 2 Dec 2026, RPQ-3): correct the payment type of a receipt.
/// <summary>POST /api/v1/commands/CorrectPaymentType (PERM-PAY-001). The receipt's payment method becomes <c>Tender</c> (an active front-desk method of the payment-method master);
/// amount, folio and the stay's totals do not change and the receipt row is never edited. A caller who may decide approvals (Manager, Owner: PERM-APR-001) approves in the same step;
/// anyone else files a 'payment-type' approval that DecideApproval executes. Reason 10 to 200 characters. <c>TillId</c> names the till that takes the cash when the new method is drawer cash.</summary>
public sealed record CorrectPaymentTypeRequest(long ReceiptId, string Tender, string Reason, string? Reference = null, int? TillId = null);

/// <summary><c>Status</c> = Corrected (done) | PendingApproval (a Manager or the Owner decides it; <c>ChangeId</c> empty).</summary>
public sealed record CorrectPaymentTypeResult(string Status, long ApprovalId, long? ChangeId);

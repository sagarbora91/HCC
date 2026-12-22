namespace Hcc.Contracts.Billing;

// F8 split folio wire contracts (DEC-152, SF-CONTRACT §2.4 / §4). Money = integer paise. Routes are "room" | "extras".
// Folio seq 1 = letter A (the guest's primary folio), 2..4 = B..D. Existing billing commands already address a folio by FolioId;
// a split folio is addressed by the FolioId from FolioSummaryDto (equivalent to the contract's optional folioSeq).

/// <summary>POST /api/v1/commands/OpenFolio (billing, PERM-FOL-002). PayerKind guest | company | udhaar (group refused: SF_PAYER_KIND).
/// company: CompanyId (name + GSTIN copied from the account); udhaar: CustomerKey of an LF B2 credit guest; guest: PayerName, optional GSTIN.</summary>
public sealed record OpenFolioRequest(long ReservationId, string PayerKind, long? CompanyId, string? CustomerKey, string? PayerName, string? PayerGstin,
    IReadOnlyList<string> Routes, string? Reason, long? NightCapPaise = null); // SF2B-CAP (SFQ-2): per-night cap of a company folio holding room, paise net of GST, whole rupees

/// <summary>POST /api/v1/commands/SetFolioRouting (billing). Applies to postings after it is set; routes exclusive across folios B–D.</summary>
public sealed record SetFolioRoutingRequest(long ReservationId, int FolioSeq, IReadOnlyList<string> Routes, string Reason, long? NightCapPaise = null, bool ClearNightCap = false); // SF2B-CAP: NightCapPaise sets the cap, ClearNightCap removes it (a cap change applies to nights posted after it)

/// <summary>POST /api/v1/commands/RemoveFolio (billing). Not folio A; only an empty folio (no charge, no receipt).</summary>
public sealed record RemoveFolioRequest(long ReservationId, int FolioSeq);

/// <summary>Result of OpenFolio / SetFolioRouting / RemoveFolio.</summary>
public sealed record FolioCommandResult(long ReservationId, long FolioId, int Seq, string Letter, string PayerKind, IReadOnlyList<string> Routes, bool Removed);

/// <summary>GET /api/v1/folios/{reservationId}: one row per folio (live and removed), seq order. Figures from FolioStatement per folio.</summary>
public sealed record FolioSummaryDto(long FolioId, int Seq, string Letter, string PayerKind, string? PayerName, string? PayerGstin, long? CompanyId,
    string? CustomerKey, IReadOnlyList<string> Routes, long NetPaise, long TaxPaise, long TotalPaise, long PaidPaise, long DepositPaise, long BalancePaise,
    string? InvoiceNo, bool Removed,
    long? NightCapPaise = null); // SF2B-CAP (SFQ-2): the per-night cap of a company folio holding room (paise, before GST); null = none

/// <summary>Checkout "settle and invoice every folio" (SF-CONTRACT §5): the invoice per folio in invoice order — company, Udhaar, guest, letter order within each (SF2A-INVORDER; a ₹0 folio gets none).</summary>
public sealed record FolioInvoiceIssued(long FolioId, int Seq, string Letter, string? InvoiceNo, long TotalPaise);

public sealed record SplitCheckoutResult(long ReservationId, IReadOnlyList<FolioInvoiceIssued> Invoices);

// SF2B-MOVE (SFQ-5, owner 2 Dec 2026): move a posted charge to another folio of the same stay.
/// <summary>POST /api/v1/commands/MoveFolioCharge (billing, PERM-FOL-002). The charge goes to <c>ToFolioSeq</c> as a reversal on its folio plus an identical new line
/// on the target (one transaction); <c>AlsoMoveChargeIds</c> = the discount lines of the same folio that reduce it and move with it. A caller who may decide approvals
/// (Manager, Owner: PERM-APR-001) approves in the same step; anyone else files a 'line-move' approval that DecideApproval executes. Reason at least 10 characters.</summary>
public sealed record MoveFolioChargeRequest(long ReservationId, long ChargeId, int ToFolioSeq, string Reason, IReadOnlyList<long>? AlsoMoveChargeIds = null, string? CompChoice = null);
// CompChoice (DEC-328, owner 22 Dec 2026): required when a complimentary night moves to a COMPANY folio — "free" keeps the night free (Rs 0.00, the memo follows), "charge" reverses the free line and posts the night on the
// company folio at the memo value (the agreed rate) with GST at the room slab of that night and no memo. Refused for a move to a guest or Udhaar folio ("charge"), ignored when no free night moves.

/// <summary>One charge moved: its reversal on the source folio and the identical new line on the target.</summary>
public sealed record ChargeMoved(long OriginalChargeId, long ReversalChargeId, long NewChargeId, int FromSeq, int ToSeq);

/// <summary><c>Status</c> = Moved (done) | PendingApproval (a Manager or the Owner decides it; <c>Moves</c> empty).</summary>
public sealed record MoveFolioChargeResult(string Status, long ApprovalId, IReadOnlyList<ChargeMoved> Moves);
// /SF2B-MOVE

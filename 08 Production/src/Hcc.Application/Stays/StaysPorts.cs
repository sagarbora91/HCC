using Hcc.Application.Commands;
using Hcc.Domain.Stays;

namespace Hcc.Application.Stays;

/// <summary>PERM ids (RBAC matrix v1 §5; contracts §3) used by the Stays module.</summary>
public static class StaysPermissions
{
    public const string GuestView = "PERM-GST-001";
    public const string GuestRegister = "PERM-GST-002";
    /// <summary>Field permission: ID type / last 4 visible; others see "Restricted".</summary>
    public const string GuestIdDetails = "PERM-GST-003";
    public const string CheckIn = "PERM-STY-001";
    public const string CheckOut = "PERM-STY-003";
}

/// <summary>
/// Port toward P4 (Billing), implemented by <c>Hcc.Application.Billing.BillingStayFolioPort</c> over the billing folio
/// service. Both methods run inside the caller's command transaction (the actor is <c>tx.Context</c>).
/// </summary>
public interface IStayFolioPort
{
    /// <summary>Returns the reservation's folio, creating it if none exists yet (check-in: "folio active").</summary>
    Task<long> EnsureFolioAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default);

    /// <summary>
    /// Throws INVALID_TRANSITION unless the folio may close: every agreed night [arrival, departure) posted, balance 0
    /// (or settled by an approved company credit — P4), deposit returned, no pending approvals (P4). Locks the folio row.
    /// </summary>
    Task AssertCheckoutSettledAsync(ICommandTransaction tx, CheckoutFolioCheck check, CancellationToken ct = default);
}

public sealed record CheckoutFolioCheck(long FolioId, long ReservationId, DateOnly Arrival, DateOnly Departure, long? CompanyCreditApprovalId, bool PaperBill = false); // DEC-332: a paper check-out may leave up to the round-off limit open (the paper bill, when entered, clears it)

// F8-INT · split folio checkout (SF-CONTRACT §4 CHECKOUT, §5). Implemented by Hcc.Application.Billing.SplitCheckoutPort; optional in StaysCommands
// (absent = today's single-folio path for every stay).
/// <summary>One settled folio of a split stay at checkout, in seq (letter) order. PayerKind (SF2A-INVORDER) drives the invoice order.</summary>
public sealed record SplitCheckoutFolio(long FolioId, int Seq, long TotalPaise, string? PayerName, string? PayerGstin, string PayerKind = "guest");

public interface IStaySplitCheckoutPort
{
    /// <summary>Null when the reservation has one live folio (the caller keeps <see cref="IStayFolioPort.AssertCheckoutSettledAsync"/>).
    /// Otherwise settles EVERY live folio (the named credit approvals executed on their own folio, balance 0, deposit returned, nothing pending,
    /// agreed nights over all folios) and returns the folios.</summary>
    Task<IReadOnlyList<SplitCheckoutFolio>?> SettleSplitAsync(ICommandTransaction tx, CheckoutFolioCheck check, IReadOnlyList<long>? creditApprovalIds, CancellationToken ct = default);

    /// <summary>After the reservation is Departed: one tax invoice per folio whose total is not 0, in invoice order (company, then Udhaar, then
    /// guest-payer folios, letter order within each; SF2A-INVORDER, owner 2 Dec 2026 SFQ-15), from the one INV series
    /// (I7, SFQ-8), the buyer = the folio payer (B2B when it carries a GSTIN). Returns the numbers issued (empty when the hotel cannot number
    /// a tax invoice yet: the folios are then invoiced later with IssueInvoice).</summary>
    Task<IReadOnlyList<string>> IssueFolioInvoicesAsync(ICommandTransaction tx, IReadOnlyList<SplitCheckoutFolio> folios, CancellationToken ct = default);
}
// F8-INT end

public sealed record ReservationRecord(
    long ReservationId,
    int PropertyId,
    string Status,
    DateOnly Arrival,
    DateOnly Departure,
    string GuestName,
    byte[] Version,
    int? RoomId,
    bool AllocationIntact);

/// <summary>A stored profile. <see cref="Draft"/> never carries the full ID number; <see cref="IdOnFile"/> says whether one is stored (DEC-068).</summary>
public sealed record GuestRecord(long GuestId, int PropertyId, GuestDraft Draft, bool Verified, string Origin, byte[] Version, bool IdOnFile = false, long? LegacyGuestId = null,
    IReadOnlySet<int>? PartyIdsOnFile = null);   // DEC-193: party seqs with a sealed number on file (never the number)

public sealed record RoomRecord(int RoomId, int PropertyId, string RoomNo, string Hk, long? OccupyingStayId, byte[] Version);

public sealed record StayRecord(long StayId, int PropertyId, long ReservationId, long FolioId, string Status, DateOnly Arrival, DateOnly Departure, int RoomId, byte[] Version);

/// <summary>Persistence port of the Stays commands (SQL adapter in Infrastructure/Stays). Lock* methods take UPDLOCK row locks.</summary>
public interface IStaysStore
{
    Task<DateOnly> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default);

    Task<ReservationRecord?> LockReservationAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default);

    Task<long?> RegisteredGuestAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default);

    Task<GuestRecord?> LockGuestAsync(ICommandTransaction tx, int propertyId, long guestId, CancellationToken ct = default);

    Task<long> InsertGuestAsync(ICommandTransaction tx, int propertyId, GuestDraft clean, bool verified, string origin, DateTime utc, CancellationToken ct = default);

    /// <summary>Versioned update (STALE_VERSION when <paramref name="expectedVersion"/> no longer matches).</summary>
    Task UpdateGuestAsync(ICommandTransaction tx, long guestId, byte[] expectedVersion, GuestDraft clean, bool verified, CancellationToken ct = default);

    Task<byte[]> GuestVersionAsync(ICommandTransaction tx, long guestId, CancellationToken ct = default);

    Task UpsertRegistrationAsync(ICommandTransaction tx, long reservationId, long guestId, int principalId, DateTime utc, CancellationToken ct = default);

    Task<RoomRecord?> LockRoomAsync(ICommandTransaction tx, int propertyId, int roomId, CancellationToken ct = default);

    Task<bool> RoomBlockedDuringAsync(ICommandTransaction tx, int roomId, DateOnly from, DateOnly to, CancellationToken ct = default);

    Task SetReservationStatusAsync(ICommandTransaction tx, long reservationId, byte[] expectedVersion, string status, CancellationToken ct = default);

    Task<(long StayId, byte[] Version)> InsertStayAsync(ICommandTransaction tx, ReservationRecord r, long guestId, long folioId, int roomId, DateOnly businessDate, int principalId, DateTime utc, CancellationToken ct = default);

    Task<StayRecord?> LockStayAsync(ICommandTransaction tx, int propertyId, long stayId, CancellationToken ct = default);

    /// <summary>Stay CheckedOut + open segment closed at the business date (versioned; STALE_VERSION on mismatch). Returns the new version.</summary>
    Task<byte[]> CheckOutStayAsync(ICommandTransaction tx, long stayId, byte[] expectedVersion, DateOnly businessDate, int principalId, DateTime utc, CancellationToken ct = default);

    Task SetRoomHkAsync(ICommandTransaction tx, int roomId, string hk, CancellationToken ct = default);
}

/// <summary>Read side of the Stays module (own connection, no transaction).</summary>
public interface IStaysReadStore
{
    /// <summary>The profile including its party; null when absent or outside the property.</summary>
    Task<GuestRecord?> GetGuestAsync(int propertyId, long guestId, CancellationToken ct = default);

    /// <summary>Guest profiles of the property, newest first, optionally filtered by name / phone / company (W4-1 front-desk list).</summary>
    Task<(int Total, IReadOnlyList<GuestRecord> Items)> ListGuestsAsync(int propertyId, string? text, int page, int pageSize, CancellationToken ct = default);
}

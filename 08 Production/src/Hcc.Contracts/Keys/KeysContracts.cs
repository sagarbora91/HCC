namespace Hcc.Contracts.Keys;

// Room keys (HCC_KeyAgent_Spec_v1). Staff endpoints: POST /api/v1/commands/{RequestKey|CancelKey|ReadKey|RecordManualKey|SaveKeyLock|RegisterKeyEncoder},
// GET /api/v1/keys/{panel|cards|log|locks|encoder}. Agent endpoints (bearer token per encoder): GET /api/v1/keys/jobs, POST /keys/jobs/{id}/state|result,
// POST /keys/encoders/{id}/heartbeat.

/// <summary>Event = issued | reissued | extended | reactivated; Reason (extension | lost | damaged | other) is required for all but issued; ValidTo yyyy-MM-dd (last day, default the reservation departure).</summary>
/// <summary>ExtraCard = one more card (Cards of them, 1-4) for the same guest: Event "issued", no reason, valid-until of the current card; the cards already out stay valid.</summary>
public sealed record RequestKeyRequest(long ReservationId, string Event, string? Reason, string? ValidTo, int Cards = 1, bool ExtraCard = false);

/// <summary>RoomNo = the room to cancel. Without it: while the stay is in house a card left in another room first, otherwise the present room.</summary>
public sealed record CancelKeyRequest(long ReservationId, string? RoomNo = null);

public sealed record ReadKeyRequest(string? Note);

/// <summary>"Key issued manually" record: Event and Reason as for RequestKeyRequest; nothing is queued. ExtraCard as for RequestKeyRequest; Cards = 1-4 written.
/// Event "cancelled" = "Key returned / cancelled by hand": no reason, a note of at most 100 characters, in-house or departed; it closes this booking's cards
/// in RoomNo, or in every room. For the other events RoomNo, when sent, must be the present room.</summary>
public sealed record RecordManualKeyRequest(long ReservationId, string Event, string? Reason, string? Note, bool ExtraCard = false, int Cards = 1, string? RoomNo = null);

public sealed record SaveKeyLockRequest(int RoomId, bool HasLock, int? LockNo, string? DoorId, string? DoorName, string? Note, string ExpectedVersion);

/// <summary>Replace = false registers a new encoder ID; true gives an existing one a new token (the old token stops working at once).</summary>
public sealed record RegisterKeyEncoderRequest(string EncoderId, string PcName, bool Replace = false);

/// <summary>Token is returned on the first answer only; a replay of the same idempotency key has no token (it is never stored).</summary>
public sealed record RegisterKeyEncoderResult(string EncoderId, string? Token);

public sealed record KeyJobView(string JobId, string Kind, string Event, string? Reason, long? ReservationId, int? RoomId, string? RoomNo, string State, string? ErrorCode,
    string? Message, string? CardNo, int RequestedBy, string RequestedByName, string RequestedUtc, string TimeoutUtc, string? FinishedUtc, string? EncoderId, string? Warning, string? Hint, bool ExtraCard = false, IReadOnlyList<string>? CardNos = null, int CardsWritten = 0);

/// <summary>Counts derived from the log of successful (done, manual or written late) events; Reactivated here is extended + reactivated for the panel line.
/// The event counts count jobs; Cards and ExtraCards count cards. Extra card jobs are not part of Issued. Late = counted events that staff must check
/// (card written late, or part-written by a failed job).</summary>
public sealed record KeyCountsView(int Issued, int Reissued, int Extended, int Reactivated, int Cancelled, int Read, int ExtraCards = 0, int Late = 0, int Cards = 0)
{
    public int ReactivatedTotal => Extended + Reactivated;
}

public sealed record KeyCardView(long CardId, string? CardNo, int RoomId, string RoomNo, string Event, string? Reason, string BeginAt, string EndAt, string Status, int IssuedBy, string IssuedUtc, bool WrittenLate = false, bool ExtraCard = false, bool PartWritten = false, bool Wrong = false);

public sealed record KeyEncoderView(string? EncoderId, string? PcName, bool Online, string? Adapter, string? Detail, string? LastSeenUtc);

public sealed record KeyPanelView(long ReservationId, int? RoomId, string? RoomNo, bool RoomHasLock, string? LockNote, KeyCountsView BookingCounts, KeyCountsView RoomCounts,
    IReadOnlyList<KeyCardView> ActiveCards, IReadOnlyList<KeyJobView> Jobs, KeyEncoderView Encoder, string? Warning, string CardExpiry, string? FolioCheckout);

public sealed record KeyLogRow(string JobId, string RequestedUtc, string Event, string? Reason, string? RoomNo, string? BookingNo, long? ReservationId, int RequestedBy, string RequestedByName, string State, string? ErrorCode, string? CardNo, bool WrittenLate = false, bool ExtraCard = false, int Cards = 1, string? Message = null, int CardsWritten = 0, bool PartWritten = false, bool Wrong = false, string? Hint = null);

/// <summary>One card that still counts: active, recorded manually, or written wrongly and not yet cancelled. No guest names.</summary>
public sealed record KeyCardItem(long CardId, long? ReservationId, string RoomNo, string? CardNo, string Status, string EventType, bool ExtraCard, bool Late, bool Partial, bool Wrong, string IssuedUtc, string EndAt);

public sealed record KeyCardList(IReadOnlyList<KeyCardItem> Items);

public sealed record KeyLogView(IReadOnlyList<KeyLogRow> Rows, KeyCountsView Totals, int Total);

public sealed record KeyLockView(int RoomId, string RoomNo, bool HasLock, int? LockNo, string? DoorId, string? DoorName, string? Note, string Version);

public sealed record KeyLockList(IReadOnlyList<KeyLockView> Locks, IReadOnlyList<KeyEncoderView> Encoders);

// ── Agent side ──
/// <summary>ExtraCard: staff asked for another card for the same guest, so the agent may answer yes when BIS says the room is occupied.</summary>
public sealed record AgentJob(string JobId, string Kind, string Room, string? DoorName, string ValidFrom, string ValidTo, int Cards, string GuestRef, string RequestedBy, int TimeoutSec, bool ExtraCard = false, string? Event = null);

public sealed record AgentStateRequest(string State);

/// <summary>One card the agent wrote, in the order written.</summary>
public sealed record AgentCard(string? CardNo, string? GuestSn);

/// <summary>CardNo / GuestSn are the first card (older agents send only these). Cards lists every written card (at most 4), also on a partly failed job.</summary>
public sealed record AgentResultRequest(string Code, string? Message, string? CardNo, string? GuestSn, string? AgentVersion, IReadOnlyList<AgentCard>? Cards = null);

public sealed record AgentHeartbeatRequest(string? Adapter, bool Online, string? Detail, bool? X86);

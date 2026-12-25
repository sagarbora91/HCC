using Hcc.Application.Commands;
using Hcc.Contracts.Keys;

namespace Hcc.Application.Keys;

/// <summary>Key permissions (migration 4721). The Manager holds all four; there is no separate key operator login.</summary>
public static class KeyPermissions
{
    public const string Read = "PERM-KEY-001";
    public const string Issue = "PERM-KEY-002";
    public const string Cancel = "PERM-KEY-003";
    public const string Configure = "PERM-KEY-004";
}

public sealed record KeyReservation(long ReservationId, string PublicNo, string Status, DateOnly Arrival, DateOnly Departure, int? RoomId, string? RoomNo, long? StayId);

/// <summary>A room where the booking has cards that still count (active, manual, wrongly written and not cancelled); HandOnly = all recorded by hand.</summary>
public sealed record KeyCardRoom(int RoomId, string RoomNo, int Cards, bool HandOnly);

public sealed record KeyLockRec(int RoomId, string RoomNo, bool HasLock, int? LockNo, string? DoorId, string? DoorName, string? Note, byte[] Version);

public sealed record KeyEncoderRec(string EncoderId, int PropertyId, string PcName, string? Adapter, bool Online, string? Detail, DateTime? LastSeenUtc, bool Enabled);

public sealed record KeyJobRec(Guid JobId, int PropertyId, string Kind, string Event, string? Reason, long? ReservationId, int? RoomId, string? RoomNo, string PayloadJson,
    int RequestedBy, string RequestedByName, DateTime RequestedUtc, string? EncoderId, string State, string? ErrorCode, string? ResultJson, DateTime TimeoutUtc, DateTime? FinishedUtc, string? Warning, bool WrittenLate = false, string? CardNos = null, int CardsWritten = 0, int CardsWrong = 0);

public sealed record KeyCardRec(long CardId, string? CardNo, int RoomId, string RoomNo, string Event, string? Reason, DateTime BeginAt, DateTime EndAt, string Status, int IssuedBy, DateTime IssuedUtc, bool WrittenLate = false, bool ExtraCard = false, bool PartWritten = false);

/// <summary>A card that still counts, of any booking.</summary>
public sealed record KeyLiveCardRec(long? ReservationId, KeyCardRec Card);

public sealed record KeyLogFilter(DateOnly? From, DateOnly? To, string? Room, string? Booking, int? User, string? Event, int Limit = 500);

/// <summary>Data-access port of the key module: transactional members belong to a staff command; the rest open their own connection (agent calls, reads).</summary>
public interface IKeyStore
{
    // ── inside a staff command ──
    Task<KeyReservation?> LockReservationAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default);

    Task<TimeOnly> FolioCheckoutAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default);

    /// <summary>The lock row of a room (created from the BIS default map when missing).</summary>
    Task<KeyLockRec?> LockOfRoomAsync(ICommandTransaction tx, int propertyId, int roomId, CancellationToken ct = default);

    Task<KeyEncoderRec?> OnlineEncoderAsync(ICommandTransaction tx, int propertyId, DateTime utcNow, CancellationToken ct = default);

    /// <summary>End of the newest card of this booking that is active or recorded manually for this room and not yet expired; null when there is
    /// none, or when the booking was given a card for another room after it (room change).</summary>
    Task<DateTime?> CurrentCardEndAsync(ICommandTransaction tx, int propertyId, long reservationId, int roomId, DateTime nowLocal, CancellationToken ct = default);

    /// <summary>The rooms of the booking's cards that still count, the room of the newest card first.</summary>
    Task<IReadOnlyList<KeyCardRoom>> CardRoomsAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default);

    /// <summary>True when another in-house booking is in this room now.</summary>
    Task<bool> HasOtherGuestAsync(ICommandTransaction tx, int propertyId, int roomId, long reservationId, CancellationToken ct = default);

    /// <summary>The booking's active and manual cards of the room become 'checked_out'. A wrongly written card keeps its status: the done cancel job clears it.</summary>
    Task CloseCardsAsync(ICommandTransaction tx, int propertyId, long reservationId, int roomId, CancellationToken ct = default);

    Task<bool> HasRunningJobAsync(ICommandTransaction tx, string encoderId, CancellationToken ct = default);

    Task InsertJobAsync(ICommandTransaction tx, KeyJobRec job, string? idemKey, CancellationToken ct = default);

    /// <summary>One row per card. Unless they are extra cards, the older cards of the room stop being current ('lost' for reason lost).</summary>
    Task InsertManualCardAsync(ICommandTransaction tx, int propertyId, Guid jobId, string ev, string? reason, long reservationId, int roomId, DateTime beginAt, DateTime endAt, int by, DateTime utc, int cards, bool extraCard, CancellationToken ct = default);

    Task<KeyLockRec?> SaveLockAsync(ICommandTransaction tx, int propertyId, SaveKeyLockRequest req, byte[] expected, int by, DateTime utc, CancellationToken ct = default);

    Task InsertEncoderAsync(ICommandTransaction tx, int propertyId, string encoderId, string pcName, string tokenHash, CancellationToken ct = default);

    /// <summary>Gives an existing encoder a new token hash and marks it offline until the agent reports with the new token. False when the ID is unknown.</summary>
    Task<bool> ReplaceEncoderTokenAsync(ICommandTransaction tx, int propertyId, string encoderId, string pcName, string tokenHash, CancellationToken ct = default);

    // ── agent side ──
    Task<KeyEncoderRec?> AuthenticateAsync(string encoderId, string tokenHash, CancellationToken ct = default);

    Task HeartbeatAsync(string encoderId, string? adapter, bool online, string? detail, bool? x86, DateTime utc, CancellationToken ct = default);

    /// <summary>Queued jobs past their time-out become expired; picked / waiting jobs the agent abandoned fail with UiTimeout.</summary>
    Task<int> ExpireAsync(int propertyId, DateTime utcNow, CancellationToken ct = default);

    /// <summary>Atomically takes the oldest queued job (one job at a time: nothing while another is picked / waiting_card for that encoder).</summary>
    Task<KeyJobRec?> ClaimNextAsync(string encoderId, int propertyId, DateTime utcNow, CancellationToken ct = default);

    Task<KeyJobRec?> GetJobAsync(Guid jobId, CancellationToken ct = default);

    Task<bool> MoveStateAsync(Guid jobId, string encoderId, string from, string to, DateTime utc, CancellationToken ct = default);

    /// <summary>Finishes a job in one transaction with its card effects. Returns the job as stored (a repeated call changes nothing).</summary>
    Task<KeyJobRec> CompleteAsync(KeyJobRec job, string encoderId, string code, string? message, string? cardNo, string? guestSn, string? agentVersion, DateTime utcNow, IReadOnlyList<AgentCard>? cards = null, CancellationToken ct = default);

    /// <summary>Cards the agent reports as written after its job failed with UiTimeout: adds their key_card rows (the job row stays as it is).
    /// A card already recorded for the job is not added again.</summary>
    Task RecordLateCardAsync(KeyJobRec job, string encoderId, IReadOnlyList<AgentCard> cards, bool wrong, DateTime utcNow, CancellationToken ct = default);

    // ── reads ──
    Task<KeyReservation?> ReservationAsync(int propertyId, long reservationId, CancellationToken ct = default);

    Task<TimeOnly> FolioCheckoutAsync(int propertyId, CancellationToken ct = default);

    Task<KeyLockRec?> LockOfRoomAsync(int propertyId, int roomId, CancellationToken ct = default);

    Task<IReadOnlyList<KeyLockRec>> LocksAsync(int propertyId, CancellationToken ct = default);

    Task<IReadOnlyList<KeyEncoderRec>> EncodersAsync(int propertyId, CancellationToken ct = default);

    Task<IReadOnlyList<KeyJobRec>> JobsOfReservationAsync(int propertyId, long reservationId, int? roomId, int limit, CancellationToken ct = default);

    Task<IReadOnlyList<KeyCardRec>> ActiveCardsAsync(int propertyId, long reservationId, CancellationToken ct = default);

    /// <summary>Every card of the property that still counts, oldest first; at most <paramref name="limit"/> (the newest).</summary>
    Task<IReadOnlyList<KeyLiveCardRec>> LiveCardsAsync(int propertyId, int limit, CancellationToken ct = default);

    Task<KeyCountsView> CountsAsync(int propertyId, long? reservationId, int? roomId, CancellationToken ct = default);

    Task<(IReadOnlyList<KeyLogRow> Rows, KeyCountsView Totals, int Total)> LogAsync(int propertyId, KeyLogFilter filter, CancellationToken ct = default);
}

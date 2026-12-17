using Hcc.Application.Commands;
using Hcc.Domain.Customers;

namespace Hcc.Application.Customers;

/// <summary>
/// PERM ids of Customers / CRM (role matrix v2, DEC-079, migration 3700 redefines the 2301 ids). View = profiles and history (Cashier masked);
/// Edit = contact reveal, tags, notes, preferences, consent (Owner, Manager, Reception); Money = lifetime spend and balances (Owner, Manager);
/// merging duplicates = PERM-CRM-003 for both steps (maker-checker: never the same person, DEC-066 pattern).
/// </summary>
public static class CustomerPermissions
{
    public const string View = "PERM-CRM-001";
    public const string Edit = "PERM-CRM-002";
    public const string Money = "PERM-CRM-004";
    public const string MergePropose = "PERM-CRM-003";
    public const string MergeDecide = "PERM-CRM-003";
    /// <summary>SF3-SMALLFIX (D-6): reversing a "Not the same person" is the Owner's (the existing Owner-only permission of the masters; no new permission).</summary>
    public const string Owner = "PERM-MST-002";
}

/// <summary>Everything the pure customer index needs, read from the other modules' tables (read side only).</summary>
public sealed record CrmSource(IReadOnlyList<CrmGuest> Guests, IReadOnlyList<CrmStay> Stays, IReadOnlyDictionary<string, string> Aliases, DateOnly Today)
{
    public IReadOnlyList<Customer> Index() => CustomerRules.Index(Guests, Stays, Aliases, Today);
}

/// <summary>PER-01: the narrow rows of the customer key pass (every guest and booking of the property, a few columns each) plus aliases and the business date.</summary>
public sealed record CrmHeadSource(IReadOnlyList<CrmGuestHead> Guests, IReadOnlyList<CrmStayHead> Stays, IReadOnlyDictionary<string, string> Aliases, DateOnly Today)
{
    public CustomerHeadIndex Heads() => CustomerRules.Heads(Guests, Stays, Aliases);

    /// <summary>
    /// The full customers of <paramref name="heads"/>, from their own bookings and profiles only (<see cref="ICustomerReadStore.LoadSomeAsync"/>), and the
    /// guest rows read (for the profile's preferences).
    /// </summary>
    public async Task<(IReadOnlyDictionary<string, Customer> Customers, IReadOnlyList<CrmGuest> Guests)> CustomersAsync(ICustomerReadStore reads, int propertyId, CustomerHeadIndex index, IReadOnlyCollection<CustomerHead> heads, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(heads);
        if (heads.Count == 0) return (new Dictionary<string, Customer>(StringComparer.Ordinal), []);
        var (res, guests) = index.RowsOf(heads);
        var detail = await reads.LoadSomeAsync(propertyId, res, guests, ct).ConfigureAwait(false);
        return (CustomerRules.Index(detail.Guests, detail.Stays, Aliases, Today).ToDictionary(c => c.Key, StringComparer.Ordinal), detail.Guests);
    }
}

/// <summary>PER-01: the full guest and booking rows of a chosen set of bookings and profiles (same shapes as <see cref="CrmSource"/>).</summary>
public sealed record CrmDetail(IReadOnlyList<CrmGuest> Guests, IReadOnlyList<CrmStay> Stays);

public sealed record CrmNote(long NoteId, string Body, int AuthorId, DateTime CreatedUtc);

public sealed record CrmPref(string Preferences, byte[] RowVer);

public sealed record CrmMerge(long MergeId, string SourceKey, string TargetKey, string SourceName, string TargetName, string Reason, string Status, int ProposedBy, DateTime ProposedUtc, int? DecidedBy, DateTime? DecidedUtc, string? DecisionNote, byte[] RowVer);

/// <summary>Per-customer data owned by this module.</summary>
public sealed record CrmOverlay(IReadOnlyList<string> Tags, IReadOnlyList<CrmNote> Notes, CrmPref? Pref, IReadOnlyList<string> MergedFrom);

/// <summary>One row of lgc.v_customer_stay (W1a LG, contract §9): an old-program stay, never a Duplicate copy.</summary>
public sealed record CrmLegacyStay(long StayId, string LegacyFy, long LegacyBookingId, int? LegacyBillNo, DateOnly Arrival, DateOnly? Departure, int Nights, string Room, int RoomCount, string Status, long? NetPaise);

/// <summary>SF3-SMALLFIX: one "Not the same person" decision (the pair is stored ordered: <see cref="KeyA"/> before <see cref="KeyB"/>, ordinal). Live while <see cref="ReversedUtc"/> is null.</summary>
public sealed record CrmDismissal(long DismissalId, string KeyA, string KeyB, string NameA, string NameB, int DismissedBy, DateTime DismissedUtc, int? ReversedBy, DateTime? ReversedUtc);

public interface ICustomerReadStore
{
    /// <summary>SF3-SMALLFIX: the "Not the same person" decisions of the property, newest first; <paramref name="liveOnly"/> leaves out the reversed ones. (A default so older test doubles still compile.)</summary>
    Task<IReadOnlyList<CrmDismissal>> DismissalsAsync(int propertyId, bool liveOnly, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CrmDismissal>>([]);

    /// <summary>Everything (every guest, booking, folio charge and alias of the property). Used by the duplicate finder and the merge / edit commands.</summary>
    Task<CrmSource> LoadAsync(int propertyId, CancellationToken ct = default);

    /// <summary>PER-01: the narrow key-pass rows (list, search, profile and merge-list reads); index-backed (migration 4910).</summary>
    Task<CrmHeadSource> HeadsAsync(int propertyId, CancellationToken ct = default);

    /// <summary>PER-01: full rows of these bookings (room, folio total, average room rate) and these guest profiles only; ids of other properties are ignored.</summary>
    Task<CrmDetail> LoadSomeAsync(int propertyId, IReadOnlyCollection<long> reservationIds, IReadOnlyCollection<long> guestIds, CancellationToken ct = default);

    /// <summary>CU-PER: guest id to e-mail for every guest profile of the property that has an e-mail (the duplicate finder's only extra column; one narrow query).</summary>
    Task<IReadOnlyDictionary<long, string>> GuestEmailsAsync(int propertyId, CancellationToken ct = default);

    Task<CrmOverlay> OverlayAsync(int propertyId, string customerKey, CancellationToken ct = default);

    /// <summary>Tags of every customer key (for list rows).</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> TagsAsync(int propertyId, CancellationToken ct = default);

    Task<IReadOnlyList<CrmMerge>> MergesAsync(int propertyId, string? status, CancellationToken ct = default);

    /// <summary>AF-CRM (PR-01 / AF-DEC-3): the property's secret for the opaque ck_ customer key; created on first use.</summary>
    Task<byte[]> KeySecretAsync(int propertyId, CancellationToken ct = default);

    /// <summary>LG §9: the legacy stays of one customer key (lgc.v_customer_stay), newest arrival first.</summary>
    Task<IReadOnlyList<CrmLegacyStay>> LegacyStaysAsync(int propertyId, string customerKey, CancellationToken ct = default);

    /// <summary>LG §9: per customer key of <paramref name="keys"/> that has legacy stays: count, nights, Σ net paise, first and last arrival.</summary>
    Task<IReadOnlyDictionary<string, (int Stays, int Nights, long NetPaise, DateOnly First, DateOnly Last)>> LegacyRollupAsync(int propertyId, IEnumerable<string> keys, CancellationToken ct = default);
}

/// <summary>Write side, inside the command transaction (locked check-then-insert).</summary>
public interface ICustomerStore
{
    /// <summary>Inserts a Pending merge; returns null when the source or target is already merged away or the source already has a pending proposal.</summary>
    Task<long?> InsertMergeAsync(ICommandTransaction tx, int propertyId, string source, string target, string sourceName, string targetName, string reason, int principalId, DateTime utc, CancellationToken ct = default);

    Task<CrmMerge?> LockMergeAsync(ICommandTransaction tx, int propertyId, long mergeId, CancellationToken ct = default);

    /// <summary>SF3-SMALLFIX: stores the pair (keys already ordered) as dismissed; returns the id and whether it was created (false = a live dismissal of the pair existed: nothing changes).</summary>
    Task<(long Id, bool Created)> InsertDismissalAsync(ICommandTransaction tx, int propertyId, string keyA, string keyB, string nameA, string nameB, int principalId, DateTime utc, CancellationToken ct = default);

    Task<CrmDismissal?> LockDismissalAsync(ICommandTransaction tx, int propertyId, long dismissalId, CancellationToken ct = default);

    /// <summary>Marks the dismissal reversed; false when it was reversed already (nothing changes).</summary>
    Task<bool> ReverseDismissalAsync(ICommandTransaction tx, long dismissalId, int principalId, DateTime utc, CancellationToken ct = default);

    Task RejectMergeAsync(ICommandTransaction tx, long mergeId, int principalId, DateTime utc, string? note, CancellationToken ct = default);

    /// <summary>
    /// Approves: writes the alias source to target (and re-points aliases that pointed at the source), moves tags/notes/preferences to the target
    /// (a differing source preference text is kept as a note), all inside the caller's transaction. False when either key is no longer a live customer key.
    /// </summary>
    Task<bool> ApproveMergeAsync(ICommandTransaction tx, CrmMerge merge, int principalId, DateTime utc, string? note, CancellationToken ct = default);

    /// <summary>False when the tag already exists.</summary>
    Task<bool> AddTagAsync(ICommandTransaction tx, int propertyId, string key, string tag, int principalId, DateTime utc, CancellationToken ct = default);

    Task<bool> RemoveTagAsync(ICommandTransaction tx, int propertyId, string key, string tag, CancellationToken ct = default);

    Task<int> TagCountAsync(ICommandTransaction tx, int propertyId, string key, CancellationToken ct = default);

    Task<long> AddNoteAsync(ICommandTransaction tx, int propertyId, string key, string body, int principalId, DateTime utc, CancellationToken ct = default);

    Task<CrmPref?> LockPrefAsync(ICommandTransaction tx, int propertyId, string key, CancellationToken ct = default);

    /// <summary>Empty text deletes the override.</summary>
    Task SetPrefAsync(ICommandTransaction tx, int propertyId, string key, string text, int principalId, DateTime utc, CancellationToken ct = default);
}

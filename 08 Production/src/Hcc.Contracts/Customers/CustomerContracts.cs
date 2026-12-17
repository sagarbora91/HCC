namespace Hcc.Contracts.Customers;

// Wire contracts for Customers / CRM (customer 360, W3-5). Money is long paise and only present for readers who may see money (null otherwise).
// Phone and e-mail are masked for roles without PERM-GST-002; no ID document data of any kind is part of these views (DEC-068).

public sealed record CustomerStayView(long ReservationId, string BookingNo, string Status, string Arrival, string Departure, int Nights, string? Room, long? TotalPaise);

/// <summary>
/// A stay from the old "Lodge" program (W1a LG, lgc.v_customer_stay; LG-HISTORY-CONTRACT §9). Read-only history: no folio, no link.
/// <c>NetPaise</c> = the legacy bill's net amount, null when the reader may not see money or the stay has no bill.
/// </summary>
public sealed record LegacyStayView(long StayId, string LegacyFy, long LegacyBookingId, int? LegacyBillNo, string Arrival, string? Departure, int Nights, string Room, int RoomCount, string Status, long? NetPaise);

/// <summary>
/// <c>Key</c> = opaque per-property token (<c>ck_...</c>); never the phone number (AF-DEC-3). The same token is accepted by every customer request.
/// <c>Stays</c> = live bookings only; <c>LegacyStays</c> = old-program stays; <c>Nights</c> and <c>LifetimePaise</c> include legacy;
/// <c>FirstStay</c> = the earlier of the first legacy and the first live arrival (LG contract §9).
/// </summary>
public sealed record CustomerSummary(string Key, string Name, string Phone, string? Email, bool Masked, int Stays, int CompletedStays, int Nights, long? LifetimePaise, string? LastStay, bool InHouse, IReadOnlyList<string> Tags,
    int LegacyStays = 0, string? FirstStay = null);

public sealed record CustomerList(IReadOnlyList<CustomerSummary> Customers, int Total, int Page, int PageSize);

public sealed record CustomerConsentView(bool WhatsApp, bool Sms, bool Email, bool OptOut);

public sealed record CustomerNoteView(long NoteId, string Body, int AuthorId, string CreatedUtc);

/// <summary><c>Key</c> = opaque per-property token (<c>ck_...</c>); never the phone number. <c>MergedFrom</c> carries tokens too.</summary>
public sealed record CustomerProfile(
    string Key, string Name, string Phone, string? Email, bool Masked, IReadOnlyList<long> GuestIds, IReadOnlyList<CustomerStayView> Stays,
    int CompletedStays, int Nights, long? LifetimePaise, long? AvgRatePaise, string? FirstStay, string? LastStay, CustomerStayView? Current, IReadOnlyList<CustomerStayView> Upcoming,
    int Cancelled, IReadOnlyList<string> TopRooms, string? Preferences, string? PreferencesVersion, IReadOnlyList<string> Tags, IReadOnlyList<CustomerNoteView> Notes,
    CustomerConsentView Consent, IReadOnlyList<string> MergedFrom,
    IReadOnlyList<LegacyStayView>? LegacyStays = null, long? LegacyLifetimePaise = null);
// LG §9: profile Nights / LifetimePaise / FirstStay include legacy (like the summary); Stays (live) and LegacyStays (newest first) are separate lists;
// LegacyLifetimePaise = the legacy part of LifetimePaise (null when money is masked).

public sealed record DuplicateCandidate(string Reason, IReadOnlyList<CustomerSummary> Customers, string SuggestedSurvivor);

/// <summary>SF3-SMALLFIX (D-6): <c>Dismissed</c> = the live "Not the same person" decisions (null / empty when none); those pairs are not in <c>Groups</c>.</summary>
public sealed record DuplicateList(IReadOnlyList<DuplicateCandidate> Groups, IReadOnlyList<MergeDismissalView>? Dismissed = null);

public sealed record MergeView(long MergeId, string SourceKey, string TargetKey, string SourceName, string TargetName, string Reason, string Status, int ProposedBy, string ProposedUtc, int? DecidedBy, string? DecidedUtc, string? DecisionNote, string Version);

public sealed record MergeList(IReadOnlyList<MergeView> Merges);

/// <summary>ProposeCustomerMerge K: <c>SourceKey</c> (the duplicate) is folded into <c>TargetKey</c> once another authorised person approves.</summary>
public sealed record ProposeCustomerMergeRequest(string SourceKey, string TargetKey, string Reason);

/// <summary>DecideCustomerMerge K V: approve or reject; never by the proposer.</summary>
public sealed record DecideCustomerMergeRequest(long MergeId, bool Approve, string ExpectedVersion, string? Note = null);

public sealed record AddCustomerTagRequest(string CustomerKey, string Tag);

public sealed record RemoveCustomerTagRequest(string CustomerKey, string Tag);

public sealed record AddCustomerNoteRequest(string CustomerKey, string Body);

/// <summary>SetCustomerPreferences K [V]: empty text clears the override (the guest profiles' preferences show again).</summary>
public sealed record SetCustomerPreferencesRequest(string CustomerKey, string Preferences, string? ExpectedVersion = null);

/// <summary>SetCustomerConsent K: marketing consent flags (stored by Messaging per guest profile); null keeps the current value.</summary>
public sealed record SetCustomerConsentRequest(string CustomerKey, bool? WhatsApp = null, bool? Sms = null, bool? Email = null, bool? OptOut = null);

public sealed record CustomerChangeResult(string CustomerKey, string Summary);

// SF3-SMALLFIX (D-6): "Not the same person". A dismissed pair is never proposed as a duplicate again; the Owner can reverse it.
/// <summary>DismissCustomerMergePair K: the two customers are different people (Owner or Manager, PERM-CRM-003; repeating it changes nothing).</summary>
public sealed record DismissCustomerMergePairRequest(string KeyA, string KeyB);

/// <summary>ReverseCustomerMergeDismissal K: the Owner makes the pair proposable again (repeating it changes nothing).</summary>
public sealed record ReverseCustomerMergeDismissalRequest(long DismissalId);

public sealed record MergeDismissalView(long DismissalId, string KeyA, string KeyB, string NameA, string NameB, int DismissedBy, string DismissedUtc, int? ReversedBy, string? ReversedUtc);
// /SF3-SMALLFIX

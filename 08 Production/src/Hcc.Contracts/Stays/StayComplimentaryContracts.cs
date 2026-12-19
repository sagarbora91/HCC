namespace Hcc.Contracts.Stays;

// SF3 compstay (DEC-266; owner 19 Dec 2026). The complimentary stay: an approved, append-only record on the reservation; its open nights post as Rs 0.00 room lines with no GST and a memo value.

/// <summary>MarkStayComplimentary: the stay (reservation) to make complimentary, the written reason (10 to 200 characters) and when it applies (next / today-next / all; default today-next).</summary>
public sealed record MarkStayComplimentaryRequest(long ReservationId, string Reason, string? Scope = null);

/// <summary>RevokeStayComplimentary: the stay stops being complimentary from the scope's first night.</summary>
public sealed record RevokeStayComplimentaryRequest(long ReservationId, string Reason, string? Scope = null);

/// <summary>Status = Applied (the requester approves: a Manager or the Owner) or PendingApproval (a Manager or the Owner decides the approval). Nights = open nights changed, MemoPaise = their memo value.</summary>
public sealed record StayComplimentaryResult(string Status, long ApprovalId, long? RecordId, int Nights, long MemoPaise);

/// <summary>One record of the stay's complimentary log as the folio read returns it (Kind = set | revoke; From = the first night it applies to).</summary>
public sealed record StayComplimentaryView(string Kind, DateOnly From, string Reason, int RequestedBy, int ApprovedBy, DateTime ApprovedUtc, long? MemoPaise);

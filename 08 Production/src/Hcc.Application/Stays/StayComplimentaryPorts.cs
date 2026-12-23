using Hcc.Application.Commands;
using Hcc.Contracts.Stays;

namespace Hcc.Application.Stays;

/// <summary>The reservation facts a complimentary change needs (status, dates, the booked rate, the stay once checked in).</summary>
public sealed record CompReservationRow(int PropertyId, long ReservationId, string Status, DateOnly Arrival, DateOnly Departure, long? RatePaise, long? StayId, long? CompanyId = null); // CompanyId: the company account the booking is billed to (a revoke of a free stay is checked against its limit)

/// <summary>One row of gst.stay_complimentary (append-only).</summary>
public sealed record CompRecordRow(long RecordId, string Kind, DateOnly From, string Reason, int RequestedBy, int ApprovedBy, DateTime RequestedUtc, DateTime ApprovedUtc, long ApprovalId, long? MemoPaise, long? StayId);

public sealed record NewCompRecord(int PropertyId, long? StayId, long ReservationId, string Kind, DateOnly From, string Reason, int RequestedBy, int ApprovedBy,
    DateTime RequestedUtc, DateTime ApprovedUtc, long ApprovalId, long? MemoPaise);

/// <summary>What a pending 'stay-complimentary' approval will do (gst.stay_complimentary_request).</summary>
public sealed record CompRequestRow(string Direction, DateOnly From, string Scope);

/// <summary>SF3 compstay store port (SQL adapter Hcc.Infrastructure.SqlServer/Stays/SqlStayComplimentaryStore; tables 4982-4985). The tx methods run inside the command transaction.</summary>
public interface IStayComplimentaryStore
{
    Task<CompReservationRow?> ReservationAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct);

    /// <summary>The records of the reservation, oldest first (record_id order).</summary>
    Task<IReadOnlyList<CompRecordRow>> RecordsAsync(ICommandTransaction tx, long reservationId, CancellationToken ct);

    Task<long> InsertRecordAsync(ICommandTransaction tx, NewCompRecord record, CancellationToken ct);

    Task InsertRequestAsync(ICommandTransaction tx, long approvalId, long reservationId, string direction, DateOnly from, string scope, CancellationToken ct);

    Task<CompRequestRow?> RequestAsync(ICommandTransaction tx, long approvalId, CancellationToken ct);

    Task InsertMemoAsync(ICommandTransaction tx, long chargeId, long memoPaise, long recordId, CancellationToken ct);

    /// <summary>charge id -> memo value for the charges of these folios that carry a memo (a complimentary night).</summary>
    Task<IReadOnlyDictionary<long, long>> MemosAsync(ICommandTransaction tx, IReadOnlyList<long> folioIds, CancellationToken ct);

    /// <summary>The id of the record that makes <paramref name="night"/> free (the LAST record whose from-date is on or before the night, when it is a 'set'), else null. Cheap; the night posting calls it.</summary>
    Task<long?> InForceRecordAsync(ICommandTransaction tx, long reservationId, DateOnly night, CancellationToken ct);

    /// <summary>Is the charge a complimentary night (does it carry a memo row)? The Owner's room-rate bill correction refuses such a night.</summary>
    Task<bool> HasMemoAsync(ICommandTransaction tx, long chargeId, CancellationToken ct);

    /// <summary>Does any folio of the reservation have a tax invoice (ivc.invoice source 'folio')?</summary>
    Task<bool> AnyFolioInvoicedAsync(ICommandTransaction tx, long reservationId, CancellationToken ct);

    // Reads outside a command (the folio read, GET)
    /// <summary>charge id -> memo value of the folio's complimentary nights.</summary>
    Task<IReadOnlyDictionary<long, long>> MemosForFolioAsync(long folioId, CancellationToken ct);

    /// <summary>The reservation's complimentary log, oldest first (empty = an ordinary stay).</summary>
    Task<IReadOnlyList<StayComplimentaryView>> LogAsync(long reservationId, CancellationToken ct);
}

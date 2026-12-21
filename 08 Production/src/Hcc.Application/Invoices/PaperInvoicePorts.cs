using Hcc.Application.Commands;

namespace Hcc.Application.Invoices;

/// <summary>The paper invoice row of a folio (<c>ivc.paper_invoice</c>, migration 5011). Status Needed / Pending / Confirmed; the paper columns are empty while Needed.</summary>
public sealed record PaperRow(long PaperId, int PropertyId, long FolioId, string Status, DateOnly? NeededDate, string? InvoiceNo, string? FyCode, int? Seq, DateOnly? PaperDate, string? PaperTime,
    string? CopyTick, string? SupplyType, string? BuyerName, string? BuyerGstin, string? BuyerAddress, string? LinesJson, string? HccJson, string? VarianceJson, bool OverBand,
    string? VarianceReason, long? RoundOffPaise, long? TotalPaise, int? EnteredBy, DateTime? EnteredUtc, int? ConfirmedBy, DateTime? ConfirmedUtc, long? InvoiceId);

/// <summary>What is written when a paper entry is saved as Pending.</summary>
public sealed record PaperSave(string InvoiceNo, string FyCode, int Seq, DateOnly PaperDate, string PaperTime, string CopyTick, string SupplyType, string? BuyerName, string? BuyerGstin,
    string? BuyerAddress, string LinesJson, string HccJson, string VarianceJson, bool OverBand, string? VarianceReason, long RoundOffPaise, long TotalPaise, int EnteredBy, DateTime EnteredUtc);

/// <summary>A paper stay that holds the day close: status Needed, or Pending with a paper date on or before the business date.</summary>
public sealed record PaperCloseItem(long FolioId, string Status, string? InvoiceNo, string? PublicNo, string? GuestName, string? RoomNo);

/// <summary>Persistence of the paper invoices, the bill books and the cancelled numbers (SQL adapter <c>SqlPaperInvoiceStore</c>, migrations 5011, 5012). Every call runs in the command's transaction.</summary>
public interface IPaperInvoiceStore
{
    /// <summary>The folio's paper row under an update lock, or null.</summary>
    Task<PaperRow?> ForFolioAsync(ICommandTransaction tx, int propertyId, long folioId, CancellationToken ct);

    /// <summary>True when the number is held by a paper row of ANOTHER folio, by an invoice or a credit note of the property.</summary>
    Task<bool> NumberInUseAsync(ICommandTransaction tx, int propertyId, string invoiceNo, long exceptFolioId, CancellationToken ct);

    Task<bool> IsCancelledAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct);

    /// <summary>The recorded book ranges (from, to) of a financial year.</summary>
    Task<IReadOnlyList<(int From, int To)>> BooksAsync(ICommandTransaction tx, int propertyId, string fyCode, CancellationToken ct);

    Task InsertBookAsync(ICommandTransaction tx, int propertyId, string fyCode, int from, int to, string? issuedTo, DateOnly issuedOn, int by, DateTime utc, CancellationToken ct);

    Task InsertCancelledAsync(ICommandTransaction tx, int propertyId, string invoiceNo, string fyCode, int seq, string reason, int by, DateTime utc, CancellationToken ct);

    /// <summary>True when the folio has any paper row (Needed, Pending or Confirmed): IssueInvoice refuses it (audit FIX1 1).</summary>
    Task<bool> HasRowAsync(ICommandTransaction tx, int propertyId, long folioId, CancellationToken ct);

    /// <summary>Serialises everything that decides the fate of one paper number (enter, cancel, take back) until the transaction ends.</summary>
    Task LockNumberAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct);

    /// <summary>Takes a cancelled number back; false when it was not cancelled.</summary>
    Task<bool> DeleteCancelledAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct);

    /// <summary>The (IST) day a number was marked cancelled, or null when it is not cancelled (PAP lane 5 N4: the month lock of the cancellation).</summary>
    Task<DateOnly?> CancelledOnAsync(ICommandTransaction tx, int propertyId, string invoiceNo, CancellationToken ct);

    /// <summary>Deletes a Needed row (the stay goes back to an ordinary system invoice); false when the row is not Needed.</summary>
    Task<bool> DeleteNeededAsync(ICommandTransaction tx, long paperId, CancellationToken ct);

    /// <summary>The stay checked out on paper: the row is created (or kept) as Needed with the check-out date.</summary>
    Task SetNeededAsync(ICommandTransaction tx, int propertyId, long folioId, DateOnly neededDate, CancellationToken ct);

    /// <summary>Saves the entry as Pending (inserts, or updates the Needed row). Returns the row id.</summary>
    Task<long> SavePendingAsync(ICommandTransaction tx, int propertyId, long folioId, PaperSave save, CancellationToken ct);

    Task ConfirmAsync(ICommandTransaction tx, long paperId, int confirmedBy, DateTime utc, long invoiceId, CancellationToken ct);

    /// <summary>A rejected entry: every paper column is cleared, the number is free again and the row is Needed (with the paper date as the check-out date).</summary>
    Task ResetToNeededAsync(ICommandTransaction tx, long paperId, DateOnly neededDate, CancellationToken ct);

    /// <summary>The ivc.series row of the manual series (created on first use, last_seq 0, never advanced): the foreign key of ivc.invoice needs it; HCC numbers nothing in this series.</summary>
    Task EnsureSeriesAsync(ICommandTransaction tx, int propertyId, string fyCode, string prefix, DateTime utc, CancellationToken ct);
}

using Hcc.Application.Commands;
using Hcc.Contracts.Invoices;

namespace Hcc.Application.Invoices;

/// <summary>An outage of the software (<c>ivc.paper_outage</c>, migration 5014).</summary>
public sealed record OutageRow(long OutageId, int PropertyId, int Serial, DateOnly StartDate, string? StartTime, string Cause, string? FirstInvoiceNo, string? FirstReceiptNo, string? FirstGrcNo, int DeclaredBy,
    DateTime DeclaredUtc, string Status, DateOnly? RestoredDate, string? RestoredTime, string? RestoreNote, int? ClosedBy, string? CloseReason, int? CountersignedBy);

/// <summary>
/// Which paper documents an outage owns on a day it shares with a neighbour (audit R1, default until O7): a document dated the shared day belongs to the outage that was not closed when it was entered. SharedStart is the first
/// outage day when the previous outage was restored on it (own documents were entered at or after OwnFrom); SharedEnd is the restoration day when the next outage starts on it (own documents were entered before NextFrom).
/// </summary>
public sealed record OutageScope(DateOnly? SharedStart, DateTime OwnFrom, DateOnly? SharedEnd, DateTime NextFrom)
{
    public static OutageScope None { get; } = new(null, DateTime.MinValue, null, DateTime.MaxValue);
}

/// <summary>One document of an outage's re-entry log (CC-03): an invoice, a receipt or a cancelled number.</summary>
public sealed record PaperLogRow(string Type, string No, DateOnly? Date, string Who, long? AmountPaise, string Status);

public sealed record OutageDayRow(DateOnly Date, int InvoiceCount, long InvoiceTotalPaise, long CollectionsPaise);

/// <summary>A paper receipt and the figures the checks need (<c>ivc.paper_receipt</c> + <c>pay.receipt</c>).</summary>
public sealed record PaperReceiptRow(long ReceiptId, string No, DateOnly PaperDate, string Tender, string Kind, long AmountPaise, bool OnShift);

public sealed record PaperShiftSave(DateOnly Date, string Shift, string? From, string? To, string? Cashier, long Opening, long Handover, long Counted, long Expected, long Difference, string? DifferenceReason,
    string PaidOutsJson, int EnteredBy, DateTime EnteredUtc);

/// <summary>Persistence of the outage, the paper receipts and the paper shifts (SQL adapter <c>SqlPaperReentryStore</c>, migrations 5014, 5015). Always inside the command's transaction unless a read says otherwise.</summary>
public interface IPaperReentryStore
{
    /// <summary>True when the property has recorded any outage.</summary>
    Task<bool> AnyOutageAsync(ICommandTransaction tx, int propertyId, CancellationToken ct);

    /// <summary>The outage that is not Closed (at most one), under an update lock, or null.</summary>
    Task<OutageRow?> NotClosedAsync(ICommandTransaction tx, int propertyId, CancellationToken ct);

    Task<OutageRow?> ByIdAsync(ICommandTransaction tx, int propertyId, long outageId, CancellationToken ct);

    Task<IReadOnlyList<OutageRow>> AllAsync(int propertyId, CancellationToken ct);

    Task<long> InsertOutageAsync(ICommandTransaction tx, int propertyId, DateOnly startDate, string? startTime, string cause, string? firstInvoiceNo, string? firstReceiptNo, string? firstGrcNo, int by, DateTime utc, CancellationToken ct);

    Task RestoreAsync(ICommandTransaction tx, long outageId, DateOnly date, string? time, string? note, int by, CancellationToken ct);

    Task UpsertDayAsync(ICommandTransaction tx, long outageId, DateOnly date, int invoiceCount, long invoiceTotal, long collections, int by, DateTime utc, CancellationToken ct);

    Task<IReadOnlyList<OutageDayRow>> DaysAsync(long outageId, CancellationToken ct);

    Task CloseAsync(ICommandTransaction tx, long outageId, int by, DateTime utc, string? reason, bool countersign, CancellationToken ct);

    Task CountersignAsync(ICommandTransaction tx, long outageId, int by, DateTime utc, CancellationToken ct);

    // ── what the close checks read ──
    Task<IReadOnlyList<string>> OpenInvoiceItemsAsync(int propertyId, CancellationToken ct);

    Task<IReadOnlyList<string>> UsedNumbersAsync(int propertyId, DateOnly from, DateOnly to, OutageScope scope, CancellationToken ct);

    /// <summary>Every paper number marked cancelled with the time it was marked (fix round 3 M1: a cancelled number fills a gap anywhere, but only one marked inside the outage's own window widens its range).</summary>
    Task<IReadOnlyList<(string No, DateTime Utc)>> CancelledNumbersAsync(int propertyId, CancellationToken ct);

    /// <summary>Every number typed on any paper invoice of the property, whichever outage (or none) it was entered under (fix round 4 R1: it fills a gap, never widens a range).</summary>
    Task<IReadOnlyList<string>> EnteredNumbersAsync(int propertyId, CancellationToken ct);

    Task<IReadOnlyList<PaperReceiptRow>> ReceiptsAsync(int propertyId, DateOnly from, DateOnly to, OutageScope scope, CancellationToken ct);

    Task<(int Count, long Total)> ConfirmedInvoicesOnAsync(int propertyId, DateOnly date, OutageScope scope, CancellationToken ct);

    /// <summary>The documents an outage owns in a window (invoices and receipts by paper date, cancelled numbers by the day they were marked), with the shared-day rule of <see cref="OutageScope"/> (PAP lane 5: the CC-03 log).</summary>
    Task<IReadOnlyList<PaperLogRow>> LogAsync(int propertyId, DateOnly from, DateOnly to, OutageScope scope, CancellationToken ct);

    // ── reads for the production screens ──
    Task<IReadOnlyList<PaperStayView>> StaysAsync(int propertyId, CancellationToken ct);

    Task<DateOnly> BusinessDateAsync(int propertyId, CancellationToken ct);

    // ── lane 3 ──
    Task<bool> ReceiptNoExistsAsync(ICommandTransaction tx, int propertyId, string no, CancellationToken ct);

    Task LockReceiptNoAsync(ICommandTransaction tx, int propertyId, string no, CancellationToken ct);

    Task InsertPaperReceiptAsync(ICommandTransaction tx, long receiptId, int propertyId, string no, DateOnly date, bool isCash, int by, DateTime utc, CancellationToken ct);

    /// <summary>True when the receipt was written on paper (it has a row in ivc.paper_receipt).</summary>
    Task<bool> IsPaperReceiptAsync(ICommandTransaction tx, long receiptId, CancellationToken ct);

    /// <summary>Cash taken for the folio on a date: shift cash and paper cash (payments and deposits), for the Rs 2,00,000 warning.</summary>
    Task<long> CashOnFolioDayAsync(ICommandTransaction tx, long folioId, DateOnly date, CancellationToken ct);

    /// <summary>All cash taken for the folio, shift cash and paper cash (payments and deposits): the stay total of the Rs 2,00,000 guard (audit R3, as the live guard's scope total).</summary>
    Task<long> CashOnFolioAsync(ICommandTransaction tx, long folioId, CancellationToken ct);

    /// <summary>The latest restoration date of any outage of the property, or null.</summary>
    Task<(int Serial, DateOnly Date, string? Time)?> LastRestorationAsync(ICommandTransaction tx, int propertyId, CancellationToken ct);

    Task<IReadOnlyList<PaperReceiptRow>> ReceiptsByNoAsync(ICommandTransaction tx, int propertyId, IReadOnlyList<string> nos, CancellationToken ct);

    Task<bool> ShiftExistsAsync(ICommandTransaction tx, int propertyId, DateOnly date, string shift, CancellationToken ct);

    Task<long> InsertShiftAsync(ICommandTransaction tx, int propertyId, PaperShiftSave save, IReadOnlyList<string> receiptNos, CancellationToken ct);
}

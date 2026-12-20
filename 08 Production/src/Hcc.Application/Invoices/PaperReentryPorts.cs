using Hcc.Application.Commands;
using Hcc.Contracts.Invoices;

namespace Hcc.Application.Invoices;

/// <summary>An outage of the software (<c>ivc.paper_outage</c>, migration 5014).</summary>
public sealed record OutageRow(long OutageId, int PropertyId, int Serial, DateOnly StartDate, string? StartTime, string Cause, string? FirstInvoiceNo, string? FirstReceiptNo, string? FirstGrcNo, int DeclaredBy,
    DateTime DeclaredUtc, string Status, DateOnly? RestoredDate, string? RestoredTime, string? RestoreNote, int? ClosedBy, string? CloseReason, int? CountersignedBy);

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

    Task<IReadOnlyList<string>> UsedNumbersAsync(int propertyId, CancellationToken ct);

    Task<IReadOnlyList<PaperReceiptRow>> ReceiptsAsync(int propertyId, DateOnly from, DateOnly to, CancellationToken ct);

    Task<(int Count, long Total)> ConfirmedInvoicesOnAsync(int propertyId, DateOnly date, CancellationToken ct);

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

    /// <summary>The latest restoration date of any outage of the property, or null.</summary>
    Task<(int Serial, DateOnly Date)?> LastRestorationAsync(ICommandTransaction tx, int propertyId, CancellationToken ct);

    Task<IReadOnlyList<PaperReceiptRow>> ReceiptsByNoAsync(ICommandTransaction tx, int propertyId, IReadOnlyList<string> nos, CancellationToken ct);

    Task<bool> ShiftExistsAsync(ICommandTransaction tx, int propertyId, DateOnly date, string shift, CancellationToken ct);

    Task<long> InsertShiftAsync(ICommandTransaction tx, int propertyId, PaperShiftSave save, IReadOnlyList<string> receiptNos, CancellationToken ct);
}

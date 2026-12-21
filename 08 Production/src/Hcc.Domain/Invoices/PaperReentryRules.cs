using System.Globalization;
using System.Text.RegularExpressions;
using Hcc.Contracts;
using Hcc.Domain.Errors;

namespace Hcc.Domain.Invoices;

/// <summary>
/// PAP lanes 3-4 · paper receipts (FO-09), paper shifts (FO-10), the outage (CC-01) and its re-entry log (CC-03) (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md sections 2.7, 2.9; DEC-326 / 327).
/// Pure rules, same codes, words and arithmetic as the prototype's 03 Prototype/src/domain/streams/paper-invoice.ts and handlers/paper-invoice.ts. Money = integer paise.
/// </summary>
public static partial class PaperReentryRules
{
    public const string NotOutage = "PAPER_NOT_OUTAGE", OutageOpenItems = "PAPER_OUTAGE_OPEN_ITEMS", OutageStatus = "PAPER_OUTAGE_STATUS", ReceiptNo = "PAPER_RECEIPT_NO", ReceiptDup = "PAPER_RECEIPT_DUP",
        ReceiptStay = "PAPER_RECEIPT_STAY", Shift = "PAPER_SHIFT", ShiftDiff = "PAPER_SHIFT_DIFF", ReceiptCorrect = "PAPER_RECEIPT_CORRECT", OutageStart = "PAPER_OUTAGE_START";

    public const string ReceiptCorrectText = "This receipt was written on paper (FO-09). Its payment type cannot be corrected here: the paper receipt stays as written; if the money really came another way, raise the refund / credit on paper and re-enter it.";

    /// <summary>Cash taken from one person in a day, in one transaction or for one event: Rs 2,00,000 or more is warned and recorded on a paper entry, never refused (Income-tax Act s.269ST; default until the owner / CA answer O4 / C6).</summary>
    public const long CashDayLimitPaise = 20_000_000;

    /// <summary>
    /// PAP lane 5 (design D5; default until the CA confirms the return date): re-entry is due 24 hours after the restoration, or at the end of the next GSTR-1 due day (the 11th of the month: this month's when the restoration
    /// falls on or before the 11th, else the next month's), whichever is earlier. It is shown red when past and never blocks an entry. Twin of the prototype's ppDueAt (local hotel time).
    /// </summary>
    public static DateTime DueAt(DateOnly restored, string? time, DateOnly? earliestDocument = null)
    {
        var at = time is { Length: 5 } && TimeOnly.TryParseExact(time, "HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t : TimeOnly.MinValue;
        var plus = restored.ToDateTime(at).AddHours(24);
        // fix round 3 S3 (default until the CA answers C9): the return date counts from the month of the paper documents: the 11th of the month AFTER the earliest paper document's month
        var basis = earliestDocument ?? restored;
        var (y, m) = basis.Month == 12 ? (basis.Year + 1, 1) : (basis.Year, basis.Month + 1);
        var ret = new DateTime(y, m, 11, 23, 59, 0, DateTimeKind.Unspecified);
        return plus < ret ? plus : ret;
    }

    public const string NotOutageText = "No outage is open for this date. Open the outage (Software Downtime Log, CC-01) first, or check the date on the paper bill.";
    public const string ReceiptNoText = "The paper receipt number must look like the printed one: R- and four to six digits (for example R-0021).";
    public const string ReceiptDupText = "This paper receipt number is already used.";
    public const string ReceiptStayText = "A paper receipt is entered on a confirmed or in-house stay (before its check-out).";
    public const string ShiftText = "Check the paper shift sheet: date, shift, opening cash, counted cash, and the receipts it lists (cash receipts of that date, each on one shift only).";
    public const string ShiftDiffText = "The counted cash differs from the book. Write the reason (10 to 200 characters); a difference above the Manager limit is decided by the Owner.";

    /// <summary>A shift difference above this (paise) is decided by the Owner (the prototype's SHIFT_MANAGER_DIFF_LIMIT).</summary>
    public const long ManagerDiffLimitPaise = 20_000;

    [GeneratedRegex(@"^R-\d{4,6}$")]
    private static partial Regex ReceiptShape();

    /// <summary>Upper case, spaces removed.</summary>
    public static string NormaliseReceipt(string? raw) => Regex.Replace((raw ?? string.Empty).ToUpperInvariant(), @"\s+", string.Empty);

    public static bool IsReceiptNo(string no) => ReceiptShape().IsMatch(no);

    public static HccException Refuse(HccErrorCode code, string reason, string message, IDictionary<string, object?>? extra = null) => PaperInvoiceRules.Refuse(code, reason, message, extra);

    /// <summary>Book = opening + cash receipts - paid-outs - handed over; difference = counted - book.</summary>
    public static (long Expected, long Difference) ShiftFigures(long opening, long cashReceipts, long paidOuts, long handover, long counted)
    {
        var expected = opening + cashReceipts - paidOuts - handover;
        return (expected, counted - expected);
    }

    /// <summary>Numbers between the first and the last number used (entered as an invoice or cancelled) that are neither: the desk enters them or marks them cancelled before the outage closes.</summary>
    public static IReadOnlyList<string> GapList(string prefix, string? firstInvoiceNo, IEnumerable<string> usedNumbers, IEnumerable<string>? widening = null, IEnumerable<string>? fillers = null)
    {
        ArgumentNullException.ThrowIfNull(usedNumbers);
        // fix round 3 M1: the range of an outage runs from its first number (or its lowest own number) to its highest own number; its own numbers are the invoices it owns and the cancelled numbers marked inside its window
        // (`widening`). Any cancelled number (`fillers`) fills a gap inside the range, but one marked before the outage opened or under another outage never widens it.
        var byYear = new SortedDictionary<string, SortedSet<int>>(StringComparer.Ordinal);
        var fill = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        // fix round 4 R2: the range ends at the highest own ENTERED number; a cancelled number widens it only below that (it never stretches it to a torn leaf far ahead), and an outage with no entered
        // number has no range. Fix round 4 R1: any entered number, whichever outage (or none) it was entered under, fills like a cancelled one (pass them in `fillers`) but never widens.
        foreach (var no in usedNumbers)
            if (PaperInvoiceRules.Parse(prefix, no) is { } p)
            {
                if (!byYear.TryGetValue(p.Fy, out var set)) byYear[p.Fy] = set = [];
                set.Add(p.Seq);
            }

        var below = new Dictionary<string, SortedSet<int>>(StringComparer.Ordinal);
        foreach (var no in widening ?? [])
            if (PaperInvoiceRules.Parse(prefix, no) is { } p && byYear.TryGetValue(p.Fy, out var own) && p.Seq <= own.Max)
            {
                if (!below.TryGetValue(p.Fy, out var set)) below[p.Fy] = set = [];
                set.Add(p.Seq);
            }

        foreach (var no in fillers ?? [])
            if (PaperInvoiceRules.Parse(prefix, no) is { } p)
            {
                if (!fill.TryGetValue(p.Fy, out var set)) fill[p.Fy] = set = [];
                set.Add(p.Seq);
            }

        var first = firstInvoiceNo is null ? null : PaperInvoiceRules.Parse(prefix, firstInvoiceNo);
        var gaps = new List<string>();
        foreach (var (fy, seqs) in byYear)
        {
            if (first is { } f && f.Fy != fy) continue;
            var lo = first is { } f2 ? f2.Seq : below.TryGetValue(fy, out var bl) ? Math.Min(seqs.Min, bl.Min) : seqs.Min;
            for (var n = lo; n <= seqs.Max; n++)
                if (!seqs.Contains(n) && !(fill.TryGetValue(fy, out var fl) && fl.Contains(n))) gaps.Add(string.Create(CultureInfo.InvariantCulture, $"{prefix}/{fy}/{PaperInvoiceRules.Marker}{n.ToString("D" + PaperInvoiceRules.Digits, CultureInfo.InvariantCulture)}"));
        }

        return gaps;
    }

    /// <summary>The dates of an outage from its start to its restoration day (both included).</summary>
    public static IEnumerable<DateOnly> Days(DateOnly from, DateOnly to)
    {
        for (var d = from; d <= to; d = d.AddDays(1)) yield return d;
    }
}

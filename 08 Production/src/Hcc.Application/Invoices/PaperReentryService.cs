using System.Globalization;
using System.Text.Json;
using Hcc.Application.Access;
using Hcc.Application.Billing;
using Hcc.Application.Closing;
using Hcc.Application.Commands;
using Hcc.Application.MoneyMasters;
using Hcc.Contracts.MoneyMasters;
using Hcc.Contracts;
using Hcc.Contracts.Invoices;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using Hcc.Domain.Money;
using Hcc.Domain.MoneyMasters;
using Re = Hcc.Domain.Invoices.PaperReentryRules;
using Rules = Hcc.Domain.Invoices.PaperInvoiceRules;

namespace Hcc.Application.Invoices;

/// <summary>
/// PAP lanes 3-4 · the outage (CC-01) with its re-entry log (CC-03), paper receipts (FO-09) and paper shifts (FO-10) (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md sections 2.7, 2.9; DEC-326 / 327).
/// A paper receipt is an ordinary <c>pay.receipt</c> (so the folio, the ledgers and the reports follow) dated the paper date with NO till and NO shift: paper cash never reaches the live drawer. Its cash sits on a paper shift
/// (an FO-10 sheet entered as a closed shift of its own). The outage closes only when every paper document is entered or cancelled, the number gaps are explained, no cash receipt is on no shift and the typed FO-23 day figures
/// agree with HCC (a difference only the Owner closes, with a reason). Prototype twin: 03 Prototype/src/services/mock/handlers/paper-invoice.ts (lanes 3-4 block).
/// </summary>
public sealed class PaperReentryService(ICommandRunner runner, IAccessPolicy policy, IPaperReentryStore store, InvoiceService core, IInvoiceStore invoices, IBillingStore billing, IPaymentMethodSource methods,
    TimeProvider clock, IBusinessDayGuard? days = null)
{
    public const string OpOpen = "OpenPaperOutage", OpRestore = "RestorePaperOutage", OpDay = "RecordPaperOutageDay", OpClose = "ClosePaperOutage", OpCountersign = "CountersignPaperOutage",
        OpReceipt = "RecordPaperReceipt", OpShift = "EnterPaperShift";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    private async Task<DateOnly> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct)
    {
        if (days is not null && await days.EnsureBusinessDayOpenAsync(tx, propertyId, ct).ConfigureAwait(false) is { } d) return d;
        return (await invoices.SupplierAsync(tx, propertyId, ct).ConfigureAwait(false)).BusinessDate;
    }

    private static string? Clip(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > n ? s.Trim()[..n] : s.Trim();

    private static string? Time(string? t) => t is { Length: 5 } && t[2] == ':' && char.IsDigit(t[0]) && char.IsDigit(t[1]) && char.IsDigit(t[3]) && char.IsDigit(t[4]) ? t : null;

    // ── the outage ──

    public async Task<CommandResult<PaperOutageResult>> OpenAsync(CommandContext ctx, OpenPaperOutageRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        var cause = (req.Cause ?? string.Empty).Trim();
        if (cause.Length is < 3 or > 200) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.Reason, "Write what failed (3 to 200 characters).");
        return await runner.RunAsync(ctx with { Operation = OpOpen }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            if (await store.NotClosedAsync(tx, ctx.PropertyId, c).ConfigureAwait(false) is not null) throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.OutageStatus, "An outage is already open: restore and close it first.");
            var start = req.StartDate ?? bd;
            if (start > bd) throw Re.Refuse(HccErrorCode.VALIDATION, Re.OutageStatus, "The outage starts on a date up to today (YYYY-MM-DD).");
            // audit note 2: two outages never overlap (their documents would appear in both logs)
            // audit R1 (default until owner question O7): the day of the previous restoration may host the next outage when it starts at or after the restored time
            var startTime = Time(req.StartTime);
            if (await store.LastRestorationAsync(tx, ctx.PropertyId, c).ConfigureAwait(false) is { } last
                && (start < last.Date || (start == last.Date && (startTime is null || last.Time is null || string.CompareOrdinal(startTime, last.Time) < 0))))
                throw Re.Refuse(HccErrorCode.VALIDATION, Re.OutageStart, $"The outage cannot start before the restoration of the previous outage (CC-01 serial {last.Serial}, restored {last.Date:yyyy-MM-dd}{(last.Time is null ? string.Empty : " " + last.Time)}); on the restoration day it needs a start time at or after the restored time.");
            string? firstInvoice = null;
            if (!string.IsNullOrWhiteSpace(req.FirstInvoiceNo))
            {
                var prefix = await core.PaperPrefixAsync(tx, ctx.PropertyId, start, c).ConfigureAwait(false);
                firstInvoice = Rules.Normalise(req.FirstInvoiceNo);
                if (firstInvoice.Length > Rules.NoMax || Rules.Parse(prefix, firstInvoice) is null) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.NoFormat, $"{Rules.NoFormatText} The prefix is {prefix}.");
            }

            string? firstReceipt = null;
            if (!string.IsNullOrWhiteSpace(req.FirstReceiptNo))
            {
                firstReceipt = Re.NormaliseReceipt(req.FirstReceiptNo);
                if (!Re.IsReceiptNo(firstReceipt)) throw Re.Refuse(HccErrorCode.VALIDATION, Re.ReceiptNo, Re.ReceiptNoText);
            }

            var id = await store.InsertOutageAsync(tx, ctx.PropertyId, start, Time(req.StartTime), cause, firstInvoice, firstReceipt, Clip(req.FirstGrcNo, 20), ctx.PrincipalId, Now, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_OUTAGE_OPENED", "paper-outage:" + N(id), $"manual mode declared from {start:yyyy-MM-dd} · {cause}", c).ConfigureAwait(false);
            return new PaperOutageResult(id, "Open");
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<PaperOutageResult>> RestoreAsync(CommandContext ctx, RestorePaperOutageRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpRestore }, req, async (tx, c) =>
        {
            var o = await store.ByIdAsync(tx, ctx.PropertyId, req.OutageId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Outage not found.");
            if (o.Status != "Open") throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.OutageStatus, "This outage is not in the right state for that (open → restored → closed).");
            // audit M1: while HCC was down nobody could close a day, so the business date is still the first outage day when HCC comes back: the restoration date is bounded by the calendar day (the clock), not by the business date
            var today = DateOnly.FromDateTime(Now.AddHours(5.5));
            var d = req.RestoredDate ?? today;
            if (d < o.StartDate || d > today) throw Re.Refuse(HccErrorCode.VALIDATION, Re.OutageStatus, "HCC was restored on a date from the outage start up to today (YYYY-MM-DD). The business date may still be on the first outage day: the restoration date is bounded by the calendar day, not by it.");
            await store.RestoreAsync(tx, o.OutageId, d, Time(req.RestoredTime), Clip(req.Note, 200), ctx.PrincipalId, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_OUTAGE_RESTORED", "paper-outage:" + N(o.OutageId), $"restored {d:yyyy-MM-dd}; re-entry within 24 hours", c).ConfigureAwait(false);
            return new PaperOutageResult(o.OutageId, "Restored");
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<PaperOutageResult>> RecordDayAsync(CommandContext ctx, RecordPaperOutageDayRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Issue, ct: ct).ConfigureAwait(false);
        if (req.InvoiceCount < 0 || req.InvoiceTotalPaise < 0 || req.CollectionsPaise < 0) throw Re.Refuse(HccErrorCode.VALIDATION, Re.OutageStatus, "Type the FO-23 figures of the day as whole numbers (a count, and amounts of 0 or more).");
        return await runner.RunAsync(ctx with { Operation = OpDay }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var o = await store.ByIdAsync(tx, ctx.PropertyId, req.OutageId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Outage not found.");
            if (o.Status == "Closed") throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.OutageStatus, "This outage is not in the right state for that (open → restored → closed).");
            if (req.Date < o.StartDate || req.Date > (o.RestoredDate ?? bd)) throw Re.Refuse(HccErrorCode.VALIDATION, Re.OutageStatus, "The day is inside the outage.");
            await store.UpsertDayAsync(tx, o.OutageId, req.Date, req.InvoiceCount, req.InvoiceTotalPaise, req.CollectionsPaise, ctx.PrincipalId, Now, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_OUTAGE_DAY_RECORDED", "paper-outage:" + N(o.OutageId), $"FO-23 of {req.Date:yyyy-MM-dd}: {req.InvoiceCount} invoices, {Rules.Money(req.InvoiceTotalPaise)}, collections {Rules.Money(req.CollectionsPaise)}", c).ConfigureAwait(false);
            return new PaperOutageResult(o.OutageId, o.Status);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>The shared-day rule of an outage (audit R1): which documents of the day it shares with its neighbours are its own.</summary>
    public async Task<OutageScope> ScopeAsync(int propertyId, OutageRow o, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(o);
        var all = await store.AllAsync(propertyId, ct).ConfigureAwait(false);
        var prev = all.Where(x => x.Serial < o.Serial && x.RestoredDate is not null).OrderByDescending(x => x.Serial).FirstOrDefault();
        var next = all.Where(x => x.Serial > o.Serial).OrderBy(x => x.Serial).FirstOrDefault();
        return new OutageScope(prev?.RestoredDate == o.StartDate ? o.StartDate : null, o.DeclaredUtc, next is not null && next.StartDate == o.RestoredDate ? o.RestoredDate : null, next?.DeclaredUtc ?? DateTime.MaxValue);
    }

    /// <summary>What keeps an outage from closing: <c>Hard</c> (open paper invoices, number gaps, cash receipts on no shift, missing FO-23 days) and <c>Totals</c> (FO-23 figures that differ from HCC; the Owner can close over these with a reason).</summary>
    public async Task<(List<string> Hard, List<string> Totals, IReadOnlyList<string> Gaps)> BlockersAsync(int propertyId, OutageRow o, DateOnly businessDate, CancellationToken ct)
    {
        var hard = new List<string>();
        var totals = new List<string>();
        hard.AddRange(await store.OpenInvoiceItemsAsync(propertyId, ct).ConfigureAwait(false));
        var scope = await ScopeAsync(propertyId, o, ct).ConfigureAwait(false);
        var upTo = o.RestoredDate ?? businessDate;
        var used = await store.UsedNumbersAsync(propertyId, o.StartDate, upTo, scope, ct).ConfigureAwait(false);
        var cancelled = await store.CancelledNumbersAsync(propertyId, ct).ConfigureAwait(false);
        var windowEnd = scope.NextFrom;
        var widening = cancelled.Where(c => c.Utc >= o.DeclaredUtc && c.Utc < windowEnd).Select(c => c.No).ToList();   // fix round 3 M1: marked inside this outage's own window
        var prefix = (o.FirstInvoiceNo ?? used.FirstOrDefault())?.Split('/')[0] ?? string.Empty;
        var entered = await store.EnteredNumbersAsync(propertyId, ct).ConfigureAwait(false);
        IReadOnlyList<string> gaps = prefix.Length == 0 ? Array.Empty<string>() : Re.GapList(prefix, o.FirstInvoiceNo, used, widening, cancelled.Select(c => c.No).Concat(entered));
        hard.AddRange(gaps.Select(g => $"Paper number {g} is neither entered nor marked cancelled"));
        var to = o.RestoredDate ?? businessDate;
        var cash = PaymentMethodBook.Effective(await methods.MethodsAsync(null, propertyId, ct).ConfigureAwait(false)).Where(m => m.SettlesToTill).Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        var receipts = await store.ReceiptsAsync(propertyId, o.StartDate, to, scope, ct).ConfigureAwait(false);
        hard.AddRange(receipts.Where(r => cash.Contains(r.Tender) && !r.OnShift).Select(r => $"Paper cash receipt {r.No} is on no paper shift (FO-10)"));
        if (o.RestoredDate is { } restored)
        {
            var dayRows = await store.DaysAsync(o.OutageId, ct).ConfigureAwait(false);
            foreach (var date in Re.Days(o.StartDate, restored))
            {
                var d = dayRows.FirstOrDefault(x => x.Date == date);
                if (d is null) { hard.Add($"The paper day summary (FO-23) of {date:yyyy-MM-dd} is not entered"); continue; }
                var (count, total) = await store.ConfirmedInvoicesOnAsync(propertyId, date, scope, ct).ConfigureAwait(false);
                var col = receipts.Where(r => r.PaperDate == date).Sum(r => r.AmountPaise);
                if (d.InvoiceCount != count || d.InvoiceTotalPaise != total) totals.Add($"{date:yyyy-MM-dd}: paper invoices {d.InvoiceCount} for {Rules.Money(d.InvoiceTotalPaise)}, HCC {count} for {Rules.Money(total)}");
                if (d.CollectionsPaise != col) totals.Add($"{date:yyyy-MM-dd}: paper collections {Rules.Money(d.CollectionsPaise)}, HCC {Rules.Money(col)}");
            }
        }

        return (hard, totals, gaps);
    }

    public async Task<CommandResult<PaperOutageResult>> CloseAsync(CommandContext ctx, ClosePaperOutageRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        var owner = await policy.HasAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Approve, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpClose }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var o = await store.ByIdAsync(tx, ctx.PropertyId, req.OutageId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Outage not found.");
            if (o.Status != "Restored") throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.OutageStatus, "Record the restoration before closing the outage.");
            var (hard, totals, _) = await BlockersAsync(ctx.PropertyId, o, bd, c).ConfigureAwait(false);
            if (hard.Count > 0)
                throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.OutageOpenItems, $"The outage cannot be closed yet: {string.Join("; ", hard.Take(5))}{(hard.Count > 5 ? $" … ({hard.Count} items)" : string.Empty)}.",
                    new Dictionary<string, object?> { ["items"] = hard });
            string? reason = null;
            if (totals.Count > 0)
            {
                if (!owner) throw Re.Refuse(HccErrorCode.FORBIDDEN, Re.OutageOpenItems, $"The day totals differ from the paper: {string.Join("; ", totals)}. Only the Owner can close with the difference explained.", new Dictionary<string, object?> { ["items"] = totals });
                reason = Rules.CleanReason(req.Reason);
            }

            await store.CloseAsync(tx, o.OutageId, ctx.PrincipalId, Now, reason, owner, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_OUTAGE_CLOSED", "paper-outage:" + N(o.OutageId), reason is null ? "closed" : $"closed with the difference explained: {reason}", c).ConfigureAwait(false);
            return new PaperOutageResult(o.OutageId, "Closed");
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<PaperOutageResult>> CountersignAsync(CommandContext ctx, CountersignPaperOutageRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Approve, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpCountersign }, req, async (tx, c) =>
        {
            var o = await store.ByIdAsync(tx, ctx.PropertyId, req.OutageId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Outage not found.");
            if (o.Status != "Closed" || o.CountersignedBy is not null) throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.OutageStatus, "This outage is not in the right state for that (open → restored → closed).");
            await store.CountersignAsync(tx, o.OutageId, ctx.PrincipalId, Now, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_OUTAGE_COUNTERSIGNED", "paper-outage:" + N(o.OutageId), "countersigned by the Owner", c).ConfigureAwait(false);
            return new PaperOutageResult(o.OutageId, "Closed");
        }, ct).ConfigureAwait(false);
    }

    // ── paper receipts (FO-09) ──

    public async Task<CommandResult<PaperReceiptResult>> RecordReceiptAsync(CommandContext ctx, RecordPaperReceiptRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        var kind = string.Equals(req.Kind, "deposit", StringComparison.OrdinalIgnoreCase) ? ReceiptKind.Deposit : ReceiptKind.Payment;
        // twin of the prototype: one coarse payments permission (PAY-001) for payments and deposits written on paper (audit note 7; the server's finer DepositRecord is not asked: the paper flow is one desk act)
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.PaymentRecord, AccessScopes.Any, ct: ct).ConfigureAwait(false);
        var amount = Paise.FromWire(req.AmountPaise).EnsureReceiptAmount();
        var no = Re.NormaliseReceipt(req.No);
        if (!Re.IsReceiptNo(no)) throw Re.Refuse(HccErrorCode.VALIDATION, Re.ReceiptNo, Re.ReceiptNoText);
        var reference = (req.Reference ?? string.Empty).Trim();
        var list = await methods.MethodsAsync(null, ctx.PropertyId, ct).ConfigureAwait(false);
        var method = PaymentMethodBook.Pick(list, req.Tender, MoneyMasterValues.FrontDesk, reference);
        return await runner.RunAsync(ctx with { Operation = OpReceipt }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var f = await billing.LockFolioAsync(tx, req.FolioId, c).ConfigureAwait(false);
            if (f is null || f.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            if (!f.IsOpen) throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.ReceiptStay, Re.ReceiptStayText);
            await EnsureDateAsync(tx, ctx.PropertyId, req.Date, bd, c).ConfigureAwait(false);
            await store.LockReceiptNoAsync(tx, ctx.PropertyId, no, c).ConfigureAwait(false);
            if (await store.ReceiptNoExistsAsync(tx, ctx.PropertyId, no, c).ConfigureAwait(false)) throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.ReceiptDup, $"{Re.ReceiptDupText} {no} is on another receipt.");
            var now = Now;
            var receipt = new NewReceipt(f.FolioId, kind, method.Name, amount, null, req.Date, null, null, reference.Length == 0 ? no : reference, null, ctx.PrincipalId, now);
            var id = await billing.InsertReceiptAsync(tx, receipt, c).ConfigureAwait(false);
            await store.InsertPaperReceiptAsync(tx, id, ctx.PropertyId, no, req.Date, method.SettlesToTill, ctx.PrincipalId, now, c).ConfigureAwait(false);
            await billing.TouchFolioAsync(tx, f.FolioId, c).ConfigureAwait(false);
            // audit S4 (default until the owner / CA answer O4 / C6): paper cash counts in the day total; crossing Rs 2,00,000 is warned and recorded, never refused (the cash is already taken)
            string? warning = null;
            if (method.SettlesToTill && (await store.CashOnFolioDayAsync(tx, f.FolioId, req.Date, c).ConfigureAwait(false) >= Re.CashDayLimitPaise || await store.CashOnFolioAsync(tx, f.FolioId, c).ConfigureAwait(false) >= Re.CashDayLimitPaise))
                warning = "WARNING: cash of Rs 2,00,000 or more from one person in a day or for one stay (Income-tax Act s.269ST). The receipt is recorded as written on paper; tell the Owner and the CA.";
            await tx.AuditAsync("PAPER_RECEIPT_RECORDED", "folio:" + N(f.FolioId), $"{no} · {method.Name} · {amount} · dated {req.Date:yyyy-MM-dd} · receipt {id}{(warning is null ? string.Empty : " · " + warning)}", c).ConfigureAwait(false);
            await tx.PublishAsync("ReceiptRecorded", f.FolioId, new { folioId = f.FolioId, receiptId = id, kind = FolioTotals.KindCode(kind), tender = method.Name, amountPaise = amount.Value, businessDate = req.Date }, c).ConfigureAwait(false);
            return new PaperReceiptResult(id, no, req.Date, amount.Value, warning);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>A paper document's date: not ahead of the business date, an earlier day only when it is the Owner's reopened day, and (once an outage is on record) inside an outage that is not closed.</summary>
    private async Task EnsureDateAsync(ICommandTransaction tx, int propertyId, DateOnly date, DateOnly bd, CancellationToken ct)
    {
        if (date > bd) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.DateAhead, Rules.DateAheadText);
        if (date < bd && (days is null || !await days.IsReopenedAsync(tx, propertyId, date, ct).ConfigureAwait(false))) throw Hcc.Domain.Closing.CloseRules.DayClosed(date);
        await PaperOutageGuard.EnsureAsync(store, tx, propertyId, date, bd, ct).ConfigureAwait(false);
    }

    // ── paper shifts (FO-10) ──

    public async Task<CommandResult<PaperShiftResult>> EnterShiftAsync(CommandContext ctx, EnterPaperShiftRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, BillingPermissions.PaymentRecord, AccessScopes.Any, ct: ct).ConfigureAwait(false);
        var owner = await policy.HasAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Approve, ct: ct).ConfigureAwait(false);
        var name = (req.Shift ?? string.Empty).Trim();
        if (name is not ("Morning" or "Evening" or "Night") || req.OpeningPaise < 0 || req.HandoverPaise < 0 || req.CountedPaise < 0) throw Re.Refuse(HccErrorCode.VALIDATION, Re.Shift, Re.ShiftText);
        var nos = (req.ReceiptNos ?? []).Select(Re.NormaliseReceipt).ToList();
        if (nos.Distinct().Count() != nos.Count) throw Re.Refuse(HccErrorCode.VALIDATION, Re.Shift, Re.ShiftText);
        var outs = (req.PaidOuts ?? []).ToList();
        if (outs.Any(p => p.AmountPaise < 0)) throw Re.Refuse(HccErrorCode.VALIDATION, Re.Shift, Re.ShiftText);
        var list = await methods.MethodsAsync(null, ctx.PropertyId, ct).ConfigureAwait(false);
        var cashNames = PaymentMethodBook.Effective(list).Where(m => m.SettlesToTill).Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        return await runner.RunAsync(ctx with { Operation = OpShift }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            await EnsureDateAsync(tx, ctx.PropertyId, req.Date, bd, c).ConfigureAwait(false);
            if (await store.ShiftExistsAsync(tx, ctx.PropertyId, req.Date, name, c).ConfigureAwait(false)) throw Re.Refuse(HccErrorCode.INVALID_TRANSITION, Re.Shift, "This paper shift is already entered.");
            var rows = await store.ReceiptsByNoAsync(tx, ctx.PropertyId, nos, c).ConfigureAwait(false);
            long cashIn = 0;
            foreach (var no in nos)
            {
                var r = rows.FirstOrDefault(x => x.No == no);
                if (r is null || !cashNames.Contains(r.Tender) || r.PaperDate != req.Date || r.OnShift)
                    throw Re.Refuse(HccErrorCode.VALIDATION, Re.Shift, $"{Re.ShiftText} {no} is not a cash paper receipt of {req.Date:yyyy-MM-dd} still on no shift.");
                cashIn += r.Kind is "refund" or "deposit-return" ? -r.AmountPaise : r.AmountPaise;
            }

            var (expected, difference) = Re.ShiftFigures(req.OpeningPaise, cashIn, outs.Sum(p => p.AmountPaise), req.HandoverPaise, req.CountedPaise);
            string? why = null;
            if (difference != 0)
            {
                why = (req.DifferenceReason ?? string.Empty).Trim();
                if (why.Length is < Rules.MinReason or > Rules.MaxReason)
                    throw Re.Refuse(HccErrorCode.VALIDATION, Re.ShiftDiff, $"{Re.ShiftDiffText} Book {Rules.Money(expected)}, counted {Rules.Money(req.CountedPaise)}.");
                if (Math.Abs(difference) > Re.ManagerDiffLimitPaise && !owner) throw Re.Refuse(HccErrorCode.FORBIDDEN, Re.ShiftDiff, Re.ShiftDiffText);
            }

            var save = new PaperShiftSave(req.Date, name, Time(req.From), Time(req.To), Clip(req.Cashier, 60), req.OpeningPaise, req.HandoverPaise, req.CountedPaise, expected, difference, why,
                JsonSerializer.Serialize(outs.Select(p => new { no = Clip(p.No, 20), purpose = Clip(p.Purpose, 80), amountPaise = p.AmountPaise })), ctx.PrincipalId, Now);
            var id = await store.InsertShiftAsync(tx, ctx.PropertyId, save, nos, c).ConfigureAwait(false);
            // audit S3 (default until the CA answers C7): the paper difference is booked like a live one (cash over / short on the paper date) through the same event; the negative id keeps its source key apart from the real shifts'. Handover and paid-outs are NOT booked (owner questions O3 / O6).
            if (difference != 0)
                await tx.PublishAsync(Hcc.Contracts.Accounting.AccountingEvents.ShiftDifferenceDecided, -id, new Hcc.Contracts.Accounting.ShiftDifferenceDecidedEvent(-id, 0, "Approved", req.Date, expected, req.CountedPaise), c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_SHIFT_ENTERED", "paper-shift:" + N(id), $"{name} {req.Date:yyyy-MM-dd} · book {Rules.Money(expected)}, counted {Rules.Money(req.CountedPaise)}{(difference != 0 ? $" · difference {Rules.Money(difference)}" : string.Empty)}", c).ConfigureAwait(false);
            return new PaperShiftResult(id, expected, difference);
        }, ct).ConfigureAwait(false);
    }

    // ── reads for the production screens ──

    public async Task<IReadOnlyList<PaperStayView>> StaysAsync(int propertyId, int principalId, CancellationToken ct = default)
    {
        await policy.RequireAsync(propertyId, principalId, InvoicePermissions.View, ct: ct).ConfigureAwait(false);
        return await store.StaysAsync(propertyId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PaperOutageView>> OutagesAsync(int propertyId, int principalId, CancellationToken ct = default)
    {
        await policy.RequireAsync(propertyId, principalId, InvoicePermissions.View, ct: ct).ConfigureAwait(false);
        var bd = await store.BusinessDateAsync(propertyId, ct).ConfigureAwait(false);
        var views = new List<PaperOutageView>();
        foreach (var o in await store.AllAsync(propertyId, ct).ConfigureAwait(false))
        {
            var dayRows = await store.DaysAsync(o.OutageId, ct).ConfigureAwait(false);
            DateOnly? earliest = null;
            if (o.RestoredDate is not null)
            {
                var own = await store.LogAsync(propertyId, o.StartDate, o.RestoredDate.Value, await ScopeAsync(propertyId, o, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                earliest = own.Where(r => r.Type is not ("Cancelled number" or "Shift") && r.Date is not null).Select(r => r.Date).Min() ?? o.StartDate;
            }

            DateTime? due = o.RestoredDate is { } rd ? Re.DueAt(rd, o.RestoredTime, earliest) : null; // PAP lane 5: the 24-hour / return-date deadline, red when past, never blocking
            IReadOnlyList<string> gaps = [];
            var blockers = new List<string>();
            var totalsOnly = new List<string>();
            if (o.Status != "Closed")
            {
                var (hard, totals, g) = await BlockersAsync(propertyId, o, bd, ct).ConfigureAwait(false);
                gaps = g;
                blockers.AddRange(hard);
                blockers.AddRange(totals);
                totalsOnly.AddRange(totals);
            }

            views.Add(new PaperOutageView(o.OutageId, o.Serial, o.StartDate, o.StartTime, o.Cause, o.FirstInvoiceNo, o.FirstReceiptNo, o.FirstGrcNo, o.DeclaredBy, o.Status, o.RestoredDate, o.RestoredTime, o.RestoreNote,
                o.CloseReason, o.ClosedBy, o.CountersignedBy, dayRows.Select(d => new PaperOutageDayView(d.Date, d.InvoiceCount, d.InvoiceTotalPaise, d.CollectionsPaise)).ToList(), gaps, blockers,
                due?.ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture), due is { } dd && o.Status != "Closed" && Now.AddHours(5.5) > dd, totalsOnly));
        }

        return views;
    }
}

/// <summary>PAP lane 4 (design 4.2 PAPER_NOT_OUTAGE): once the property has recorded any outage, a paper document needs an outage that is not closed and covers its date. With none on record nothing changes.</summary>
public static class PaperOutageGuard
{
    public static async Task EnsureAsync(IPaperReentryStore store, ICommandTransaction tx, int propertyId, DateOnly date, DateOnly businessDate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!await store.AnyOutageAsync(tx, propertyId, ct).ConfigureAwait(false)) return;
        var o = await store.NotClosedAsync(tx, propertyId, ct).ConfigureAwait(false);
        if (o is null || date < o.StartDate || date > (o.RestoredDate ?? businessDate))
            throw PaperReentryRules.Refuse(HccErrorCode.INVALID_TRANSITION, PaperReentryRules.NotOutage, PaperReentryRules.NotOutageText);
    }
}

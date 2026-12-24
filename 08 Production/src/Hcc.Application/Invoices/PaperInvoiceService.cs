using System.Globalization;
using System.Text.Json;
using Hcc.Application.Access;
using Hcc.Application.Accounting;
using Hcc.Application.Billing;
using Hcc.Application.Closing;
using Hcc.Application.Commands;
using Hcc.Contracts;
using Hcc.Contracts.Invoices;
using Hcc.Domain.Billing;
using Hcc.Domain.Closing;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using Hcc.Domain.Money;
using Rules = Hcc.Domain.Invoices.PaperInvoiceRules;

namespace Hcc.Application.Invoices;

/// <summary>
/// PAP lanes 1-2 · paper bills re-entry (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; owner rulings DEC-326 / 327, 20 Dec 2026). The bill book of the manual series (PREFIX/2627/M0001 …) is typed
/// in from the paper copy; HCC never generates a number of it. The stay has already checked out (CheckoutStay) and the folio is settled: only the INVOICE document waits. EnterPaperInvoice saves the entry as
/// Pending (every rule: number, date, locks, split, recipient, arithmetic, round-off bound, folio total, slab variance) and a caller who holds PERM-INV-007 (Manager, Owner) confirms in the same step;
/// ConfirmPaperInvoice does it for another person; RejectPaperInvoice frees the number and puts the stay back to "needs a paper invoice" (it never gets a system number). The confirmed invoice carries the
/// PAPER figures as issued (taxable, CGST, SGST, round-off, total) over HCC's own invoice lines; the folio, cash book and ledgers keep HCC's figures. A Pending or Needed paper invoice holds the day close
/// (CloseRules.Paper). Prototype twin: 03 Prototype/src/services/mock/handlers/paper-invoice.ts.
/// </summary>
public sealed class PaperInvoiceService(ICommandRunner runner, IAccessPolicy policy, IPaperInvoiceStore store, IInvoiceStore invoices, IEnumerable<IInvoiceSource> sources, IBillingStore billing,
    InvoiceService core, TimeProvider clock, IBusinessDayGuard? days = null, IAccountingDayHooks? dayHooks = null, IYearLockGuard? years = null, IPaperReentryStore? outages = null)
{
    public const string OpEnter = "EnterPaperInvoice", OpConfirm = "ConfirmPaperInvoice", OpReject = "RejectPaperInvoice", OpNeeded = "MarkPaperInvoiceNeeded", OpBook = "RecordPaperBook", OpCancel = "CancelPaperNumber", OpUncancel = "UncancelPaperNumber", OpRelease = "ReleasePaperStay";

    public const string EventConfirmed = "PaperInvoiceConfirmed";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    private IInvoiceSource FolioSource => sources.First(s => string.Equals(s.Kind, FolioInvoiceSource.FolioKind, StringComparison.OrdinalIgnoreCase));

    private Task<bool> HoldsAsync(int propertyId, int principalId, string permission, CancellationToken ct) => policy.HasAsync(propertyId, principalId, permission, ct: ct);

    // ── the figures the confirmed invoice stores, and what is kept next to them ──

    private sealed record StoredLine(string Desc, string Sac, int Qty, int Bps, long Gross, long Taxable, long Cgst, long Sgst);

    private sealed record StoredHcc(IReadOnlyList<Rules.Slab> Slabs, long Taxable, long Cgst, long Sgst, long Total);

    /// <summary>The folio as a document (it must be a settled, checked-out folio with something to invoice) and HCC's figures of it.</summary>
    private async Task<(InvoiceSourceDocument Doc, IReadOnlyList<InvoiceLine> Lines, Rules.Figures Hcc)> LoadFolioAsync(ICommandTransaction tx, int propertyId, long folioId, CancellationToken ct)
    {
        var doc = FolioSource is FolioInvoiceSource folioSource
            ? await folioSource.LoadForPaperAsync(tx, propertyId, folioId, ct).ConfigureAwait(false) // DEC-332: a paper check-out may still carry the round-off as an open balance
            : await FolioSource.LoadForIssueAsync(tx, propertyId, folioId, ct).ConfigureAwait(false);
        var lines = InvoiceRules.BuildLines(doc.Lines, interState: false);
        var hcc = Rules.HccFigures(lines.Select(l => (l.Taxable.Value, l.Bps, l.Cgst.Value, l.Sgst.Value)));
        return (doc, lines, hcc);
    }

    private async Task<DateOnly> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct)
    {
        if (days is not null && await days.EnsureBusinessDayOpenAsync(tx, propertyId, ct).ConfigureAwait(false) is { } d) return d;
        return (await invoices.SupplierAsync(tx, propertyId, ct).ConfigureAwait(false)).BusinessDate;
    }

    private async Task EnsureNotLockedAsync(ICommandTransaction tx, int propertyId, DateOnly date, CancellationToken ct)
    {
        if ((dayHooks is not null && await dayHooks.IsLockedAsync(tx, propertyId, date, ct).ConfigureAwait(false))
            || (years is not null && await years.LockedFyAsync(tx, propertyId, date, ct).ConfigureAwait(false) is not null))
            throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.MonthLocked, Rules.MonthLockedText);
    }

    /// <summary>The typed number against the pattern, the financial year of the date, the other documents, the cancelled numbers and the recorded books. Returns the normalised number, its FY code and sequence.</summary>
    private async Task<(string No, string Fy, int Seq, string Prefix)> CheckNumberAsync(ICommandTransaction tx, int propertyId, string? raw, DateOnly date, long folioId, CancellationToken ct)
    {
        var prefix = await core.PaperPrefixAsync(tx, propertyId, date, ct).ConfigureAwait(false);
        var no = Rules.Normalise(raw);
        if (no.Length > Rules.NoMax) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.NoFormat, $"{Rules.NoFormatText} The prefix is {prefix}; the whole number is at most {Rules.NoMax} characters. Add a manual-series row with a shorter prefix (Master configuration › Numbering series), or shorten the tax-invoice prefix.");
        if (Rules.Parse(prefix, no) is not { } p) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.NoFormat, $"{Rules.NoFormatText} The prefix is {prefix}.");
        await store.LockNumberAsync(tx, propertyId, no, ct).ConfigureAwait(false); // audit FIX1 5: two entries / a cancel and an entry of one number are serialised; the second sees the first's result
        if (p.Fy != InvoiceNumbering.FyCode(date)) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.NoFy, Rules.NoFyText);
        if (p.Seq < 1) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.NoFormat, Rules.NoFormatText);
        if (await store.NumberInUseAsync(tx, propertyId, no, folioId, ct).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NoDuplicate, $"{Rules.NoDuplicateText} {no} is held by another document.");
        if (await store.IsCancelledAsync(tx, propertyId, no, ct).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NoCancelled, Rules.NoCancelledText);
        var books = await store.BooksAsync(tx, propertyId, p.Fy, ct).ConfigureAwait(false);
        if (books.Count > 0 && !books.Any(b => p.Seq >= b.From && p.Seq <= b.To)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NoRange, Rules.NoRangeText);
        return (no, p.Fy, p.Seq, prefix);
    }

    // ── MarkPaperInvoiceNeeded ──

    /// <summary>The stay checked out on paper and its paper invoice number is typed next: the row is Needed (the day cannot close until it is entered and confirmed). No system number is ever issued for it.</summary>
    public async Task<CommandResult<PaperAckResult>> MarkNeededAsync(CommandContext ctx, FolioPaperRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Issue, ct: ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpNeeded }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var f = await billing.LockFolioAsync(tx, req.FolioId, c).ConfigureAwait(false);
            if (f is null || f.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            if (f.ReservationStatus != "Departed") throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Status, Rules.StatusText);
            if (await billing.IsSplitStayAsync(tx, req.FolioId, c).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.SplitV1, Rules.SplitV1Text);
            if (await invoices.InvoiceIdForSourceAsync(tx, ctx.PropertyId, FolioInvoiceSource.FolioKind, req.FolioId, c).ConfigureAwait(false) is not null) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Status, Rules.StatusText);
            if (outages is not null) await PaperOutageGuard.EnsureAsync(outages, tx, ctx.PropertyId, bd, bd, c).ConfigureAwait(false); // audit S1: marking a stay "checked out on paper" needs an open outage once one is on record
            await store.SetNeededAsync(tx, ctx.PropertyId, req.FolioId, bd, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_INVOICE_NEEDED", "folio:" + N(req.FolioId), $"checked out on paper {bd:yyyy-MM-dd}: the paper invoice number is typed next", c).ConfigureAwait(false);
            return new PaperAckResult("Needed");
        }, ct).ConfigureAwait(false);
    }

    // ── EnterPaperInvoice ──

    public async Task<CommandResult<PaperInvoiceResult>> EnterAsync(CommandContext ctx, EnterPaperInvoiceRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Issue, ct: ct).ConfigureAwait(false);
        var confirms = await HoldsAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct).ConfigureAwait(false);
        var owner = await HoldsAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Approve, ct).ConfigureAwait(false); // PERM-INV-003: Owner only
        return await runner.RunAsync(ctx with { Operation = OpEnter }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var folio = await billing.LockFolioAsync(tx, req.FolioId, c).ConfigureAwait(false);
            if (folio is null || folio.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            if (folio.ReservationStatus != "Departed") throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Status, Rules.StatusText);
            if (await billing.IsSplitStayAsync(tx, req.FolioId, c).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.SplitV1, Rules.SplitV1Text);
            if (await invoices.InvoiceIdForSourceAsync(tx, ctx.PropertyId, FolioInvoiceSource.FolioKind, req.FolioId, c).ConfigureAwait(false) is not null) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Status, Rules.StatusText);
            var row = await store.ForFolioAsync(tx, ctx.PropertyId, req.FolioId, c).ConfigureAwait(false);
            if (row is { Status: Rules.Pending }) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.PendingCode, Rules.PendingText);
            // audit FIX1 2: the stay must already be marked "needs a paper invoice" (CheckoutStay with PaperBill, or MarkPaperInvoiceNeeded): a refused entry then leaves it marked, visible to the day close
            if (row is not { Status: Rules.Needed }) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Status, "This stay is not marked as checked out on paper: check it out as a paper bill (or mark it) first.");

            // the date: not ahead of the business date; an earlier day only when it is the day the stay checked out (recorded as Needed) and the Owner reopened it; D4: the day the guest left
            var date = req.Date;
            if (date > bd) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.DateAhead, Rules.DateAheadText);
            if (date < bd && (days is null || !await days.IsReopenedAsync(tx, ctx.PropertyId, date, c).ConfigureAwait(false))) throw CloseRules.DayClosed(date);
            var leftOn = row.NeededDate ?? bd;
            if (date != leftOn) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.DateStay, Rules.DateStayText);
            await EnsureNotLockedAsync(tx, ctx.PropertyId, date, c).ConfigureAwait(false);
            // audit S1: no outage guard here: the stay was marked (CheckoutStay {PaperBill} / MarkPaperInvoiceNeeded) inside an open outage, so its number is accepted whatever has happened to the outage since

            var number = await CheckNumberAsync(tx, ctx.PropertyId, req.No, date, req.FolioId, c).ConfigureAwait(false);

            // the recipient as written on the paper copy
            var rec = req.Recipient;
            var gstin = (rec?.Gstin ?? string.Empty).Trim().ToUpperInvariant();
            var b2b = string.Equals(rec?.Type, "B2B", StringComparison.OrdinalIgnoreCase) || (string.IsNullOrWhiteSpace(rec?.Type) && gstin.Length > 0);
            if (b2b && Gstin.Problem(gstin, "company") is { } problem) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.Gstin, problem);
            if (!b2b && gstin.Length > 0) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.Gstin, "A bill to a person (B2C) carries no GSTIN. Choose B2B for a company bill.");
            var party = await invoices.FolioPartyAsync(tx, req.FolioId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            var name = string.IsNullOrWhiteSpace(rec?.Name) ? party.GuestName : rec!.Name!.Trim();

            // the figures
            var (_, _, hcc) = await LoadFolioAsync(tx, ctx.PropertyId, req.FolioId, c).ConfigureAwait(false);
            var typed = (req.Lines ?? []).Select(l => new Rules.PaperLine((l.Desc ?? string.Empty).Trim(), (l.Sac ?? string.Empty).Trim(), l.Qty ?? 1, l.Bps, l.GrossPaise, l.TaxablePaise, l.CgstPaise, l.SgstPaise)).ToList();
            var a = Rules.Assess(typed, req.RoundOffPaise ?? 0, req.TotalPaise, hcc, req.VarianceReason);
            var now = Now;
            var save = new PaperSave(number.No, number.Fy, number.Seq, date, (req.Time ?? string.Empty).Trim(), (req.Copy ?? string.Empty).Trim(), b2b ? "B2B" : "B2C", name, b2b ? gstin : null,
                string.IsNullOrWhiteSpace(rec?.Address) ? null : rec!.Address!.Trim(),
                JsonSerializer.Serialize(typed.Select(l => new StoredLine(l.Desc, l.Sac, l.Qty, l.Bps, l.Gross, l.Taxable, l.Cgst, l.Sgst)), Json),
                JsonSerializer.Serialize(new StoredHcc(hcc.Slabs, hcc.Taxable, hcc.Cgst, hcc.Sgst, hcc.Total), Json), JsonSerializer.Serialize(a.VarianceList, Json), a.IsOverBand,
                a.IsOverBand ? req.VarianceReason!.Trim() : null, req.RoundOffPaise ?? 0, req.TotalPaise, ctx.PrincipalId, now);
            var paperId = await store.SavePendingAsync(tx, ctx.PropertyId, req.FolioId, save, c).ConfigureAwait(false);
            var roundNote = await PostRoundOffAsync(tx, ctx, req.FolioId, number.No, req.TotalPaise, hcc.Total, date, c).ConfigureAwait(false); // DEC-332
            await tx.AuditAsync("PAPER_INVOICE_ENTERED", "folio:" + N(req.FolioId), $"{number.No} dated {date:yyyy-MM-dd} · total {Rules.Money(req.TotalPaise)}{(a.IsOverBand ? " · slab variance beyond the band" : string.Empty)}{roundNote}", c).ConfigureAwait(false);

            // a Manager / the Owner confirms in the same step; a variance beyond the band only the Owner
            if (confirms && (!a.IsOverBand || owner))
            {
                var row2 = (await store.ForFolioAsync(tx, ctx.PropertyId, req.FolioId, c).ConfigureAwait(false))!;
                var id = await ConfirmCoreAsync(tx, ctx, row2, c).ConfigureAwait(false);
                return new PaperInvoiceResult(Rules.Confirmed, number.No, id, a.IsOverBand, req.TotalPaise);
            }

            _ = paperId;
            return new PaperInvoiceResult(Rules.Pending, number.No, null, a.IsOverBand, req.TotalPaise);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>DEC-332 (owner 22 Dec 2026): the round-off (paper total minus HCC's exact figure) is posted as a folio line of its own (Correction kind, no GST, the words of <see cref="Rules.RoundOffLabel"/>), so the folio equals the paper total.
    /// Only when the money fits: the folio balance before the line is exactly minus the round-off (the guest paid the paper total). A folio settled at HCC's exact figure (balance 0) gets no line (the paper carries the rounding alone).
    /// Any other balance is refused (PAPER_ROUND_SETTLE). The line books to the existing adjustment ledger (line:adjustment, 4910 Refunds, reversals and credit notes): CA to confirm, or a ledger of its own.</summary>
    private async Task<string> PostRoundOffAsync(ICommandTransaction tx, CommandContext ctx, long folioId, string no, long paperTotal, long hccTotal, DateOnly date, CancellationToken c)
    {
        var r = paperTotal - hccTotal;
        var figures = FolioStatement.Compute(await billing.LinesAsync(tx, folioId, c).ConfigureAwait(false), await billing.ReceiptsAsync(tx, folioId, c).ConfigureAwait(false));
        if (r == 0)
        {
            // DEC-334: the paper total equals HCC's figure: nothing to round, so nothing may be open
            if (figures.Balance.Value != 0) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.RoundSettle, $"{Rules.RoundSettleText} Paper {Rules.Money(paperTotal)}, folio {Rules.Money(hccTotal)}, received {Rules.Money(hccTotal - figures.Balance.Value)}.");
            return string.Empty;
        }
        if (figures.Balance.Value == 0) return $" · folio settled at HCC's figure: no round-off line (paper differs by {Rules.Money(r)})";
        if (figures.Balance.Value != -r) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.RoundSettle, $"{Rules.RoundSettleText} Paper {Rules.Money(paperTotal)}, folio {Rules.Money(hccTotal)}, received {Rules.Money(hccTotal - figures.Balance.Value)}.");
        var line = new NewCharge(folioId, ChargeKind.Correction, date, $"{Rules.RoundOffLabel} {no}", new Paise(r), 0, Paise.Zero, null, null, ctx.PrincipalId, Now, ExplicitFolio: true, RoundOff: true);
        var id = await billing.InsertChargeAsync(tx, line, c).ConfigureAwait(false);
        await tx.PublishAsync("ChargePosted", folioId, new { folioId, chargeId = id, kind = "correction", serviceDate = date, amountPaise = r, taxPaise = 0L }, c).ConfigureAwait(false);
        return $" · round-off {Rules.Money(r)} posted on the folio (no GST)";
    }

    /// <summary>DEC-332: a rejected entry withdraws its round-off line (a reversal of the same words).</summary>
    private async Task ReverseRoundOffAsync(ICommandTransaction tx, CommandContext ctx, long folioId, string no, DateOnly businessDate, CancellationToken c)
    {
        var lines = await billing.LinesAsync(tx, folioId, c).ConfigureAwait(false);
        var reversed = lines.Where(l => l.ReversesChargeId is not null).Select(l => l.ReversesChargeId!.Value).ToHashSet();
        foreach (var l in lines.Where(l => l.RoundOff && l.ReversesChargeId is null && l.Label == $"{Rules.RoundOffLabel} {no}" && !reversed.Contains(l.ChargeId)))
        {
            var rev = new NewCharge(folioId, ChargeKind.Correction, businessDate, $"Reversal · {l.Label}", -l.Amount, 0, Paise.Zero, l.ChargeId, null, ctx.PrincipalId, Now, ExplicitFolio: true);
            var id = await billing.InsertChargeAsync(tx, rev, c).ConfigureAwait(false);
            await tx.PublishAsync("ChargePosted", folioId, new { folioId, chargeId = id, kind = "correction", serviceDate = businessDate, amountPaise = rev.Amount.Value, taxPaise = 0L }, c).ConfigureAwait(false);
        }
    }

    // ── ConfirmPaperInvoice ──

    public async Task<CommandResult<PaperInvoiceResult>> ConfirmAsync(CommandContext ctx, FolioPaperRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        var owner = await HoldsAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.Approve, ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpConfirm }, req, async (tx, c) =>
        {
            await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var f = await billing.LockFolioAsync(tx, req.FolioId, c).ConfigureAwait(false);
            if (f is null || f.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            var row = await store.ForFolioAsync(tx, ctx.PropertyId, req.FolioId, c).ConfigureAwait(false);
            if (row is not { Status: Rules.Pending }) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NotFound, Rules.NotFoundText);
            if (row.EnteredBy == ctx.PrincipalId) throw Rules.Refuse(HccErrorCode.FORBIDDEN, Rules.Approver, Rules.ApproverText);
            if (row.OverBand && !owner) throw Rules.Refuse(HccErrorCode.FORBIDDEN, Rules.Approver, "A slab variance beyond the rounding band is confirmed by the Owner only.");
            var id = await ConfirmCoreAsync(tx, ctx, row, c).ConfigureAwait(false);
            return new PaperInvoiceResult(Rules.Confirmed, row.InvoiceNo!, id, row.OverBand, row.TotalPaise ?? 0);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Every rule again against the folio as it stands now, then the invoice: HCC's own lines, the paper figures as issued, the round-off line, the paper date.</summary>
    private async Task<long> ConfirmCoreAsync(ICommandTransaction tx, CommandContext ctx, PaperRow row, CancellationToken c)
    {
        var date = row.PaperDate!.Value;
        await EnsureNotLockedAsync(tx, ctx.PropertyId, date, c).ConfigureAwait(false);
        var number = await CheckNumberAsync(tx, ctx.PropertyId, row.InvoiceNo, date, row.FolioId, c).ConfigureAwait(false);
        var (doc, lines, hcc) = await LoadFolioAsync(tx, ctx.PropertyId, row.FolioId, c).ConfigureAwait(false);
        var total = row.TotalPaise!.Value;
        if (!Rules.TotalAgrees(hcc.Total, total)) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.TotalMismatch, $"{Rules.TotalMismatchText} Paper {Rules.Money(total)}, folio {Rules.Money(hcc.Total)}.");
        var typed = JsonSerializer.Deserialize<List<StoredLine>>(row.LinesJson!, Json)!;
        var (supplier, supplierGstin, supplierState) = await core.PaperSupplierAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
        var recipient = new Recipient(string.Equals(row.SupplyType, "B2B", StringComparison.Ordinal) ? SupplyType.B2B : SupplyType.B2C, row.BuyerName, row.BuyerGstin, row.BuyerAddress, supplierState, false);
        var paperFigures = new InvoiceFigures(new Paise(typed.Sum(l => l.Taxable)), new Paise(typed.Sum(l => l.Cgst)), new Paise(typed.Sum(l => l.Sgst)), Paise.Zero, new Paise(total));
        var now = Now;
        await store.EnsureSeriesAsync(tx, ctx.PropertyId, number.Fy, number.Prefix, now, c).ConfigureAwait(false);
        // PAP lane 5 (DEC-327): the stored invoice carries the PAPER lines as typed (the register, GSTR-1, the re-print read them); the folio, the cash book and the ledgers keep HCC's own figures. SAC = HCC's by the line's words.
        var paperLines = typed.Select((l, i) =>
        {
            var category = Rules.CategoryOf(l.Desc, l.Sac);
            return new InvoiceLine(i + 1, null, "paper", date, l.Desc, category, SacCodes.For(category), new Paise(l.Taxable), l.Bps, new Paise(l.Cgst + l.Sgst), new Paise(l.Cgst), new Paise(l.Sgst), Paise.Zero);
        }).ToList();
        var record = new InvoiceRecord(0, ctx.PropertyId, InvoiceDocType.ManualInvoice, number.No, number.Fy, number.Seq, date, FolioInvoiceSource.FolioKind, row.FolioId, doc.Reference, doc.PeriodFrom, doc.PeriodTo,
            recipient, supplier.Name, supplierGstin, supplierState, supplier.Address, paperLines, paperFigures, InvoiceRules.Words(new Paise(total)), ctx.PrincipalId, now, 1, new Paise(row.RoundOffPaise ?? 0));
        var invoiceId = await invoices.InsertInvoiceAsync(tx, record, c).ConfigureAwait(false);
        await store.ConfirmAsync(tx, row.PaperId, ctx.PrincipalId, now, invoiceId, c).ConfigureAwait(false);
        await tx.AuditAsync("PAPER_INVOICE_CONFIRMED", "invoice:" + N(invoiceId), $"Tax invoice {number.No} (paper, dated {date:yyyy-MM-dd}) · folio {N(row.FolioId)} · total {Rules.Money(total)} · entered by {N(row.EnteredBy ?? 0)}", c).ConfigureAwait(false);
        await tx.PublishAsync(EventConfirmed, invoiceId, new { invoiceId, invoiceNo = number.No, docType = "MAN", invoiceDate = date, folioId = row.FolioId, totalPaise = total, roundOffPaise = row.RoundOffPaise ?? 0 }, c).ConfigureAwait(false);
        return invoiceId;
    }

    // ── RejectPaperInvoice ──

    public async Task<CommandResult<PaperAckResult>> RejectAsync(CommandContext ctx, RejectPaperInvoiceRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        var reason = Rules.CleanReason(req.Reason);
        return await runner.RunAsync(ctx with { Operation = OpReject }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false); // R7-5: the reversal is dated the business date, as in the prototype
            var f = await billing.LockFolioAsync(tx, req.FolioId, c).ConfigureAwait(false);
            if (f is null || f.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            var row = await store.ForFolioAsync(tx, ctx.PropertyId, req.FolioId, c).ConfigureAwait(false);
            if (row is not { Status: Rules.Pending }) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NotFound, Rules.NotFoundText);
            await ReverseRoundOffAsync(tx, ctx, req.FolioId, row.InvoiceNo!, bd, c).ConfigureAwait(false); // DEC-332
            await store.ResetToNeededAsync(tx, row.PaperId, row.PaperDate!.Value, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_INVOICE_REJECTED", "folio:" + N(req.FolioId), $"{row.InvoiceNo} rejected: {reason} · the number is free again; the stay still needs its paper invoice", c).ConfigureAwait(false);
            return new PaperAckResult("Rejected");
        }, ct).ConfigureAwait(false);
    }

    // ── RecordPaperBook / CancelPaperNumber ──

    public async Task<CommandResult<PaperAckResult>> RecordBookAsync(CommandContext ctx, RecordPaperBookRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        if (req.From < 1 || req.To > Math.Pow(10, Rules.Digits) - 1 || req.From > req.To) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.Book, Rules.BookText);
        return await runner.RunAsync(ctx with { Operation = OpBook }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var on = req.Date ?? bd;
            var fy = InvoiceNumbering.FyCode(on);
            var books = await store.BooksAsync(tx, ctx.PropertyId, fy, c).ConfigureAwait(false);
            if (books.Any(b => req.From <= b.To && req.To >= b.From)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.Book, "This range overlaps a bill book already recorded for the financial year.");
            var who = string.IsNullOrWhiteSpace(req.IssuedTo) ? null : req.IssuedTo.Trim();
            await store.InsertBookAsync(tx, ctx.PropertyId, fy, req.From, req.To, who is { Length: > 60 } ? who[..60] : who, on, ctx.PrincipalId, Now, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_BOOK_RECORDED", "paper-book:" + fy, $"{req.From}-{req.To} for FY {Rules.FyLabel(fy)}", c).ConfigureAwait(false);
            return new PaperAckResult("Recorded");
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<PaperAckResult>> CancelNumberAsync(CommandContext ctx, CancelPaperNumberRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        var reason = Rules.CleanReason(req.Reason);
        return await runner.RunAsync(ctx with { Operation = OpCancel }, req, async (tx, c) =>
        {
            var bd = await BusinessDateAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var on = req.Date ?? bd;
            var prefix = await core.PaperPrefixAsync(tx, ctx.PropertyId, on, c).ConfigureAwait(false);
            var no = Rules.Normalise(req.No);
            if (no.Length > Rules.NoMax || Rules.Parse(prefix, no) is not { } p) throw Rules.Refuse(HccErrorCode.VALIDATION, Rules.NoFormat, $"{Rules.NoFormatText} The prefix is {prefix}.");
            // PAP lane 5 (N4 of audit 2 of lanes 1-2; default until the CA answers C5): cancelling a number changes the cancelled count of a month's GSTR-1 table 13, so a locked month refuses it until the Owner unlocks it
            await EnsureNotLockedAsync(tx, ctx.PropertyId, on, c).ConfigureAwait(false);
            await EnsureNotLockedAsync(tx, ctx.PropertyId, DateOnly.FromDateTime(Now.AddHours(5.5)), c).ConfigureAwait(false);
            await store.LockNumberAsync(tx, ctx.PropertyId, no, c).ConfigureAwait(false); // audit FIX1 5
            if (await store.NumberInUseAsync(tx, ctx.PropertyId, no, 0, c).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NoDuplicate, Rules.NoDuplicateText);
            if (await store.IsCancelledAsync(tx, ctx.PropertyId, no, c).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NoCancelled, "This number is already marked cancelled.");
            await store.InsertCancelledAsync(tx, ctx.PropertyId, no, p.Fy, p.Seq, reason, ctx.PrincipalId, Now, c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_NUMBER_CANCELLED", "paper-number:" + no, reason, c).ConfigureAwait(false);
            return new PaperAckResult("Cancelled");
        }, ct).ConfigureAwait(false);
    }

    // ── UncancelPaperNumber / ReleasePaperStay (audit FIX1 4) ──

    /// <summary>A number cancelled by mistake is taken back (Manager / Owner, reason, audit-logged): it can carry its invoice again.</summary>
    public async Task<CommandResult<PaperAckResult>> UncancelNumberAsync(CommandContext ctx, UncancelPaperNumberRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        var reason = Rules.CleanReason(req.Reason);
        return await runner.RunAsync(ctx with { Operation = OpUncancel }, req, async (tx, c) =>
        {
            var no = Rules.Normalise(req.No);
            await store.LockNumberAsync(tx, ctx.PropertyId, no, c).ConfigureAwait(false);
            if (await store.CancelledOnAsync(tx, ctx.PropertyId, no, c).ConfigureAwait(false) is { } cancelledOn) await EnsureNotLockedAsync(tx, ctx.PropertyId, cancelledOn, c).ConfigureAwait(false); // N4: the month it was cancelled in
            if (!await store.DeleteCancelledAsync(tx, ctx.PropertyId, no, c).ConfigureAwait(false)) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NoNotCancelled, Rules.NoNotCancelledText);
            await tx.AuditAsync("PAPER_NUMBER_RESTORED", "paper-number:" + no, reason, c).ConfigureAwait(false);
            return new PaperAckResult("Restored");
        }, ct).ConfigureAwait(false);
    }

    /// <summary>A stay marked "needs a paper invoice" by mistake goes back to an ordinary system invoice: the row is deleted (Manager / Owner, reason, audit-logged); IssueInvoice then numbers it as for any stay. A Pending entry is rejected first.</summary>
    public async Task<CommandResult<PaperAckResult>> ReleaseStayAsync(CommandContext ctx, ReleasePaperStayRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, InvoicePermissions.PaperConfirm, ct: ct).ConfigureAwait(false);
        var reason = Rules.CleanReason(req.Reason);
        return await runner.RunAsync(ctx with { Operation = OpRelease }, req, async (tx, c) =>
        {
            var f = await billing.LockFolioAsync(tx, req.FolioId, c).ConfigureAwait(false);
            if (f is null || f.PropertyId != ctx.PropertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
            var row = await store.ForFolioAsync(tx, ctx.PropertyId, req.FolioId, c).ConfigureAwait(false);
            if (row is not { Status: Rules.Needed }) throw Rules.Refuse(HccErrorCode.INVALID_TRANSITION, Rules.NotFound, "Only a stay that waits for its paper invoice number can go back to a system invoice (reject a pending paper invoice first).");
            await store.DeleteNeededAsync(tx, row.PaperId, c).ConfigureAwait(false);
            // audit N1: the release ends like its prototype twin: the system invoice is issued in the SAME transaction (dated the business date). If it cannot be issued (no hotel GSTIN, folio not settled) the whole release is refused
            // with the invoice's own message and the stay stays marked: the day close stays blocked until it is right.
            var issued = await core.IssueInTransactionAsync(tx, new IssueInvoiceRequest(FolioInvoiceSource.FolioKind, req.FolioId), c).ConfigureAwait(false);
            await tx.AuditAsync("PAPER_STAY_RELEASED", "folio:" + N(req.FolioId), $"not a paper bill: system tax invoice {issued.InvoiceNo} issued · {reason}", c).ConfigureAwait(false);
            return new PaperAckResult("Released", issued.InvoiceNo);
        }, ct).ConfigureAwait(false);
    }
}

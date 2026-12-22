using System.Globalization;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Application.Invoices;

/// <summary>
/// The stay folio as an invoice source, over Billing's public ports only (<see cref="IBillingStore"/>, <see cref="IGstChargeSnapshots"/>):
/// no Billing file is changed. Issue needs a checked-out (Departed) folio with balance 0 — the prototype allocated the number at checkout,
/// which required exactly that. A credit note posts one negative folio line per credit line (kind correction, at the invoice line's
/// stored rate, CGST/SGST snapshot in <c>tax.charge_gst</c>) and publishes Billing's <c>ChargePosted</c> event, the hook Accounting already
/// consumes (contra revenue "line:adjustment", 4910 Refunds, reversals and credit notes). The folio balance turns into a credit the
/// guest can be refunded through Billing's refund flow (prototype "A settled departed stay requires a credit note before a refund").
/// </summary>
public sealed class FolioInvoiceSource(IBillingStore billing, IGstChargeSnapshots gst, IInvoiceStore store, TimeProvider clock) : IInvoiceSource
{
    public const string FolioKind = "folio";

    public string Kind => FolioKind;

    private async Task<FolioHeader> LockFolioAsync(ICommandTransaction tx, int propertyId, long folioId, CancellationToken ct)
    {
        var f = await billing.LockFolioAsync(tx, folioId, ct).ConfigureAwait(false);
        if (f is null || f.PropertyId != propertyId) throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
        return f;
    }

    public Task LockAsync(ICommandTransaction tx, int propertyId, long sourceId, CancellationToken ct) => LockFolioAsync(tx, propertyId, sourceId, ct);

    public Task<InvoiceSourceDocument> LoadForIssueAsync(ICommandTransaction tx, int propertyId, long sourceId, CancellationToken ct) => LoadAsync(tx, propertyId, sourceId, 0, ct);

    /// <summary>DEC-332: the folio of a paper check-out as a document: the balance may differ from zero by up to the round-off limit (the paper bill's round-off line has not been posted yet).</summary>
    public Task<InvoiceSourceDocument> LoadForPaperAsync(ICommandTransaction tx, int propertyId, long sourceId, CancellationToken ct) => LoadAsync(tx, propertyId, sourceId, Hcc.Domain.Invoices.PaperInvoiceRules.RoundMaxPaise, ct);

    private async Task<InvoiceSourceDocument> LoadAsync(ICommandTransaction tx, int propertyId, long sourceId, long balanceTolerancePaise, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        var f = await LockFolioAsync(tx, propertyId, sourceId, ct).ConfigureAwait(false);
        if (f.ReservationStatus != "Departed")
            throw new HccException(HccErrorCode.INVALID_TRANSITION, "Check the guest out first: the tax invoice is issued for a settled, checked-out folio.");
        var lines = await billing.LinesAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        // SF2B merge (SFQ-8 with SFQ-5): a folio emptied by moves has nothing to invoice (refused like an empty folio)
        if (lines.Count > 0 && !SplitFolioRules.FolioHasLiveLine(lines.Select(l => l.ChargeId), new HashSet<long>(await billing.MovedAwayChargeIdsAsync(tx, f.FolioId, ct).ConfigureAwait(false))))
            throw new HccException(HccErrorCode.INVALID_TRANSITION, "There is nothing to invoice on this folio.");
        var figures = FolioStatement.Compute(lines, await billing.ReceiptsAsync(tx, f.FolioId, ct).ConfigureAwait(false));
        if (Math.Abs(figures.Balance.Value) > balanceTolerancePaise) throw new HccException(HccErrorCode.INVALID_TRANSITION, "Settle the folio exactly before issuing the tax invoice.");
        var party = await store.FolioPartyAsync(tx, f.FolioId, ct).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Folio not found.");
        var source = new List<SourceLine>(lines.Count);
        var moves = await billing.ChargeMovesAsync(tx, f.FolioId, ct).ConfigureAwait(false); // SF3-A1: "Moved to / from folio X" under a moved line
        foreach (var l in lines)
        {
            if (Hcc.Domain.Invoices.PaperInvoiceRules.IsRoundOffLabel(l.Label)) continue; // DEC-332: the paper round-off line (and its reversal) is no invoice line: the paper figures carry it
            var snap = await gst.FindAsync(tx, l.ChargeId, ct).ConfigureAwait(false);
            var category = snap?.Category ?? (l.Kind is ChargeKind.Room or ChargeKind.Discount ? GstCategory.Room : GstCategories.OfLabel(l.Label));
            var description = l.Kind == ChargeKind.Room && party.RoomNo is { } room ? $"{l.Label} · Room {room}" : l.Label;
            description += MoveText(moves, l.ChargeId); // SF3-A1
            source.Add(new SourceLine(l.ChargeId, BillingCodes.Code(l.Kind), l.ServiceDate, description, category, l.Amount, l.TaxBps, l.Tax, snap?.Cgst, snap?.Sgst));
        }

        return new InvoiceSourceDocument(FolioKind, f.FolioId, party.PublicNo, party.GuestName, party.Arrival, party.Departure, source);
    }

    /// <summary>SF3-A1 (SFQ-5): the words a printed invoice adds to a moved charge, the same as the folio print (<c>DocumentBuilders.Folio</c>) and the prototype's sfMoveDocSuffix:
    /// <c>Label (Moved to folio B · approved by X)</c>, <c>Label (Moved from folio A · approved by X)</c> and on the reversal <c>(Reversal of the move to folio B · approved by X)</c>;
    /// the approver is left out when no name is known.</summary>
    public static string MoveText(IReadOnlyList<ChargeMoveLink> moves, long chargeId)
    {
        ArgumentNullException.ThrowIfNull(moves);
        static string Wrap(string words, ChargeMoveLink m) => " (" + words + (m.ApprovedByName is { Length: > 0 } n ? " · approved by " + n : "") + ")";
        if (moves.FirstOrDefault(x => x.OriginalChargeId == chargeId) is { } o) return Wrap($"Moved to folio {o.ToLetter}", o);
        if (moves.FirstOrDefault(x => x.ReversalChargeId == chargeId) is { } r) return Wrap($"Reversal of the move to folio {r.ToLetter}", r);
        return moves.FirstOrDefault(x => x.NewChargeId == chargeId) is { } n2 ? Wrap($"Moved from folio {n2.FromLetter}", n2) : "";
    }

    /// <summary>SF2B-MEALS20 (SFQ-20): line-by-line facts of this folio's invoice (see <see cref="CreditAdjustContext"/>): the lines to name on a split stay's mixed-rate folio with no room night,
    /// the net of live discounts that name each charge, and the invoice lines that may not be reduced. Built from the folio's own lines and the same rules as a discount (<see cref="LineAdjustmentRules"/>).</summary>
    public async Task<CreditAdjustContext?> AdjustmentContextAsync(ICommandTransaction tx, InvoiceRecord inv, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(inv);
        var lines = await billing.LinesAsync(tx, inv.SourceId, ct).ConfigureAwait(false);
        var needs = LineAdjustmentRules.NeedsLine(await billing.IsSplitStayAsync(tx, inv.SourceId, ct).ConfigureAwait(false), lines);
        var linked = new Dictionary<int, Paise>();
        var blocked = new HashSet<int>();
        foreach (var l in inv.Lines)
        {
            if (l.SourceLineId is not { } sid || LineAdjustmentRules.Adjustable(lines, sid) is null) { blocked.Add(l.LineNo); continue; }
            var discounts = lines.Where(x => x.AdjustsChargeId == sid && x.Kind == ChargeKind.Discount && x.ReversesChargeId is null).ToList();
            var ids = discounts.Select(x => x.ChargeId).ToHashSet();
            var net = discounts.Concat(lines.Where(x => x.ReversesChargeId is { } r && ids.Contains(r))).Aggregate(Paise.Zero, (a, x) => a + x.Amount);
            if (net != Paise.Zero) linked[l.LineNo] = -net;
        }

        return new CreditAdjustContext(needs, linked, blocked);
    }

    public async Task<IReadOnlyList<long?>> PostCreditAsync(ICommandTransaction tx, int propertyId, long sourceId, string creditNoteNo, string reason, DateOnly date,
        IReadOnlyList<CreditPosting> lines, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(lines);
        var f = await LockFolioAsync(tx, propertyId, sourceId, ct).ConfigureAwait(false);
        var now = clock.GetUtcNow().UtcDateTime;
        var ids = new List<long?>(lines.Count);
        foreach (var c in lines)
        {
            var label = $"Credit note {creditNoteNo} · {reason}";
            if (label.Length > 200) label = label[..200];
            var amount = -c.Taxable;
            var tax = -c.Tax;
            if (MoneyMath.TaxOf(amount, c.Bps) != tax) throw new InvalidOperationException("Credit posting tax does not follow the line rate.");
            var id = await billing.InsertChargeAsync(tx, new NewCharge(f.FolioId, ChargeKind.Correction, date, label, amount, c.Bps, tax, null, null, tx.Context.PrincipalId, now,
                AdjustsChargeId: c.LinkSource ? c.SourceLineId : null), ct).ConfigureAwait(false); // SF2B-MEALS20 (SFQ-20): a named-line credit links its line to the charge it reduces
            var original = c.SourceLineId is { } sid ? await gst.FindAsync(tx, sid, ct).ConfigureAwait(false) : null;
            // The credit line's own CGST / SGST, negated like the tax (A03a-04: a line credited in full ends at exactly its invoiced heads);
            // an IGST credit line carries no CGST / SGST, so the folio snapshot keeps the kernel split as before.
            var split = c.Cgst + c.Sgst == c.Tax ? new GstSplit(tax, -c.Cgst, -c.Sgst) : GstMath.Split(tax);
            await gst.RecordAsync(tx, new GstChargeSnapshot(id, c.Category, c.Bps, original?.Itc ?? false, tax, split.Cgst, split.Sgst,
                "Credit note " + creditNoteNo + (c.SourceLineId is { } s2 ? " · charge " + s2.ToString(CultureInfo.InvariantCulture) : "")), ct).ConfigureAwait(false);
            await tx.PublishAsync("ChargePosted", f.FolioId, new { folioId = f.FolioId, chargeId = id, kind = "correction", serviceDate = date, amountPaise = amount.Value, taxPaise = tax.Value }, ct).ConfigureAwait(false);
            ids.Add(id);
        }

        await billing.TouchFolioAsync(tx, f.FolioId, ct).ConfigureAwait(false);
        return ids;
    }
}

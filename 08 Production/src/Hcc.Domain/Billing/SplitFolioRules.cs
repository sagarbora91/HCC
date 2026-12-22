using System.Text.Json;
using Hcc.Contracts;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;

namespace Hcc.Domain.Billing;

/// <summary>
/// F8 split folio rules (DEC-152, SF-CONTRACT §2.2 / §4 / §7). Pure: the application service loads the snapshot, calls these, then writes.
/// Refusals use the existing error codes with <c>details.reason</c> = one of the <c>SF_*</c> reasons (MEAS pattern).
/// </summary>
public static class SplitFolioRules
{
    public const string FolioLimit = "SF_FOLIO_LIMIT", RouteTaken = "SF_ROUTE_TAKEN", CompanyFolio = "SF_COMPANY_FOLIO",
        CompanyMismatch = "SF_COMPANY_MISMATCH", // SF2B-TWOCO (owner 2 Dec 2026, SFQ-14): no longer raised; the booking's company may differ from a company folio's company
        CompanyTwice = "SF_COMPANY_TWICE", CompanyInactive = "SF_COMPANY_INACTIVE", // SF2B-TWOCO: the same company twice on one stay; a retired company account
        GroupSameCompany = "SF_GROUP_SAME_COMPANY", PayerKindReason = "SF_PAYER_KIND", // SF2B-GRPSPLIT (owner 2 Dec 2026, SFQ-10): SF_GROUP_MEMBER is gone; a group member may be split
        FolioNotEmpty = "SF_FOLIO_NOT_EMPTY", FolioInvoiced = "SF_FOLIO_INVOICED",
        DepositFolio = "SF_DEPOSIT_FOLIO", FolioUnknown = "SF_FOLIO_UNKNOWN",
        FolioNoInvoice = "SF_FOLIO_NO_INVOICE", NilInvoiceCorrection = "SF_NIL_INVOICE_CORRECTION", // SF2B-INV: SF_SPLIT_BILL_CORRECTION is gone (owner 2 Dec 2026, SFQ-11: a split stay's folio invoice is cancelled and re-issued)
        // SF2B-MOVE (SFQ-5): move a posted charge to another folio. DepositFolio now guards OTA credit only (SFQ-12: a deposit sits on the folio of whoever paid it).
        MoveSameFolio = "SF_MOVE_SAME_FOLIO", MoveLine = "SF_MOVE_LINE", MoveInvoiced = "SF_MOVE_INVOICED", MoveReason = "SF_MOVE_REASON",
        MoveGroupRouted = "SF_MOVE_GROUP_ROUTED", MoveLockedPeriod = "SF_MOVE_LOCKED_PERIOD", MoveDiscountRate = "SF_MOVE_DISCOUNT_RATE", MoveLeavesDiscount = "SF_MOVE_LEAVES_DISCOUNT", MoveDiscountExceeds = "SF_MOVE_DISCOUNT_EXCEEDS",
        // SF2B-CAP (SFQ-2): the per-night cap of a company folio
        MoveCompChoice = "SF_MOVE_COMP_CHOICE", // DEC-328
        CapNeedsRoom = "SF_CAP_NEEDS_ROOM", CapAmount = "SF_CAP_AMOUNT", MoveCapPair = "SF_MOVE_CAP_PAIR", CapBillCorrection = "SF_CAP_BILL_CORRECTION", CapTaxMismatch = "SF_CAP_TAX_MISMATCH";

    // SF2B-CAP · per-night cap (owner 2 Dec 2026, SFQ-2). Words are the prototype's (domain/streams/folio-cap.ts).
    public const string CapNeedsRoomText = "A per-night cap belongs on a company folio that holds the room route. Route the room to this company folio first (or clear the cap before taking the room away).";
    public const string CapAmountText = "The cap per night is a whole number of rupees, at least Rs 1 (before GST).";
    public const string MoveCapPairText = "A room night split by the company's per-night cap (company share + guest share) cannot be moved to another folio. Clear the cap, or use a credit note.";
    public const string CapBillCorrectionText = "A room rate cannot be corrected on a bill whose room night is split by a per-night cap. Use a credit note.";
    public const string CapTaxMismatchText = "The two shares of this capped night do not add up to the tax of the whole night. Nothing was posted.";

    /// <summary>Whole rupees, at least Rs 1 (integer paise, a multiple of 100).</summary>
    public static bool CapAmountOk(long paise) => paise >= 100 && paise % 100 == 0;

    /// <summary>A cap may be set on a live COMPANY folio (never folio A) that holds the room route after this command; the amount is whole rupees.</summary>
    public static void EnsureCap(long capPaise, string payerKind, int seq, bool holdsRoom)
    {
        if (!CapAmountOk(capPaise)) throw Refuse(HccErrorCode.VALIDATION, CapAmount, CapAmountText);
        if (payerKind != "company" || seq == FolioRouting.PrimarySeq || !holdsRoom) throw Refuse(HccErrorCode.VALIDATION, CapNeedsRoom, CapNeedsRoomText);
    }

    /// <summary>Taking `room` away from a folio that still carries a cap is refused (clear the cap first, or in the same command).</summary>
    public static void EnsureRoomKeepsCap(FolioRoutingSnapshot snap, FolioRef f, IReadOnlyCollection<FolioRouteCategory> newRoutes)
    {
        ArgumentNullException.ThrowIfNull(snap);
        if (f.Seq == FolioRouting.PrimarySeq)
        {
            // routing `room` to folio A takes it from the capped folio that holds it
            if (newRoutes.Contains(FolioRouteCategory.Room) && snap.Routes.TryGetValue(FolioRouteCategory.Room, out var fid)
                && snap.Folios.FirstOrDefault(x => x.FolioId == fid) is { Removed: false, NightCapPaise: not null })
                throw Refuse(HccErrorCode.VALIDATION, CapNeedsRoom, CapNeedsRoomText);
            return;
        }
        var holdsNow = snap.Routes.TryGetValue(FolioRouteCategory.Room, out var h) && h == f.FolioId;
        if (holdsNow && f.NightCapPaise is not null && !newRoutes.Contains(FolioRouteCategory.Room)) throw Refuse(HccErrorCode.VALIDATION, CapNeedsRoom, CapNeedsRoomText);
    }

    /// <summary>The cap cut of one night: rate at or under the cap (or no cap) = one line (returns null); otherwise (cap line, rest line) amounts. Throws when the tax of the two lines differs from the tax of the whole night.</summary>
    public static (long CapAmount, long Remainder)? CutNight(long ratePaise, long? capPaise, int bps, Func<long, int, long> lineTax)
    {
        ArgumentNullException.ThrowIfNull(lineTax);
        if (capPaise is not { } cap || ratePaise <= cap) return null;
        var rest = ratePaise - cap;
        if (lineTax(cap, bps) + lineTax(rest, bps) != lineTax(ratePaise, bps)) throw Refuse(HccErrorCode.VALIDATION, CapTaxMismatch, CapTaxMismatchText);
        return (cap, rest);
    }
    // /SF2B-CAP

    /// <summary>D7 refusal wording: <c>CompanyCreditRules.Message(..., what)</c>.</summary>
    public const string CreditWhat = "split folio";

    public static readonly string[] PayerKinds = ["guest", "company", "group", "udhaar"];

    // SF2A-INVORDER
    /// <summary>Invoice order of a split stay (owner 2 Dec 2026, SFQ-15; SF-CONTRACT §5.2): company folios take the lowest numbers, then Udhaar,
    /// then guest-payer folios (folio A is a guest folio, so it follows every company and Udhaar folio). 'group' is not built; it ranks after
    /// Udhaar. An unknown kind ranks as guest. Mirrors the prototype's <c>SF_INVOICE_RANK</c> (domain/streams/folio-split.ts).</summary>
    public static int InvoiceRank(string? payerKind) => payerKind switch
    {
        "company" => 0,
        "udhaar" => 1,
        "group" => 2,
        _ => 3,
    };

    /// <summary>The folios in the order their tax invoices are numbered: by <see cref="InvoiceRank"/>, then by folio_seq (letter order).</summary>
    public static IEnumerable<T> InInvoiceOrder<T>(IEnumerable<T> folios, Func<T, string?> payerKind, Func<T, int> seq) =>
        folios.OrderBy(f => InvoiceRank(payerKind(f))).ThenBy(seq);
    // /SF2A-INVORDER

    public static HccException Refuse(HccErrorCode code, string reason, string message, IDictionary<string, object?>? extra = null)
    {
        var d = new Dictionary<string, JsonElement> { ["reason"] = JsonSerializer.SerializeToElement(reason) };
        if (extra is not null) foreach (var (k, v) in extra) d[k] = JsonSerializer.SerializeToElement(v);
        return new HccException(code, message, d);
    }

    /// <summary>Checks for OpenFolio (§4): stay Confirmed or InHouse, ≤ 4 live folios (SF2B-GRPSPLIT, SFQ-10: a group member may be split; a company folio for the group's own company is refused), payer kind guest / company / udhaar,
    /// one live folio per company (SF2B-TWOCO, owner 2 Dec 2026, SFQ-14: two different companies may each pay a part of one stay; the booking's own company
    /// is not compared), exclusive routes. <paramref name="companyName"/> = the company's current name from its account (the refusal text uses it, as the prototype does). Returns the seq for the new folio (the lowest never-used seq: a removed letter is not reused).</summary>
    public static int EnsureCanOpen(FolioRoutingSnapshot snap, string status, bool groupMember, string payerKind, long? companyId,
        string? customerKey, IReadOnlyCollection<FolioRouteCategory> routes, string? companyName = null, long? groupCompanyId = null)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(routes);
        if (status is not ("Confirmed" or "InHouse"))
            throw Refuse(HccErrorCode.INVALID_TRANSITION, "INVALID_TRANSITION", $"A folio can be opened only on a Confirmed or In-house stay (this one is {status}).");
        // SF2B-GRPSPLIT (SFQ-10): that money already reaches the group's company through the master share of folio A
        if (groupMember && payerKind == "company" && companyId is { } coId && groupCompanyId == coId)
            throw Refuse(HccErrorCode.INVALID_TRANSITION, GroupSameCompany, GroupSameCompanyMessage(companyName));
        if (payerKind is not ("guest" or "company" or "udhaar"))
            throw Refuse(HccErrorCode.VALIDATION, PayerKindReason, "A split folio is paid by a guest, a company or an Udhaar credit guest.");
        if (snap.Folios.Count >= FolioRouting.MaxFolios || snap.Live.Count() >= FolioRouting.MaxFolios)
            throw Refuse(HccErrorCode.INVALID_TRANSITION, FolioLimit, $"A stay has at most {FolioRouting.MaxFolios} folios.");
        if (payerKind == "company")
        {
            if (companyId is null) throw Refuse(HccErrorCode.VALIDATION, PayerKindReason, "Choose the company account that pays this folio.");
            if (snap.Live.FirstOrDefault(f => f.PayerKind == "company" && f.CompanyId == companyId) is { } held)
                throw Refuse(HccErrorCode.INVALID_TRANSITION, CompanyTwice, CompanyTwiceMessage(companyName ?? held.PayerName ?? "This company", held.Letter));
        }
        if (payerKind == "udhaar" && string.IsNullOrWhiteSpace(customerKey))
            throw Refuse(HccErrorCode.VALIDATION, PayerKindReason, "Choose the Udhaar credit guest who pays this folio.");
        EnsureRoutesFree(snap, routes, exceptSeq: null);
        return snap.Folios.Count == 0 ? 2 : snap.Folios.Max(f => f.Seq) + 1;
    }

    /// <summary>Refusal text of a company folio for the company a group master is billed to (SF2B-GRPSPLIT; prototype <c>sfGroupSameCompanyMsg</c>, same words).</summary>
    public static string GroupSameCompanyMessage(string? company) =>
        $"{company ?? "This company"} is already billed for this stay through the group master. A member's company folio is for a different company.";

    /// <summary>Refusal text of moving a line that has a master share (SF2B-GRPSPLIT, SFQ-10; prototype has no routed lines).</summary>
    public const string MoveGroupRoutedText = "This line is routed to the group master. Re-route it to the guest in the group first (Groups & corporate), then move it. Once the group is settled or closed its lines stay on folio A.";

    /// <summary>Refusal text of a second folio for a company that already holds one on the stay (prototype <c>sfCompanyTwiceMsg</c>, same words).</summary>
    public static string CompanyTwiceMessage(string company, string letter) => $"{company} already pays folio {letter} of this stay. A company holds one folio per stay.";

    /// <summary>Routes are exclusive across the split folios B–D (folio A takes every category no other folio holds).</summary>
    public static void EnsureRoutesFree(FolioRoutingSnapshot snap, IReadOnlyCollection<FolioRouteCategory> routes, int? exceptSeq)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(routes);
        foreach (var c in routes)
        {
            if (!snap.Routes.TryGetValue(c, out var fid)) continue;
            var holder = snap.Folios.FirstOrDefault(f => f.FolioId == fid);
            if (holder is null || holder.Removed || holder.Seq == FolioRouting.PrimarySeq || holder.Seq == exceptSeq) continue;
            throw Refuse(HccErrorCode.VALIDATION, RouteTaken, $"{FolioRouting.Code(c)} is already routed to folio {holder.Letter}.");
        }
    }

    /// <summary>SetFolioRouting: the folio must be live; routes exclusive.</summary>
    public static FolioRef EnsureCanRoute(FolioRoutingSnapshot snap, int seq, IReadOnlyCollection<FolioRouteCategory> routes)
    {
        var f = Live(snap, seq);
        EnsureRoutesFree(snap, routes, seq);
        return f;
    }

    /// <summary>RemoveFolio: not A, live, no charge and no receipt, not invoiced.</summary>
    public static FolioRef EnsureCanRemove(FolioRoutingSnapshot snap, int seq, int charges, int receipts, bool invoiced)
    {
        if (seq == FolioRouting.PrimarySeq) throw Refuse(HccErrorCode.INVALID_TRANSITION, FolioNotEmpty, "Folio A (the guest's) cannot be removed.");
        var f = Live(snap, seq);
        if (invoiced) throw Refuse(HccErrorCode.INVALID_TRANSITION, FolioInvoiced, $"Folio {f.Letter} is invoiced.");
        if (charges > 0 || receipts > 0)
            throw Refuse(HccErrorCode.INVALID_TRANSITION, FolioNotEmpty, $"Folio {f.Letter} has lines or receipts; only an empty folio is removed.");
        return f;
    }

    /// <summary>A live folio by seq, else NOT_FOUND with SF_FOLIO_UNKNOWN.</summary>
    public static FolioRef Live(FolioRoutingSnapshot snap, int seq)
    {
        ArgumentNullException.ThrowIfNull(snap);
        return snap.Folios.FirstOrDefault(f => f.Seq == seq && !f.Removed)
            ?? throw Refuse(HccErrorCode.NOT_FOUND, FolioUnknown, $"This stay has no folio {(seq is >= 1 and <= 4 ? FolioRouting.Letter(seq) : seq.ToString(System.Globalization.CultureInfo.InvariantCulture))}.");
    }

    /// <summary>Receipt-kind table (§3, SFQ-12 owner 2 Dec 2026): a deposit, its return and its application sit on the folio of whoever paid it (any folio;
    /// applied to that folio's own balance only); OTA credit on A only; company credit on the company folio (single-folio stay: A); guest credit on A or an
    /// udhaar folio; no cash on a company folio (DEC-076, which also covers a cash deposit).</summary>
    public static void EnsureReceiptFolio(FolioRoutingSnapshot snap, string receiptKind, string? method, int seq)
    {
        var f = Live(snap, seq);
        switch (receiptKind)
        {
            case "ota-credit" when seq != FolioRouting.PrimarySeq:
                throw Refuse(HccErrorCode.VALIDATION, DepositFolio, "OTA credit is held on folio A only.");
            case "company-credit" when snap.IsSplit && f.PayerKind != "company":
                throw Refuse(HccErrorCode.VALIDATION, CompanyFolio, "Company credit goes on the company folio only.");
            case "guest-credit" when seq != FolioRouting.PrimarySeq && f.PayerKind != "udhaar":
                throw Refuse(HccErrorCode.VALIDATION, PayerKindReason, "Guest credit goes on folio A or an Udhaar folio.");
        }
        if (f.PayerKind == "company" && string.Equals(method, "Cash", StringComparison.OrdinalIgnoreCase))
            throw Refuse(HccErrorCode.VALIDATION, CompanyFolio, "A company folio is not paid in cash (bank transfer, UPI or card).");
    }

    // SF2B-MOVE · move a posted charge to another folio of the same stay (SFQ-5, owner 2 Dec 2026; SF-CONTRACT deviation 6 rewritten, §4)
    /// <summary>A posted charge as the move rules see it. <paramref name="Reversed"/> = a reversal row exists for it.</summary>
    public sealed record MovableLine(long ChargeId, ChargeKind Kind, long FolioId, long? ReversesChargeId, bool Reversed, int TaxBps = 0, long? AdjustsChargeId = null, long AmountPaise = 0, bool CapPair = false); // SF2B-CAP: CapPair = half of a capped night (SFQ-2); SF2B-MEALS20: AdjustsChargeId = the charge a discount names (SFQ-20); SF2B stage-2 fix 1: AmountPaise = net (a discount is negative)

    /// <summary>The refusal of a move whose line falls in a locked accounting day, GST month or financial year (one typed reason; unlock first). A closed but not locked
    /// business day is allowed: the pair nets to zero there and keeps the date of supply.</summary>
    public static HccException LockedPeriod(DateOnly date, string what) =>
        Refuse(HccErrorCode.INVALID_TRANSITION, MoveLockedPeriod, $"A charge dated {date:yyyy-MM-dd} cannot be moved: that day is in a locked {what}. Unlock it first (Owner), then move the charge.");

    /// <summary>"Does this folio hold a live posted line?" ignoring moved-away pairs: a charge that was moved to another folio (the original and its reversal,
    /// <paramref name="movePairChargeIds"/>) counts as nothing posted. Receipts are not lines. A folio emptied by moves has no live line.</summary>
    public static bool FolioHasLiveLine(IEnumerable<long> folioChargeIds, ISet<long> movePairChargeIds)
    {
        ArgumentNullException.ThrowIfNull(folioChargeIds);
        ArgumentNullException.ThrowIfNull(movePairChargeIds);
        return folioChargeIds.Any(id => !movePairChargeIds.Contains(id));
    }

    /// <summary>A live line of the source folio as the leaves-discount check sees it (amount = net, a discount is negative).</summary>
    public sealed record LiveLine(long ChargeId, ChargeKind Kind, int TaxBps, long AmountPaise, long? AdjustsChargeId = null); // SF2B-MEALS20: AdjustsChargeId = the charge a discount names (SFQ-20)

    /// <summary>After <paramref name="movedChargeIds"/> leave the source folio, it must not hold a live discount without a live charge line at that discount's GST rate,
    /// and its live net must stay at or above zero (SFQ-5 with SFQ-8). <paramref name="sourceLive"/> = the source folio's live lines before the move (no reversal, not reversed).
    /// Checked at the request and again at the approval. Prototype twin: <c>sfMoveLeavesDiscount</c>.</summary>
    public static void EnsureNotLeavingDiscount(IEnumerable<LiveLine> sourceLive, ISet<long> movedChargeIds)
    {
        ArgumentNullException.ThrowIfNull(sourceLive);
        ArgumentNullException.ThrowIfNull(movedChargeIds);
        var left = sourceLive.Where(l => !movedChargeIds.Contains(l.ChargeId)).ToList();
        var stranded = left.Sum(l => l.AmountPaise) < 0
            // SF2B-MEALS20 (SFQ-20): a discount that names its charge is stranded exactly when that charge leaves; a discount without a link keeps the stage-1 rule (any live charge at its rate)
            || left.Any(d => d.Kind == ChargeKind.Discount && (d.AdjustsChargeId is { } named
                ? !left.Any(c => c.ChargeId == named)
                : !left.Any(c => c.Kind != ChargeKind.Discount && c.Kind != ChargeKind.Correction && c.TaxBps == d.TaxBps)));
        if (stranded)
            throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLeavesDiscount, "This charge has a discount on the same folio. Move the discount with it (name it), or the folio would be left with a discount and nothing to reduce.");
    }

    public const string MoveDiscountExceedsText = "The discounts moved with this charge are more than the charge, so the target folio would go below zero. Move a smaller discount, or correct it first.";

    public const int MoveMinReason = 10;

    /// <summary>DEC-328 (owner 22 Dec 2026): the two answers when a complimentary night moves to a company folio. Twin: the prototype's SF_COMP_CHOICES.</summary>
    public const string CompFree = "free", CompCharge = "charge";

    public const string MoveCompChoiceText = "This night is complimentary. Choose what the company folio gets: keep the night free, or charge the company the agreed rate.";

    public const string MoveCompChoiceOnlyCompanyText = "Only a complimentary night moved to a company folio can be charged to the company.";

    /// <summary>
    /// DEC-328: the choice that applies to this move. A free night moved to a COMPANY folio needs "free" or "charge" (nothing chosen is refused); a move to any other folio keeps the night free and "charge" is refused;
    /// with no free night in the move the answer is ignored (null). Returns the normalised choice or null.
    /// </summary>
    public static string? CompChoiceFor(string toPayerKind, bool anyFreeNight, string? raw)
    {
        var c = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (anyFreeNight && toPayerKind == "company")
        {
            if (c is not (CompFree or CompCharge)) throw Refuse(HccErrorCode.VALIDATION, MoveCompChoice, MoveCompChoiceText);
            return c;
        }

        if (c == CompCharge) throw Refuse(HccErrorCode.VALIDATION, MoveCompChoice, MoveCompChoiceOnlyCompanyText);
        return null;
    }

    /// <summary>
    /// Checks of MoveFolioCharge, in the order the owner's words give them. The stay is in house; no folio of it is invoiced; the reason has at least
    /// <see cref="MoveMinReason"/> characters; the stay is split and the target is a live folio; the first line is a live room, service, food or meal-plan
    /// line (not a reversal, not already reversed, not a discount, credit-note or correction line); every further line is a live discount line of the
    /// same source folio that moves with it; source and target differ. Returns the target folio.
    /// </summary>
    public static FolioRef EnsureCanMove(FolioRoutingSnapshot snap, string stayStatus, bool anyFolioInvoiced, string? reason, int toSeq, IReadOnlyList<MovableLine> lines)
    {
        ArgumentNullException.ThrowIfNull(snap);
        ArgumentNullException.ThrowIfNull(lines);
        if (anyFolioInvoiced || stayStatus == "Departed")
            throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveInvoiced, "A charge is moved before check-out only: this stay is departed or already has a tax invoice (use a credit note).");
        if (stayStatus != "InHouse") throw Refuse(HccErrorCode.INVALID_TRANSITION, "INVALID_TRANSITION", "A charge is moved while the guest is in house.");
        if ((reason ?? "").Trim().Length < MoveMinReason)
            throw Refuse(HccErrorCode.VALIDATION, MoveReason, $"Give the reason for moving the charge (at least {MoveMinReason} characters).");
        if ((reason ?? "").Trim().Length > 200) throw HccException.Validation("Keep the reason to 200 characters.");
        if (!snap.IsSplit) throw Refuse(HccErrorCode.NOT_FOUND, FolioUnknown, "This stay has one folio only. Open another folio first (Split bill).");
        var to = Live(snap, toSeq);
        if (lines.Count == 0) throw Refuse(HccErrorCode.NOT_FOUND, MoveLine, "The posted line to move was not found.");
        long? from = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.CapPair) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveCapPair, MoveCapPairText); // SF2B-CAP
            if (l.ReversesChargeId is not null) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLine, "A reversal line cannot be moved.");
            if (l.Reversed) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLine, "This line is already reversed or moved.");
            if (l.Kind == ChargeKind.Correction) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLine, "A credit note or correction line follows its original: it cannot be moved on its own.");
            if (i == 0 && l.Kind == ChargeKind.Discount) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLine, "A discount moves with the line it reduces: name it when you move that line.");
            if (i > 0 && l.Kind != ChargeKind.Discount) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLine, "Only a discount line moves with the charge it reduces.");
            if (i > 0 && l.AdjustsChargeId is { } named && named != lines[0].ChargeId) // SF2B-MEALS20 (SFQ-20): the discount's own link
                throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLine, "That discount reduces another line: it moves only with the charge it names.");
            if (i > 0 && l.TaxBps != lines[0].TaxBps)
                throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveDiscountRate, "A discount moves with a charge only at the same GST rate as the charge (a discount at another rate would leave a mixed-rate discount on a folio).");
            if (lines.Take(i).Any(x => x.ChargeId == l.ChargeId)) throw Refuse(HccErrorCode.VALIDATION, MoveLine, "A line is named twice.");
            if (from is null) from = l.FolioId;
            else if (from != l.FolioId) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveLine, "A discount moves with its charge only when both are on the same folio.");
        }

        if (from == to.FolioId) throw Refuse(HccErrorCode.VALIDATION, MoveSameFolio, $"The charge is already on folio {to.Letter}.");
        // SF2B stage-2 fix 1 (audit finding 1): the lines that move together land on the TARGET folio; their net must not be negative (an unlinked discount may be larger than the one charge it travels with).
        if (lines.Sum(l => l.AmountPaise) < 0) throw Refuse(HccErrorCode.INVALID_TRANSITION, MoveDiscountExceeds, MoveDiscountExceedsText);
        return to;
    }
    // /SF2B-MOVE

    // ---- D7 (SF-CONTRACT §7) ----

    /// <summary>Exposure of a company folio: posted lines of the folio + their GST + the agreed room nights not yet posted (only when room is
    /// routed to it) with GST − receipts on that folio (payments − refunds, company credit already moved off). Never below 0. Deposits are on A.</summary>
    public static Paise FolioExposure(Paise postedNetAndTax, Paise unpostedRoomNetAndTax, bool roomRouted, Paise received)
    {
        var e = postedNetAndTax + (roomRouted ? unpostedRoomNetAndTax : Paise.Zero) - received;
        return e < Paise.Zero ? Paise.Zero : e;
    }

    /// <summary>Night postings are never refused by D7 (they would stop the day close); every other line onto a company folio is.</summary>
    public static bool IsNightPosting(ChargeKind kind, bool fromNightRun) => fromNightRun && kind == ChargeKind.Room;

    /// <summary>D7 check of a command that adds <paramref name="needed"/> to a company folio: refused when used + needed &gt; limit
    /// (<c>used</c> = the company's exposure without this stay's company folio). Same text and details as <see cref="CompanyCreditRules"/>.</summary>
    public static void EnsureCompanyCredit(long companyId, string company, Paise limit, Paise used, Paise needed)
        => CompanyCreditRules.Ensure(companyId, company, limit, used, needed, CreditWhat);
}

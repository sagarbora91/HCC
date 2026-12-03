using Hcc.Contracts;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;

namespace Hcc.Domain.Billing;

/// <summary>
/// SF2B meals20 · line-by-line discount and credit note (owner 2 Dec 2026, SFQ-20; for the CA). On a split stay's folio with no room night whose lines carry more than one
/// GST rate, a discount or credit note names the posted charge it reduces: it takes that charge's own <c>tax_bps</c> snapshot (tax half away from zero per line), is capped by
/// what is left of that charge (its net less the live discounts and credit lines that name it) and carries the link (<c>bill.charge.adjusts_charge_id</c>, migration 4961).
/// With no line named, a folio with a room night or a single rate keeps today's rule; a mixed-rate folio with no room night refuses with <see cref="PickLine"/>. Every refusal has
/// one typed reason and the words of the prototype twin (<c>gstAdjustmentMixed</c>, <c>adjustLine</c> in folio.ts). Checked when requested and again when approved.
/// </summary>
public static class LineAdjustmentRules
{
    public const string PickLine = "SF_ADJUST_PICK_LINE", LineReason = "SF_ADJUST_LINE", Cap = "SF_ADJUST_CAP", Twice = "SF_ADJUST_TWICE";

    public const string PickLineText = "This folio has no room night and its lines carry different GST rates: pick the line the discount or credit note reduces (it takes that line's GST rate).";
    public const string LineText = "That line cannot be reduced: choose a charge of this folio that is not a discount, credit, correction or reversal and is not already reversed.";
    public const string CapText = "A discount or credit note cannot be more than what is left of that line (its net, less the discounts and credit notes already on it).";
    public const string TwiceText = "Name each line once.";

    public static HccException PickLineRefusal() => SplitFolioRules.Refuse(HccErrorCode.VALIDATION, PickLine, PickLineText);

    public static HccException LineRefusal() => SplitFolioRules.Refuse(HccErrorCode.VALIDATION, LineReason, LineText);

    public static HccException CapRefusal() => SplitFolioRules.Refuse(HccErrorCode.VALIDATION, Cap, CapText);

    public static HccException TwiceRefusal() => SplitFolioRules.Refuse(HccErrorCode.VALIDATION, Twice, TwiceText);

    private static bool Reversed(IReadOnlyList<PostedLine> lines, PostedLine l) => lines.Any(r => r.ReversesChargeId == l.ChargeId);

    /// <summary>True when the folio of a split stay has no live room night and its live lines carry more than one GST rate: no single adjustment rate exists, so the line must be named.
    /// Always false on a single-folio stay (invariant I1) and on a folio with a room night. Prototype twin: <c>gstAdjustmentMixed</c>.</summary>
    public static bool NeedsLine(bool splitStay, IReadOnlyList<PostedLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (!splitStay) return false;
        if (lines.Any(l => l.Kind == ChargeKind.Room && l.ReversesChargeId is null && !Reversed(lines, l))) return false;
        return lines.Where(l => l.Kind is not ChargeKind.Correction && l.ReversesChargeId is null && !Reversed(lines, l)).Select(l => l.TaxBps).Distinct().Count() > 1;
    }

    /// <summary>The charge a discount or credit may name: a live room, service or food line above zero (not a discount, credit, correction or reversal, not already reversed).</summary>
    public static PostedLine? Adjustable(IReadOnlyList<PostedLine> lines, long chargeId)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var l = lines.FirstOrDefault(x => x.ChargeId == chargeId);
        if (l is null || l.ReversesChargeId is not null || l.Amount <= Paise.Zero || l.Kind is not (ChargeKind.Room or ChargeKind.Service or ChargeKind.Food) || Reversed(lines, l)) return null;
        return l;
    }

    /// <summary>What is left of <paramref name="charge"/>: its net and tax less the live discounts and credit lines that name it (the reversal of such a line gives it back).</summary>
    public static (Paise Net, Paise Tax) Remaining(IReadOnlyList<PostedLine> lines, PostedLine charge)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(charge);
        var linked = lines.Where(x => x.AdjustsChargeId == charge.ChargeId && x.ReversesChargeId is null).ToList();
        var ids = linked.Select(x => x.ChargeId).ToHashSet();
        var undone = lines.Where(x => x.ReversesChargeId is { } r && ids.Contains(r));
        var all = linked.Concat(undone).Prepend(charge).ToList();
        return (all.Aggregate(Paise.Zero, (a, x) => a + x.Amount), all.Aggregate(Paise.Zero, (a, x) => a + x.Tax));
    }

    /// <summary>The named charge of a discount: refused with <see cref="LineReason"/> when it is not an adjustable line of this folio, <see cref="Cap"/> when <paramref name="amount"/> is more than what is left of it.</summary>
    public static PostedLine RequireLine(IReadOnlyList<PostedLine> lines, long chargeId, Paise amount)
    {
        var l = Adjustable(lines, chargeId) ?? throw LineRefusal();
        if (amount > Remaining(lines, l).Net) throw CapRefusal();
        return l;
    }

    /// <summary>Discount rules at the request and at the approval: a named line must be adjustable and cap the amount; no line named on a mixed-rate no-room folio is refused. Returns the named charge or null.</summary>
    public static PostedLine? CheckDiscount(bool splitStay, IReadOnlyList<PostedLine> lines, long? chargeId, Paise amount)
    {
        if (chargeId is { } id) return RequireLine(lines, id, amount);
        if (NeedsLine(splitStay, lines)) throw PickLineRefusal();
        return null;
    }
}

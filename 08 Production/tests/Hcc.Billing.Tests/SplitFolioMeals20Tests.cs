using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;

namespace Hcc.Billing.Tests;

/// <summary>[SF2B-MEALS20] Pure rules of SFQ-3 (a meal plan posted as its own line is routed as extras) and SFQ-20 (line-by-line discount / credit: the named line, its rate, its cap, the typed
/// reasons with the prototype's words) and of the move reading the link.</summary>
public class SplitFolioMeals20Tests
{
    private static FolioRef F(long id, int seq, string kind = "guest", long? co = null) => new(id, seq, kind, co, null, "Payer", null, false);

    private static string Reason(Action a) => Assert.Throws<HccException>(a).Details!["reason"].GetString()!;

    private static PostedLine L(long id, ChargeKind kind, long amount, int bps, long? reverses = null, long? adjusts = null) =>
        new(id, kind, new DateOnly(2026, 10, 24), "line " + id, new Paise(amount), bps, MoneyMath.TaxOf(new Paise(amount), bps), reverses, adjusts);

    // ── SFQ-3 ──

    [Fact]
    public void A_meal_plan_posted_as_its_own_line_is_routed_as_extras_a_night_and_a_discount_as_room()
    {
        Assert.Equal(FolioRouteCategory.Extras, FolioRouting.CategoryOf(ChargeKind.Service, MealPlanLine.Separate));
        Assert.Equal(FolioRouteCategory.Extras, FolioRouting.CategoryOf(ChargeKind.Service, MealPlanLine.None));
        Assert.Equal(FolioRouteCategory.Extras, FolioRouting.CategoryOf(ChargeKind.Food, MealPlanLine.None));
        Assert.Equal(FolioRouteCategory.Room, FolioRouting.CategoryOf(ChargeKind.Room, MealPlanLine.None));
        Assert.Equal(FolioRouteCategory.Room, FolioRouting.CategoryOf(ChargeKind.Discount, MealPlanLine.None));
    }

    [Fact]
    public void With_company_for_room_and_guest_for_extras_the_plan_line_resolves_to_the_guest_folio_and_a_reversal_of_it_stays_on_its_own_folio()
    {
        var snap = new FolioRoutingSnapshot([F(10, 1), F(11, 2, "company", 7)], new Dictionary<FolioRouteCategory, long> { [FolioRouteCategory.Room] = 11 });
        Assert.Equal(10, FolioRouting.Resolve(snap, ChargeKind.Service, MealPlanLine.Separate, null, null)); // the guest pays the plan
        Assert.Equal(11, FolioRouting.Resolve(snap, ChargeKind.Room, MealPlanLine.None, null, null)); // the night stays on the company folio
        // extras routed to the company folio: the plan follows extras
        var both = new FolioRoutingSnapshot(snap.Folios, new Dictionary<FolioRouteCategory, long> { [FolioRouteCategory.Room] = 11, [FolioRouteCategory.Extras] = 11 });
        Assert.Equal(11, FolioRouting.Resolve(both, ChargeKind.Service, MealPlanLine.Separate, null, null));
        // a reversal / re-post / credit of a plan line already on folio 10 stays there whatever the route says (I4)
        Assert.Equal(10, FolioRouting.Resolve(both, ChargeKind.Correction, MealPlanLine.Separate, 10, null));
        Assert.Equal(10, FolioRouting.Resolve(both, ChargeKind.Service, MealPlanLine.Separate, 10, null));
    }

    // ── SFQ-20: the line rules ──

    [Fact]
    public void NeedsLine_only_on_a_split_stays_folio_with_no_live_room_night_and_more_than_one_rate()
    {
        var mixed = new[] { L(1, ChargeKind.Service, 50000, 1800), L(2, ChargeKind.Food, 120000, 500) };
        Assert.True(LineAdjustmentRules.NeedsLine(true, mixed));
        Assert.False(LineAdjustmentRules.NeedsLine(false, mixed), "a single-folio stay is today's (I1)");
        Assert.False(LineAdjustmentRules.NeedsLine(true, [.. mixed, L(3, ChargeKind.Room, 300000, 500)]), "a folio with a room night keeps today's rule");
        Assert.False(LineAdjustmentRules.NeedsLine(true, [L(1, ChargeKind.Service, 50000, 1800), L(2, ChargeKind.Service, 20000, 1800)]), "a single rate");
        // the other rate is reversed: one live rate left
        Assert.False(LineAdjustmentRules.NeedsLine(true, [.. mixed, L(9, ChargeKind.Correction, -120000, 500, reverses: 2)]));
        // fix round 1 (finding 5, prototype twin gstAdjustmentMixed): a reversed original and its reversal are not a rate; a reversed room night is not a room night
        Assert.False(LineAdjustmentRules.NeedsLine(true, [L(1, ChargeKind.Service, 50000, 1800), L(2, ChargeKind.Correction, -50000, 1800, reverses: 1), L(3, ChargeKind.Food, 120000, 500)]));
        Assert.True(LineAdjustmentRules.NeedsLine(true, [.. mixed, L(7, ChargeKind.Room, 300000, 500), L(8, ChargeKind.Correction, -300000, 500, reverses: 7)]));
    }

    [Fact]
    public void Adjustable_is_a_live_room_service_or_food_line_above_zero()
    {
        var lines = new[] { L(1, ChargeKind.Service, 50000, 1800), L(2, ChargeKind.Discount, -1000, 1800, adjusts: 1), L(3, ChargeKind.Service, 7000, 1800), L(4, ChargeKind.Correction, -7000, 1800, reverses: 3),
            L(5, ChargeKind.Food, 12000, 500), L(6, ChargeKind.Service, 0, 1800) };
        Assert.NotNull(LineAdjustmentRules.Adjustable(lines, 1));
        Assert.Null(LineAdjustmentRules.Adjustable(lines, 2)); // a discount
        Assert.Null(LineAdjustmentRules.Adjustable(lines, 3)); // already reversed
        Assert.Null(LineAdjustmentRules.Adjustable(lines, 4)); // a reversal
        Assert.NotNull(LineAdjustmentRules.Adjustable(lines, 5));
        Assert.Null(LineAdjustmentRules.Adjustable(lines, 6)); // nothing to reduce
        Assert.Null(LineAdjustmentRules.Adjustable(lines, 99));
    }

    [Fact]
    public void Remaining_is_the_net_less_the_live_discounts_and_credit_lines_that_name_the_charge_and_a_reversal_gives_it_back()
    {
        var lines = new List<PostedLine> { L(1, ChargeKind.Service, 50000, 1800), L(2, ChargeKind.Discount, -10000, 1800, adjusts: 1), L(3, ChargeKind.Correction, -5000, 1800, adjusts: 1) };
        var charge = lines[0];
        Assert.Equal((new Paise(35000), new Paise(9000 - 1800 - 900)), LineAdjustmentRules.Remaining(lines, charge));
        lines.Add(L(4, ChargeKind.Correction, 10000, 1800, reverses: 2)); // the discount is reversed: given back
        Assert.Equal(new Paise(45000), LineAdjustmentRules.Remaining(lines, charge).Net);
    }

    [Fact]
    public void CheckDiscount_named_line_its_cap_and_the_pick_line_refusal_with_the_prototype_words()
    {
        var lines = new[] { L(1, ChargeKind.Service, 50000, 1800), L(2, ChargeKind.Food, 120000, 500), L(3, ChargeKind.Discount, -30000, 1800, adjusts: 1) };
        Assert.Equal(1, LineAdjustmentRules.CheckDiscount(true, lines, 1, new Paise(20000))!.ChargeId);
        var cap = Assert.Throws<HccException>(() => LineAdjustmentRules.CheckDiscount(true, lines, 1, new Paise(20001)));
        Assert.Equal((LineAdjustmentRules.Cap, LineAdjustmentRules.CapText), (cap.Details!["reason"].GetString(), cap.Message));
        var line = Assert.Throws<HccException>(() => LineAdjustmentRules.CheckDiscount(true, lines, 3, new Paise(1)));
        Assert.Equal((LineAdjustmentRules.LineReason, LineAdjustmentRules.LineText), (line.Details!["reason"].GetString(), line.Message));
        var pick = Assert.Throws<HccException>(() => LineAdjustmentRules.CheckDiscount(true, lines, null, new Paise(1)));
        Assert.Equal((LineAdjustmentRules.PickLine, LineAdjustmentRules.PickLineText), (pick.Details!["reason"].GetString(), pick.Message));
        Assert.Equal(HccErrorCode.VALIDATION, pick.Code);
        Assert.Null(LineAdjustmentRules.CheckDiscount(false, lines, null, new Paise(1))); // a single-folio stay: no line needed
        // the words the prototype uses (gst.ts GST_ADJUSTMENT_MIXED_MSG / GST_ADJUST_LINE_MSG / GST_ADJUST_CAP_MSG)
        Assert.Equal("This folio has no room night and its lines carry different GST rates: pick the line the discount or credit note reduces (it takes that line's GST rate).", LineAdjustmentRules.PickLineText);
        Assert.Equal("A discount or credit note cannot be more than what is left of that line (its net, less the discounts and credit notes already on it).", LineAdjustmentRules.CapText);
        Assert.Equal("That line cannot be reduced: choose a charge of this folio that is not a discount, credit, correction or reversal and is not already reversed.", LineAdjustmentRules.LineText);
    }

    // ── the move reads the link ──

    [Fact]
    public void A_discount_that_names_its_charge_is_stranded_exactly_when_that_charge_leaves_and_an_unlinked_one_keeps_the_stage_1_rule()
    {
        // linked: laundry (18 %) 1 and food (5 %) 2; discount 3 names laundry
        SplitFolioRules.LiveLine Live(long id, ChargeKind k, int bps, long amount, long? adj = null) => new(id, k, bps, amount, adj);
        var live = new[] { Live(1, ChargeKind.Service, 1800, 50000), Live(2, ChargeKind.Food, 500, 120000), Live(3, ChargeKind.Discount, 1800, -10000, 1) };
        Assert.Equal(SplitFolioRules.MoveLeavesDiscount, Reason(() => SplitFolioRules.EnsureNotLeavingDiscount(live, new HashSet<long> { 1 })));
        SplitFolioRules.EnsureNotLeavingDiscount(live, new HashSet<long> { 1, 3 }); // named with it: fine
        SplitFolioRules.EnsureNotLeavingDiscount(live, new HashSet<long> { 2 }); // another line leaves: the discount's own charge stays
        // an unlinked 18 % discount is covered by any live 18 % charge (stage 1): moving the food line leaves it fine, moving the laundry does not
        var unlinked = new[] { Live(1, ChargeKind.Service, 1800, 50000), Live(2, ChargeKind.Food, 500, 120000), Live(3, ChargeKind.Discount, 1800, -10000) };
        SplitFolioRules.EnsureNotLeavingDiscount(unlinked, new HashSet<long> { 2 });
        Assert.Equal(SplitFolioRules.MoveLeavesDiscount, Reason(() => SplitFolioRules.EnsureNotLeavingDiscount(unlinked, new HashSet<long> { 1 })));
    }

    [Fact]
    public void A_discount_named_in_alsoMove_must_name_the_charge_that_moves()
    {
        var snap = new FolioRoutingSnapshot([F(10, 1), F(11, 2)], new Dictionary<FolioRouteCategory, long>());
        SplitFolioRules.MovableLine M(long id, ChargeKind k, int bps, long? adj = null) => new(id, k, 10, null, false, bps, adj);
        // the discount names charge 2, not the moved charge 1
        Assert.Equal(SplitFolioRules.MoveLine, Reason(() => SplitFolioRules.EnsureCanMove(snap, "InHouse", false, "A long enough reason", 2, [M(1, ChargeKind.Service, 1800), M(3, ChargeKind.Discount, 1800, 2)])));
        // the discount names the moved charge: allowed
        Assert.Equal(2, SplitFolioRules.EnsureCanMove(snap, "InHouse", false, "A long enough reason", 2, [M(1, ChargeKind.Service, 1800), M(3, ChargeKind.Discount, 1800, 1)]).Seq);
        // an unlinked discount at the same rate: stage-1 behaviour
        Assert.Equal(2, SplitFolioRules.EnsureCanMove(snap, "InHouse", false, "A long enough reason", 2, [M(1, ChargeKind.Service, 1800), M(3, ChargeKind.Discount, 1800)]).Seq);
    }
}

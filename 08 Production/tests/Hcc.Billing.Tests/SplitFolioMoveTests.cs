using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using static Hcc.Domain.Billing.SplitFolioRules;

namespace Hcc.Billing.Tests;

/// <summary>[SF2B-MOVE] SFQ-5 rules of MoveFolioCharge (pure): in house, not invoiced, reason of 10 characters, a live room / service / food line with its discount
/// lines, two different live folios of a split stay.</summary>
public class SplitFolioMoveTests
{
    private static FolioRef F(long id, int seq, string kind = "guest", bool removed = false) => new(id, seq, kind, kind == "company" ? 7 : null, null, "Payer", null, removed);

    private static FolioRoutingSnapshot Split() => new([F(10, 1), F(11, 2, "guest")], new Dictionary<FolioRouteCategory, long>());

    private static MovableLine L(long id, ChargeKind kind = ChargeKind.Service, long folio = 10, long? reverses = null, bool reversed = false) => new(id, kind, folio, reverses, reversed);

    private static string Reason(Action a)
    {
        var e = Assert.Throws<HccException>(a);
        return e.Details!["reason"].GetString()!;
    }

    private const string Why = "Brother pays his laundry";

    [Fact]
    public void A_live_service_line_moves_to_another_live_folio()
    {
        Assert.Equal(11, EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1)]).FolioId);
        Assert.Equal(10, EnsureCanMove(Split(), "InHouse", false, Why, 1, [L(1, folio: 11)]).FolioId); // and back
        Assert.Equal(11, EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1, ChargeKind.Room), L(2, ChargeKind.Discount)]).FolioId); // a night with its discount
        Assert.Equal(11, EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1, ChargeKind.Food)]).FolioId);
    }

    [Fact]
    public void Refusals_carry_their_reason()
    {
        Assert.Equal("SF_MOVE_INVOICED", Reason(() => EnsureCanMove(Split(), "Departed", false, Why, 2, [L(1)])));
        Assert.Equal("SF_MOVE_INVOICED", Reason(() => EnsureCanMove(Split(), "InHouse", true, Why, 2, [L(1)])));
        Assert.Equal("SF_MOVE_REASON", Reason(() => EnsureCanMove(Split(), "InHouse", false, "too short", 2, [L(1)])));
        Assert.Equal("SF_MOVE_REASON", Reason(() => EnsureCanMove(Split(), "InHouse", false, null, 2, [L(1)])));
        Assert.Equal("SF_MOVE_SAME_FOLIO", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 1, [L(1)])));
        Assert.Equal("SF_FOLIO_UNKNOWN", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 4, [L(1)])));
        Assert.Equal("SF_FOLIO_UNKNOWN", Reason(() => EnsureCanMove(new FolioRoutingSnapshot([F(10, 1)], new Dictionary<FolioRouteCategory, long>()), "InHouse", false, Why, 2, [L(1)])));
        Assert.Equal("SF_MOVE_LINE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1, reverses: 9)]))); // a reversal
        Assert.Equal("SF_MOVE_LINE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1, reversed: true)]))); // already reversed / moved
        Assert.Equal("SF_MOVE_LINE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1, ChargeKind.Correction)]))); // credit note / correction
        Assert.Equal("SF_MOVE_LINE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1, ChargeKind.Discount)]))); // a discount alone
        Assert.Equal("SF_MOVE_LINE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1), L(2, ChargeKind.Service)]))); // only a discount rides along
        Assert.Equal("SF_MOVE_LINE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1), L(2, ChargeKind.Discount, folio: 11)]))); // companion on another folio
        Assert.Equal("SF_MOVE_LINE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1), L(1, ChargeKind.Discount)]))); // a line named twice
    }

    [Fact]
    public void A_discount_rides_only_at_the_same_GST_rate_as_the_charge()
    {
        Assert.Equal(11, EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1, ChargeKind.Room) with { TaxBps = 500 }, L(2, ChargeKind.Discount) with { TaxBps = 500 }]).FolioId);
        Assert.Equal("SF_MOVE_DISCOUNT_RATE", Reason(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [L(1) with { TaxBps = 1800 }, L(2, ChargeKind.Discount) with { TaxBps = 500 }])));
    }

    [Fact]
    public void A_discount_moved_with_its_charge_may_not_be_larger_than_the_charge_so_the_target_folio_never_ends_below_zero()
    {
        // stage-2 audit finding 1 (the probe: Rs 300 laundry, unlinked Rs 500 discount at the same rate)
        var charge = L(1) with { TaxBps = 1800, AmountPaise = 30_000 };
        var words = "The discounts moved with this charge are more than the charge, so the target folio would go below zero. Move a smaller discount, or correct it first.";
        var e = Assert.Throws<HccException>(() => EnsureCanMove(Split(), "InHouse", false, Why, 2, [charge, L(2, ChargeKind.Discount) with { TaxBps = 1800, AmountPaise = -50_000 }]));
        Assert.Equal("SF_MOVE_DISCOUNT_EXCEEDS", e.Details!["reason"].GetString());
        Assert.Equal(words, e.Message);
        // exactly the charge, and less than the charge: pass
        Assert.Equal(11, EnsureCanMove(Split(), "InHouse", false, Why, 2, [charge, L(2, ChargeKind.Discount) with { TaxBps = 1800, AmountPaise = -30_000 }]).FolioId);
        Assert.Equal(11, EnsureCanMove(Split(), "InHouse", false, Why, 2, [charge, L(2, ChargeKind.Discount) with { TaxBps = 1800, AmountPaise = -20_000 }]).FolioId);
    }

    private static LiveLine Live(long id, ChargeKind kind, int bps, long amount) => new(id, kind, bps, amount);

    [Fact]
    public void A_move_may_not_leave_a_discount_without_a_live_charge_at_its_rate_or_a_negative_net()
    {
        var night = Live(1, ChargeKind.Room, 500, 300_000);
        var disc = Live(2, ChargeKind.Discount, 500, -20_000);
        var words = "This charge has a discount on the same folio. Move the discount with it (name it), or the folio would be left with a discount and nothing to reduce.";
        // the discount stays behind: refused, one typed reason, the plain words
        var e = Assert.Throws<HccException>(() => EnsureNotLeavingDiscount([night, disc], new HashSet<long> { 1 }));
        Assert.Equal("SF_MOVE_LEAVES_DISCOUNT", e.Details!["reason"].GetString());
        Assert.Equal(words, e.Message);
        // the discount is named (moves with the night): passes
        EnsureNotLeavingDiscount([night, disc], new HashSet<long> { 1, 2 });
        // another live charge at the same rate stays and the net stays >= 0: passes
        EnsureNotLeavingDiscount([night, Live(3, ChargeKind.Room, 500, 300_000), disc], new HashSet<long> { 1 });
        // a live charge at ANOTHER rate does not cover the discount
        Assert.Equal("SF_MOVE_LEAVES_DISCOUNT", Reason(() => EnsureNotLeavingDiscount([night, Live(3, ChargeKind.Service, 1800, 50_000), disc], new HashSet<long> { 1 })));
        // the net would go below zero (discount larger than what stays)
        Assert.Equal("SF_MOVE_LEAVES_DISCOUNT", Reason(() => EnsureNotLeavingDiscount([night, Live(3, ChargeKind.Room, 500, 10_000), Live(4, ChargeKind.Discount, 500, -20_000)], new HashSet<long> { 1 })));
        // a folio with no discount is never stranded
        EnsureNotLeavingDiscount([night, Live(3, ChargeKind.Service, 1800, 50_000)], new HashSet<long> { 1 });
    }

    [Fact]
    public void A_folio_emptied_by_moves_has_no_live_line()
    {
        var pairs = new HashSet<long> { 1, 2 }; // the original and its reversal of a move
        Assert.False(FolioHasLiveLine([1L, 2L], pairs));
        Assert.True(FolioHasLiveLine([1L, 2L, 3L], pairs)); // any other line counts
        Assert.False(FolioHasLiveLine([], pairs));
        Assert.True(FolioHasLiveLine([5L], new HashSet<long>()));
    }

    [Fact]
    public void The_moved_to_folio_must_be_live()
    {
        var gone = new FolioRoutingSnapshot([F(10, 1), F(11, 2, removed: true)], new Dictionary<FolioRouteCategory, long>());
        Assert.Equal("SF_FOLIO_UNKNOWN", Reason(() => EnsureCanMove(gone, "InHouse", false, Why, 2, [L(1)])));
    }

    [Fact]
    public void Approval_action_round_trips_and_is_decided_by_its_own_module()
    {
        Assert.Equal("line-move", BillingCodes.Code(AdjustmentAction.LineMove));
        Assert.Equal(AdjustmentAction.LineMove, BillingCodes.ParseAction("line-move"));
        Assert.True(ApprovalRules.IsLfMoney(AdjustmentAction.LineMove));
    }
}

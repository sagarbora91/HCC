using Hcc.Contracts;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Invoices.Tests.Domain;

/// <summary>[SF2B-MEALS20] SFQ-20 on the credit note: on a split stay's mixed-rate folio with no room night an amount credit is refused (pick the lines), named lines are capped per line (net after earlier
/// credits and the discounts that name the line), each credit line at its own rate to the paisa; other sources and folios keep today's messages.</summary>
public class Sf2bMeals20CreditRulesTests
{
    private static Paise P(long v) => new(v);

    private static InvoiceLine Inv(int no, long charge, GstCategory cat, long taxable, int bps)
    {
        var tax = MoneyMath.TaxOf(P(taxable), bps);
        var cg = new Paise(tax.Value - (tax.Value / 2));
        return new InvoiceLine(no, charge, "service", new DateOnly(2026, 10, 24), "line " + no, cat, "9997", P(taxable), bps, tax, cg, new Paise(tax.Value / 2), Paise.Zero);
    }

    private static IReadOnlyList<CreditableLine> Fresh(params InvoiceLine[] lines) => lines.Select(l => new CreditableLine(l, Paise.Zero, Paise.Zero, Paise.Zero, Paise.Zero)).ToList();

    private static string Reason(Action a) => Assert.Throws<HccException>(a).Details!["reason"].GetString()!;

    private static readonly InvoiceLine Laundry = Inv(1, 9001, GstCategory.Laundry, 50000, 1800);
    private static readonly InvoiceLine Food = Inv(2, 9002, GstCategory.Food, 120000, 500);

    private static CreditAdjustContext Ctx(bool needs = true, params (int No, long Discount)[] linked) =>
        new(needs, linked.ToDictionary(x => x.No, x => P(x.Discount)), new HashSet<int>());

    [Fact]
    public void An_earlier_credit_that_names_no_line_reduces_what_is_left_on_each_line_the_per_line_cap_the_prototype_twin_follows_fix_round_1_finding_6()
    {
        // a ₹170 amount credit spread over laundry ₹500 and food ₹1,200 in proportion to what each had left: laundry 5,000, food 12,000 already credited
        var lines = new List<CreditableLine>
        {
            new(Laundry, P(5000), MoneyMath.TaxOf(P(5000), 1800), Paise.Zero, Paise.Zero),
            new(Food, P(12000), MoneyMath.TaxOf(P(12000), 500), Paise.Zero, Paise.Zero),
        };
        Assert.Equal(45000L, lines[0].RemainingTaxable.Value);
        Assert.Equal(108000L, lines[1].RemainingTaxable.Value);
        Assert.Equal(LineAdjustmentRules.Cap, Reason(() => CreditNoteRules.Plan(lines, CreditMode.Lines, null, [new RequestedCreditLine(1, P(45001))], false, Ctx())));
        Assert.Single(CreditNoteRules.Plan(lines, CreditMode.Lines, null, [new RequestedCreditLine(1, P(45000))], false, Ctx()), c => c.InvoiceLineNo == 1);
    }

    [Fact]
    public void Amount_mode_on_a_folio_that_needs_its_lines_named_is_refused_with_the_pick_line_reason_and_other_modes_are_not()
    {
        var lines = Fresh(Laundry, Food);
        var e = Assert.Throws<HccException>(() => CreditNoteRules.Plan(lines, CreditMode.Amount, P(10000), null, false, Ctx()));
        Assert.Equal((LineAdjustmentRules.PickLine, LineAdjustmentRules.PickLineText), (e.Details!["reason"].GetString(), e.Message));
        Assert.NotEmpty(CreditNoteRules.Plan(lines, CreditMode.Full, null, null, false, Ctx()));
        Assert.NotEmpty(CreditNoteRules.Plan(lines, CreditMode.Amount, P(10000), null, false, Ctx(needs: false))); // a folio with a room night or one rate: today's amount credit
        Assert.NotEmpty(CreditNoteRules.Plan(lines, CreditMode.Amount, P(10000), null, false)); // another source: no context, today's rule
    }

    [Fact]
    public void Credit_over_two_named_lines_gives_one_credit_line_each_at_its_own_rate_tax_half_away_from_zero_per_line()
    {
        var plan = CreditNoteRules.Plan(Fresh(Laundry, Food), CreditMode.Lines, null, [new RequestedCreditLine(1, P(33333)), new RequestedCreditLine(2, P(20000))], false, Ctx());
        Assert.Equal(2, plan.Count);
        Assert.Equal((1, 1800, 33333L, 6000L), (plan[0].InvoiceLineNo, plan[0].Bps, plan[0].Taxable.Value, plan[0].Tax.Value)); // 33333 × 18 % = 5999.94 → 6000
        Assert.Equal((2, 500, 20000L, 1000L), (plan[1].InvoiceLineNo, plan[1].Bps, plan[1].Taxable.Value, plan[1].Tax.Value));
        Assert.Equal(7000L, CreditNoteRules.Totals(plan).Cgst.Value + CreditNoteRules.Totals(plan).Sgst.Value);
    }

    [Fact]
    public void The_cap_per_line_is_its_net_after_earlier_credits_and_the_discounts_that_name_it_with_one_typed_reason_and_the_prototype_words()
    {
        // laundry 50,000 with a 10,000 discount naming it: 40,000 left
        var ctx = Ctx(true, (1, 10000));
        CreditNoteRules.Plan(Fresh(Laundry, Food), CreditMode.Lines, null, [new RequestedCreditLine(1, P(40000))], false, ctx);
        var e = Assert.Throws<HccException>(() => CreditNoteRules.Plan(Fresh(Laundry, Food), CreditMode.Lines, null, [new RequestedCreditLine(1, P(40001))], false, ctx));
        Assert.Equal((LineAdjustmentRules.Cap, LineAdjustmentRules.CapText), (e.Details!["reason"].GetString(), e.Message));
        // after an earlier credit of 30,000 on the 50,000 line only 20,000 is left
        var credited = new[] { new CreditableLine(Laundry, P(30000), P(5400), P(2700), P(2700)), new CreditableLine(Food, Paise.Zero, Paise.Zero, Paise.Zero, Paise.Zero) };
        Assert.Equal(LineAdjustmentRules.Cap, Reason(() => CreditNoteRules.Plan(credited, CreditMode.Lines, null, [new RequestedCreditLine(1, P(20001))], false, Ctx(true))));
        CreditNoteRules.Plan(credited, CreditMode.Lines, null, [new RequestedCreditLine(1, P(20000))], false, Ctx(true)); // exactly what is left is fine
        // the same lines with no context (another source) keep today's message and no typed reason
        var old = Assert.Throws<HccException>(() => CreditNoteRules.Plan(credited, CreditMode.Lines, null, [new RequestedCreditLine(1, P(20001))], false));
        Assert.Contains("has only", old.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Naming_a_line_twice_a_blocked_line_and_a_discount_line_have_typed_reasons_with_context_and_today_s_messages_without()
    {
        var disc = Inv(3, 9003, GstCategory.Laundry, -10000, 1800);
        var lines = Fresh(Laundry, Food, disc);
        var twice = Assert.Throws<HccException>(() => CreditNoteRules.Plan(lines, CreditMode.Lines, null, [new RequestedCreditLine(1, P(100)), new RequestedCreditLine(1, P(100))], false, Ctx()));
        Assert.Equal((LineAdjustmentRules.Twice, LineAdjustmentRules.TwiceText), (twice.Details!["reason"].GetString(), twice.Message));
        Assert.Equal(LineAdjustmentRules.LineReason, Reason(() => CreditNoteRules.Plan(lines, CreditMode.Lines, null, [new RequestedCreditLine(3, P(100))], false, Ctx())));
        var blocked = new CreditAdjustContext(true, new Dictionary<int, Paise>(), new HashSet<int> { 2 });
        Assert.Equal(LineAdjustmentRules.LineReason, Reason(() => CreditNoteRules.Plan(lines, CreditMode.Lines, null, [new RequestedCreditLine(2, P(100))], false, blocked)));
        var plain = Assert.Throws<HccException>(() => CreditNoteRules.Plan(lines, CreditMode.Lines, null, [new RequestedCreditLine(3, P(100))], false));
        Assert.Contains("discount or reversal", plain.Message, StringComparison.Ordinal);
    }
}

using Hcc.Application.Invoices;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Stays;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Invoices.Tests.Sql;

/// <summary>
/// FIX8 (22 Dec 2026, evening) · R7-1 / R7-2 (DEC-334): a paper check-out leaves only the round-off of a legal paper total open (the money received a whole rupee within 0.50 of HCC's figure); everything else is refused at the
/// desk, in rupees, while the guest is there. Entry: a paper total equal to HCC's figure needs the folio settled exactly. Also the 0.50 boundary both ways and a corrected entry after a reject leaving ONE live line.
/// Probes P1, P1b, P2 of 05 Delivery Evidence/Paper/fix7-RECHECK.md. Prototype twin: 03 Prototype/tests/sync-zz-pap-fix8.mjs. Fictional data.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Fix8PaperCheckoutRuleSqlTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string No12 = "INV/2627/M0012";
    private static readonly DateOnly D24 = new(2026, 10, 24);

    private static PaperInvoiceService Svc(InvoiceWorld w) => w.H.Get<PaperInvoiceService>();

    private sealed record Folio(long StayId, long FolioId, long Laundry, long LaundryTax, long Total);

    /// <summary>The harness stay (Rs 4,200.00 paid, NOT checked out) plus a laundry charge so that the folio total ends in <paramref name="frac"/> paise (0 = a whole-rupee folio).</summary>
    private static async Task<Folio> StayWithFractionAsync(InvoiceWorld w, int frac)
    {
        var st = await w.DepartedStayAsync("105", ac006: false, checkout: false, ct: Ct);
        for (long a = 10_000; a < 200_000; a++)
        {
            var tax = GstMath.LineTax(new Paise(a), 1800).Value;
            if ((420_000 + a + tax) % 100 != frac) continue;
            await w.H.Billing.PostChargeAsync(w.H.As(w.H.Reception), Hotel.Key(), new PostChargeRequest(st.FolioId, "Laundry service", a), Ct);
            return new Folio(st.StayId, st.FolioId, a, tax, 420_000 + a + tax);
        }
        throw new InvalidOperationException("no laundry amount found");
    }

    private static EnterPaperInvoiceRequest Req(Folio f, long total, long roundOff) =>
        new(f.FolioId, No12, D24, "14:05", "Original", new PaperRecipientRequest("B2C", "Meera Joshi (fictional)", null, null),
        [
            new PaperLineRequest("Room accommodation, 2 nights", "996311", 2, 500, 420_000, 400_000, 10_000, 10_000),
            new PaperLineRequest("Laundry service", "999799", 1, 1800, f.Laundry + f.LaundryTax, f.Laundry, GstMath.Split(new Paise(f.LaundryTax)).Cgst.Value, GstMath.Split(new Paise(f.LaundryTax)).Sgst.Value),
        ], roundOff, total, null);

    /// <summary>The guest has paid the 4,200.00 of the room; this pays the laundry's gross minus <paramref name="short"/> (negative = more).</summary>
    private static Task PayLaundryAsync(InvoiceWorld w, Folio f, long @short) => w.H.PayAsync(f.FolioId, f.Laundry + f.LaundryTax - @short, "UPI", ct: Ct);

    private static async Task<(string Message, string? Reason)> CheckoutFailsAsync(InvoiceWorld w, Folio f)
    {
        var version = await w.H.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {f.StayId}", Ct);
        var e = await Assert.ThrowsAsync<HccException>(() => w.H.Stays.CheckoutStayAsync(w.H.Ctx(w.H.Reception, "CheckoutStay"), new CheckoutStayRequest(f.StayId, version, PaperBill: true), Ct));
        return (e.Message, e.Details?["reason"].GetString());
    }

    private static async Task CheckoutAsync(InvoiceWorld w, Folio f)
    {
        var version = await w.H.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {f.StayId}", Ct);
        await w.H.Stays.CheckoutStayAsync(w.H.Ctx(w.H.Reception, "CheckoutStay"), new CheckoutStayRequest(f.StayId, version, PaperBill: true), Ct);
    }

    private static async Task<long> BalanceAsync(InvoiceWorld w, Folio f) => (await w.H.BillingQueries.GetFolioAsync(w.H.As(w.H.Owner), f.FolioId, Ct)).Totals.BalancePaise;

    private static async Task<string> ReasonAsync(Func<Task> act)
    {
        var e = await Assert.ThrowsAsync<HccException>(act);
        return e.Details?["reason"].GetString() ?? e.Code.ToString();
    }

    private static Task<long> LiveRoundOffLinesAsync(InvoiceWorld w, Folio f) =>
        w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge c WHERE c.folio_id = {f.FolioId} AND c.label = '{PaperInvoiceRules.RoundOffLabel} {No12}' AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL;", Ct);

    [Fact]
    public async Task P1_a_whole_rupee_folio_paid_half_a_rupee_short_is_refused_at_the_paper_check_out_in_rupees_and_the_stay_stays_in_house()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var f = await StayWithFractionAsync(w, 0);
        await PayLaundryAsync(w, f, 50);                                         // 0.50 open: received a half rupee
        Assert.Equal(50L, await BalanceAsync(w, f));
        var (msg, _) = await CheckoutFailsAsync(w, f);
        Assert.Contains("collect 0.50 more", msg, StringComparison.Ordinal);
        Assert.DoesNotContain("paise", msg, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.paper_invoice WHERE folio_id = {f.FolioId};", Ct));   // not marked, not departed
        // P1b: paid 0.30 too much
        await using var w2 = await InvoiceWorld.CreateAsync(ct: Ct);
        var g = await StayWithFractionAsync(w2, 0);
        await PayLaundryAsync(w2, g, -30);
        var (msg2, _) = await CheckoutFailsAsync(w2, g);
        Assert.Contains("refund 0.30", msg2, StringComparison.Ordinal);
    }

    [Fact]
    public async Task P2_a_folio_of_Rs_x_80_paid_Rs_x_40_is_refused_at_the_desk_the_next_rupee_is_the_legal_one()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var f = await StayWithFractionAsync(w, 80);
        await PayLaundryAsync(w, f, 40);
        var (msg, _) = await CheckoutFailsAsync(w, f);
        Assert.Contains("collect 0.40 more", msg, StringComparison.Ordinal);
        await w.H.PayAsync(f.FolioId, 60, "UPI", ct: Ct);                          // up to the next rupee: 0.20 over
        Assert.Equal(-20L, await BalanceAsync(w, f));
        await CheckoutAsync(w, f);
        Assert.Equal("Confirmed", (await Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Req(f, f.Total + 20, 20), Ct)).Value.Outcome);
        Assert.Equal(0L, await BalanceAsync(w, f));
    }

    [Fact]
    public async Task P1b_at_entry_a_paper_total_equal_to_HCCs_figure_needs_the_folio_settled_exactly()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var f = await StayWithFractionAsync(w, 40);
        await PayLaundryAsync(w, f, 40);                                          // legal open amount for a rounded-down bill
        await CheckoutAsync(w, f);
        Assert.Equal(40L, await BalanceAsync(w, f));
        // a bill typed at HCC's own figure (not rounded) would leave the 0.40 open for good: refused
        var exact = new EnterPaperInvoiceRequest(f.FolioId, No12, D24, "14:05", "Original", new PaperRecipientRequest("B2C", "Meera Joshi (fictional)", null, null),
            Req(f, f.Total, 0).Lines, f.Total - (400_000 + 20_000 + f.Laundry + f.LaundryTax), f.Total, null);
        var reason = await ReasonAsync(() => Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), exact, Ct));
        Assert.True(reason is "PAPER_ROUND_SETTLE" or "PAPER_ROUNDOFF" or "PAPER_ARITH", reason);   // never accepted
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {f.FolioId} AND label LIKE '{PaperInvoiceRules.RoundOffLabel}%';", Ct));
    }

    [Fact]
    public async Task The_half_rupee_boundary_works_both_ways_and_a_corrected_entry_after_a_reject_leaves_exactly_one_live_line()
    {
        foreach (var r in new long[] { -50, 50 })
        {
            await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
            var f = await StayWithFractionAsync(w, 50);
            await PayLaundryAsync(w, f, -r);                                      // paid H-50 (open +0.50) or H+50 (open -0.50)
            await CheckoutAsync(w, f);
            Assert.Equal(-r, await BalanceAsync(w, f));
            Assert.Equal("Pending", (await Svc(w).EnterAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpEnter), Req(f, f.Total + r, r), Ct)).Value.Outcome);
            Assert.Equal(1L, await LiveRoundOffLinesAsync(w, f));
            Assert.Equal(0L, await BalanceAsync(w, f));
            await Svc(w).RejectAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpReject), new RejectPaperInvoiceRequest(f.FolioId, "Typed from the wrong copy"), Ct);
            Assert.Equal(0L, await LiveRoundOffLinesAsync(w, f));
            // the reversal is dated the business date (R7-5), as in the prototype
            Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {f.FolioId} AND reverses_charge_id IS NOT NULL AND label LIKE 'Reversal · {PaperInvoiceRules.RoundOffLabel}%' AND service_date = '2026-10-24';", Ct));
            Assert.Equal("Confirmed", (await Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Req(f, f.Total + r, r), Ct)).Value.Outcome);
            Assert.Equal(1L, await LiveRoundOffLinesAsync(w, f));                  // exactly one live line
            Assert.Equal(3L, await w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {f.FolioId} AND label LIKE '%{PaperInvoiceRules.RoundOffLabel}%';", Ct));   // line, reversal, line
            Assert.Equal(0L, await BalanceAsync(w, f));
        }
    }

    [Fact]
    public void The_pure_rule_and_its_words()
    {
        Assert.True(PaperInvoiceRules.CheckoutOpenOk(212_100, 0));
        Assert.False(PaperInvoiceRules.CheckoutOpenOk(212_100, 50));
        Assert.False(PaperInvoiceRules.CheckoutOpenOk(212_100, -30));
        Assert.False(PaperInvoiceRules.CheckoutOpenOk(212_180, 40));
        Assert.True(PaperInvoiceRules.CheckoutOpenOk(212_140, 40));
        Assert.True(PaperInvoiceRules.CheckoutOpenOk(212_160, -40));
        Assert.True(PaperInvoiceRules.CheckoutOpenOk(212_150, 50));
        Assert.True(PaperInvoiceRules.CheckoutOpenOk(212_150, -50));
        Assert.False(PaperInvoiceRules.CheckoutOpenOk(212_140, 140));
        Assert.Contains("collect 0.50 more", PaperInvoiceRules.CheckoutOpenText(212_100, 50), StringComparison.Ordinal);   // Rules.Money prints plain rupees
    }

    [Fact]
    public void CapTaxMismatch_refuses_a_cut_whose_two_taxes_differ_from_the_nights_tax_and_the_charge_path_uses_that_same_cut()
    {
        // DEC-333: the charge path (SplitFolioService.ApplyAsync) and a normal night (StayRateCommands) both call SplitFolioRules.CutNight. With whole-rupee caps and the legal slabs the two taxes always add up
        // (a whole-rupee cap has an exact tax), so the guard is shown with a tax function that rounds each half up: the pair then differs from the night's tax and is refused with SF_CAP_TAX_MISMATCH.
        static long RoundUp(long amount, int bps) => (amount * bps + 9_999) / 10_000;
        var e = Assert.Throws<HccException>(() => Hcc.Domain.Billing.SplitFolioRules.CutNight(300_001, 200_000, 500, (a, b) => a == 300_001 ? RoundUp(a, b) - 1 : RoundUp(a, b)));
        Assert.Equal("SF_CAP_TAX_MISMATCH", e.Details!["reason"].GetString());
        // the real slab function holds for the golden case
        Assert.Equal((200_000L, 100_000L), Hcc.Domain.Billing.SplitFolioRules.CutNight(300_000, 200_000, 500, (a, b) => GstMath.LineTax(new Paise(a), b).Value));
    }
}

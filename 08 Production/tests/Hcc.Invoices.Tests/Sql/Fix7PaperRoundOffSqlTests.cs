using Hcc.Application.Accounting;
using Hcc.Application.Invoices;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Stays;
using Hcc.Contracts;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Invoices.Tests.Sql;

/// <summary>
/// FIX7 DEC-332 (F6-2, owner 22 Dec 2026): the paper bill's round-off is a folio line (Correction kind, no GST), so the folio equals the paper total and a paper check-out after the guest paid the ROUNDED total goes through.
/// The departed stay of the harness (room 105, Rs 4,200.00) gets a laundry charge (18 %) whose amount is found so that the folio total ends in the wanted paise; the guest pays the rounded paper total, not the balance.
/// Fictional data. Prototype twin: 03 Prototype/tests/sync-zz-pap-fix7.mjs.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Fix7PaperRoundOffSqlTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string No12 = "INV/2627/M0012";
    private static readonly DateOnly D24 = new(2026, 10, 24);

    private static PaperInvoiceService Svc(InvoiceWorld w) => w.H.Get<PaperInvoiceService>();

    private sealed record Folio(long StayId, long FolioId, long Laundry, long LaundryTax, long Total);

    /// <summary>The harness stay (Rs 4,200.00 paid, NOT checked out) plus a laundry charge so that the folio total ends in <paramref name="frac"/> paise.</summary>
    private static async Task<Folio> StayWithFractionAsync(InvoiceWorld w, int frac)
    {
        var st = await w.DepartedStayAsync("105", ac006: false, checkout: false, ct: Ct);
        for (long a = 10_000; a < 200_000; a++)
        {
            var tax = GstMath.LineTax(new Paise(a), 1800).Value;
            if ((420_000 + a + tax) % 100 != frac) continue;
            await w.H.Billing.PostChargeAsync(w.H.As(w.H.Reception), Hotel.Key(), new PostChargeRequest(st.FolioId, "Laundry service", a), Ct);
            var f = await w.H.BillingQueries.GetFolioAsync(w.H.As(w.H.Owner), st.FolioId, Ct);
            Assert.Equal(420_000 + a + tax, f.Totals.BalancePaise + 420_000);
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

    private static async Task PayAsync(InvoiceWorld w, Folio f, long toPay) => await w.H.PayAsync(f.FolioId, toPay, "UPI", ct: Ct);

    private static async Task CheckoutPaperAsync(InvoiceWorld w, Folio f, bool paper = true)
    {
        var version = await w.H.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {f.StayId}", Ct);
        await w.H.Stays.CheckoutStayAsync(w.H.Ctx(w.H.Reception, "CheckoutStay"), new CheckoutStayRequest(f.StayId, version, PaperBill: paper), Ct);
    }

    private static async Task<long> BalanceAsync(InvoiceWorld w, Folio f) => (await w.H.BillingQueries.GetFolioAsync(w.H.As(w.H.Owner), f.FolioId, Ct)).Totals.BalancePaise;

    private static async Task<string> ReasonAsync(Func<Task> act)
    {
        var e = await Assert.ThrowsAsync<HccException>(act);
        return e.Details?["reason"].GetString() ?? e.Code.ToString();
    }

    [Fact]
    public async Task The_guest_pays_the_rounded_paper_total_the_paper_check_out_goes_through_and_the_entry_posts_the_round_off_line()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var f = await StayWithFractionAsync(w, 40);
        var paperTotal = f.Total - 40;
        await PayAsync(w, f, f.Laundry + f.LaundryTax - 40);               // the ROUNDED total, not the folio balance
        Assert.Equal(40L, await BalanceAsync(w, f));
        // an ordinary (system) check-out still needs the folio exactly settled
        await Assert.ThrowsAsync<HccException>(() => CheckoutPaperAsync(w, f, paper: false));
        await CheckoutPaperAsync(w, f);                                    // a paper check-out may leave the round-off open
        Assert.Equal(40L, await BalanceAsync(w, f));
        // a total that does not fit the money received (exactly 0.50 would, but this folio is .40): refused by the DEC-330 rules before the money rule
        var done = (await Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Req(f, paperTotal, -40), Ct)).Value;
        Assert.Equal("Confirmed", done.Outcome);
        Assert.Equal(0L, await BalanceAsync(w, f));                         // the folio equals the paper total
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {f.FolioId} AND kind = 'correction' AND amount_paise = -40 AND tax_paise = 0 AND tax_bps = 0 AND label = '{PaperInvoiceRules.RoundOffLabel} {No12}';", Ct));
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {f.FolioId} AND doc_type = 'MAN' AND total_paise = {paperTotal} AND round_off_paise = -40;", Ct));
        // GSTR-1 side (DEC-327): the stored invoice lines are the PAPER lines, the round-off line is not one of them, HCC's own figures never include it
        Assert.Equal(2L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice_line l JOIN ivc.invoice i ON i.invoice_id = l.invoice_id WHERE i.source_id = {f.FolioId} AND i.doc_type = 'MAN';", Ct));
        // the event that books it carries kind correction and no tax (so it lands on the adjustment ledger, never on room or service revenue)
        Assert.True(await w.H.LongAsync("SELECT COUNT(*) FROM plat.outbox WHERE event_type = 'ChargePosted' AND payload LIKE '%\"kind\":\"correction\"%' AND payload LIKE '%\"amountPaise\":-40%';", Ct) >= 1);
    }

    [Fact]
    public async Task A_folio_paid_at_the_exact_figure_gets_no_line_and_a_payment_that_does_not_fit_is_refused()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var f = await StayWithFractionAsync(w, 50);
        await PayAsync(w, f, f.Laundry + f.LaundryTax - 50);
        await CheckoutPaperAsync(w, f);
        Assert.Equal(50L, await BalanceAsync(w, f));
        // the paper total rounded the OTHER way (0.50 is allowed either way) does not fit the money: refused, nothing posted
        Assert.Equal("PAPER_ROUND_SETTLE", await ReasonAsync(() => Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Req(f, f.Total + 50, 50), Ct)));
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {f.FolioId} AND label LIKE '{PaperInvoiceRules.RoundOffLabel}%';", Ct));
        Assert.Equal("Confirmed", (await Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Req(f, f.Total - 50, -50), Ct)).Value.Outcome);
        Assert.Equal(0L, await BalanceAsync(w, f));

        await using var w2 = await InvoiceWorld.CreateAsync(ct: Ct);
        var g = await StayWithFractionAsync(w2, 40);
        await PayAsync(w2, g, g.Laundry + g.LaundryTax);                    // paid HCC's exact figure
        await CheckoutPaperAsync(w2, g);
        Assert.Equal(0L, await BalanceAsync(w2, g));
        Assert.Equal("Confirmed", (await Svc(w2).EnterAsync(w2.H.Ctx(w2.H.Manager, PaperInvoiceService.OpEnter), Req(g, g.Total - 40, -40), Ct)).Value.Outcome);
        Assert.Equal(0L, await w2.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {g.FolioId} AND label LIKE '{PaperInvoiceRules.RoundOffLabel}%';", Ct));   // no line: the cash was HCC's figure
        Assert.Equal(0L, await BalanceAsync(w2, g));
    }

    [Fact]
    public async Task Rejecting_the_entry_withdraws_the_round_off_line_and_the_corrected_entry_posts_it_once()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var f = await StayWithFractionAsync(w, 40);
        await PayAsync(w, f, f.Laundry + f.LaundryTax - 40);
        await CheckoutPaperAsync(w, f);
        Assert.Equal("Pending", (await Svc(w).EnterAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpEnter), Req(f, f.Total - 40, -40), Ct)).Value.Outcome);
        Assert.Equal(0L, await BalanceAsync(w, f));
        await Svc(w).RejectAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpReject), new RejectPaperInvoiceRequest(f.FolioId, "Typed from the wrong copy"), Ct);
        Assert.Equal(40L, await BalanceAsync(w, f));                         // as before the entry
        Assert.Equal(2L, await w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {f.FolioId} AND label LIKE '%{PaperInvoiceRules.RoundOffLabel}%';", Ct));   // the line and its reversal
        Assert.Equal("Confirmed", (await Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Req(f, f.Total - 40, -40), Ct)).Value.Outcome);
        Assert.Equal(0L, await BalanceAsync(w, f));
    }

    [Fact]
    public void The_round_off_line_books_to_the_adjustment_ledger_and_the_voucher_balances()
    {
        // a positive and a negative round-off, no tax: each voucher balances and only line:adjustment moves (never line:room / line:service)
        foreach (var amount in new long[] { -40, 60, -50, 50 })
        {
            var src = AccountingEventMapper.Charge(9, 301, "correction", D24, amount, 0, 0);
            Assert.Equal(src.Debit, src.Credit);
            Assert.All(src.Entries.Where(e => e.MapKey.StartsWith("line:", StringComparison.Ordinal)), e => Assert.Equal("line:adjustment", e.MapKey));
            Assert.Equal(amount, src.Entries.Where(e => e.MapKey == "line:adjustment").Sum(e => e.CreditPaise - e.DebitPaise));
            Assert.DoesNotContain(src.Entries, e => e.MapKey is "line:room" or "line:service" or "line:food");
        }
    }

    // ── LEFTOVERS2 (fix7 recheck R7-5): the round-off line is found by its own mark (bill.charge_round_off, 4991), not by its words ──

    [Fact]
    public async Task A_typed_charge_with_the_round_off_words_is_an_ordinary_charge_on_the_folio_and_on_the_tax_invoice()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, checkout: false, ct: Ct);
        await w.H.Billing.PostChargeAsync(w.H.As(w.H.Reception), Hotel.Key(), new PostChargeRequest(st.FolioId, $"Laundry {PaperInvoiceRules.RoundOffLabel}", 10_000), Ct);
        await w.H.PayAsync(st.FolioId, 11_800, "UPI", ct: Ct);
        var f = new Folio(st.StayId, st.FolioId, 10_000, 1_800, 431_800);
        await CheckoutPaperAsync(w, f, paper: false);
        Assert.DoesNotContain((await w.H.BillingQueries.GetFolioAsync(w.H.As(w.H.Owner), st.FolioId, Ct)).Lines, l => l.RoundOff);
        await w.IssueAsync(st.FolioId, ct: Ct);
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice_line l JOIN ivc.invoice i ON i.invoice_id = l.invoice_id WHERE i.source_id = {st.FolioId} AND l.description LIKE '%{PaperInvoiceRules.RoundOffLabel}%';", Ct));
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {st.FolioId} AND total_paise = 431800;", Ct));
    }

    [Fact]
    public async Task The_round_off_line_and_its_reversal_carry_the_mark_and_4991_marks_only_the_real_line_of_rows_that_were_already_there()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var f = await StayWithFractionAsync(w, 40);
        await PayAsync(w, f, f.Laundry + f.LaundryTax - 40);
        await CheckoutPaperAsync(w, f);
        await Svc(w).EnterAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpEnter), Req(f, f.Total - 40, -40), Ct);
        await Svc(w).RejectAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpReject), new RejectPaperInvoiceRequest(f.FolioId, "Typed from the wrong copy"), Ct);

        async Task MarkedAsync()
        {
            var lines = (await w.H.BillingQueries.GetFolioAsync(w.H.As(w.H.Owner), f.FolioId, Ct)).Lines;
            Assert.Equal([-40L, 40L], lines.Where(l => l.RoundOff).Select(l => l.AmountPaise));   // the line, then its reversal
            Assert.Equal(1L, await w.H.LongAsync("SELECT COUNT(*) FROM bill.charge_round_off;", Ct));   // only the original is marked
        }

        await MarkedAsync();

        // a database that had the line before 4991: the script marks it (and only it: not the reversal, not the room or laundry lines), and running it again changes nothing
        await w.H.ScalarAsync("DROP TABLE bill.charge_round_off;", Ct);
        for (var run = 0; run < 2; run++) await Run4991Async(w);
        await MarkedAsync();
    }

    [Fact]
    public async Task The_4991_back_fill_leaves_a_typed_service_charge_of_at_most_50_paise_with_the_same_first_words_unmarked()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, checkout: false, ct: Ct);
        await w.H.Billing.PostChargeAsync(w.H.As(w.H.Reception), Hotel.Key(), new PostChargeRequest(st.FolioId, $"{PaperInvoiceRules.RoundOffLabel} {No12}", 40), Ct);
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioId} AND kind = 'service' AND amount_paise = 40 AND label LIKE N'{PaperInvoiceRules.RoundOffLabel} %';", Ct));
        await w.H.ScalarAsync("DROP TABLE bill.charge_round_off;", Ct);
        await Run4991Async(w);
        Assert.Equal(0L, await w.H.LongAsync("SELECT COUNT(*) FROM bill.charge_round_off;", Ct));
    }

    private static async Task Run4991Async(InvoiceWorld w)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "database", "migrations"))) dir = dir.Parent;
        var text = await File.ReadAllTextAsync(Path.Combine(dir!.FullName, "database", "migrations", "4991_charge_round_off.sql"), Ct);
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(text, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline).Where(x => x.Trim().Length > 0))
            await w.H.ScalarAsync(batch, Ct);
    }
}

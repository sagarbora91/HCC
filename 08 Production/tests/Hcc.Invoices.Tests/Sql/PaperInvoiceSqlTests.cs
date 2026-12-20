using Hcc.Application.Commands;
using Hcc.Application.Invoices;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Invoices;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;

namespace Hcc.Invoices.Tests.Sql;

/// <summary>
/// PAP lanes 1-2 · paper bills re-entry on the real composition (design note 02 Planning/HCC_Paper_Bills_Reentry_Design_v1.md; DEC-326 / 327). The stay is the harness's departed stay: room 105, 22 → 24 Oct 2026,
/// two nights at Rs 2,000.00 net + 5 % GST = Rs 4,200.00 paid by UPI, checked out on 24 Oct. The paper invoice INV/2627/M0012 (prefix = the invoicePrefix default) of that stay, written by hand: one line "Room accommodation,
/// 2 nights", gross 420000, taxable 400000, CGST 10000, SGST 10000, round-off 0, total 420000 (Appendix A: Rs 2,100.00 = 2,000.00 + 50.00 + 50.00 per night). No variance. Fictional data.
/// </summary>
[Trait("Category", "Sql")]
public sealed class PaperInvoiceSqlTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string No12 = "INV/2627/M0012";

    private static readonly DateOnly D24 = new(2026, 10, 24);

    private static PaperLineRequest Room(long gross = 420_000, long taxable = 400_000, long cgst = 10_000, long sgst = 10_000) =>
        new("Room accommodation, 2 nights", "996311", 2, 500, gross, taxable, cgst, sgst);

    private static EnterPaperInvoiceRequest Req(long folio, string no = No12, DateOnly? date = null, long total = 420_000, long roundOff = 0, IReadOnlyList<PaperLineRequest>? lines = null,
        string? reason = null, PaperRecipientRequest? who = null) =>
        new(folio, no, date ?? D24, "14:05", "Original", who ?? new PaperRecipientRequest("B2C", "Meera Joshi (fictional)", null, null), lines ?? [Room()], roundOff, total, reason);

    private static PaperInvoiceService Svc(InvoiceWorld w) => w.H.Get<PaperInvoiceService>();

    private static Task<CommandResult<PaperInvoiceResult>> EnterAsync(InvoiceWorld w, int who, EnterPaperInvoiceRequest r) =>
        Svc(w).EnterAsync(w.H.Ctx(who, PaperInvoiceService.OpEnter), r, Ct);

    private static async Task<string> ReasonAsync(Func<Task> act)
    {
        var e = await Assert.ThrowsAsync<HccException>(act);
        return e.Details!["reason"].GetString()!;
    }

    private static Task<IReadOnlyList<string>> BlockingAsync(InvoiceWorld w) =>
        w.H.Closing.GetPreflightAsync(w.H.As(w.H.Owner), D24, Ct).ContinueWith(t => (IReadOnlyList<string>)t.Result.Checks.Where(c => c.Blocking).Select(c => c.Id).ToList(), Ct);

    [Fact]
    public async Task Reception_enters_Pending_then_a_Manager_confirms_the_invoice_carries_the_paper_figures_and_the_paper_date()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        var pending = (await EnterAsync(w, w.H.Reception, Req(st.FolioId))).Value;
        Assert.Equal(("Pending", No12, null), (pending.Outcome, pending.InvoiceNo, pending.InvoiceId));
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {st.FolioId};", Ct));
        // the enterer (and Reception at all) cannot confirm; the day cannot close with a Pending paper invoice
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => Svc(w).ConfirmAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpConfirm), new FolioPaperRequest(st.FolioId), Ct))).Code);
        Assert.Contains("paper", await BlockingAsync(w));
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => w.H.CloseAsync(ct: Ct));
        Assert.Contains("paper invoices confirmed", ex.Message, StringComparison.OrdinalIgnoreCase);
        var done = (await Svc(w).ConfirmAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpConfirm), new FolioPaperRequest(st.FolioId), Ct)).Value;
        Assert.Equal(("Confirmed", No12), (done.Outcome, done.InvoiceNo));
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {st.FolioId} AND doc_type = 'MAN' AND invoice_no = '{No12}' AND invoice_date = '2026-10-24' AND total_paise = 420000 AND round_off_paise = 0 AND taxable_paise = 400000 AND cgst_paise = 10000 AND sgst_paise = 10000;", Ct));
        Assert.Equal(0L, await w.H.LongAsync($"SELECT last_seq FROM ivc.series WHERE property_id = {w.H.PropertyId} AND fy_code = '2627' AND doc_type = 'MAN';", Ct)); // only the foreign-key anchor: HCC numbers nothing in the manual series
        Assert.Equal(12L, await w.H.LongAsync($"SELECT seq FROM ivc.invoice WHERE invoice_no = '{No12}';", Ct));
        Assert.DoesNotContain("paper", await BlockingAsync(w));
        // the invoice is returned for the folio (no system number is issued afterwards)
        var again = (await w.Invoices.IssueInvoiceAsync(w.H.Ctx(w.H.Owner, InvoiceService.OpIssue), new IssueInvoiceRequest("folio", st.FolioId), Ct)).Value;
        Assert.Equal((No12, false), (again.InvoiceNo, again.Created));
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.series WHERE doc_type = 'INV';", Ct));
    }

    [Fact]
    public async Task A_Manager_who_enters_confirms_in_the_same_step_and_a_slab_variance_beyond_the_band_waits_for_the_Owner()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        // CGST 100.50 / SGST 99.50 on paper (a 100-paise variance on each part), the same total
        var off = Req(st.FolioId, lines: [Room(cgst: 10_050, sgst: 9_950)]);
        Assert.Equal("PAPER_SLAB_VARIANCE", await ReasonAsync(() => EnterAsync(w, w.H.Manager, off)));
        var held = (await EnterAsync(w, w.H.Manager, off with { VarianceReason = "cashier split the tax unevenly" })).Value;
        Assert.Equal(("Pending", true), (held.Outcome, held.OverBand));
        Assert.Equal("PAPER_APPROVER", await ReasonAsync(() => Svc(w).ConfirmAsync(w.H.Ctx(w.H.Manager2, PaperInvoiceService.OpConfirm), new FolioPaperRequest(st.FolioId), Ct)));
        var done = (await Svc(w).ConfirmAsync(w.H.Ctx(w.H.Owner, PaperInvoiceService.OpConfirm), new FolioPaperRequest(st.FolioId), Ct)).Value;
        Assert.Equal("Confirmed", done.Outcome);
        var st2 = await w.DepartedStayAsync("106", ac006: false, ct: Ct);
        var inBand = (await EnterAsync(w, w.H.Manager, Req(st2.FolioId, "INV/2627/M0013"))).Value;
        Assert.Equal("Confirmed", inBand.Outcome); // inside the band: the Manager confirms at once
    }

    [Fact]
    public async Task Reject_frees_the_number_and_the_stay_needs_a_paper_invoice_never_a_system_number()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        await EnterAsync(w, w.H.Reception, Req(st.FolioId));
        Assert.Equal("PAPER_REASON", await ReasonAsync(() => Svc(w).RejectAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpReject), new RejectPaperInvoiceRequest(st.FolioId, "short"), Ct)));
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => Svc(w).RejectAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpReject), new RejectPaperInvoiceRequest(st.FolioId, "number misread from the carbon copy"), Ct))).Code);
        await Svc(w).RejectAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpReject), new RejectPaperInvoiceRequest(st.FolioId, "number misread from the carbon copy"), Ct);
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.paper_invoice WHERE folio_id = {st.FolioId} AND status = 'Needed' AND invoice_no IS NULL;", Ct));
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {st.FolioId};", Ct));
        Assert.Contains("paper", await BlockingAsync(w)); // still holds the day
        // the freed number can be used by another stay; the rejected stay takes a corrected entry
        var st2 = await w.DepartedStayAsync("106", ac006: false, ct: Ct);
        Assert.Equal("Confirmed", (await EnterAsync(w, w.H.Manager, Req(st2.FolioId))).Value.Outcome);
        Assert.Equal("Confirmed", (await EnterAsync(w, w.H.Manager, Req(st.FolioId, "INV/2627/M0014"))).Value.Outcome);
        Assert.Equal("PAPER_NOT_FOUND", await ReasonAsync(() => Svc(w).RejectAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpReject), new RejectPaperInvoiceRequest(st.FolioId, "number misread from the carbon copy"), Ct)));
    }

    [Fact]
    public async Task Checked_out_on_paper_without_a_number_holds_the_close_until_the_invoice_is_entered()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        await Svc(w).MarkNeededAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpNeeded), new FolioPaperRequest(st.FolioId), Ct);
        Assert.Contains("paper", await BlockingAsync(w));
        await Expect.Fails(HccErrorCode.DAY_CLOSED, () => EnterAsync(w, w.H.Reception, Req(st.FolioId, date: D24.AddDays(-1))));
        Assert.Equal("Confirmed", (await EnterAsync(w, w.H.Owner, Req(st.FolioId))).Value.Outcome);
        Assert.DoesNotContain("paper", await BlockingAsync(w));
    }

    [Fact]
    public async Task Number_rules_format_year_duplicate_cancelled_and_books()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var a = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        var b = await w.DepartedStayAsync("106", ac006: false, ct: Ct);
        foreach (var bad in new[] { "M0012", "INV/2627/0012", "INV/2627/M012", "HPE/2627/M0012", "INV/2627/M0000" })
            Assert.Equal("PAPER_NO_FORMAT", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(a.FolioId, bad))));
        Assert.Equal("PAPER_NO_FY", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(a.FolioId, "INV/2728/M0012"))));
        Assert.Equal("Confirmed", (await EnterAsync(w, w.H.Manager, Req(a.FolioId, " inv/2627/m0012 "))).Value.Outcome);
        Assert.Equal("PAPER_NO_DUPLICATE", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(b.FolioId))));
        // a cancelled number carries no invoice; a used one cannot be cancelled; only a Manager / Owner cancels
        await Svc(w).CancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpCancel), new CancelPaperNumberRequest("INV/2627/M0013", "form torn while writing", null), Ct);
        Assert.Equal("PAPER_NO_CANCELLED", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(b.FolioId, "INV/2627/M0013"))));
        Assert.Equal("PAPER_NO_DUPLICATE", await ReasonAsync(() => Svc(w).CancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpCancel), new CancelPaperNumberRequest(No12, "form torn while writing", null), Ct)));
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => Svc(w).CancelNumberAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpCancel), new CancelPaperNumberRequest("INV/2627/M0020", "form torn while writing", null), Ct))).Code);
        // books: once a book of the year exists the number must lie inside one; overlapping books are refused
        await Svc(w).RecordBookAsync(w.H.Ctx(w.H.Owner, PaperInvoiceService.OpBook), new RecordPaperBookRequest(1, 50, "night desk", null), Ct);
        Assert.Equal("PAPER_BOOK", await ReasonAsync(() => Svc(w).RecordBookAsync(w.H.Ctx(w.H.Owner, PaperInvoiceService.OpBook), new RecordPaperBookRequest(50, 100, null, null), Ct)));
        Assert.Equal("PAPER_BOOK", await ReasonAsync(() => Svc(w).RecordBookAsync(w.H.Ctx(w.H.Owner, PaperInvoiceService.OpBook), new RecordPaperBookRequest(9, 3, null, null), Ct)));
        Assert.Equal("PAPER_NO_RANGE", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(b.FolioId, "INV/2627/M0051"))));
        Assert.Equal("Confirmed", (await EnterAsync(w, w.H.Manager, Req(b.FolioId, "INV/2627/M0050"))).Value.Outcome);
    }

    [Fact]
    public async Task Date_total_and_figures_rules()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        Assert.Equal("PAPER_DATE_AHEAD", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(st.FolioId, date: D24.AddDays(1)))));
        var closed = await Expect.Fails(HccErrorCode.DAY_CLOSED, () => EnterAsync(w, w.H.Manager, Req(st.FolioId, date: D24.AddDays(-1))));
        Assert.Contains("closed", closed.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("PAPER_TOTAL_MISMATCH", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(st.FolioId, lines: [Room(gross: 419_998, taxable: 399_998)], total: 419_998))));
        Assert.Equal("PAPER_ARITH", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(st.FolioId, total: 420_001))));
        Assert.Equal("PAPER_ROUNDOFF", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(st.FolioId, lines: [Room(cgst: 9_994, sgst: 9_994)], roundOff: 12))));
        Assert.Equal("PAPER_LINES", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(st.FolioId, lines: []))));
        Assert.Equal("PAPER_GSTIN", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(st.FolioId, who: new PaperRecipientRequest("B2B", "Deccan Agro (fictional)", "27AAPFU0939F1ZX", null)))));
        Assert.Equal("PAPER_GSTIN", await ReasonAsync(() => EnterAsync(w, w.H.Manager, Req(st.FolioId, who: new PaperRecipientRequest("B2C", "Meera Joshi", "27AAPFU0939F1ZV", null)))));
        var ok = (await EnterAsync(w, w.H.Manager, Req(st.FolioId, who: new PaperRecipientRequest("B2B", "Deccan Agro (fictional)", "27AAPFU0939F1ZV", "Latur")))).Value;
        Assert.Equal("Confirmed", ok.Outcome);
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {st.FolioId} AND supply_type = 'B2B' AND buyer_gstin = '27AAPFU0939F1ZV';", Ct));
    }

    [Fact]
    public async Task Nothing_changes_for_ordinary_invoices_the_constraint_holds_for_every_row_and_a_bad_round_off_row_is_refused()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: true, ct: Ct);
        var inv = await w.IssueAsync(st.FolioId, ct: Ct);
        Assert.Equal(("INV/2627/0000001", true), (inv.InvoiceNo, inv.Created));
        Assert.Equal(0L, await w.H.LongAsync("SELECT COUNT(*) FROM ivc.invoice WHERE total_paise <> taxable_paise + cgst_paise + sgst_paise + igst_paise + round_off_paise;", Ct));
        Assert.Equal(0L, await w.H.LongAsync("SELECT COUNT(*) FROM ivc.invoice WHERE doc_type <> 'MAN' AND round_off_paise <> 0;", Ct));
        Assert.Equal(1L, await w.H.LongAsync("SELECT COUNT(*) FROM ivc.series WHERE doc_type = 'INV';", Ct));
        Assert.Equal(0L, await w.H.LongAsync("SELECT COUNT(*) FROM ivc.series WHERE doc_type = 'MAN';", Ct));
        // the constraint reads parts + round-off = total: an invoice whose round-off does not close the gap cannot be inserted (the old rule holds with round-off 0)
        Assert.Equal(1L, await w.H.LongAsync("SELECT COUNT(*) FROM sys.check_constraints WHERE name = 'CK_ivc_invoice_total' AND definition LIKE '%round_off_paise%';", Ct));
        Assert.Equal(1L, await w.H.LongAsync("SELECT COUNT(*) FROM sys.default_constraints WHERE name = 'DF_ivc_invoice_round_off';", Ct));
    }
}

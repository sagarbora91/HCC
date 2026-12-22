using System.Globalization;
using Hcc.Application.Billing;
using Hcc.Application.Invoices;
using Hcc.Application.Reporting.Rpt;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Invoices;
using Hcc.Domain.Errors;
using Hcc.Domain.Invoices;

namespace Hcc.Invoices.Tests.Sql;

/// <summary>
/// PAP lane 5 · the paper invoice in the books of the CA: the stored invoice carries the paper lines, GSTR-1 table 13 has the manual series row and reads the paper figures (DEC-327), the three paper reports, the COPY
/// re-print and the GST month lock on cancel / un-cancel (N4). Stay of room 105, 22 → 24 Oct 2026, folio Rs 4,200.00; the paper invoice HPE-style INV/2627/M0012 as in PaperInvoiceSqlTests but with a Rs 0.02 round-off:
/// taxable 399,998, CGST 10,000, SGST 10,000, round-off +2, total 420,000 (taxable difference -2 paise inside the 5-paise band). Fictional data.
/// </summary>
[Trait("Category", "Sql")]
public sealed class PaperReportsSqlTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string No12 = "INV/2627/M0012";

    private static readonly DateOnly D24 = new(2026, 10, 24);

    private static PaperInvoiceService Svc(InvoiceWorld w) => w.H.Get<PaperInvoiceService>();

    private static async Task<(long Folio, long InvoiceId)> ConfirmedAsync(InvoiceWorld w, string room = "105")
    {
        var st = await w.DepartedStayAsync(room, ac006: false, ct: Ct);
        await Svc(w).MarkNeededAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpNeeded), new FolioPaperRequest(st.FolioId), Ct);
        var lines = new List<PaperLineRequest> { new("Room accommodation, 2 nights", "996311", 2, 500, 420_000, 399_998, 10_000, 10_000) };
        var result = (await Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter),
            new EnterPaperInvoiceRequest(st.FolioId, No12, D24, "14:05", "Original", new PaperRecipientRequest("B2C", "Meera Joshi (fictional)", null, null), lines, 2, 420_000, null), Ct)).Value;
        Assert.Equal("Confirmed", result.Outcome);
        return (st.FolioId, result.InvoiceId!.Value);
    }

    private static async Task<ReportResult> RunAsync(InvoiceWorld w, string id, params (string Key, string Value)[] extra)
    {
        var selector = w.H.Get<IReportCatalogue>().Find(id)!;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in extra) values[k] = v;
        return await selector.SelectAsync(new Caller(w.H.PropertyId, w.H.Owner), new BoundParams(values, D24, D24), Ct);
    }

    [Fact]
    public async Task The_stored_invoice_carries_the_paper_lines_and_the_hotel_SAC_of_their_words()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var (_, invoiceId) = await ConfirmedAsync(w);
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice_line WHERE invoice_id = {invoiceId} AND line_no = 1 AND kind = 'paper' AND category = 'room' AND sac = '996311' AND taxable_paise = 399998 AND cgst_paise = 10000 AND sgst_paise = 10000;", Ct));
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE invoice_id = {invoiceId} AND doc_type = 'MAN' AND round_off_paise = 2 AND total_paise = 420000;", Ct));
        Assert.Equal(Hcc.Domain.Tax.GstCategory.Laundry, PaperInvoiceRules.CategoryOf("Laundry, 3 items"));
        Assert.Equal(Hcc.Domain.Tax.GstCategory.Food, PaperInvoiceRules.CategoryOf("Food (room service)"));
        Assert.Equal(Hcc.Domain.Tax.GstCategory.Room, PaperInvoiceRules.CategoryOf("Room accommodation, 2 nights"));
        Assert.Equal(Hcc.Domain.Tax.GstCategory.Other, PaperInvoiceRules.CategoryOf("Extra bed"));
        // fix round 3 S6: the typed SAC is the line's kind; a room line that names breakfast stays accommodation
        Assert.Equal(Hcc.Domain.Tax.GstCategory.Room, PaperInvoiceRules.CategoryOf("Room 105, 2 nights with breakfast (CP)", "996311"));
        Assert.Equal(Hcc.Domain.Tax.GstCategory.Food, PaperInvoiceRules.CategoryOf("Room 105, 2 nights with breakfast (CP)"));
        Assert.Equal(Hcc.Domain.Tax.GstCategory.Laundry, PaperInvoiceRules.CategoryOf("Laundry", "999715"));
    }

    [Fact]
    public async Task Gstr1_has_the_manual_series_row_with_the_paper_figures_and_counts_cancelled_numbers()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await ConfirmedAsync(w);
        var q = w.H.Get<InvoiceQueries>();
        var g = await q.Gstr1Async(w.H.PropertyId, w.H.Owner, D24, D24, Ct);
        var man = Assert.Single(g.Documents, d => d.DocType == "MAN");
        Assert.Equal((No12, No12, 1, 0), (man.First, man.Last, man.Count, man.Cancelled));
        Assert.DoesNotContain(g.Documents, d => d.DocType == "INV");
        var b2cs = Assert.Single(g.Rates, r => r.Section == "B2CS" && r.TaxBps == 500);
        Assert.Equal((399_998L, 10_000L, 10_000L), (b2cs.TaxablePaise, b2cs.CgstPaise, b2cs.SgstPaise));   // the paper's figures, not HCC's 400,000
        await Svc(w).CancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpCancel), new CancelPaperNumberRequest("INV/2627/M0013", "spoilt while writing, kept in the book", D24), Ct);
        // the number is counted on the day it was marked cancelled (the real day, IST), so the period runs to today
        var man2 = Assert.Single((await q.Gstr1Async(w.H.PropertyId, w.H.Owner, D24, DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5)), Ct)).Documents, d => d.DocType == "MAN");
        Assert.Equal((No12, "INV/2627/M0013", 2, 1), (man2.First, man2.Last, man2.Count, man2.Cancelled));               // total numbers = entered + cancelled, net issued = entered; first / last cover both (fix round 3 S2)
    }

    [Fact]
    public async Task The_three_paper_reports_and_the_register_show_the_paper_figures()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await ConfirmedAsync(w);
        var reg = await RunAsync(w, "rpt.tax.invoice-register", ("series", "MAN"));
        var row = reg.Rows.First(r => r.Kind == ReportRowKind.Row).Cells;
        Assert.Equal((No12, 2L, 420_000L), ((string)row["invoiceNo"]!, (long)row["roundOff"]!, (long)row["net"]!));
        Assert.Contains("14:05", (string)row["paper"]!, StringComparison.Ordinal);
        var paper = (await RunAsync(w, "rpt.tax.paper-register")).Rows.First(r => r.Kind == ReportRowKind.Row).Cells;
        Assert.Equal((No12, 399_998L, 10_000L, 2L, 420_000L, 420_000L, "Confirmed"), ((string)paper["no"]!, (long)paper["taxable"]!, (long)paper["cgst"]!, (long)paper["roundOff"]!, (long)paper["total"]!, (long)paper["hccTotal"]!, (string)paper["status"]!));
        var round = (await RunAsync(w, "rpt.tax.paper-rounding")).Rows.Single(r => r.Kind == ReportRowKind.Row).Cells;
        Assert.Equal((5.0, -2L, 0L, 0L, 2L), ((double)round["rate"]!, (long)round["diffTaxable"]!, (long)round["diffCgst"]!, (long)round["diffSgst"]!, (long)round["roundOff"]!));
        var docs = await RunAsync(w, "rpt.tax.documents-issued");
        Assert.Contains(docs.Rows, r => r.Cells.GetValueOrDefault("series") as string == "MAN");
    }

    [Fact]
    public async Task The_reentry_report_lists_the_outage_its_paper_and_its_gaps()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await w.SetBusinessDateAsync("2026-10-24", Ct);
        var re = w.H.Get<PaperReentryService>();
        await re.OpenAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpOpen), new OpenPaperOutageRequest(D24, "22:10", "Server stopped, screen frozen", No12, null, null), Ct);
        await ConfirmedAsync(w);
        var rows = (await RunAsync(w, "rpt.admin.paper-reentry")).Rows.Select(r => (string)r.Cells["type"]!).ToList();
        Assert.Equal(["Outage", "Invoice"], rows);
        Assert.Equal(HccErrorCode.VALIDATION, (await Assert.ThrowsAsync<HccException>(() => w.H.Get<IReportCatalogue>().Find("rpt.tax.paper-register")!.SelectAsync(new Caller(w.H.PropertyId, w.H.Owner), new BoundParams(new Dictionary<string, string>(), D24, D24.AddDays(400)), Ct))).Code);
    }

    [Fact]
    public async Task SRV1_B_the_reentry_log_and_CC03_list_the_entered_paper_shift_sheet_without_touching_the_totals()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await w.SetBusinessDateAsync("2026-10-24", Ct);
        var re = w.H.Get<PaperReentryService>();
        await re.OpenAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpOpen), new OpenPaperOutageRequest(D24, "22:10", "Server stopped, screen frozen", No12, null, null), Ct);
        await ConfirmedAsync(w);
        // an FO-10 sheet with a Rs 10 shortage: opening 5,000.00, nothing handed over, counted 4,990.00
        var shift = (await re.EnterShiftAsync(w.H.Ctx(w.H.Cashier, PaperReentryService.OpShift),
            new EnterPaperShiftRequest(D24, "Morning", "06:00", "14:00", "Desk cashier (fictional)", 500_000, 0, 499_000, [], null, "a Rs 10 note was missing at the count"), Ct)).Value;
        var rows = (await RunAsync(w, "rpt.admin.paper-reentry")).Rows;
        Assert.Equal(["Outage", "Invoice", "Shift"], rows.Select(r => (string)r.Cells["type"]!).ToList());
        var sh = rows[2].Cells;
        Assert.Equal(("PSH-" + shift.ShiftId, "Desk cashier (fictional) · Morning 06:00-14:00", 499_000L, "Entered, difference -10.00"), ((string)sh["no"]!, (string)sh["who"]!, Convert.ToInt64(sh["amount"], CultureInfo.InvariantCulture), (string)sh["status"]!));
        Assert.Equal(D24, (DateOnly)sh["date"]!);
        // the totals rule of the prototype: a shift is a row of the log, never part of the invoice figures
        Assert.Equal(420_000L, rows.Where(r => (string)r.Cells["type"]! == "Invoice").Sum(r => Convert.ToInt64(r.Cells["amount"], CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task The_reprint_is_a_COPY_with_the_paper_figures_and_the_round_off_never_Original()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var (_, invoiceId) = await ConfirmedAsync(w);
        var doc = await w.H.Get<InvoiceQueries>().RenderInvoiceAsync(w.H.PropertyId, w.H.Owner, invoiceId, "text", Ct);
        Assert.Contains("COPY of manual invoice INV/2627/M0012 issued on paper on 24 Oct 2026", doc.Content, StringComparison.Ordinal);
        Assert.Contains("Round-off", doc.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("Original", doc.Content, StringComparison.Ordinal);                 // the mark says "original held by the guest", never the word as a label of this printout
        Assert.Contains("₹3,999.98", doc.Content, StringComparison.Ordinal);                // the paper's taxable value
    }

    [Fact]
    public async Task S1_the_gstr1_view_carries_the_paper_tax_variance_and_the_gst_summary_names_it_as_its_own_line()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var st = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        await Svc(w).MarkNeededAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpNeeded), new FolioPaperRequest(st.FolioId), Ct);
        // paper GST 19,999 against HCC's 20,000: CGST +1, SGST -2, round-off +1 (inside the 5-paise band)
        var lines = new List<PaperLineRequest> { new("Room accommodation, 2 nights", "996311", 2, 500, 420_000, 400_000, 10_001, 9_998) };
        await Svc(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), new EnterPaperInvoiceRequest(st.FolioId, No12, D24, "14:05", "Original", new PaperRecipientRequest("B2C", "Meera Joshi (fictional)", null, null), lines, 1, 420_000, null), Ct);
        var g = await w.H.Get<InvoiceQueries>().Gstr1Async(w.H.PropertyId, w.H.Owner, D24, D24, Ct);
        Assert.Equal(-1L, g.PaperTaxVariancePaise);
        var projector = new Hcc.Infrastructure.SqlServer.Accounting.AccountingVoucherProjector(w.H.Platform.Connections, w.H.Platform.Outbox, new Hcc.Infrastructure.SqlServer.Accounting.StoredChargeGstReader(), TimeProvider.System);
        await projector.RunOnceAsync(ct: Ct);
        var summary = await w.H.Get<Hcc.Application.Accounting.GstSummaryQueries>().SummaryAsync(new Caller(w.H.PropertyId, w.H.Owner), "2026-10", Ct);
        Assert.Contains(summary.Ties.Differences, d => d.StartsWith("Paper invoices: the GST as written on the paper differs from HCC's by", StringComparison.Ordinal));
        Assert.DoesNotContain(summary.Ties.Differences, d => d.StartsWith("Books output GST", StringComparison.Ordinal));
        Assert.True(summary.Ties.Gstr1);
    }

    [Fact]
    public async Task M1_an_outage_with_a_leaf_torn_and_cancelled_before_it_opened_still_has_no_gaps()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await w.SetBusinessDateAsync("2026-10-24", Ct);
        await Svc(w).CancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpCancel), new CancelPaperNumberRequest("INV/2627/M0050", "torn last leaf of the book", D24), Ct);
        var re = w.H.Get<PaperReentryService>();
        await re.OpenAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpOpen), new OpenPaperOutageRequest(D24, "22:10", "Server stopped, screen frozen", No12, null, null), Ct);
        await ConfirmedAsync(w);
        var view = (await re.OutagesAsync(w.H.PropertyId, w.H.Owner, Ct)).Single();
        Assert.Empty(view.Gaps);
        Assert.DoesNotContain(view.Blockers, b => b.Contains("neither entered", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_deadline_is_24_hours_or_the_next_return_date_whichever_is_earlier_and_the_view_flags_it_red()
    {
        Assert.Equal(new DateTime(2026, 10, 25, 16, 0, 0), PaperReentryRules.DueAt(new DateOnly(2026, 10, 24), "16:00"));
        Assert.Equal(new DateTime(2026, 10, 12, 10, 0, 0), PaperReentryRules.DueAt(new DateOnly(2026, 10, 11), "10:00"));      // the return date counts from the month of the paper (October: 11 Nov), so 24 hours come first
        Assert.Equal(new DateTime(2026, 10, 13, 9, 0, 0), PaperReentryRules.DueAt(new DateOnly(2026, 10, 12), "09:00"));
        Assert.Equal(new DateTime(2026, 12, 11, 23, 59, 0), PaperReentryRules.DueAt(new DateOnly(2026, 12, 12), "09:00", new DateOnly(2026, 11, 28)));   // fix round 3 S3: bills of 28 Nov, restored 12 Dec: the November return was due on 11 Dec
        Assert.Equal(new DateTime(2027, 1, 1, 23, 0, 0), PaperReentryRules.DueAt(new DateOnly(2026, 12, 31), "23:00"));
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await w.SetBusinessDateAsync("2026-10-24", Ct);
        var re = w.H.Get<PaperReentryService>();
        await re.OpenAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpOpen), new OpenPaperOutageRequest(D24, "22:10", "Server stopped, screen frozen", null, null, null), Ct);
        var open = (await re.OutagesAsync(w.H.PropertyId, w.H.Owner, Ct)).Single();
        Assert.Equal((null, false), (open.DeadlineAt, open.Overdue));
        await re.RestoreAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpRestore), new RestorePaperOutageRequest(open.OutageId, D24, "16:00", null), Ct);
        var restored = (await re.OutagesAsync(w.H.PropertyId, w.H.Owner, Ct)).Single();
        Assert.Equal(("2026-10-25T16:00", true), (restored.DeadlineAt, restored.Overdue));    // the real clock is long past 25 Oct 2026
    }

    [Fact]
    public async Task N4_cancel_and_uncancel_of_a_paper_number_respect_the_month_lock_until_the_Owner_unlocks_it()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await w.SetBusinessDateAsync("2026-10-24", Ct);
        var cancel = new CancelPaperNumberRequest("INV/2627/M0013", "spoilt while writing, kept in the book", D24);
        await Svc(w).CancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpCancel), cancel, Ct);
        // a number is counted in the month of the day it was marked cancelled (the real day, IST): lock that day
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));
        await w.H.ScalarAsync($"INSERT acc.period_lock(property_id, business_date, voucher_count, debit_paise, credit_paise, locked_by, locked_utc) VALUES ({w.H.PropertyId}, '{today:yyyy-MM-dd}', 0, 0, 0, {w.H.Owner}, SYSUTCDATETIME());", Ct);
        var refused = await Assert.ThrowsAsync<HccException>(() => Svc(w).CancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpCancel), cancel with { No = "INV/2627/M0014" }, Ct));
        Assert.Equal("PAPER_MONTH_LOCKED", refused.Details!["reason"].GetString());
        var refused2 = await Assert.ThrowsAsync<HccException>(() => Svc(w).UncancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpUncancel), new UncancelPaperNumberRequest("INV/2627/M0013", "cancelled by mistake, the form is fine"), Ct));
        Assert.Equal("PAPER_MONTH_LOCKED", refused2.Details!["reason"].GetString());
        await w.H.ScalarAsync($"UPDATE acc.period_lock SET unlocked_by = {w.H.Owner}, unlocked_utc = SYSUTCDATETIME(), unlock_reason = 'Owner unlock' WHERE property_id = {w.H.PropertyId};", Ct);
        await Svc(w).UncancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpUncancel), new UncancelPaperNumberRequest("INV/2627/M0013", "cancelled by mistake, the form is fine"), Ct);
    }
}

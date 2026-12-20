using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Invoices;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Stays;
using Hcc.Domain.Errors;
using Hcc.Infrastructure.SqlServer.Connection;
using Microsoft.Data.SqlClient;

namespace Hcc.Invoices.Tests.Sql;

/// <summary>
/// PAP lanes 3-4 on the real composition (design note sections 2.7, 2.9; DEC-326 / 327). In-house stay of room 105, 22 → 24 Oct 2026, two nights at Rs 2,000.00 net + 5 % = Rs 4,200.00, nothing paid yet; HCC's business date is
/// the first outage day (24 Oct, Case A). Paper: advance R-0021 Rs 2,000.00 UPI, balance R-0034 Rs 2,200.00 cash, paper invoice INV/2627/M0012 Rs 4,200.00; paper shift Morning: opening Rs 5,000.00, cash in 2,200.00,
/// handed to the owner 2,200.00, counted 5,000.00; FO-23 of 24 Oct: 1 invoice Rs 4,200.00, collections Rs 4,200.00. Fictional data.
/// </summary>
[Trait("Category", "Sql")]
public sealed class PaperReentrySqlTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string No12 = "INV/2627/M0012";

    private static readonly DateOnly D24 = new(2026, 10, 24);

    private static PaperReentryService Re(InvoiceWorld w) => w.H.Get<PaperReentryService>();

    private static PaperInvoiceService Inv(InvoiceWorld w) => w.H.Get<PaperInvoiceService>();

    private static async Task<string> ReasonAsync(Func<Task> act) => (await Assert.ThrowsAsync<HccException>(act)).Details!["reason"].GetString()!;

    private static async Task<(long StayId, long FolioId)> InHouseAsync(InvoiceWorld w, string room)
    {
        await w.SetBusinessDateAsync("2026-10-22", Ct);
        var (_, stayId, folioId) = await w.H.SeedInHouseAsync(room, "2026-10-22", "2026-10-24", ct: Ct);
        await w.H.Billing.PostRoomNightAsync(w.H.As(w.H.Owner), Hotel.Key(), new PostRoomNightRequest(stayId, new DateOnly(2026, 10, 22)), Ct);
        await w.SetBusinessDateAsync("2026-10-23", Ct);
        await w.H.Billing.PostRoomNightAsync(w.H.As(w.H.Owner), Hotel.Key(), new PostRoomNightRequest(stayId, new DateOnly(2026, 10, 23)), Ct);
        await w.SetBusinessDateAsync("2026-10-24", Ct);
        return (stayId, folioId);
    }

    private static Task<CommandResult<PaperOutageResult>> OpenAsync(InvoiceWorld w, int who = 0) =>
        Re(w).OpenAsync(w.H.Ctx(who == 0 ? w.H.Manager : who, PaperReentryService.OpOpen), new OpenPaperOutageRequest(D24, "22:10", "Server stopped, screen frozen", No12, "R-0021", "G-0107"), Ct);

    private static Task<CommandResult<PaperReceiptResult>> ReceiptAsync(InvoiceWorld w, long folio, string no, long amount, string tender, string? reference = null, DateOnly? date = null, int who = 0) =>
        Re(w).RecordReceiptAsync(w.H.Ctx(who == 0 ? w.H.Reception : who, PaperReentryService.OpReceipt), new RecordPaperReceiptRequest(folio, no, date ?? D24, amount, tender, reference, "payment"), Ct);

    private static EnterPaperInvoiceRequest Paper(long folio, string no = No12) => new(folio, no, D24, "14:05", "Original", new PaperRecipientRequest("B2C", "Meera Joshi (fictional)", null, null),
        [new PaperLineRequest("Room accommodation, 2 nights", "996311", 2, 500, 420_000, 400_000, 10_000, 10_000)], 0, 420_000, null);

    private static Task<CommandResult<PaperShiftResult>> ShiftAsync(InvoiceWorld w, string name = "Morning", IReadOnlyList<string>? nos = null, long counted = 500_000, long handover = 220_000, string? why = null, int who = 0) =>
        Re(w).EnterShiftAsync(w.H.Ctx(who == 0 ? w.H.Cashier : who, PaperReentryService.OpShift),
            new EnterPaperShiftRequest(D24, name, "06:00", "14:00", "Desk cashier (fictional)", 500_000, handover, counted, nos ?? ["R-0034"], null, why), Ct);

    /// <summary>The golden outage day, entered up to the restoration (not closed): returns the stay's folio.</summary>
    private static async Task<long> GoldenAsync(InvoiceWorld w)
    {
        var (stay, folio) = await InHouseAsync(w, "105");
        await OpenAsync(w);
        await ReceiptAsync(w, folio, "R-0021", 200_000, "UPI", "UPI-REF-77");
        await ReceiptAsync(w, folio, "R-0034", 220_000, "Cash");
        var version = await w.H.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {stay}", Ct);
        await w.H.Stays.CheckoutStayAsync(w.H.Ctx(w.H.Reception, "CheckoutStay"), new CheckoutStayRequest(stay, version, PaperBill: true), Ct);
        await Inv(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Paper(folio), Ct);
        await ShiftAsync(w);
        var o = (await Re(w).OutagesAsync(w.H.PropertyId, w.H.Owner, Ct)).Single();
        await Re(w).RecordDayAsync(w.H.Ctx(w.H.Reception, PaperReentryService.OpDay), new RecordPaperOutageDayRequest(o.OutageId, D24, 1, 420_000, 420_000), Ct);
        await Re(w).RestoreAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpRestore), new RestorePaperOutageRequest(o.OutageId, D24, "16:00", "service restarted"), Ct);
        return folio;
    }

    [Fact]
    public async Task Golden_day_receipts_shift_log_blockers_close_and_countersign()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var folio = await GoldenAsync(w);
        // paper cash never reaches a till: no cash movement, no shift, and the folio is settled by the two receipts
        Assert.Equal(0L, await w.H.LongAsync("SELECT COUNT(*) FROM pay.cash_movement;", Ct));
        Assert.Equal(2L, await w.H.LongAsync($"SELECT COUNT(*) FROM pay.receipt r JOIN ivc.paper_receipt p ON p.receipt_id = r.receipt_id WHERE r.folio_id = {folio} AND r.till_id IS NULL AND r.shift_id IS NULL AND r.business_date = '2026-10-24';", Ct));
        Assert.Equal((500_000L, 0L), (await w.H.LongAsync("SELECT expected_paise FROM ivc.paper_shift;", Ct), await w.H.LongAsync("SELECT difference_paise FROM ivc.paper_shift;", Ct)));
        var o = (await Re(w).OutagesAsync(w.H.PropertyId, w.H.Owner, Ct)).Single();
        Assert.Equal(("Restored", 1, No12, "R-0021"), (o.Status, o.Serial, o.FirstInvoiceNo, o.FirstReceiptNo));
        Assert.Empty(o.Gaps);
        Assert.Empty(o.Blockers);
        Assert.Single(o.Days);
        // read side for the production screens (audit N2)
        var stay = Assert.Single(await Re(w).StaysAsync(w.H.PropertyId, w.H.Owner, Ct));
        Assert.Equal(("Confirmed", No12, 420_000L), (stay.Status, stay.InvoiceNo, stay.TotalPaise));
        // a Manager closes, the Owner countersigns
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => Re(w).CloseAsync(w.H.Ctx(w.H.Reception, PaperReentryService.OpClose), new ClosePaperOutageRequest(o.OutageId, null), Ct))).Code);
        await Re(w).CloseAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpClose), new ClosePaperOutageRequest(o.OutageId, null), Ct);
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.paper_outage WHERE outage_id = {o.OutageId} AND status = 'Closed' AND countersigned_by IS NOT NULL;", Ct));
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => Re(w).CountersignAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpCountersign), new CountersignPaperOutageRequest(o.OutageId), Ct))).Code);
        await Re(w).CountersignAsync(w.H.Ctx(w.H.Owner, PaperReentryService.OpCountersign), new CountersignPaperOutageRequest(o.OutageId), Ct);
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.paper_outage WHERE outage_id = {o.OutageId} AND countersigned_by IS NOT NULL;", Ct));
        // a closed outage takes no more paper documents (design 4.2 PAPER_NOT_OUTAGE)
        var b = await InHouseAsync(w, "106");
        Assert.Equal("PAPER_NOT_OUTAGE", await ReasonAsync(() => ReceiptAsync(w, b.FolioId, "R-0050", 1_000, "UPI", "UPI-REF-1")));
    }

    [Fact]
    public async Task Receipt_rules_number_duplicate_method_reference_stay_and_date()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var (_, folio) = await InHouseAsync(w, "105");
        var ok = (await ReceiptAsync(w, folio, "r-0021", 200_000, "UPI", "UPI-REF-77")).Value;
        Assert.Equal(("R-0021", 200_000L), (ok.No, ok.AmountPaise));
        Assert.Equal("PAPER_RECEIPT_DUP", await ReasonAsync(() => ReceiptAsync(w, folio, "R-0021", 1_000, "UPI", "UPI-REF-78")));
        foreach (var bad in new[] { "", "0021", "R-21", "RC-0021", "R-1234567" })
            Assert.Equal("PAPER_RECEIPT_NO", await ReasonAsync(() => ReceiptAsync(w, folio, bad, 1_000, "UPI", "UPI-REF-79")));
        await Assert.ThrowsAsync<HccException>(() => ReceiptAsync(w, folio, "R-0022", 1_000, "UPI")); // a UPI receipt needs its reference
        Assert.Equal("PAPER_DATE_AHEAD", await ReasonAsync(() => ReceiptAsync(w, folio, "R-0022", 1_000, "UPI", "UPI-REF-80", D24.AddDays(1))));
        await Assert.ThrowsAsync<HccException>(() => ReceiptAsync(w, folio, "R-0022", 1_000, "UPI", "UPI-REF-80", D24.AddDays(-1))); // an earlier closed day
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => ReceiptAsync(w, folio, "R-0022", 1_000, "UPI", "UPI-REF-80", who: w.H.Accountant))).Code);
        // a departed stay takes no paper receipt
        var done = await w.DepartedStayAsync("106", ac006: false, ct: Ct);
        Assert.Equal("PAPER_RECEIPT_STAY", await ReasonAsync(() => ReceiptAsync(w, done.FolioId, "R-0023", 1_000, "UPI", "UPI-REF-81")));
    }

    [Fact]
    public async Task Shift_rules_difference_reason_owner_limit_one_shift_per_receipt_cash_only()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var (_, folio) = await InHouseAsync(w, "105");
        await ReceiptAsync(w, folio, "R-0034", 220_000, "Cash");
        await ReceiptAsync(w, folio, "R-0021", 200_000, "UPI", "UPI-REF-77");
        Assert.Equal("PAPER_SHIFT_DIFF", await ReasonAsync(() => ShiftAsync(w, counted: 499_000)));
        Assert.Equal("PAPER_SHIFT_DIFF", await ReasonAsync(() => ShiftAsync(w, counted: 400_000, why: "a big shortage, counted twice", who: w.H.Manager)));
        Assert.Equal(-100_000L, (await ShiftAsync(w, counted: 400_000, why: "a big shortage, counted twice", who: w.H.Owner)).Value.DifferencePaise);
        Assert.Equal("PAPER_SHIFT", await ReasonAsync(() => ShiftAsync(w, "Evening", ["R-0034"])));   // already on the morning shift
        Assert.Equal("PAPER_SHIFT", await ReasonAsync(() => ShiftAsync(w, "Morning")));                // the shift is entered once
        Assert.Equal("PAPER_SHIFT", await ReasonAsync(() => ShiftAsync(w, "Night", ["R-0021"])));      // a UPI receipt is not cash
        Assert.Equal("PAPER_SHIFT", await ReasonAsync(() => ShiftAsync(w, "Night", ["R-9999"])));
        Assert.Equal(1L, await w.H.LongAsync("SELECT COUNT(*) FROM ivc.paper_shift_receipt;", Ct));
    }

    [Fact]
    public async Task Close_blockers_gap_open_invoice_cash_on_no_shift_and_the_FO23_day_each_say_which()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var (stay, folio) = await InHouseAsync(w, "105");
        await OpenAsync(w);
        await ReceiptAsync(w, folio, "R-0021", 200_000, "UPI", "UPI-REF-77");
        await ReceiptAsync(w, folio, "R-0034", 220_000, "Cash");
        var version = await w.H.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {stay}", Ct);
        await w.H.Stays.CheckoutStayAsync(w.H.Ctx(w.H.Reception, "CheckoutStay"), new CheckoutStayRequest(stay, version, PaperBill: true), Ct);
        await Inv(w).EnterAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpEnter), Paper(folio, "INV/2627/M0015"), Ct); // Pending; M0012 - M0014 never used
        var o0 = (await Re(w).OutagesAsync(w.H.PropertyId, w.H.Owner, Ct)).Single();
        await Re(w).RestoreAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpRestore), new RestorePaperOutageRequest(o0.OutageId, D24, null, null), Ct);
        var o = (await Re(w).OutagesAsync(w.H.PropertyId, w.H.Owner, Ct)).Single();
        Assert.Equal(["INV/2627/M0012", "INV/2627/M0013", "INV/2627/M0014"], o.Gaps);
        var text = string.Join(" | ", o.Blockers);
        foreach (var part in new[] { "waits for confirmation", "M0012 is neither", "M0014 is neither", "R-0034 is on no paper shift", "(FO-23) of 2026-10-24" }) Assert.Contains(part, text, StringComparison.Ordinal);
        Assert.Equal("PAPER_OUTAGE_OPEN_ITEMS", await ReasonAsync(() => Re(w).CloseAsync(w.H.Ctx(w.H.Owner, PaperReentryService.OpClose), new ClosePaperOutageRequest(o.OutageId, "close it anyway please"), Ct)));
        // clear them one by one
        await Inv(w).ConfirmAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpConfirm), new FolioPaperRequest(folio), Ct);
        foreach (var n in new[] { "12", "13", "14" })
            await Inv(w).CancelNumberAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpCancel), new CancelPaperNumberRequest("INV/2627/M00" + n, "forms spoilt while writing, kept", null), Ct);
        await ShiftAsync(w);
        // the FO-23 figures differ from HCC: only the Owner closes, with a reason
        await Re(w).RecordDayAsync(w.H.Ctx(w.H.Reception, PaperReentryService.OpDay), new RecordPaperOutageDayRequest(o.OutageId, D24, 1, 419_000, 420_000), Ct);
        Assert.Equal("PAPER_OUTAGE_OPEN_ITEMS", await ReasonAsync(() => Re(w).CloseAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpClose), new ClosePaperOutageRequest(o.OutageId, null), Ct)));
        Assert.Equal("PAPER_REASON", await ReasonAsync(() => Re(w).CloseAsync(w.H.Ctx(w.H.Owner, PaperReentryService.OpClose), new ClosePaperOutageRequest(o.OutageId, null), Ct)));
        await Re(w).CloseAsync(w.H.Ctx(w.H.Owner, PaperReentryService.OpClose), new ClosePaperOutageRequest(o.OutageId, "the paper summary was added up wrongly"), Ct);
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.paper_outage WHERE outage_id = {o.OutageId} AND status = 'Closed' AND close_reason IS NOT NULL AND countersigned_by IS NOT NULL;", Ct));
    }

    [Fact]
    public async Task One_outage_at_a_time_and_the_first_numbers_are_checked()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        await w.SetBusinessDateAsync("2026-10-24", Ct);
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => OpenAsync(w, w.H.Reception))).Code);
        Assert.Equal("PAPER_NO_FORMAT", await ReasonAsync(() => Re(w).OpenAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpOpen), new OpenPaperOutageRequest(D24, null, "Server stopped", "M0012", null, null), Ct)));
        Assert.Equal("PAPER_RECEIPT_NO", await ReasonAsync(() => Re(w).OpenAsync(w.H.Ctx(w.H.Manager, PaperReentryService.OpOpen), new OpenPaperOutageRequest(D24, null, "Server stopped", null, "21", null), Ct)));
        await OpenAsync(w);
        Assert.Equal("PAPER_OUTAGE_STATUS", await ReasonAsync(() => OpenAsync(w)));
    }

    [Fact]
    public async Task N1_release_issues_the_system_invoice_in_the_same_step_and_a_paper_stay_with_a_bill_correction_request_is_refused()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var a = await w.DepartedStayAsync("105", ac006: false, ct: Ct);
        await Inv(w).MarkNeededAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpNeeded), new FolioPaperRequest(a.FolioId), Ct);
        var released = (await Inv(w).ReleaseStayAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpRelease), new ReleasePaperStayRequest(a.FolioId, "not a paper bill, ordinary invoice"), Ct)).Value;
        Assert.Equal(("Released", "INV/2627/0000001"), (released.Outcome, released.InvoiceNo));
        Assert.Equal(1L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {a.FolioId} AND invoice_no = 'INV/2627/0000001';", Ct));
        Assert.Equal(0L, await w.H.LongAsync($"SELECT COUNT(*) FROM ivc.paper_invoice WHERE folio_id = {a.FolioId};", Ct));
        // a confirmed paper invoice cannot be corrected through a bill correction (PAPER_CN_V1)
        var b = await w.DepartedStayAsync("106", ac006: false, ct: Ct);
        await Inv(w).MarkNeededAsync(w.H.Ctx(w.H.Reception, PaperInvoiceService.OpNeeded), new FolioPaperRequest(b.FolioId), Ct);
        await Inv(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Paper(b.FolioId), Ct);
        Assert.Equal("PAPER_CN_V1", await ReasonAsync(() => w.H.Get<BillCorrectionService>().RequestAsync(w.H.Ctx(w.H.Reception, BillCorrectionService.OpRequest),
            new(No12, [new BillChangeIn("room-rate", Night: new DateOnly(2026, 10, 23), NewRatePaise: 150000)], "Agreed corporate rate"), Ct)));
    }

    [Fact]
    public async Task N3_two_entries_of_one_number_really_overlap_both_wait_on_the_number_lock_then_one_wins_and_one_gets_PAPER_NO_DUPLICATE()
    {
        await using var w = await InvoiceWorld.CreateAsync(ct: Ct);
        var (sa, fa) = await InHouseAsync(w, "105");
        var (sb, fb) = await InHouseAsync(w, "106");
        foreach (var (stay, folio) in new[] { (sa, fa), (sb, fb) })
        {
            await w.H.Billing.RecordReceiptAsync(w.H.As(w.H.Owner), Hotel.Key(), new RecordReceiptRequest(folio, "payment", "UPI", 420_000, "UPI-REF-9", null), Ct);
            var version = await w.H.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {stay}", Ct);
            await w.H.Stays.CheckoutStayAsync(w.H.Ctx(w.H.Reception, "CheckoutStay"), new CheckoutStayRequest(stay, version, PaperBill: true), Ct);
        }

        // a separate connection holds the number's application lock, so both entries must queue behind it (this is the overlap: neither can finish before the lock is released)
        var connections = w.H.Platform.Connections;
        await using var conn = await connections.OpenAsync(Ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(Ct);
        await using (var cmd = new SqlCommand("DECLARE @r INT; EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0; SELECT @r;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@res", $"paper-no:{w.H.PropertyId}:{No12}");
            Assert.True(Convert.ToInt32(await cmd.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture) >= 0);
        }

        var t1 = Task.Run(() => Inv(w).EnterAsync(w.H.Ctx(w.H.Manager, PaperInvoiceService.OpEnter), Paper(fa), Ct), Ct);
        var t2 = Task.Run(() => Inv(w).EnterAsync(w.H.Ctx(w.H.Manager2, PaperInvoiceService.OpEnter), Paper(fb), Ct), Ct);
        await Task.Delay(1500, Ct);
        Assert.False(t1.IsCompleted);
        Assert.False(t2.IsCompleted);
        await tx.CommitAsync(Ct);
        var results = new List<string>();
        foreach (var t in new[] { t1, t2 })
            try { await t; results.Add("ok"); }
            catch (HccException e) { results.Add(e.Details?["reason"].GetString() ?? e.Code.ToString()); }
        Assert.Single(results, r => r == "ok");
        Assert.Single(results, r => r == "PAPER_NO_DUPLICATE");
    }
}

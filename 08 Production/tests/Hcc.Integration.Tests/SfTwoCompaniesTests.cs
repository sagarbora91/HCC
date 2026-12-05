using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF2B-TWOCO] SFQ-14 (owner 2 Dec 2026): two different companies may each pay a part of one stay, on SQL Server through the real HTTP stack (migration 4957: one live
/// folio per company per stay). Prototype twin: <c>03 Prototype/tests/stream-sf2b-twoco.mjs</c>. The stay: room 201, three nights of 3,000 + 5 % (folio B, Deccan Agro),
/// room-service food 1,200 + 5 % (folio C, Marathwada Steels), the guest's own laundry 500 + 18 % (folio A, B2C) = 11,300 like the single-company golden. Fictional data;
/// GSTINs 27AAPFU0939F1ZV and 27AABCM4521K1ZI (both pass the GSTIN check character).
/// </summary>
[Trait("Category", "Sql")]
public sealed class SfTwoCompaniesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string GstinX = "27AAPFU0939F1ZV", GstinY = "27AABCM4521K1ZI", NameX = "Deccan Agro Ltd (fictional)", NameY = "Marathwada Steels Ltd (fictional)";

    private sealed record Two(long ReservationId, CheckInResult Stay, long FolioA, long FolioB, long FolioC, long CompanyX, long CompanyY);

    private static async Task<(long ReservationId, CheckInResult Stay)> BookAsync(HccServer s, EndToEndTests.Staff staff)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var guest = "Two Company Guest (fictional)";
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guest, "9800000401"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guest, "9800000401", Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1401")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        return (booking.ReservationId, await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct));
    }

    /// <summary>Checked-in stay with company folios B (X pays the room) and C (Y pays the extras); nothing posted yet.</summary>
    private static async Task<Two> OpenTwoAsync(HccServer s, EndToEndTests.Staff staff, long limitX = 50_000_000, long limitY = 50_000_000)
    {
        var (rid, stay) = await BookAsync(s, staff);
        var x = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, NameX, GstinX, City: "Latur", CreditLimitPaise: limitX), Ct);
        var y = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, NameY, GstinY, City: "Latur", CreditLimitPaise: limitY), Ct);
        var b = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(rid, "company", x.CompanyId, null, null, null, ["room"], "Deccan pays the room"), Ct);
        var c = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(rid, "company", y.CompanyId, null, null, null, ["extras"], "Marathwada pays the extras"), Ct);
        return new Two(rid, stay, stay.FolioId, b.FolioId, c.FolioId, x.CompanyId, y.CompanyId);
    }

    /// <summary>The golden postings: advance 100 UPI on A, laundry on A (explicit), food routed to C, three nights routed to B.</summary>
    private static async Task PostGoldenAsync(HccServer s, EndToEndTests.Staff staff, Two r)
    {
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(r.FolioA, "payment", "UPI", 10_000, "UPI-TWOCO-1", null), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(r.FolioA, "Laundry", 50_000, "laundry", ExplicitFolio: true), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(r.FolioA, "Room service food", 120_000, "food"), Ct); // routed: extras → C
        for (var d = new DateOnly(2026, 10, 24); d < new DateOnly(2026, 10, 27); d = d.AddDays(1))
        {
            await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(r.Stay.StayId, d), Ct);
            await EndToEndTests.CloseDayAsync(s, staff.Owner, d);
        }
    }

    private static async Task<AdjustmentResult> RequestCreditAsync(EndToEndTests.Staff staff, long folioId, string who)
    {
        var fv = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{folioId}", Ct);
        return await Wire.CommandAsync<AdjustmentResult>(staff.Reception, "RequestAdjustment", new RequestAdjustmentRequest("credit", folioId, null, fv.Totals.BalancePaise, "Bill to " + who, fv.Version), Ct);
    }

    private static async Task<long> NetBalanceAsync(EndToEndTests.Staff staff, long folioId) => (await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{folioId}", Ct)).Totals.BalancePaise;

    private static async Task<string> NoOfAsync(HccServer s, long folio) => (string)(await s.ScalarAsync($"SELECT invoice_no FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {folio} AND revision = (SELECT MAX(revision) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {folio})", Ct))!;

    private static int SeqOf(string no) => int.Parse(no[(no.LastIndexOf('/') + 1)..], CultureInfo.InvariantCulture);

    /// <summary>Folio A paid in cash through a till, both company credits requested and approved; returns the two approval ids (B, C).</summary>
    private static async Task<(long B, long C)> SettleToCheckoutAsync(HccServer s, EndToEndTests.Staff staff, Two r)
    {
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500_000), Ct);
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(r.FolioA, "payment", "Cash", 49_000, null, till.TillId), Ct);
        var rb = await RequestCreditAsync(staff, r.FolioB, "Deccan Agro (fictional)");
        var rc = await RequestCreditAsync(staff, r.FolioC, "Marathwada Steels (fictional)");
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(rb.ApprovalId!.Value, true, "Company account", rb.ApprovalVersion!), Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(rc.ApprovalId!.Value, true, "Company account", rc.ApprovalVersion!), Ct);
        return (rb.ApprovalId.Value, rc.ApprovalId.Value);
    }

    [Fact]
    public async Task SF2B_TWOCO_golden_two_B2B_invoices_with_two_GSTINs_then_the_guest_invoice_sum_11300_receivable_per_company()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff);
        await PostGoldenAsync(s, staff, r);
        Assert.Equal(945_000L, await NetBalanceAsync(staff, r.FolioB));
        Assert.Equal(126_000L, await NetBalanceAsync(staff, r.FolioC));
        Assert.Equal(49_000L, await NetBalanceAsync(staff, r.FolioA));
        var (ab, ac) = await SettleToCheckoutAsync(s, staff, r);
        var co = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion, CreditApprovalIds: [ab, ac]), Ct);

        // DEC-294 order: company folios in letter order among themselves (B, C), then the guest folio A; consecutive numbers
        var (noA, noB, noC) = (await NoOfAsync(s, r.FolioA), await NoOfAsync(s, r.FolioB), await NoOfAsync(s, r.FolioC));
        Assert.Equal(new[] { noB, noC, noA }, co.InvoiceNos);
        Assert.Equal((SeqOf(noB) + 1, SeqOf(noC) + 1), (SeqOf(noC), SeqOf(noA)));
        Assert.Equal(3, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
        // each company invoice is B2B with its OWN name and GSTIN; the guest invoice is B2C
        async Task<object?> Col(string c, long f) => await s.ScalarAsync($"SELECT {c} FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {f}", Ct);
        Assert.Equal(("B2B", NameX, GstinX), ((string)(await Col("supply_type", r.FolioB))!, (string)(await Col("buyer_name", r.FolioB))!, (string)(await Col("buyer_gstin", r.FolioB))!));
        Assert.Equal(("B2B", NameY, GstinY), ((string)(await Col("supply_type", r.FolioC))!, (string)(await Col("buyer_name", r.FolioC))!, (string)(await Col("buyer_gstin", r.FolioC))!));
        Assert.Equal("B2C", (string)(await Col("supply_type", r.FolioA))!);
        Assert.NotEqual(GstinX, GstinY);
        // figures per folio and Σ = the single-company golden stay (11,300.00) to the paisa: taxable 10,700 (9,000 + 1,200 + 500), CGST 300, SGST 300
        long Sum(string c) => Convert.ToInt64(s.ScalarAsync($"SELECT SUM({c}) FROM ivc.invoice", Ct).GetAwaiter().GetResult(), CultureInfo.InvariantCulture);
        Assert.Equal((1_070_000L, 30_000L, 30_000L, 1_130_000L), (Sum("taxable_paise"), Sum("cgst_paise"), Sum("sgst_paise"), Sum("total_paise")));
        Assert.Equal((900_000L, 120_000L, 50_000L), (Convert.ToInt64(await Col("taxable_paise", r.FolioB), CultureInfo.InvariantCulture), Convert.ToInt64(await Col("taxable_paise", r.FolioC), CultureInfo.InvariantCulture),
            Convert.ToInt64(await Col("taxable_paise", r.FolioA), CultureInfo.InvariantCulture)));
        // receivable: each company-credit receipt names ITS folio's company (1110/<company>), never the booking's or the other company's
        long Credit(long company) => Convert.ToInt64(s.ScalarAsync($"SELECT ISNULL(SUM(amount_paise), 0) FROM pay.receipt WHERE kind = 'company-credit' AND company_id = {company}", Ct).GetAwaiter().GetResult(), CultureInfo.InvariantCulture);
        Assert.Equal((945_000L, 126_000L), (Credit(r.CompanyX), Credit(r.CompanyY)));
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM pay.receipt WHERE kind = 'company-credit' AND company_id IS NOT NULL", Ct));
    }

    [Fact]
    public async Task SF2B_TWOCO_the_same_company_twice_is_refused_SF_COMPANY_TWICE_and_the_database_index_agrees()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff);
        var twice = await Wire.CommandFailsAsync(staff.Owner, "OpenFolio", new OpenFolioRequest(r.ReservationId, "company", r.CompanyY, null, null, null, [], null), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("SF_COMPANY_TWICE", twice.Details!["reason"].GetString());
        Assert.Equal($"{NameY} already pays folio C of this stay. A company holds one folio per stay.", twice.Message);
        // the filtered unique index (migration 4957) refuses a second live folio of the same company even around the application
        var dup = await Assert.ThrowsAnyAsync<Exception>(() => s.ScalarAsync($"INSERT bill.folio(reservation_id, folio_seq, payer_kind, payer_company_id, payer_name) VALUES ({r.ReservationId}, 4, 'company', {r.CompanyX}, N'dup'); SELECT 1", Ct));
        Assert.Contains("UX_folio_one_per_company", dup.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM sys.indexes WHERE name = N'UX_folio_one_company' AND object_id = OBJECT_ID(N'bill.folio')", Ct)); // the old one-per-stay index is gone
        // a retired company is refused with its own typed reason
        var z = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Retired Co (fictional)", "29AAKCM7788P1Z4", City: "Latur", CreditLimitPaise: 1_000_000), Ct);
        await Wire.CommandAsync<object>(staff.Owner, "SetCompanyActive", new { companyId = z.CompanyId, active = false }, Ct);
        var retired = await Wire.CommandFailsAsync(staff.Owner, "OpenFolio", new OpenFolioRequest(r.ReservationId, "company", z.CompanyId, null, null, null, [], null), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("SF_COMPANY_INACTIVE", retired.Details!["reason"].GetString());
        // a removed company folio frees the company: one LIVE folio per company (the removed letter C is not reused)
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "RemoveFolio", new RemoveFolioRequest(r.ReservationId, 3), Ct);
        var again = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(r.ReservationId, "company", r.CompanyY, null, null, null, ["extras"], "Marathwada again"), Ct);
        Assert.Equal("D", again.Letter);
    }

    [Fact]
    public async Task SF2B_TWOCO_posting_guard_per_company_one_refused_while_the_other_company_and_the_guest_folio_pass()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff, limitX: 50_000_000, limitY: 100_000); // Marathwada limit Rs 1,000
        // 2,000 + 18 % = 2,360 onto C (Marathwada) is over its own limit; onto B (Deccan) and A it passes
        var refused = await Wire.CommandFailsAsync(staff.Owner, "PostCharge", new PostChargeRequest(r.FolioC, "Laundry", 200_000, "laundry", ExplicitFolio: true), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains($"Credit limit exceeded for {NameY}", refused.Message, StringComparison.Ordinal);
        Assert.Contains("this split folio needs", refused.Message, StringComparison.Ordinal);
        Assert.Equal("CREDIT_LIMIT", refused.Details!["reason"].GetString());
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {r.FolioC}", Ct));
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(r.FolioB, "Laundry", 200_000, "laundry", ExplicitFolio: true), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(r.FolioA, "Laundry", 200_000, "laundry", ExplicitFolio: true), Ct);
        // the nights are never refused: Marathwada's limit does not touch folio B's night posting
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(r.Stay.StayId, new DateOnly(2026, 10, 24)), Ct);
        // exposure per company: Deccan counts folio B only, Marathwada folio C only (the stay is not counted twice)
        var book = await Wire.GetAsync<CompanyBookView>(staff.Owner, "/groups/companies", Ct);
        var fb = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{r.ReservationId}/summary", Ct);
        long bBal = fb.Single(f => f.Letter == "B").BalancePaise, cBal = fb.Single(f => f.Letter == "C").BalancePaise;
        var exposureX = book.Companies.Single(c => c.CompanyId == r.CompanyX).Credit!.ExposurePaise;
        var exposureY = book.Companies.Single(c => c.CompanyId == r.CompanyY).Credit!.ExposurePaise;
        Assert.Equal(0L, cBal);
        Assert.Equal(0L, exposureY);                 // folio C is empty: nothing is counted for Marathwada
        Assert.True(exposureX >= bBal && exposureX > 0, "Deccan counts folio B (3 agreed nights + the laundry)");
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM bill.folio WHERE payer_kind = 'company' AND payer_company_id = " + r.CompanyX + " AND removed_utc IS NULL", Ct));
    }

    [Fact]
    public async Task SF2B_TWOCO_opening_a_company_folio_that_takes_the_room_is_checked_against_that_companys_own_limit()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (rid, _) = await BookAsync(s, staff);
        var x = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, NameX, GstinX, City: "Latur", CreditLimitPaise: 50_000_000), Ct);
        var y = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, NameY, GstinY, City: "Latur", CreditLimitPaise: 100_000), Ct);
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(rid, "company", x.CompanyId, null, null, null, ["extras"], "Deccan pays the extras"), Ct);
        // Marathwada (limit Rs 1,000) cannot take the room (three agreed nights, Rs 9,450) although Deccan's folio exists and has room to spare
        var refused = await Wire.CommandFailsAsync(staff.Owner, "OpenFolio", new OpenFolioRequest(rid, "company", y.CompanyId, null, null, null, ["room"], "Marathwada pays the room"), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains($"Credit limit exceeded for {NameY}", refused.Message, StringComparison.Ordinal);
        Assert.Contains("this split folio needs", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM bill.folio WHERE reservation_id = {rid} AND payer_kind = 'company'", Ct));
    }

    [Fact]
    public async Task SF2B_TWOCO_company_credit_per_folio_one_company_refused_at_request_approval_and_checkout_while_the_other_passes()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff);
        await PostGoldenAsync(s, staff, r);
        var lower = "UPDATE grp.company_account SET credit_limit_paise = 50000 WHERE company_id = " + r.CompanyY + "; SELECT 1";
        // request: Marathwada's limit (Rs 500) is below its folio C (Rs 1,260): C is refused, B (Deccan) passes
        await s.ScalarAsync(lower, Ct);
        var refusedAtRequest = await Wire.CommandFailsAsync(staff.Reception, "RequestAdjustment",
            new RequestAdjustmentRequest("credit", r.FolioC, null, 126_000, "Bill to Marathwada", (await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{r.FolioC}", Ct)).Version), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains($"Credit limit exceeded for {NameY}", refusedAtRequest.Message, StringComparison.Ordinal);
        Assert.Contains("split folio", refusedAtRequest.Message, StringComparison.Ordinal);
        var okB = await RequestCreditAsync(staff, r.FolioB, "Deccan Agro (fictional)");
        Assert.NotNull(okB.ApprovalId);
        // restore the limit, file C's request, then lower the limit again: the approval re-check refuses C while B's approval passes
        await s.ScalarAsync("UPDATE grp.company_account SET credit_limit_paise = 50000000 WHERE company_id = " + r.CompanyY + "; SELECT 1", Ct);
        var okC = await RequestCreditAsync(staff, r.FolioC, "Marathwada Steels (fictional)");
        await s.ScalarAsync(lower, Ct);
        var refusedAtApproval = await Wire.CommandFailsAsync(staff.Owner, "DecideApproval", new DecideApprovalRequest(okC.ApprovalId!.Value, true, "Company account", okC.ApprovalVersion!), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains($"Credit limit exceeded for {NameY}", refusedAtApproval.Message, StringComparison.Ordinal);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(okB.ApprovalId!.Value, true, "Company account", okB.ApprovalVersion!), Ct);
        // restore, approve C; lower again before check-out: the check-out re-check refuses (the whole check-out rolls back), then passes once the Owner raised the limit
        await s.ScalarAsync("UPDATE grp.company_account SET credit_limit_paise = 50000000 WHERE company_id = " + r.CompanyY + "; SELECT 1", Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(okC.ApprovalId!.Value, true, "Company account", okC.ApprovalVersion!), Ct);
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500_000), Ct);
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(r.FolioA, "payment", "Cash", 49_000, null, till.TillId), Ct);
        await s.ScalarAsync(lower, Ct);
        var refusedAtCheckout = await Wire.CommandFailsAsync(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion, CreditApprovalIds: [okB.ApprovalId.Value, okC.ApprovalId.Value]), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains($"Credit limit exceeded for {NameY}", refusedAtCheckout.Message, StringComparison.Ordinal);
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM pay.receipt WHERE kind = 'company-credit'", Ct));       // rolled back: not even Deccan's credit was booked
        Assert.Equal("InHouse", await s.ScalarAsync($"SELECT status FROM inv.reservation WHERE reservation_id = {r.ReservationId}", Ct));
        await s.ScalarAsync("UPDATE grp.company_account SET credit_limit_paise = 50000000 WHERE company_id = " + r.CompanyY + "; SELECT 1", Ct);
        var done = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion, CreditApprovalIds: [okB.ApprovalId.Value, okC.ApprovalId.Value]), Ct);
        Assert.Equal(3, done.InvoiceNos!.Count);
    }

    [Fact]
    public async Task SF2B_TWOCO_a_move_onto_either_company_folio_is_guarded_by_that_companys_limit()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff, limitX: 50_000_000, limitY: 100_000); // Marathwada limit Rs 1,000
        var laundry = await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(r.FolioA, "Laundry big", 300_000, "laundry", ExplicitFolio: true), Ct);
        // to folio C (Marathwada, seq 3): refused by Marathwada's limit, nothing moved
        var refused = await Wire.CommandFailsAsync(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(r.ReservationId, laundry.ChargeId, 3, "Marathwada pays this laundry"), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains($"Credit limit exceeded for {NameY}", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM bill.charge_move", Ct));
        // to folio B (Deccan, seq 2): passes (Deccan's limit is large)
        var moved = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(r.ReservationId, laundry.ChargeId, 2, "Deccan pays this laundry"), Ct);
        Assert.Equal("Moved", moved.Status);
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM bill.charge_move", Ct));
    }

    [Fact]
    public async Task SF2B_TWOCO_credit_note_and_re_issue_on_the_second_companys_folio_touch_only_that_folios_invoice()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff);
        await PostGoldenAsync(s, staff, r);
        var (ab, ac) = await SettleToCheckoutAsync(s, staff, r);
        await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion, CreditApprovalIds: [ab, ac]), Ct);
        var (noA, noB, noC) = (await NoOfAsync(s, r.FolioA), await NoOfAsync(s, r.FolioB), await NoOfAsync(s, r.FolioC));
        var totalB = Convert.ToInt64(await s.ScalarAsync($"SELECT total_paise FROM ivc.invoice WHERE invoice_no = '{noB}'", Ct), CultureInfo.InvariantCulture);

        // credit note on folio C's invoice: it refers to C's invoice (Marathwada, B2B), B and A are untouched
        var invC = await s.CountAsync($"SELECT invoice_id FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {r.FolioC}", Ct);
        var cn = await Wire.CommandAsync<CreditNoteRequestResult>(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invC, "amount", "Food discount after the stay (fictional)", 20_000), Ct);
        Assert.Equal(invC, await s.CountAsync($"SELECT invoice_id FROM ivc.credit_note_request WHERE request_id = {cn.RequestId}", Ct));
        if (cn.CreditNoteId is { } noteId)
        {
            Assert.Equal(invC, await s.CountAsync($"SELECT invoice_id FROM ivc.credit_note WHERE credit_note_id = {noteId}", Ct));
            Assert.Equal(GstinY, (string)(await s.ScalarAsync($"SELECT i.buyer_gstin FROM ivc.credit_note n JOIN ivc.invoice i ON i.invoice_id = n.invoice_id WHERE n.credit_note_id = {noteId}", Ct))!);
        }

        // bill correction (cancel and re-issue) of folio C: new number next in the INV series, B and A keep their invoices
        var change = new Hcc.Application.Invoices.BillChangeIn("add-line", Label: "Late fee", AmountPaise: 10_000, GstCategory: "laundry", ServiceDate: new DateOnly(2026, 10, 26));
        var rq = await Wire.CommandAsync<Hcc.Application.Invoices.BillCorrectionRequestResult>(staff.Reception, "RequestBillCorrection",
            new Hcc.Application.Invoices.RequestBillCorrectionRequest(noC, [change], "Late fee forgotten (fictional)", "C"), Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(rq.ApprovalId, true, "Approved", rq.ApprovalVersion), Ct);
        var newC = (string)(await s.ScalarAsync($"SELECT invoice_no FROM ivc.invoice WHERE source_id = {r.FolioC} AND source_kind = 'folio' AND revision = 2", Ct))!;
        Assert.Equal(SeqOf(noA) + 1, SeqOf(newC));
        Assert.Equal(2, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {r.FolioC}", Ct));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {r.FolioB}", Ct));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {r.FolioA}", Ct));
        Assert.Equal(totalB, Convert.ToInt64(await s.ScalarAsync($"SELECT total_paise FROM ivc.invoice WHERE invoice_no = '{noB}'", Ct), CultureInfo.InvariantCulture));
        Assert.Equal((GstinY, "B2B", NameY), ((string)(await s.ScalarAsync($"SELECT buyer_gstin FROM ivc.invoice WHERE invoice_no = '{newC}'", Ct))!, (string)(await s.ScalarAsync($"SELECT supply_type FROM ivc.invoice WHERE invoice_no = '{newC}'", Ct))!,
            (string)(await s.ScalarAsync($"SELECT buyer_name FROM ivc.invoice WHERE invoice_no = '{newC}'", Ct))!));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.bill_correction WHERE folio_id = {r.FolioC} AND status = 'Issued'", Ct));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM ivc.bill_correction WHERE folio_id <> {r.FolioC}", Ct));
    }

    [Fact]
    public async Task SF2B_TWOCO_R6_R8_reports_attribute_each_company_only_its_own_folio_one_row_per_stay()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff, limitX: 50_000_000, limitY: 50_000_000);
        await PostGoldenAsync(s, staff, r);
        async Task<JsonNode> Report(string id, string q)
        {
            using var resp = await staff.Owner.GetAsync(ApiConventions.BasePath + "/reports/" + id + "?all=true" + q, Ct);
            var body = await resp.Content.ReadAsStringAsync(Ct);
            Assert.True(resp.IsSuccessStatusCode, body);
            return JsonNode.Parse(body)!;
        }

        // company-business: Deccan = folio B (3 nights), Marathwada = folio C (the food); the guest's laundry on A belongs to neither; the stay is never counted twice
        var cb = (await Report("rpt.guests.company-business", "&from=2026-10-24&to=2026-10-27"))["rows"]!.AsArray();
        Assert.Equal(1L, Assert.Single(cb, n => ((string?)n!["cells"]!["company"] ?? "").StartsWith("Total", StringComparison.Ordinal))!["cells"]!["guests"]!.GetValue<long>()); // one guest on two company folios: counted once in the Total (SF2B audit note 2)
        var x = Assert.Single(cb, n => (string?)n!["cells"]!["company"] == NameX)!["cells"]!;
        var y = Assert.Single(cb, n => (string?)n!["cells"]!["company"] == NameY)!["cells"]!;
        Assert.Equal((900_000L, 0L, 3L), (x["tariff"]!.GetValue<long>(), x["other"]!.GetValue<long>(), x["roomNights"]!.GetValue<long>()));
        Assert.Equal((0L, 120_000L, 0L), (y["tariff"]!.GetValue<long>(), y["other"]!.GetValue<long>(), y["roomNights"]!.GetValue<long>()));

        // company-credit: used = each company's own folio (B 9,450; C 1,260), the stay once per company
        var cc = await Report("rpt.money.company-credit", "");
        long Used(string name) => Assert.Single(cc["rows"]!.AsArray(), n => (string?)n!["cells"]!["company"] == name)!["cells"]!["used"]!.GetValue<long>();
        Assert.Equal((945_000L, 126_000L), (Used(NameX), Used(NameY)));

        // high-balance: one row for the stay, both companies named, the balance once (A 490 + B 9,450 + C 1,260), the limit cell blank (two companies)
        var hb = (await Report("rpt.money.high-balance", "&threshold=0"))["rows"]!.AsArray().Where(n => n!["cells"]?["room"] is not null).ToList();
        var row = Assert.Single(hb)!["cells"]!;
        Assert.Equal($"{NameX}, {NameY}", (string?)row["company"]);
        Assert.Equal(49_000L + 945_000L + 126_000L, row["balance"]!.GetValue<long>());
        Assert.Null(row["limit"]);                                                 // two companies: their limits are not added; the cell is blank (SF2B audit note 1)
        Assert.DoesNotContain("over by", (string)row["exception"]!, StringComparison.Ordinal); // neither company folio is over its own limit in this stay, so no per-folio line is listed (the over-limit wording is pinned in MeasDailyRulesTests)
    }
    [Fact]
    public async Task SF2B_FIX2_high_balance_names_the_over_limit_company_folio_end_to_end_and_not_the_other_folio()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await OpenTwoAsync(s, staff);
        await PostGoldenAsync(s, staff, r);
        // C (Marathwada) holds Rs 1,260; its limit is lowered to Rs 1,000: over its own limit, while B (Deccan, Rs 9,450 on a Rs 5,00,000 limit) is not
        await Wire.CommandAsync<CompanyResult>(staff.Owner, "SetCompanyLimit", new SetCompanyLimitRequest(r.CompanyY, 100_000, "Limit below the folio (test)"), Ct);
        using var resp = await staff.Owner.GetAsync(ApiConventions.BasePath + "/reports/rpt.money.high-balance?all=true&threshold=0", Ct);
        var body = await resp.Content.ReadAsStringAsync(Ct);
        Assert.True(resp.IsSuccessStatusCode, body);
        var row = Assert.Single(JsonNode.Parse(body)!["rows"]!.AsArray(), n => n!["cells"]?["room"] is not null)!["cells"]!;
        var exception = (string)row["exception"]!;
        Assert.Contains("folio C", exception, StringComparison.Ordinal);
        Assert.Contains("over by", exception, StringComparison.Ordinal);
        Assert.DoesNotContain("folio B", exception, StringComparison.Ordinal);
        Assert.Null(row["limit"]);
    }
}

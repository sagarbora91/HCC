using System.Globalization;
using System.Net;
using System.Text.Json;
using Hcc.Contracts;
using Hcc.Contracts.Access;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [F8-TESTS2] Server side of the split-folio cross-check tests listed in F8-INT-DONE: golden variants (b) and (d), the bill-correction
/// refusal (M3), M1 (a night posted on A, then the room routed to B), the folio-join audit on the real HTTP lists (a split stay is not
/// listed twice) and the DEC-061 walk for Housekeeping, Supervisor and Maintenance. Variant (c) (SF-CONTRACT §5.7c) relies on the posting-time D7 check of F8-FIX (M2). Tests only, no product
/// code. Fictional data; company GSTIN 27AAPFU0939F1ZV (valid check digit). Owner-question defaults used: SFQ-6 (night posting is never
/// refused), SFQ-11 (bill correction on a split stay: cancel and re-issue that folio's invoice, SF2B-INV), SFQ-13 (Manager credit limit ₹10,000 per company folio).
/// </summary>
[Trait("Category", "Sql")]
public sealed class F8Tests2SplitTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string CompanyGstin = "27AAPFU0939F1ZV";
    private const string FirstPin = "816305";

    private const string Seed = """
        INSERT inv.property(code, name, time_zone, business_date) VALUES ('DEMO', N'HCC Demo Residency (fictional)', 'Asia/Kolkata', '2026-10-24');
        DECLARE @p INT = SCOPE_IDENTITY();
        UPDATE inv.property SET gstin = '27AAAAA0000A1Z2', address = N'12 Station Road, Latur (fictional)' WHERE property_id = @p;
        INSERT inv.room_type(property_id, code, max_occupancy, name, rack_rate_paise, sort_order) VALUES (@p, 'Deluxe', 3, N'Deluxe', 300000, 1);
        DECLARE @t INT = SCOPE_IDENTITY();
        INSERT inv.room(property_id, room_no, room_type_id) VALUES (@p, '201', @t);
        EXEC inv.usp_rebuild_type_night_count @p, '2026-10-01', '2027-01-01';
        SELECT @p;
        """;

    private sealed record Split(long ReservationId, long StayId, string StayVersion, long FolioA, long FolioB, long CompanyId);

    /// <summary>Book 3 nights ₹3,000, register, check in, company folio B takes the room (routes set before the nights unless <paramref name="routeNow"/> is false).</summary>
    private static async Task<(Split S, int RoomId)> CheckInSplitAsync(HccServer s, EndToEndTests.Staff staff, bool routeRoom = true, long limitPaise = 5_000_000)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Tests2 Split Guest (fictional)", "9800000202"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Tests2 Split Guest (fictional)", "9800000202", Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1202")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var company = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Deccan Agro Ltd (fictional)", CompanyGstin, City: "Latur", CreditLimitPaise: limitPaise), Ct);
        var opened = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio",
            new OpenFolioRequest(booking.ReservationId, "company", company.CompanyId, null, null, null, routeRoom ? ["room"] : [], "Company pays the room"), Ct);
        return (new Split(booking.ReservationId, stay.StayId, stay.StayVersion, stay.FolioId, opened.FolioId, company.CompanyId), room);
    }

    private static async Task PostNightAsync(HccServer s, EndToEndTests.Staff staff, Split sp, DateOnly d)
    {
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(sp.StayId, d), Ct);
        await EndToEndTests.CloseDayAsync(s, staff.Owner, d);
    }

    /// <summary>Not-OK reply of a command: status and error body.</summary>
    private static async Task<(HttpStatusCode Status, ErrorResponse Error)> FailAsync(HttpClient c, string name, object body)
    {
        using var r = await Wire.PostAsync(c, "/commands/" + name, body, Wire.NewKey(name), Ct);
        var text = await r.Content.ReadAsStringAsync(Ct);
        Assert.NotEqual(HttpStatusCode.OK, r.StatusCode);
        return (r.StatusCode, JsonSerializer.Deserialize<ErrorResponse>(text, HccServer.Json)!);
    }

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    // ── variant (b): the D7 limit is lowered before checkout ─────────────────────────────────────────────────────
    [Fact]
    public async Task F8_TESTS2_variant_b_limit_lowered_before_checkout_company_credit_cannot_settle_B_guest_folio_unaffected()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (sp, _) = await CheckInSplitAsync(s, staff);
        for (var d = new DateOnly(2026, 10, 24); d < new DateOnly(2026, 10, 27); d = d.AddDays(1)) await PostNightAsync(s, staff, sp, d);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(sp.FolioA, "Laundry", 50000, "laundry"), Ct);

        // The Owner lowers the limit to ₹9,000 (the company folio is ₹9,450).
        await Wire.CommandAsync<CompanyResult>(staff.Owner, "SetCompanyLimit", new SetCompanyLimitRequest(sp.CompanyId, 900_000, "Lowered by the owner (test)"), Ct);

        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500000), Ct);
        // Guest folio A pays on its own: unaffected by the company limit.
        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{sp.ReservationId}/summary", Ct);
        var a = summary.Single(f => f.Letter == "A");
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(sp.FolioA, "payment", "Cash", a.BalancePaise, null, till.TillId), Ct);
        summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{sp.ReservationId}/summary", Ct);
        Assert.Equal(0L, summary.Single(f => f.Letter == "A").BalancePaise);
        Assert.Equal(945000L, summary.Single(f => f.Letter == "B").BalancePaise);

        // Company credit for B: refused at request / approval / checkout (D7 is re-checked at each). At least the whole path must not settle B.
        var fb = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{sp.FolioB}", Ct);
        using var req = await Wire.PostAsync(staff.Reception, "/commands/RequestAdjustment", new RequestAdjustmentRequest("credit", sp.FolioB, null, 945000, "Bill to Deccan (limit lowered)", fb.Version), Wire.NewKey("req"), Ct);
        var settled = false;
        if (req.StatusCode == HttpStatusCode.OK)
        {
            var r = JsonSerializer.Deserialize<AdjustmentResult>(await req.Content.ReadAsStringAsync(Ct), HccServer.Json)!;
            var (st, _) = await FailOrAsync(staff.Owner, "DecideApproval", new DecideApprovalRequest(r.ApprovalId!.Value, true, "Company account", r.ApprovalVersion!));
            if (st == HttpStatusCode.OK)
            {
                var (st2, _) = await FailOrAsync(staff.Reception, "CheckoutStay", new CheckoutStayRequest(sp.StayId, sp.StayVersion, r.ApprovalId.Value));
                settled = st2 == HttpStatusCode.OK;
            }
        }
        Assert.False(settled, "company credit must not settle folio B above the lowered limit");
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM pay.receipt WHERE folio_id = {sp.FolioB} AND kind = 'company-credit'", Ct));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {sp.FolioB}", Ct));
        // Guest folio A still carries no company money.
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM pay.receipt WHERE folio_id = {sp.FolioA} AND kind = 'company-credit'", Ct));
    }

    private static async Task<(HttpStatusCode, string)> FailOrAsync(HttpClient c, string name, object body)
    {
        using var r = await Wire.PostAsync(c, "/commands/" + name, body, Wire.NewKey(name), Ct);
        return (r.StatusCode, await r.Content.ReadAsStringAsync(Ct));
    }

    // ── variant (c): an extra posted to B over the limit (SF-CONTRACT §5.7c) ─────────────────────────────────────
    [Fact]
    public async Task F8_TESTS2_variant_c_extra_onto_B_over_limit_refused_same_onto_A_passes()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (sp, _) = await CheckInSplitAsync(s, staff);
        for (var d = new DateOnly(2026, 10, 24); d < new DateOnly(2026, 10, 27); d = d.AddDays(1)) await PostNightAsync(s, staff, sp, d);
        await Wire.CommandAsync<CompanyResult>(staff.Owner, "SetCompanyLimit", new SetCompanyLimitRequest(sp.CompanyId, 1_000_000, "Tight limit (test)"), Ct);
        var (st, err) = await FailAsync(staff.Owner, "PostCharge", new PostChargeRequest(sp.FolioB, "Banquet extra", 60000, "laundry", ExplicitFolio: true));
        Assert.Equal("INVALID_TRANSITION", err.Code);
        Assert.NotEqual(HttpStatusCode.OK, st);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(sp.FolioA, "Banquet extra", 60000, "laundry", ExplicitFolio: true), Ct);
    }

    // ── M1: a night posted on A, then the room routed to B ───────────────────────────────────────────────────────
    [Fact]
    public async Task F8_TESTS2_M1_night_posted_on_A_then_room_routed_to_B_later_nights_follow_the_route_company_exposure_counts_B_only()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (sp, _) = await CheckInSplitAsync(s, staff, routeRoom: false);
        await PostNightAsync(s, staff, sp, new DateOnly(2026, 10, 24));                       // routed to A (no route set yet)
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "SetFolioRouting", new SetFolioRoutingRequest(sp.ReservationId, 2, ["room"], "Company pays from tonight"), Ct);
        await PostNightAsync(s, staff, sp, new DateOnly(2026, 10, 25));                       // routed to B
        await PostNightAsync(s, staff, sp, new DateOnly(2026, 10, 26));

        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {sp.FolioA} AND kind = 'room'", Ct));
        Assert.Equal(2, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {sp.FolioB} AND kind = 'room'", Ct));
        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{sp.ReservationId}/summary", Ct);
        Assert.Equal((300000L, 15000L, 315000L), (summary.Single(f => f.Letter == "A").NetPaise, summary.Single(f => f.Letter == "A").TaxPaise, summary.Single(f => f.Letter == "A").TotalPaise));
        Assert.Equal((600000L, 30000L, 630000L), (summary.Single(f => f.Letter == "B").NetPaise, summary.Single(f => f.Letter == "B").TaxPaise, summary.Single(f => f.Letter == "B").TotalPaise));
        Assert.Equal(945000L, summary.Sum(f => f.TotalPaise));                              // I2: stay = Σ folios, to the paisa
        // I6: no charge ever moved folio; the company's exposure counts the company folio (₹6,300), never the ₹3,150 on the guest folio.
        var book = await Wire.GetAsync<CompanyBookView>(staff.Owner, "/groups/companies", Ct);
        Assert.Equal(630000L, book.Companies.Single(c => c.CompanyId == sp.CompanyId).Credit!.ExposurePaise);
    }

    // ── M3: bill correction on a split stay is refused (SFQ-11) ──────────────────────────────────────────────────
    // SF2B-INV (owner 2 Dec 2026, SFQ-11): the old test pinned "bill correction refused on a split stay"; the rule is now: that folio's invoice is cancelled and re-issued.
    [Fact]
    public async Task F8_TESTS2_M3_bill_correction_on_a_split_stay_cancels_and_reissues_that_folios_invoice_only()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (sp, _) = await CheckInSplitAsync(s, staff);
        for (var d = new DateOnly(2026, 10, 24); d < new DateOnly(2026, 10, 27); d = d.AddDays(1)) await PostNightAsync(s, staff, sp, d);
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500000), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(sp.FolioA, "Laundry", 50000, "laundry"), Ct); // folio A needs a line, else it gets no invoice (SFQ-8)
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(sp.FolioA, "payment", "Cash", 59000, null, till.TillId), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(sp.FolioB, "Minibar (fictional)", 20000, "other", ExplicitFolio: true), Ct); // a service line on folio B
        var fb = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{sp.FolioB}", Ct);
        var req = await Wire.CommandAsync<AdjustmentResult>(staff.Reception, "RequestAdjustment", new RequestAdjustmentRequest("credit", sp.FolioB, null, fb.Totals.BalancePaise, "Bill to Deccan Agro (fictional)", fb.Version), Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(req.ApprovalId!.Value, true, "Company account", req.ApprovalVersion!), Ct);
        var checkout = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(sp.StayId, sp.StayVersion, req.ApprovalId.Value), Ct);
        Assert.Equal(2, checkout.InvoiceNos!.Count);
        var noB = checkout.InvoiceNos[0]; // company folio first (SFQ-15)
        var noA = checkout.InvoiceNos[1];
        var totalA = Convert.ToInt64(await s.ScalarAsync($"SELECT total_paise FROM ivc.invoice WHERE invoice_no = '{noA}'", Ct));
        // service-lines report: each row shows the invoice number of its own folio (SF2B-INV)
        var bd = Convert.ToDateTime(await s.ScalarAsync("SELECT business_date FROM inv.property", Ct), CultureInfo.InvariantCulture).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using (var rr = await staff.Owner.GetAsync(ApiConventions.BasePath + $"/reports/rpt.guests.service-lines?all=true&from=2026-10-24&to={bd}", Ct))
        {
            var body = await rr.Content.ReadAsStringAsync(Ct);
            Assert.True(rr.IsSuccessStatusCode, body);
            var rows = System.Text.Json.Nodes.JsonNode.Parse(body)!["rows"]!.AsArray().Select(x => x!["cells"]!).ToList();
            Assert.Equal(noA, (string?)rows.Single(r => (string?)r?["item"] == "Laundry")["billRef"]);
            Assert.Equal(noB, (string?)rows.Single(r => ((string?)r?["item"] ?? "").StartsWith("Minibar", StringComparison.Ordinal))["billRef"]);
        }

        // refusals: a folio letter that is not this invoice's folio; a folio with no invoice yet
        var change = new Hcc.Application.Invoices.BillChangeIn("add-line", Label: "Late fee", AmountPaise: 10000, GstCategory: "laundry", ServiceDate: new DateOnly(2026, 10, 26));
        var (st1, e1) = await FailAsync(staff.Reception, "RequestBillCorrection", new Hcc.Application.Invoices.RequestBillCorrectionRequest(noB, [change], "Test correction", "A"));
        Assert.True((int)st1 is >= 400 and < 500, "client error, not a 500: " + st1);
        Assert.Equal("SF_FOLIO_UNKNOWN", ReasonOf(e1));
        var (st2, e2) = await FailAsync(staff.Reception, "RequestBillCorrection", new Hcc.Application.Invoices.RequestBillCorrectionRequest("HPE/2627/9999", [change], "Test correction", "B"));
        Assert.True((int)st2 is >= 400 and < 500, "client error, not a 500: " + st2);
        Assert.Equal("SF_FOLIO_NO_INVOICE", ReasonOf(e2));
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice WHERE revision > 1", Ct));

        // re-issue folio B: Reception asks, the Owner approves (same rules as a single-folio correction)
        var rq = await Wire.CommandAsync<Hcc.Application.Invoices.BillCorrectionRequestResult>(staff.Reception, "RequestBillCorrection",
            new Hcc.Application.Invoices.RequestBillCorrectionRequest(noB, [change], "Late fee forgotten (fictional)", "B"), Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(rq.ApprovalId, true, "Approved", rq.ApprovalVersion), Ct);

        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice WHERE revision > 1", Ct));
        Assert.Equal(2, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {sp.FolioB}", Ct)); // old B (superseded) + new B
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_id = {sp.FolioA}", Ct));  // folio A: no new invoice
        Assert.Equal(totalA, Convert.ToInt64(await s.ScalarAsync($"SELECT total_paise FROM ivc.invoice WHERE invoice_no = '{noA}'", Ct)));
        var newB = (string)(await s.ScalarAsync($"SELECT invoice_no FROM ivc.invoice WHERE source_id = {sp.FolioB} AND revision = 2", Ct))!;
        Assert.NotEqual(noB, newB);
        Assert.Equal(Seq(noA) + 1, Seq(newB)); // the new number is the next in the one INV series
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.bill_correction WHERE folio_id = {sp.FolioB} AND status = 'Issued'", Ct));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM ivc.bill_correction WHERE folio_id = {sp.FolioA}", Ct));
        // the register shows the folio letter; a second correction of the superseded number is refused
        var list = await Wire.GetAsync<IReadOnlyList<Hcc.Application.Invoices.BillCorrectionListRow>>(staff.Owner, "/invoices/corrections", Ct);
        Assert.Equal("B", Assert.Single(list).Folio);
        var (st3, e3) = await FailAsync(staff.Reception, "RequestBillCorrection", new Hcc.Application.Invoices.RequestBillCorrectionRequest(noB, [change], "Again", "B"));
        Assert.True((int)st3 is >= 400 and < 500, "the superseded invoice cannot be corrected again: " + st3);
        Assert.Contains("already superseded", e3.Message, StringComparison.Ordinal);
        // the re-issued invoice keeps the company buyer and GSTIN (B2B)
        Assert.Equal(CompanyGstin, (string)(await s.ScalarAsync($"SELECT buyer_gstin FROM ivc.invoice WHERE invoice_no = '{newB}'", Ct))!);
        Assert.Equal("B2B", (string)(await s.ScalarAsync($"SELECT supply_type FROM ivc.invoice WHERE invoice_no = '{newB}'", Ct))!);
        Assert.Equal("Deccan Agro Ltd (fictional)", (string)(await s.ScalarAsync($"SELECT buyer_name FROM ivc.invoice WHERE invoice_no = '{newB}'", Ct))!);
    }

    private static int Seq(string invoiceNo) => int.Parse(invoiceNo[(invoiceNo.LastIndexOf('/') + 1)..], CultureInfo.InvariantCulture);

    // SF2B-INV (owner 2 Dec 2026, SFQ-8): a folio that ends at Rs 0 still gets a tax invoice; a folio with no line at all gets none.
    [Fact]
    public async Task F8_TESTS2_SFQ8_a_folio_with_lines_at_zero_total_is_invoiced_an_empty_folio_is_not()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (sp, _) = await CheckInSplitAsync(s, staff);
        for (var d = new DateOnly(2026, 10, 24); d < new DateOnly(2026, 10, 27); d = d.AddDays(1)) await PostNightAsync(s, staff, sp, d);
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500000), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(sp.FolioA, "Laundry", 50000, "laundry"), Ct);
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(sp.FolioA, "payment", "Cash", 59000, null, till.TillId), Ct);
        // folio C: a guest payer with no line at all
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(sp.ReservationId, "guest", null, null, "Empty Payer (fictional)", null, [], "Nothing posted here"), Ct);
        // folio B: three nights, then a full (100 %) discount: net 0 and tax 0, but lines are posted
        var fb = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{sp.FolioB}", Ct);
        var disc = await Wire.CommandAsync<AdjustmentResult>(staff.Owner, "RequestAdjustment", new RequestAdjustmentRequest("discount", sp.FolioB, null, 900000, "Complimentary company stay (fictional)", fb.Version), Ct);
        Assert.Equal("Posted", disc.Outcome);
        var fb2 = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{sp.FolioB}", Ct);
        Assert.Equal(0, fb2.Totals.TotalPaise);

        var checkout = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(sp.StayId, sp.StayVersion), Ct);
        Assert.Equal(2, checkout.InvoiceNos!.Count);                                                       // B at Rs 0 and A: not the empty C
        Assert.Equal(0L, Convert.ToInt64(await s.ScalarAsync($"SELECT total_paise FROM ivc.invoice WHERE invoice_no = '{checkout.InvoiceNos[0]}'", Ct)));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE invoice_no = '{checkout.InvoiceNos[0]}' AND source_id = {sp.FolioB}", Ct)); // company folio first
        Assert.True(await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice_line WHERE invoice_id = (SELECT invoice_id FROM ivc.invoice WHERE source_id = {sp.FolioB})", Ct) >= 4, "its lines print");
        Assert.Equal(Seq(checkout.InvoiceNos[0]) + 1, Seq(checkout.InvoiceNos[1]));
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
        // the Rs 0 invoice adds nothing to the GST totals
        Assert.Equal(0L, Convert.ToInt64(await s.ScalarAsync($"SELECT cgst_paise + sgst_paise + igst_paise + taxable_paise FROM ivc.invoice WHERE source_id = {sp.FolioB}", Ct)));
        // a Rs 0 invoice cannot be corrected: refused at the request, no correction or approval left, invoices and series untouched
        var apprBefore = await s.CountAsync("SELECT COUNT(*) FROM bill.approval", Ct);
        var (stN, eN) = await FailAsync(staff.Reception, "RequestBillCorrection", new Hcc.Application.Invoices.RequestBillCorrectionRequest(checkout.InvoiceNos[0],
            [new Hcc.Application.Invoices.BillChangeIn("add-line", Label: "Late fee", AmountPaise: 10000, GstCategory: "laundry", ServiceDate: new DateOnly(2026, 10, 26))], "Complimentary stay billed later (fictional)", "B"));
        Assert.True((int)stN is >= 400 and < 500, "client error: " + stN);
        Assert.Equal("SF_NIL_INVOICE_CORRECTION", ReasonOf(eN));
        Assert.Contains("nothing to credit", eN.Message, StringComparison.Ordinal);
        Assert.Equal(apprBefore, await s.CountAsync("SELECT COUNT(*) FROM bill.approval", Ct));
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM ivc.bill_correction", Ct));
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
    }

    // SF2B-INV merge (SFQ-8 with SFQ-5): a folio whose only lines were moved away gets NO invoice; a folio with a charge and a plain reversal (not a move) still gets its nil invoice.
    private static async Task<(CheckoutStayResult Checkout, Split Sp)> CheckOutFolioBAfterAsync(HccServer s, EndToEndTests.Staff staff, bool moveIt)
    {
        var (sp, _) = await CheckInSplitAsync(s, staff, routeRoom: false); // nights stay on folio A; folio B (company) holds only the laundry
        for (var d = new DateOnly(2026, 10, 24); d < new DateOnly(2026, 10, 27); d = d.AddDays(1)) await PostNightAsync(s, staff, sp, d);
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500000), Ct);
        var laundry = await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(sp.FolioB, "Laundry", 50000, "laundry", null, ExplicitFolio: true), Ct);
        if (moveIt)
        {
            var mv = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(sp.ReservationId, laundry.ChargeId, 1, "Guest pays his own laundry"), Ct);
            Assert.Equal("Moved", mv.Status);
        }
        else
        {
            var fb = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{sp.FolioB}", Ct);
            var rev = await Wire.CommandAsync<AdjustmentResult>(staff.Reception, "RequestAdjustment", new RequestAdjustmentRequest("correction", sp.FolioB, laundry.ChargeId, 50000, "Laundry posted by mistake (fictional)", fb.Version), Ct);
            Assert.Equal("PendingApproval", rev.Outcome);
            await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(rev.ApprovalId!.Value, true, "Posted by mistake", rev.ApprovalVersion!), Ct);
        }
        var fbNow = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{sp.FolioB}", Ct);
        Assert.Equal(0, fbNow.Totals.TotalPaise);
        var fa = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{sp.FolioA}", Ct);
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(sp.FolioA, "payment", "Cash", fa.Totals.TotalPaise, null, till.TillId), Ct);
        var checkout = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(sp.StayId, sp.StayVersion), Ct);
        return (checkout, sp);
    }

    [Fact]
    public async Task F8_TESTS2_SFQ8_with_SFQ5_a_folio_emptied_by_a_move_gets_no_invoice_and_burns_no_number()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (checkout, sp) = await CheckOutFolioBAfterAsync(s, staff, moveIt: true);
        Assert.Single(checkout.InvoiceNos!);                                                               // folio A only
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {sp.FolioA}", Ct));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {sp.FolioB}", Ct));
        Assert.Equal(1, Seq(checkout.InvoiceNos![0]));                                                     // the series starts at 1: no number was burnt for B
        // a direct "Issue invoice" for the emptied folio is refused like an empty folio, nothing numbered
        var (st, e) = await FailAsync(staff.Owner, "IssueInvoice", new Hcc.Contracts.Invoices.IssueInvoiceRequest("folio", sp.FolioB));
        Assert.True((int)st is >= 400 and < 500, "client error: " + st);
        Assert.Contains("nothing to invoice", e.Message, StringComparison.Ordinal);
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
    }

    [Fact]
    public async Task F8_TESTS2_SFQ8_a_folio_with_a_charge_and_a_plain_reversal_still_gets_its_nil_invoice()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (checkout, sp) = await CheckOutFolioBAfterAsync(s, staff, moveIt: false);
        Assert.Equal(2, checkout.InvoiceNos!.Count);                                                       // company folio B first (nil), then A
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {sp.FolioB} AND total_paise = 0", Ct));
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM ivc.invoice", Ct));
    }

    // ── variant (d): DEC-061 walk ────────────────────────────────────────────────────────────────────────────────
    [Fact]
    public async Task F8_TESTS2_variant_d_DEC061_walk_Housekeeping_Supervisor_Maintenance_see_no_folio_money()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (sp, _) = await CheckInSplitAsync(s, staff);
        await PostNightAsync(s, staff, sp, new DateOnly(2026, 10, 24));

        var clients = new List<(string Who, HttpClient C)> { ("HKP", staff.Housekeeper) };
        using var sup = await PinClientAsync(s, staff, "sup.neha", "Neha (Supervisor)", "SUP", "829471");
        using var mnt = await PinClientAsync(s, staff, "mnt.joseph", "Joseph (Maintenance)", "MNT", "940263");
        clients.Add(("SUP", sup));
        clients.Add(("MNT", mnt));

        var folioBVersion = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{sp.FolioB}", Ct)).Version;
        foreach (var (who, c) in clients)
        {
            // the folio summary endpoint grants (the split dialog, the folio switcher, the settle sheet and the phone folio read these)
            foreach (var path in new[] { $"/folios/by-reservation/{sp.ReservationId}/summary", $"/folios/by-reservation/{sp.ReservationId}", $"/folios/{sp.FolioA}", $"/folios/{sp.FolioB}" })
            {
                using var r = await c.GetAsync(ApiConventions.BasePath + path, Ct);
                Assert.True(r.StatusCode == HttpStatusCode.Forbidden, $"{who} GET {path}: expected 403, got {(int)r.StatusCode}");
                Assert.DoesNotContain("945000", await r.Content.ReadAsStringAsync(Ct));
            }
            // every split / folio money command
            await Wire.CommandFailsAsync(c, "OpenFolio", new OpenFolioRequest(sp.ReservationId, "guest", null, null, "Second Person", null, [], "x"), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
            await Wire.CommandFailsAsync(c, "SetFolioRouting", new SetFolioRoutingRequest(sp.ReservationId, 2, [], "No longer pays"), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
            await Wire.CommandFailsAsync(c, "RemoveFolio", new RemoveFolioRequest(sp.ReservationId, 2), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
            await Wire.CommandFailsAsync(c, "RecordReceipt", new RecordReceiptRequest(sp.FolioB, "payment", "UPI", 100, "UPI-X", null), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
            await Wire.CommandFailsAsync(c, "PostCharge", new PostChargeRequest(sp.FolioB, "x", 100, "laundry"), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
            await Wire.CommandFailsAsync(c, "RequestAdjustment", new RequestAdjustmentRequest("credit", sp.FolioB, null, 100, "x", folioBVersion), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
            await Wire.CommandFailsAsync(c, "CheckoutStay", new CheckoutStayRequest(sp.StayId, sp.StayVersion), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
        }
        // the same reads are open to the Owner (the walk is not refusing everything)
        Assert.Equal(2, (await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{sp.ReservationId}/summary", Ct)).Count);
    }

    private static async Task<HttpClient> PinClientAsync(HccServer s, EndToEndTests.Staff staff, string login, string name, string role, string pin)
    {
        var u = await Wire.CommandAsync<UserVersionResult>(staff.Owner, "CreateUser", new CreateUserRequest(login, name, [new RoleAssignmentInput(role)]), Ct);
        await Wire.CommandAsync<UserVersionResult>(staff.Owner, "SetCredential", new SetCredentialRequest(u.UserId, null, FirstPin, u.Version), Ct);
        var c = s.DeviceClient(staff.DeviceToken);
        using var r = await Wire.PostAsync(c, "/auth/sign-in", new SignInRequest(login, Pin: FirstPin, ReturnToken: true), null, Ct);
        var result = await Wire.OkAsync<SignInResult>(r, login + " sign-in", Ct);
        HccServer.UseBearer(c, result.SessionToken!);
        await Wire.CommandAsync<UserVersionResult>(c, "ChangeOwnCredential", new ChangeOwnCredentialRequest(FirstPin, null, pin), Ct);
        return c;
    }

    // ── folio-join audit: a split stay is listed once on the HTTP lists ──────────────────────────────────────────
    [Fact]
    public async Task F8_TESTS2_folio_join_audit_opening_a_second_folio_does_not_duplicate_the_stay_on_any_list()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        // the stay checked in with ONE folio first: take the list sizes, then split it and compare
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Audit Split Guest (fictional)", "9800000203"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Audit Split Guest (fictional)", "9800000203", Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1203")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 24)), Ct);

        var lists = new[] { "/reservations", "/reservations?view=inhouse", "/guests", "/stays" };
        async Task<Dictionary<string, int>> CountsAsync()
        {
            var m = new Dictionary<string, int>();
            foreach (var path in lists)
            {
                using var r = await staff.Owner.GetAsync(ApiConventions.BasePath + path, Ct);
                var text = await r.Content.ReadAsStringAsync(Ct);
                m[path] = r.StatusCode == HttpStatusCode.OK ? System.Text.RegularExpressions.Regex.Count(text, "Audit Split Guest") : -1;
            }
            return m;
        }
        var before = await CountsAsync();
        var company = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Audit Co (fictional)", CompanyGstin, City: "Latur", CreditLimitPaise: 5_000_000), Ct);
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", company.CompanyId, null, null, null, ["extras"], "Company pays the extras"), Ct);
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "guest", null, null, "Second Person (fictional)", null, [], "Another person pays"), Ct);
        var after = await CountsAsync();
        foreach (var path in lists) Assert.True(before[path] == after[path], $"{path}: guest listed {before[path]}× before the split and {after[path]}× after");
        Assert.Contains(before.Values, v => v > 0); // at least one list really shows the guest (the audit is not vacuous)
    }
}

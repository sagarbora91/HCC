using System.Globalization;
using System.Net;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Domain.Billing;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF3-A1] SFQ-5 over HTTP with the real composition. (1) The golden stay (Deccan Agro; unsplit control Rs 11,300): the laundry moves A to B; folio A is 1,260.00, folio B 10,040.00, the
/// sum is unchanged, the laundry keeps 18 % on B; the folio read carries the link and the note on both sides; after check-out the tax invoice of A prints "Moved to folio B" under the
/// laundry and that of B prints "Moved from folio A", each with the approver. (2) <c>SF_MOVE_DISCOUNT_EXCEEDS</c> end to end, at the request (Owner and Reception alike: the refusal comes
/// before an approval is filed) with the prototype's words. Fictional data; company GSTIN 27AAPFU0939F1ZV.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3MoveViewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<long> LongAsync(HccServer s, string sql) => Convert.ToInt64(await s.ScalarAsync(sql, Ct), CultureInfo.InvariantCulture);

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    [Fact]
    public async Task SF3_MOVEVIEW_golden_laundry_A_to_B_figures_the_links_and_the_words_on_both_invoices()
    {
        var fx = SfGoldenTests.Fixture();
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await SfGoldenTests.RunAsync(s, staff, fx, checkout: false);
        var laundry = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {r.FolioA} AND label = N'Laundry'");

        var mv = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(r.ReservationId, laundry, 2, "Company pays the laundry"), Ct);
        Assert.Equal("Moved", mv.Status);
        var m = Assert.Single(mv.Moves);

        // the golden: A net 1,700 + 150 = 1,850 -> net 1,200.00 + tax 60.00 = 1,260.00; B 9,450 -> net 9,500.00 + tax 540.00 = 10,040.00; sum 11,300.00 unchanged
        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{r.ReservationId}/summary", Ct);
        var a = summary.Single(f => f.Letter == "A");
        var b = summary.Single(f => f.Letter == "B");
        Assert.Equal((120_000L, 6_000L), (a.NetPaise, a.TaxPaise));
        Assert.Equal((950_000L, 54_000L), (b.NetPaise, b.TaxPaise));
        Assert.Equal(SfGoldenTests.L(fx, "stay", "totalPaise"), a.NetPaise + a.TaxPaise + b.NetPaise + b.TaxPaise);
        Assert.Equal((50_000L, 1800L, 9_000L), (await LongAsync(s, $"SELECT amount_paise FROM bill.charge WHERE charge_id = {m.NewChargeId}"),
            await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {m.NewChargeId}"), await LongAsync(s, $"SELECT tax_paise FROM bill.charge WHERE charge_id = {m.NewChargeId}")));

        // the folio read carries the link and the words (server DTO)
        var viewA = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        var viewB = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioB}", Ct);
        var rev = viewA.Lines.Single(l => l.ChargeId == m.ReversalChargeId);
        Assert.Equal(m.NewChargeId, rev.MovedToChargeId);
        Assert.StartsWith("Moved to folio B", viewA.Lines.Single(l => l.ChargeId == laundry).MoveNote, StringComparison.Ordinal);
        var nw = viewB.Lines.Single(l => l.ChargeId == m.NewChargeId);
        Assert.Equal(laundry, nw.MovedFromChargeId);
        Assert.StartsWith("Moved from folio A", nw.MoveNote, StringComparison.Ordinal);
        Assert.Contains("approved by", nw.MoveNote, StringComparison.Ordinal);

        // check-out: A = 1,260.00 (advance UPI 1,000.00 + cash 260.00), B = 10,040.00 on company credit
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500000), Ct);
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(r.FolioA, "payment", "Cash", 26_000, null, till.TillId), Ct);
        var fb = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{r.FolioB}", Ct);
        var req = await Wire.CommandAsync<AdjustmentResult>(staff.Reception, "RequestAdjustment", new RequestAdjustmentRequest("credit", r.FolioB, null, 1_004_000, "Bill to Deccan Agro (fictional)", fb.Version), Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(req.ApprovalId!.Value, true, "Company account", req.ApprovalVersion!), Ct);
        var co = await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(r.Stay.StayId, r.Stay.StayVersion, CreditApprovalIds: [req.ApprovalId.Value]), Ct);
        Assert.Equal(2, co.InvoiceNos!.Count);
        Assert.Equal(126_000L, await LongAsync(s, $"SELECT total_paise FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {r.FolioA}"));
        Assert.Equal(1_004_000L, await LongAsync(s, $"SELECT total_paise FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {r.FolioB}"));

        Task<int> Lines(long folio, string like) => s.CountAsync($"SELECT COUNT(*) FROM ivc.invoice_line l JOIN ivc.invoice i ON i.invoice_id = l.invoice_id WHERE i.source_kind = 'folio' AND i.source_id = {folio} AND l.description LIKE N'{like}'", Ct);
        // the same literal strings as the prototype's printed folio and the server's folio print (Sf3 prototype test stream-sf3-moveview.mjs); the approver is the Owner, display name "Sagar (Owner)" (fictional demo user)
        var by = await s.ScalarAsync("SELECT display_name FROM plat.app_user WHERE user_id = (SELECT approved_by FROM bill.charge_move WHERE original_charge_id = " + laundry + ")", Ct);
        Assert.Equal("Sagar (Owner)", (string)by!); // the name that prints is the server display name as it is (the prototype prints the part before " · ": "Sagar")
        var who = (string)by!;
        Assert.Equal(1, await Lines(r.FolioA, $"Laundry (Moved to folio B · approved by {who})"));                                                   // the original on A
        Assert.Equal(1, await Lines(r.FolioA, $"Moved to folio B · Laundry (Reversal of the move to folio B · approved by {who})"));               // its reversal
        Assert.Equal(0, await Lines(r.FolioA, "%Moved from folio%"));
        Assert.Equal(1, await Lines(r.FolioB, $"Laundry (Moved from folio A · approved by {who})"));                                                // the new line on B
        Assert.Equal(0, await Lines(r.FolioB, "%Moved to folio%"));
        Assert.Equal(1, await Lines(r.FolioA, "Room service food"));                                                                                 // an unmoved line prints as before
    }

    /// <summary>In-house stay, one room night posted on folio A (5 %), a guest folio B (no routes).</summary>
    private static async Task<(long ReservationId, long FolioA, long FolioB)> NightStayAsync(HccServer s, EndToEndTests.Staff staff)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-26", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Move View Guest (fictional)", "9800000801"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Move View Guest (fictional)", "9800000801", Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1801")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var b = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "guest", null, null, "Brother (fictional)", null, [], "Brother pays what is moved"), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 24)), Ct);
        return (booking.ReservationId, stay.FolioId, b.FolioId);
    }

    [Fact]
    public async Task SF3_MOVEVIEW_SF_MOVE_DISCOUNT_EXCEEDS_over_HTTP_the_refusal_comes_at_the_request_for_Owner_and_Reception_and_nothing_is_posted()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var (rid, fa, _) = await NightStayAsync(s, staff);
        var food = (await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(fa, "Room service food", 120_000, "food", ExplicitFolio: true), Ct)).ChargeId; // 5 %
        var v = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{fa}", Ct);
        var disc = await Wire.CommandAsync<AdjustmentResult>(staff.Owner, "RequestAdjustment", new RequestAdjustmentRequest("discount", fa, null, 200_000, "Goodwill (test)", v.Version), Ct); // one rate on the folio: unnamed is fine
        Assert.Equal("Posted", disc.Outcome);
        var before = await s.CountAsync("SELECT COUNT(*) FROM bill.charge", Ct);

        // the food (Rs 1,200) travels with a Rs 2,000 discount: the target folio would go below zero
        var req = new MoveFolioChargeRequest(rid, food, 2, "Brother pays his food", [disc.ChargeId!.Value]);
        var e = await Wire.CommandFailsAsync(staff.Owner, "MoveFolioCharge", req, HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal(SplitFolioRules.MoveDiscountExceeds, ReasonOf(e));
        Assert.StartsWith("The discounts moved with this charge are more than the charge", e.Message, StringComparison.Ordinal);
        var e2 = await Wire.CommandFailsAsync(staff.Reception, "MoveFolioCharge", req, HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal(SplitFolioRules.MoveDiscountExceeds, ReasonOf(e2)); // Reception only files a request, but the plan is checked before the approval row exists
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM bill.approval WHERE action = 'line-move'", Ct));
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM bill.charge_move", Ct));
        Assert.Equal(before, await s.CountAsync("SELECT COUNT(*) FROM bill.charge", Ct));

    }

    [Fact]
    public async Task SF3_MOVEVIEW_DecideCreditNote_refuses_an_expired_request_and_posts_nothing_one_pending_request_per_invoice()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var run = await SfGoldenTests.RunAsync(s, staff, SfGoldenTests.Fixture(), checkout: true);
        var laundry = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {run.FolioA} AND label = N'Laundry'");
        var invA = await LongAsync(s, $"SELECT invoice_id FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {run.FolioA}");

        // Reception asks to credit Rs 400.00 of the laundry (Rs 500.00): a request, nothing posted
        var asked = await Wire.CommandAsync<CreditNoteRequestResult>(staff.Reception, "RequestCreditNote", new RequestCreditNoteRequest(invA, "lines", "Service recovery after departure (test)",
            Lines: [new CreditLineRequest(0, 40_000, laundry)]), Ct);
        Assert.Equal("PendingApproval", asked.Outcome);
        var notes = await s.CountAsync("SELECT COUNT(*) FROM ivc.credit_note", Ct);
        var corrections = await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {run.FolioA} AND kind = 'correction'", Ct);

        // while it waits, no other credit can be filed on that invoice: the credits it was planned against cannot change under it
        var second = await Wire.CommandFailsAsync(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "lines", "Owner credit (test)", Lines: [new CreditLineRequest(0, 40_000, laundry)]),
            HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("A credit-note request is already pending for this invoice.", second.Message);

        // 24 hours pass: the Owner cannot approve it any more, and nothing is posted
        await s.ScalarAsync($"UPDATE ivc.credit_note_request SET expires_utc = '2000-01-01' WHERE request_id = {asked.RequestId}; SELECT 1;", Ct);
        var rowVer = (byte[])(await s.ScalarAsync($"SELECT row_ver FROM ivc.credit_note_request WHERE request_id = {asked.RequestId}", Ct))!; // the edit bumped the row version: read the token as the Owner's screen would
        var late = await Wire.CommandFailsAsync(staff.Owner, "DecideCreditNote", new DecideCreditNoteRequest(asked.RequestId, true, "Approved (test)", Convert.ToBase64String(rowVer)),
            HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.StartsWith("This request expired (24 hours)", late.Message, StringComparison.Ordinal);
        Assert.Equal(notes, await s.CountAsync("SELECT COUNT(*) FROM ivc.credit_note", Ct));
        Assert.Equal(corrections, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {run.FolioA} AND kind = 'correction'", Ct));
    }
}

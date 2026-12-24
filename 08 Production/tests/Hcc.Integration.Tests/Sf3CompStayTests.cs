using System.Globalization;
using System.Net;
using Hcc.Application.Stays;
using Hcc.Contracts;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF3-C1] The complimentary stay over HTTP with the real composition (part 2: the two commands are mapped). The golden stay of SF-GOLDEN: Housekeeping is refused; a short reason is refused with the
/// prototype's words (COMP_REASON); Reception asks (a pending 'stay-complimentary' approval, nothing changes and the stay has no record); Reception cannot decide it; the Owner approves through DecideApproval;
/// the folio read then carries the record (who asked, who approved, why) and the Rs 0 lines with their memo; the Owner revokes with a reason (applied in the same step).
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3CompStayTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The golden seed with a second Deluxe room (202) for the stay whose nights are all still open.</summary>
    private static readonly string Seed = SfGoldenTests.Seed.Replace("VALUES (@p, '201', @t);", "VALUES (@p, '201', @t), (@p, '202', @t);", StringComparison.Ordinal);

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    [Fact]
    public async Task SF3_COMPSTAY_over_HTTP_Reception_asks_the_Owner_approves_and_the_folio_read_carries_the_record_and_the_memo()
    {
        var fx = SfGoldenTests.Fixture();
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        await SfGoldenTests.RunAsync(s, staff, fx, checkout: false); // three nights on closed days: the business date is now 27 Oct 2026
        // a second stay with every night still open
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-27", "2026-10-29", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Comp Http Guest (fictional)", "9800000302"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Comp Http Guest (fictional)", "9800000302", Address: "5 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1302")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var r = (ReservationId: booking.ReservationId, FolioA: stay.FolioId);
        const string why = "owner's guest";
        var before = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        Assert.Null(before.Complimentary); // an ordinary stay: no record on the wire

        await Wire.CommandFailsAsync(staff.Housekeeper, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, why), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
        var shortReason = await Wire.CommandFailsAsync(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, "free"), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("COMP_REASON", ReasonOf(shortReason));

        var req = await Wire.CommandAsync<StayComplimentaryResult>(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, why), Ct);
        Assert.Equal("PendingApproval", req.Status);
        var mid = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        Assert.Null(mid.Complimentary);                                  // positive control: a pending request changes nothing
        Assert.Equal(before.Totals, mid.Totals);
        var apr = mid.Approvals.Single(a => a.ApprovalId == req.ApprovalId);
        Assert.Equal("stay-complimentary", apr.Action);
        await Wire.CommandFailsAsync(staff.Reception, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "self", apr.Version), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);

        var decided = await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "seen", apr.Version), Ct);
        Assert.Equal(("stay-complimentary", "Executed"), (decided.Action, decided.Status));
        var after = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        var rec = Assert.Single(after.Complimentary!);
        Assert.Equal(("set", why), (rec.Kind, rec.Reason));
        // the night run now posts the free night: Rs 0.00, no GST, the agreed rate as memo (PostRoomNightAsync calls the posting helper)
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 27)), Ct);
        var night = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct)).Lines, l => l.Kind == "room");
        Assert.Equal((0L, 0, 0L), (night.AmountPaise, night.TaxBps, night.TaxPaise));
        Assert.True(night.MemoPaise > 0);

        var again = await Wire.CommandFailsAsync(staff.Owner, "MarkStayComplimentary", new MarkStayComplimentaryRequest(r.ReservationId, why), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("COMP_ALREADY", ReasonOf(again));
        var rev = await Wire.CommandAsync<StayComplimentaryResult>(staff.Owner, "RevokeStayComplimentary", new RevokeStayComplimentaryRequest(r.ReservationId, "guest will pay from tonight"), Ct);
        Assert.Equal("Applied", rev.Status);
        Assert.Equal(["set", "revoke"], (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct)).Complimentary!.Select(x => x.Kind).ToArray());
    }

    /// <summary>
    /// SRV1 gap C (DEC-321): a complimentary night moved to another folio (SF_LINE_MOVE / MoveFolioCharge: a reversal + an identical new line) keeps its memo on the new line, so the night is still complimentary
    /// for the readers (memo rows of live lines: not reversing, not reversed), counted once, the money untouched; the original's memo row stays (append-only) and the folio read shows the memo on the moved line.
    /// </summary>
    [Fact]
    public async Task SRV1_C_a_complimentary_night_moved_to_another_folio_keeps_its_memo_and_counts_once()
    {
        var fx = SfGoldenTests.Fixture();
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        await SfGoldenTests.RunAsync(s, staff, fx, checkout: false);
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-27", "2026-10-29", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Comp Move Guest (fictional)", "9800000303"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Comp Move Guest (fictional)", "9800000303", Address: "6 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1303")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var mark = await Wire.CommandAsync<StayComplimentaryResult>(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(booking.ReservationId, "owner's guest"), Ct);
        var apr = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == mark.ApprovalId);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "seen", apr.Version), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 27)), Ct);
        var night = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct)).Lines, l => l.Kind == "room");
        var memo = night.MemoPaise!.Value;
        Assert.True(memo > 0);
        // LEFTOVERS2 (tn2 finding 1): the flash "Comps" row, before and after the move
        async Task<long> CompsAsync()
        {
            using var resp = await staff.Owner.GetAsync(ApiConventions.BasePath + "/reports/rpt.guests.manager-flash?from=2026-10-27&all=true", Ct);
            var body = await resp.Content.ReadAsStringAsync(Ct);
            Assert.True(resp.IsSuccessStatusCode, body);
            return Assert.Single(System.Text.Json.Nodes.JsonNode.Parse(body)!["rows"]!.AsArray(), x => (string?)x!["cells"]!["kpi"] == "Comps")!["cells"]!["cntActual"]!.GetValue<long>();
        }

        Assert.Equal(1L, await CompsAsync());

        var guestB = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "guest", null, null, "Brother (fictional)", null, [], "Brother pays the night"), Ct);
        Assert.Equal("Moved", (await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, guestB.Seq, "Brother pays the night"), Ct)).Status);
        Assert.Equal(1L, await CompsAsync());

        // the readers' own test of a live complimentary night: a memo row on a line that is neither a reversal nor reversed (SqlAnalyticsInputSource, MeasDaily, the Owner digest)
        const string live = "SELECT COUNT(*) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {0} AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL";
        Assert.Equal(1L, await s.CountAsync(string.Format(CultureInfo.InvariantCulture, live, booking.ReservationId), Ct));
        Assert.Equal(memo, Convert.ToInt64(await s.ScalarAsync($"SELECT SUM(m.memo_paise) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL", Ct), CultureInfo.InvariantCulture));
        Assert.Equal(2L, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId}", Ct)); // the original's row stays (append-only), the new line's row is added
        // the new line is on folio B, free, with the memo; the money did not move
        var onB = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{guestB.FolioId}", Ct)).Lines, l => l.Kind == "room");
        Assert.Equal((0L, 0, memo), (onB.AmountPaise, onB.TaxBps, onB.MemoPaise));
        Assert.Equal(0L, Convert.ToInt64(await s.ScalarAsync($"SELECT ISNULL(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.kind = 'room'", Ct), CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// FIX6 DEC-329 (owner 22 Dec 2026, "keep the nights free"): a rate change on a complimentary stay re-posts the open free night at Rs 0.00 with the memo = the NEW rate (never as a charged night);
    /// the night counts once (one live memo row, the new value); a night moved to another folio stays on that folio.
    /// </summary>
    [Fact]
    public async Task FIX6_DEC329_a_rate_change_on_a_complimentary_stay_keeps_the_night_free_and_updates_the_memo()
    {
        var fx = SfGoldenTests.Fixture();
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        await SfGoldenTests.RunAsync(s, staff, fx, checkout: false);
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-27", "2026-10-29", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Comp Rate Guest (fictional)", "9800000304"), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Comp Rate Guest (fictional)", "9800000304", Address: "7 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1304")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var mark = await Wire.CommandAsync<StayComplimentaryResult>(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(booking.ReservationId, "owner's guest"), Ct);
        var apr = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == mark.ApprovalId);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "seen", apr.Version), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 27)), Ct);
        var before = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct)).Lines, l => l.Kind == "room");
        Assert.Equal(0L, before.AmountPaise);
        const long newRate = 450000; // Rs 4,500.00: above Rs 7,500 would change the slab, so stay below it; the memo must be exactly this
        Assert.NotEqual(newRate, before.MemoPaise);

        var change = await Wire.CommandAsync<StayRateChangeResult>(staff.Owner, "ChangeStayRate", new ChangeStayRateRequest(stay.StayId, newRate, null, null, "today-next", "Rate corrected (test)"), Ct);
        Assert.Equal("Applied", change.Status);

        var folio = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct);
        var liveRoom = folio.Lines.Where(l => l.Kind == "room" && l.AmountPaise == 0 && l.MemoPaise == newRate).ToList();
        var live = Assert.Single(liveRoom);                                                    // the night is re-posted FREE with the new memo, not charged
        Assert.Equal((0L, 0), (live.AmountPaise, live.TaxBps));
        Assert.Equal(0L, Convert.ToInt64(await s.ScalarAsync($"SELECT ISNULL(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.kind = 'room'", Ct), CultureInfo.InvariantCulture));
        // counted once: exactly one live memo row, the new value (the old row stays, append-only, on the reversed line)
        const string liveSql = "SELECT COUNT(*) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {0} AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL";
        Assert.Equal(1L, await s.CountAsync(string.Format(CultureInfo.InvariantCulture, liveSql, booking.ReservationId), Ct));
        Assert.Equal(newRate, Convert.ToInt64(await s.ScalarAsync($"SELECT SUM(m.memo_paise) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL", Ct), CultureInfo.InvariantCulture));
    }

    /// <summary>The golden stay of SF-GOLDEN, then a second stay (room 202, every night open) marked complimentary with tonight's free night posted, and a COMPANY folio B opened on it (extras only: the night stays on A).</summary>
    private static async Task<(EndToEndTests.Staff Staff, ReservationResult Booking, CheckInResult Stay, FolioCommandResult Company, FolioCommandResult Guest, FolioView NightFolio, long Memo)> CompNightAsync(HccServer s, string guestName, string phone, string last4)
    {
        var fx = SfGoldenTests.Fixture();
        var staff = await EndToEndTests.SignInStaffAsync(s);
        var run = await SfGoldenTests.RunAsync(s, staff, fx, checkout: false);
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-27", "2026-10-29", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guestName, phone), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guestName, phone, Address: "8 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: last4)), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var mark = await Wire.CommandAsync<StayComplimentaryResult>(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(booking.ReservationId, "owner's guest"), Ct);
        var apr = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == mark.ApprovalId);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "seen", apr.Version), Ct);
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 27)), Ct);
        var company = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", run.CompanyId, null, null, null, ["extras"], "Company pays the extras"), Ct);
        var guest = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "guest", null, null, "Brother (fictional)", null, [], "Brother pays something"), Ct);
        var view = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct);
        return (staff, booking, stay, company, guest, view, Assert.Single(view.Lines, l => l.Kind == "room").MemoPaise!.Value);
    }

    /// <summary>
    /// FIX6 DEC-328 (owner 22 Dec 2026): moving a free night to a COMPANY folio asks "free" or "charge". Nothing chosen is refused (SF_MOVE_COMP_CHOICE); "charge" reverses the free line and posts the night on the company
    /// folio at the memo value with GST at the room slab of that night and NO memo, so the night is a normal sold night counted once (no live memo row left, room money = the memo value); a guest folio takes the night free
    /// and refuses "charge".
    /// </summary>
    [Fact]
    public async Task FIX6_DEC328_a_free_night_moved_to_a_company_folio_can_be_charged_to_the_company()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var (staff, booking, stay, company, guest, view, memo) = await CompNightAsync(s, "Comp Charge Guest (fictional)", "9800000305", "1305");
        var night = Assert.Single(view.Lines, l => l.Kind == "room");
        Assert.True(memo > 0);

        // nothing chosen: refused with the typed reason, nothing moved
        var none = await Wire.CommandFailsAsync(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host"), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("SF_MOVE_COMP_CHOICE", ReasonOf(none));
        // to the guest folio "charge" is refused, free is fine (and is the only answer)
        var onlyCompany = await Wire.CommandFailsAsync(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, guest.Seq, "Brother is the host", null, "charge"), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("SF_MOVE_COMP_CHOICE", ReasonOf(onlyCompany));

        var moved = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "charge"), Ct);
        Assert.Equal("Moved", moved.Status);
        var onB = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{company.FolioId}", Ct)).Lines, l => l.Kind == "room");
        Assert.Equal(memo, onB.AmountPaise);                          // the agreed rate, charged
        Assert.True(onB.TaxBps > 0 && onB.TaxPaise > 0);              // GST at the room slab of that night
        Assert.Null(onB.MemoPaise);                                   // no memo: a normal sold night
        Assert.DoesNotContain("Complimentary", onB.Label, StringComparison.Ordinal);
        // the free line was reversed (Rs 0), counted once: no live memo row, room money = the memo value
        const string liveSql = "SELECT COUNT(*) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {0} AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL";
        Assert.Equal(0L, await s.CountAsync(string.Format(CultureInfo.InvariantCulture, liveSql, booking.ReservationId), Ct));
        Assert.Equal(memo, Convert.ToInt64(await s.ScalarAsync($"SELECT ISNULL(SUM(c.amount_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.kind = 'room'", Ct), CultureInfo.InvariantCulture));
        // the audit line says which was chosen and the amount
        var audit = Convert.ToString(await s.ScalarAsync("SELECT TOP (1) detail FROM plat.audit_event WHERE action = 'CHARGE_MOVED'", Ct), CultureInfo.InvariantCulture);
        Assert.Contains("charged to the company", audit, StringComparison.Ordinal);
        _ = stay;
    }

    /// <summary>
    /// FIX10 point 10: "Charge the company" is checked against the company's limit like every move onto its folio (the app refuses it; the server skipped the check).
    /// One paisa short: refused, nothing saved, and through an approval the request stays Pending. Exactly at the limit: it passes.
    /// </summary>
    [Fact]
    public async Task FIX10_charging_a_free_night_to_the_company_is_refused_beyond_its_limit_and_passes_exactly_at_it()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var (staff, booking, _, company, _, view, memo) = await CompNightAsync(s, "Comp Limit Guest (fictional)", "9800000309", "1309");
        var night = Assert.Single(view.Lines, l => l.Kind == "room");
        var co = await s.CountAsync($"SELECT payer_company_id FROM bill.folio WHERE folio_id = {company.FolioId}", Ct);
        var needed = memo + (memo * 500 / 10_000); // the room slab of this rate is 5 %
        var used = (await Wire.GetAsync<CompanyBookView>(staff.Owner, "/groups/companies", Ct)).Companies.Single(c => c.CompanyId == co).Credit!.ExposurePaise;
        Task LimitAsync(long limit) => s.ScalarAsync(string.Format(CultureInfo.InvariantCulture, "UPDATE grp.company_account SET credit_limit_paise = {0} WHERE company_id = {1}", limit, co), Ct);
        Task<int> ChargesAsync() => s.CountAsync($"SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId}", Ct);
        var rows = await ChargesAsync();

        await LimitAsync(used + needed - 1);
        var request = new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "charge");
        var over = await Wire.CommandFailsAsync(staff.Owner, "MoveFolioCharge", request, HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
        Assert.Equal(rows, await ChargesAsync());
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM bill.charge_move", Ct));
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM bill.approval WHERE action = 'line-move'", Ct));

        // through an approval: the request is filed, the decision is refused, the request stays Pending and nothing is posted
        var filed = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Reception, "MoveFolioCharge", request, Ct);
        var pending = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{view.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == filed.ApprovalId);
        var decide = await Wire.CommandFailsAsync(staff.Owner, "DecideApproval", new DecideApprovalRequest(pending.ApprovalId, true, "seen", pending.Version), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(decide));
        Assert.Equal("Pending", (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{view.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == filed.ApprovalId).Status);
        Assert.Equal(rows, await ChargesAsync());

        await LimitAsync(used + needed); // exactly at the limit
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(pending.ApprovalId, true, "seen", pending.Version), Ct);
        var onB = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{company.FolioId}", Ct)).Lines, l => l.Kind == "room");
        Assert.Equal((memo, needed - memo), (onB.AmountPaise, onB.TaxPaise));
    }

    /// <summary>FIX6 DEC-328 "Keep the night free": Rs 0.00 on the company folio, the memo follows, still one complimentary night; a Reception request carries the choice into the approval, the Owner decides it.</summary>
    [Fact]
    public async Task FIX6_DEC328_keep_the_night_free_and_a_request_carries_the_choice_into_the_approval()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var (staff, booking, _, company, guest, view, memo) = await CompNightAsync(s, "Comp Free Guest (fictional)", "9800000306", "1306");
        var night = Assert.Single(view.Lines, l => l.Kind == "room");
        // Reception asks to charge the company: a pending approval with the choice and the amount of the night
        var req = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Reception, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "charge"), Ct);
        Assert.Equal("PendingApproval", req.Status);
        var pending = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{view.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId);
        Assert.Equal(("line-move", "charge", memo), (pending.Action, pending.CompChoice, pending.AmountPaise));
        // the Owner rejects it, and Reception asks again to keep the night free
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(pending.ApprovalId, false, "keep it free", pending.Version), Ct);
        var again = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Reception, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "free"), Ct);
        var p2 = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{view.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == again.ApprovalId);
        Assert.Equal("free", p2.CompChoice);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(p2.ApprovalId, true, "seen", p2.Version), Ct);
        var onB = Assert.Single((await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{company.FolioId}", Ct)).Lines, l => l.Kind == "room");
        Assert.Equal((0L, 0, memo), (onB.AmountPaise, onB.TaxBps, onB.MemoPaise));   // free, the memo follows
        const string liveSql = "SELECT COUNT(*) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {0} AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL";
        Assert.Equal(1L, await s.CountAsync(string.Format(CultureInfo.InvariantCulture, liveSql, booking.ReservationId), Ct)); // counted once
        // to the guest folio: free, no choice asked (a second night would be needed to move again, so only the rule is checked on the unmoved stay in the domain tests)
        _ = guest;
    }

    /// <summary>
    /// FIX7 DEC-331 (F6-1, owner 22 Dec 2026): a night charged to the company (DEC-328 "Charge the company") is a charged line: a later rate change re-posts it as a charged night at the new rate on the same folio,
    /// never free again (before, the date still being covered by the complimentary record made it a Rs 0.00 night and the company's charge vanished).
    /// </summary>
    [Fact]
    public async Task FIX7_DEC331_a_night_charged_to_the_company_is_not_touched_when_the_rate_changes()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var (staff, booking, stay, company, _, view, memo) = await CompNightAsync(s, "Comp Rate Charge Guest (fictional)", "9800000307", "1307");
        var night = Assert.Single(view.Lines, l => l.Kind == "room");
        await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "charge"), Ct);
        const long newRate = 450000;
        Assert.NotEqual(newRate, memo);

        await Wire.CommandAsync<StayRateChangeResult>(staff.Owner, "ChangeStayRate", new ChangeStayRateRequest(stay.StayId, newRate, null, null, "today-next", "Rate corrected (test)"), Ct);

        var onB = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{company.FolioId}", Ct);
        var live = onB.Lines.Where(l => l.Kind == "room" && l.AmountPaise > 0 && l.MemoPaise is null && !l.Reversed).ToList();
        var charged = Assert.Single(live);                                         // the same charged line on folio B: not re-posted, not free
        Assert.Equal(memo, charged.AmountPaise);
        Assert.DoesNotContain(onB.Lines, l => l.Kind == "correction" && l.ReversesChargeId == charged.ChargeId);
        Assert.True(charged.TaxBps > 0 && charged.TaxPaise > 0);
        Assert.DoesNotContain(onB.Lines, l => l.Kind == "room" && l.AmountPaise == 0 && l.MemoPaise is not null && l.ReversesChargeId is null && l.ChargeId != night.ChargeId && l.ServiceDate == night.ServiceDate);
        // money: the stay's room money is the new rate once (nothing free, nothing lost)
        Assert.Equal(memo, Convert.ToInt64(await s.ScalarAsync($"SELECT ISNULL(SUM(c.amount_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.kind = 'room' AND c.reversed_by_charge_id IS NULL", Ct), CultureInfo.InvariantCulture));
        const string liveSql = "SELECT COUNT(*) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {0} AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL";
        Assert.Equal(0L, await s.CountAsync(string.Format(CultureInfo.InvariantCulture, liveSql, booking.ReservationId), Ct));   // no live memo row: a sold night, not a complimentary one
    }

    /// <summary>
    /// FIX7 DEC-333 (F6-3, owner 22 Dec 2026): "Charge the company" on a company folio with a per-night cap follows the cap like any other night (SF2B cap rules, DEC-303): the company up to the cap, the rest on folio A,
    /// both at the full night's GST slab, tax of the pair = tax of the night, one night counted.
    /// </summary>
    [Fact]
    public async Task FIX7_DEC333_charge_the_company_follows_the_per_night_cap()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var (staff, booking, _, company, _, view, memo) = await CompNightAsync(s, "Comp Cap Guest (fictional)", "9800000308", "1308");
        var night = Assert.Single(view.Lines, l => l.Kind == "room");
        var cap = memo / 2 / 100 * 100;                                              // whole rupees, under the night
        Assert.True(cap > 0 && cap < memo);
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "SetFolioRouting", new SetFolioRoutingRequest(booking.ReservationId, company.Seq, ["room", "extras"], "Cap the room", cap), Ct);

        await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "charge"), Ct);

        var b = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{company.FolioId}", Ct);
        var companyShare = Assert.Single(b.Lines, l => l.Kind == "room" && l.AmountPaise > 0);
        Assert.Equal(cap, companyShare.AmountPaise);
        Assert.Null(companyShare.MemoPaise);
        var a = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{view.FolioId}", Ct);
        var rest = Assert.Single(a.Lines, l => l.Kind == "room" && l.AmountPaise > 0 && l.NightRestOfChargeId == companyShare.ChargeId);   // the guest's share on folio A, linked to the company's
        Assert.Equal(memo - cap, rest.AmountPaise);
        Assert.Equal(companyShare.TaxBps, rest.TaxBps);
        long Tax(long amount, int bps) => (amount * bps + (amount >= 0 ? 5000 : -5000)) / 10000;
        Assert.Equal(Tax(memo, companyShare.TaxBps), companyShare.TaxPaise + rest.TaxPaise);   // tax of the pair = tax of the night
        Assert.Equal(memo, Convert.ToInt64(await s.ScalarAsync($"SELECT ISNULL(SUM(c.amount_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.kind = 'room'", Ct), CultureInfo.InvariantCulture));
        // one night: the same two GST snapshots add up to the night's tax (CGST + SGST)
        Assert.Equal(Tax(memo, companyShare.TaxBps), Convert.ToInt64(await s.ScalarAsync($"SELECT ISNULL(SUM(g.tax_paise), 0) FROM tax.charge_gst g JOIN bill.charge c ON c.charge_id = g.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {booking.ReservationId} AND c.kind = 'room' AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL", Ct), CultureInfo.InvariantCulture));
    }

    /// <summary>FIX7 F6-4 / F6-5: the audit and the request text of a complimentary move say rupees, never raw paise; the approval of a kept-free move carries the memo value (as the prototype now does).</summary>
    [Fact]
    public async Task FIX7_F64_F65_audit_text_is_in_rupees_and_a_kept_free_approval_carries_the_memo()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var (staff, booking, _, company, _, view, memo) = await CompNightAsync(s, "Comp Text Guest (fictional)", "9800000309", "1309");
        var night = Assert.Single(view.Lines, l => l.Kind == "room");
        var rupees = new Hcc.Domain.Money.Paise(memo).ToString();
        var req = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Reception, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "free"), Ct);
        var apr = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{view.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId);
        Assert.Equal(memo, apr.AmountPaise);                                                           // F6-5: the memo value, as the prototype
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "seen", apr.Version), Ct);
        var audit = Convert.ToString(await s.ScalarAsync("SELECT TOP (1) detail FROM plat.audit_event WHERE action = 'CHARGE_MOVED' ORDER BY 1 DESC", Ct), CultureInfo.InvariantCulture)!;
        Assert.Contains("kept free", audit, StringComparison.Ordinal);
        Assert.Contains(rupees, audit, StringComparison.Ordinal);                                      // F6-4: "₹3,000" and not "memo 300000"
        Assert.DoesNotContain($"memo {memo}", audit, StringComparison.Ordinal);
    }

    /// <summary>
    /// FIX8 R7-3 (DEC-331 by the line's own mark, migration 4990): a night charged to the company is never re-priced by a rate change, also AFTER the complimentary record is revoked, and the mark survives a later move
    /// of the line to another folio.
    /// </summary>
    [Fact]
    public async Task FIX8_R73_a_company_charged_night_is_not_re_priced_after_a_revoke_and_after_a_later_move()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var (staff, booking, stay, company, _, view, memo) = await CompNightAsync(s, "Comp Revoke Guest (fictional)", "9800000310", "1310");
        var night = Assert.Single(view.Lines, l => l.Kind == "room");
        await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, night.ChargeId, company.Seq, "Company is the host", null, "charge"), Ct);
        Assert.Equal(1L, await s.CountAsync("SELECT COUNT(*) FROM bill.charge_company_charged", Ct));                    // the mark of the charged line
        await Wire.CommandAsync<StayComplimentaryResult>(staff.Owner, "RevokeStayComplimentary", new RevokeStayComplimentaryRequest(booking.ReservationId, "guest will pay from tonight"), Ct);

        async Task<FolioLineView> LiveRoomAsync(long folioId)
        {
            var f = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{folioId}", Ct);
            return Assert.Single(f.Lines, l => l.Kind == "room" && l.AmountPaise > 0 && !l.Reversed);
        }

        const long newRate = 450000;
        await Wire.CommandAsync<StayRateChangeResult>(staff.Owner, "ChangeStayRate", new ChangeStayRateRequest(stay.StayId, newRate, null, null, "today-next", "Rate corrected (test)"), Ct);
        var onB = await LiveRoomAsync(company.FolioId);
        Assert.Equal((memo, night.ServiceDate), (onB.AmountPaise, onB.ServiceDate));                                       // R7-3: not re-priced after the revoke

        // a later move of the charged night to the guest folio keeps the mark, and a second rate change leaves it alone
        await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(booking.ReservationId, onB.ChargeId, 1, "Guest pays this one after all"), Ct);
        Assert.Equal(2L, await s.CountAsync("SELECT COUNT(*) FROM bill.charge_company_charged", Ct));
        await Wire.CommandAsync<StayRateChangeResult>(staff.Owner, "ChangeStayRate", new ChangeStayRateRequest(stay.StayId, 500000, null, null, "today-next", "Rate corrected again (test)"), Ct);
        var onA = await LiveRoomAsync(view.FolioId);
        Assert.Equal(memo, onA.AmountPaise);
    }
}

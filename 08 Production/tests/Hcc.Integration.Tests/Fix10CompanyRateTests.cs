using System.Globalization;
using System.Net;
using Hcc.Application.Stays;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// FIX10 point 11: an in-house RATE INCREASE on an unsplit company stay is held to the company's limit (nights not posted yet included). Refused (409 CREDIT_LIMIT, nothing saved,
/// an approval stays Pending) only when the increase raises the exposure beyond the limit; exactly at the limit passes; a lower rate passes even when the company is over.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Fix10CompanyRateTests
{
    private const long Step = 100_000;            // Rs 1,000 more per night; both rates stay in the 5 % room slab
    private const long StepWithTax = 105_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string Seed = SfGoldenTests.Seed.Replace("VALUES (@p, '201', @t);", "VALUES (@p, '201', @t), (@p, '202', @t), (@p, '203', @t);", StringComparison.Ordinal);

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    private sealed record World(HccServer S, EndToEndTests.Staff Staff, ReservationResult Booking, CheckInResult Stay, long Company, long Rate)
    {
        /// <summary>What the company owes or will owe, as the server says it.</summary>
        public async Task<long> UsedAsync() => (await Wire.GetAsync<CompanyBookView>(Staff.Owner, "/groups/companies", Ct)).Companies.Single(c => c.CompanyId == Company).Credit!.ExposurePaise;

        public Task LimitAsync(long limit) => S.ScalarAsync(string.Format(CultureInfo.InvariantCulture, "UPDATE grp.company_account SET credit_limit_paise = {0} WHERE company_id = {1}", limit, Company), Ct);

        /// <summary>Everything a rate change writes: the reservation's rate, its night prices, its departure and the change log.</summary>
        public async Task<string> SavedAsync() => Convert.ToString(await S.ScalarAsync(string.Format(CultureInfo.InvariantCulture, """
            SELECT CONCAT(r.nightly_rate_paise, '|', r.departure, '|', r.room_id, '|',
                   (SELECT SUM(n.rate_paise) FROM inv.reservation_night n WHERE n.reservation_id = r.reservation_id), '|',
                   (SELECT COUNT(*) FROM gst.stay_rate_change), '|', (SELECT COUNT(*) FROM bill.charge))
              FROM inv.reservation r WHERE r.reservation_id = {0}
            """, Booking.ReservationId), Ct), CultureInfo.InvariantCulture)!;
    }

    /// <summary>Room 202 booked to the company for 27-29 Oct (two nights, none posted), checked in.</summary>
    private static async Task<World> WorldAsync(HccServer s, string phone)
    {
        var fx = SfGoldenTests.Fixture();
        var staff = await EndToEndTests.SignInStaffAsync(s);
        var run = await SfGoldenTests.RunAsync(s, staff, fx, checkout: false);
        await s.ScalarAsync($"UPDATE grp.company_account SET credit_limit_paise = 100000000 WHERE company_id = {run.CompanyId}", Ct);
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-27", "2026-10-29", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation",
            new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Rise Guest (fictional)", phone), room, Company: new CompanyInput("Company", null, run.CompanyId)), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Rise Guest (fictional)", phone, Address: "8 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: phone[^4..])), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var rate = Convert.ToInt64(await s.ScalarAsync($"SELECT nightly_rate_paise FROM inv.reservation WHERE reservation_id = {booking.ReservationId}", Ct), CultureInfo.InvariantCulture);
        Assert.True(rate + Step <= 750_000, "fixture rate moved out of the 5 % slab");
        return new World(s, staff, booking, stay, run.CompanyId, rate);
    }

    private static ChangeStayRateRequest Change(World w, long rate) => new(w.Stay.StayId, rate, null, null, "today-next", "Rate corrected (test)");

    [Fact]
    public async Task FIX10_a_higher_rate_is_refused_one_paisa_over_the_limit_and_passes_exactly_at_it()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000310");
        var limit = await w.UsedAsync() + (2 * StepWithTax);
        var saved = await w.SavedAsync();

        await w.LimitAsync(limit - 1);
        var over = await Wire.CommandFailsAsync(w.Staff.Owner, "ChangeStayRate", Change(w, w.Rate + Step), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
        Assert.Equal(saved, await w.SavedAsync());

        await w.LimitAsync(limit);
        await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Owner, "ChangeStayRate", Change(w, w.Rate + Step), Ct);
        Assert.Equal(limit, await w.UsedAsync());

        await w.LimitAsync(100); // already over its limit: a lower rate still passes
        await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Owner, "ChangeStayRate", Change(w, w.Rate), Ct);
    }

    [Fact]
    public async Task FIX10_through_an_approval_a_rise_over_the_limit_is_refused_and_the_request_stays_pending()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000311");
        var limit = await w.UsedAsync() + (2 * StepWithTax);
        var saved = await w.SavedAsync();
        await w.LimitAsync(limit - 1);

        var filed = await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Reception, "ChangeStayRate", Change(w, w.Rate + Step), Ct);
        Assert.Equal("PendingApproval", filed.Status);
        async Task<ApprovalView> ApprovalAsync() => (await Wire.GetAsync<FolioView>(w.Staff.Owner, $"/folios/{w.Stay.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == filed.ApprovalId);
        var pending = await ApprovalAsync();
        var refused = await Wire.CommandFailsAsync(w.Staff.Owner, "DecideApproval", new DecideApprovalRequest(pending.ApprovalId, true, "seen", pending.Version), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(refused));
        Assert.Equal("Pending", (await ApprovalAsync()).Status);
        Assert.Equal(saved, await w.SavedAsync());

        await w.LimitAsync(limit);
        await Wire.CommandAsync<ApprovalResult>(w.Staff.Owner, "DecideApproval", new DecideApprovalRequest(pending.ApprovalId, true, "seen", pending.Version), Ct);
        Assert.Equal(limit, await w.UsedAsync());
    }

    [Fact]
    public async Task FIX10_a_room_move_with_a_higher_rate_is_judged_the_same_way()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000312");
        var to = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '203'", Ct);
        var limit = await w.UsedAsync() + (2 * StepWithTax);
        var saved = await w.SavedAsync();
        var move = new MoveRoomRequest(w.Stay.StayId, w.Stay.StayVersion, to, "Better room", "change", w.Rate + Step);

        await w.LimitAsync(limit - 1);
        var over = await Wire.CommandFailsAsync(w.Staff.Owner, "MoveRoom", move, HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
        Assert.Equal(saved, await w.SavedAsync());

        await w.LimitAsync(limit);
        await Wire.CommandAsync<MoveRoomResult>(w.Staff.Owner, "MoveRoom", move, Ct);
        Assert.Equal(limit, await w.UsedAsync());
    }

    /// <summary>Only the rise is judged on an extension: the added night at the agreed rate is not itself a refusal (unchanged), the higher rate on all three nights is.</summary>
    [Fact]
    public async Task FIX10_an_extension_with_a_higher_rate_judges_the_rise_only()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000313");
        var night = w.Rate + (w.Rate * 500 / 10_000);
        var limit = await w.UsedAsync() + night + (3 * StepWithTax);
        var saved = await w.SavedAsync();
        var extend = new ExtendStayRequest(w.Stay.StayId, w.Stay.StayVersion, "2026-10-30", "Stays on", "change", w.Rate + Step);

        await w.LimitAsync(limit - 1);
        var over = await Wire.CommandFailsAsync(w.Staff.Owner, "ExtendStay", extend, HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
        Assert.Equal(saved, await w.SavedAsync());

        await w.LimitAsync(limit);
        await Wire.CommandAsync<ChangeStayDatesResult>(w.Staff.Owner, "ExtendStay", extend, Ct);
        Assert.Equal(limit, await w.UsedAsync());
    }
}

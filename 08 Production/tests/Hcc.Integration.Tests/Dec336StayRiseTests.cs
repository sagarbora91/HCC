using System.Globalization;
using System.Net;
using Hcc.Application.Stays;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Catalogue;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// DEC-336: the company limit is checked on every rise of a stay, also when guests are added, the stay is extended at the same rate or the meal plan changes. Exactly at the limit
/// passes, one paisa less refuses and saves nothing, a change that raises nothing passes even over the limit.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Dec336StayRiseTests
{
    private const long Night = 315_000; // Rs 3,000 + 5 %

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string Seed = SfGoldenTests.Seed.Replace("VALUES (@p, '201', @t);", "VALUES (@p, '201', @t), (@p, '202', @t);", StringComparison.Ordinal);

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    private sealed record World(HccServer S, EndToEndTests.Staff Staff, ReservationResult Booking, CheckInResult Stay, long Master, long Group, string GroupVersion)
    {
        public async Task<long> UsedAsync(long company) => (await Wire.GetAsync<CompanyBookView>(Staff.Owner, "/groups/companies", Ct)).Companies.Single(c => c.CompanyId == company).Credit!.ExposurePaise;

        public Task LimitAsync(long company, long limit) => S.ScalarAsync(string.Format(CultureInfo.InvariantCulture, "UPDATE grp.company_account SET credit_limit_paise = {0} WHERE company_id = {1}", limit, company), Ct);

        public async Task<string> SavedAsync() => Convert.ToString(await S.ScalarAsync(string.Format(CultureInfo.InvariantCulture, """
            SELECT CONCAT(r.nightly_rate_paise, '|', r.adults, '|', r.children, '|', r.departure, '|', (SELECT COUNT(*) FROM inv.reservation_night n WHERE n.reservation_id = r.reservation_id), '|',
                   (SELECT SUM(n.rate_paise) FROM inv.reservation_night n WHERE n.reservation_id = r.reservation_id), '|', (SELECT meal_plan_id FROM bill.reservation_meal_plan p WHERE p.reservation_id = r.reservation_id), '|',
                   (SELECT COUNT(*) FROM gst.stay_rate_change), '|', (SELECT COUNT(*) FROM bill.charge), '|', (SELECT COUNT(*) FROM bill.approval))
              FROM inv.reservation r WHERE r.reservation_id = {0}
            """, Booking.ReservationId), Ct), CultureInfo.InvariantCulture)!;

        /// <summary>The change raises <paramref name="company"/> by <paramref name="rise"/>: refused one paisa under, nothing saved; accepted exactly at the limit.</summary>
        public async Task RiseIsJudgedAsync(long company, long rise, string command, Func<Task<object>> request)
        {
            var limit = await UsedAsync(company) + rise;
            var saved = await SavedAsync();
            await LimitAsync(company, limit - 1);
            var over = await Wire.CommandFailsAsync(Staff.Owner, command, await request(), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
            Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
            Assert.Equal(saved, await SavedAsync());
            await LimitAsync(company, limit);
            await Wire.CommandAsync<object>(Staff.Owner, command, await request(), Ct);
            Assert.Equal(limit, await UsedAsync(company));
        }

        public async Task RouteAsync(string category, string target)
        {
            var version = await S.ScalarAsync($"SELECT row_ver FROM grp.group_account WHERE group_id = {Group}", Ct);
            await Wire.CommandAsync<GroupResult>(Staff.Owner, "SetGroupRouting",
                new SetGroupRoutingRequest(Group, VersionToken.ToWire((byte[])version!), Booking.ReservationId, category, target), Ct);
        }

        public async Task<object> ExtendAsync(string departure)
        {
            var version = await S.ScalarAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {Stay.StayId}", Ct);
            return new ExtendStayRequest(Stay.StayId, VersionToken.ToWire((byte[])version!), departure, "Stays on (test)");
        }

        public ChangeStayRateRequest Guests(int children) => new(Stay.StayId, null, null, children, "today-next", "Guest count corrected (test)");

        public SetReservationMealPlanRequest Plan(string? code) => new(Booking.ReservationId, code);
    }

    private static async Task<long> CompanyAsync(EndToEndTests.Staff staff, string name, string gstin)
        => (await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, name, gstin, City: "Latur", CreditLimitPaise: 100_000_000), Ct)).CompanyId;

    /// <summary>Room 202 from 24 Oct, checked in, at Rs 3,000, a member of a company-billed group master; the plans MAP (Rs 750 a head) and MPX (Rs 200), both separate.</summary>
    private static async Task<World> WorldAsync(HccServer s, string phone, string departure = "2026-10-26")
    {
        var staff = await EndToEndTests.SignInStaffAsync(s);
        var master = await CompanyAsync(staff, "Master Co (fictional)", "27AAFCD1234L1Z3");
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", departure, 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation",
            new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Member Guest (fictional)", phone), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto("Member Guest (fictional)", phone, Address: "8 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: phone[^4..])), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        foreach (var (code, price) in new[] { ("MAP", 75_000L), ("MPX", 20_000L) })
            await Wire.CommandAsync<object>(staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, code, code + " (test)", ["B", "D"], "separate", null, [new DatedAmount("2026-10-24", price)]), Ct);
        var group = await Wire.CommandAsync<GroupResult>(staff.Owner, "CreateGroup",
            new CreateGroupRequest("Marriage party (fictional)", null, "Organiser (fictional)", "Master Co (fictional)", "Accounts desk", CompanyId: master), Ct);
        var attached = await Wire.CommandAsync<GroupResult>(staff.Owner, "AttachGroupMember", new GroupMemberRequest(group.GroupId, group.Version, booking.ReservationId), Ct);
        return new World(s, staff, booking, stay, master, group.GroupId, attached.Version);
    }

    [Fact]
    public async Task A_child_added_on_MAP_raises_11812_50_to_14175_and_is_held_to_the_limit()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000360", "2026-10-27");
        await w.RouteAsync("extras", "master");
        await Wire.CommandAsync<ReservationMealPlanResult>(w.Staff.Owner, "SetReservationMealPlan", w.Plan("MAP"), Ct);
        Assert.Equal(1_181_250, await w.UsedAsync(w.Master));
        await w.RiseIsJudgedAsync(w.Master, 236_250, "ChangeStayRate", () => Task.FromResult<object>(w.Guests(1)));
        Assert.Equal(1_417_500, await w.UsedAsync(w.Master));

        await w.LimitAsync(w.Master, 100); // already over: fewer guests raise nothing
        await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Owner, "ChangeStayRate", w.Guests(0), Ct);
        await w.RouteAsync("extras", "guest"); // and a child whose meals the guest pays raises nothing for the company
        await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Owner, "ChangeStayRate", w.Guests(1), Ct);
    }

    [Fact]
    public async Task One_more_night_at_the_same_rate_adds_2100_to_the_group_company_and_is_held_to_the_limit()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000361");
        await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Owner, "ChangeStayRate", new ChangeStayRateRequest(w.Stay.StayId, 200_000, null, null, "today-next", "Agreed rate (test)"), Ct);
        Assert.Equal(2 * 210_000, await w.UsedAsync(w.Master));
        await w.RiseIsJudgedAsync(w.Master, 210_000, "ExtendStay", () => w.ExtendAsync("2026-10-27"));

        await w.RouteAsync("room", "guest");
        await w.LimitAsync(w.Master, 0); // nothing of the added night reaches the company
        await Wire.CommandAsync<ChangeStayDatesResult>(w.Staff.Owner, "ExtendStay", await w.ExtendAsync("2026-10-28"), Ct);
    }

    [Fact]
    public async Task A_dearer_meal_plan_adds_420_when_extras_go_to_the_master_and_nothing_when_the_guest_pays()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000362");
        await w.LimitAsync(w.Master, 0); // over the limit, extras paid by the guest (the default route): the plan is not the company's
        await Wire.CommandAsync<ReservationMealPlanResult>(w.Staff.Owner, "SetReservationMealPlan", w.Plan("MPX"), Ct);
        Assert.Equal(2 * Night, await w.UsedAsync(w.Master));
        await Wire.CommandAsync<ReservationMealPlanResult>(w.Staff.Owner, "SetReservationMealPlan", w.Plan(null), Ct);

        await w.LimitAsync(w.Master, 100_000_000);
        await w.RouteAsync("extras", "master");
        await w.RiseIsJudgedAsync(w.Master, 42_000, "SetReservationMealPlan", () => Task.FromResult<object>(w.Plan("MPX")));

        await w.LimitAsync(w.Master, 100); // already over: dropping the plan raises nothing
        await Wire.CommandAsync<ReservationMealPlanResult>(w.Staff.Owner, "SetReservationMealPlan", w.Plan(null), Ct);
        Assert.Equal(2 * Night, await w.UsedAsync(w.Master));
    }

    /// <summary>
    /// Audit N1 (not reachable through a command: the folio's company is set in the database): the block company with a folio of its own on the stay is left to ONE check, the
    /// whole-figure watch. The figure of such a stay is the company's folio (as the facts read it), so this pins that taking d7 away leaves the rise judged.
    /// </summary>
    [Fact]
    public async Task N1_the_group_company_with_its_own_folio_is_still_judged()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000363");
        var other = await CompanyAsync(w.Staff, "Room Co (fictional)", "27AABCK5678M1Z9");
        await Wire.CommandAsync<FolioCommandResult>(w.Staff.Owner, "OpenFolio",
            new OpenFolioRequest(w.Booking.ReservationId, "company", other, null, null, null, ["room"], "Company pays the room"), Ct);
        await s.ScalarAsync($"UPDATE bill.folio SET payer_company_id = {w.Master} WHERE reservation_id = {w.Booking.ReservationId} AND payer_company_id = {other}", Ct);

        var change = new ChangeStayRateRequest(w.Stay.StayId, 400_000, null, null, "today-next", "Rate corrected (test)");
        await w.RiseIsJudgedAsync(w.Master, 2 * 105_000, "ChangeStayRate", () => Task.FromResult<object>(change));
    }
}

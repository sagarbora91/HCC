using System.Globalization;
using System.Net;
using Microsoft.Data.SqlClient;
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
/// DEC-335 with FIX10 point 11: an in-house rate increase of a group member is held to the limit of the company billed by the group master (the member's agreed nights are in its
/// exposure), also when only the rest above a split folio's per-night cap reaches the master, and a member billed to its own company is judged against that company for its own share.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Dec335GroupRateTests
{
    private const long Step = 100_000;          // Rs 1,000 more per night, inside the 5 % room slab
    private const long StepWithTax = 105_000;
    private const long Rate = 300_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string Seed = SfGoldenTests.Seed.Replace("VALUES (@p, '201', @t);", "VALUES (@p, '201', @t), (@p, '202', @t), (@p, '203', @t);", StringComparison.Ordinal);

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    private sealed record World(HccServer S, EndToEndTests.Staff Staff, ReservationResult Booking, CheckInResult Stay, long Master, long? Own, long Group, string GroupVersion)
    {
        public async Task<long> UsedAsync(long company) => (await Wire.GetAsync<CompanyBookView>(Staff.Owner, "/groups/companies", Ct)).Companies.Single(c => c.CompanyId == company).Credit!.ExposurePaise;

        public Task LimitAsync(long company, long limit) => S.ScalarAsync(string.Format(CultureInfo.InvariantCulture, "UPDATE grp.company_account SET credit_limit_paise = {0} WHERE company_id = {1}", limit, company), Ct);

        public async Task<string> SavedAsync() => Convert.ToString(await S.ScalarAsync(string.Format(CultureInfo.InvariantCulture, """
            SELECT CONCAT(r.nightly_rate_paise, '|', (SELECT SUM(n.rate_paise) FROM inv.reservation_night n WHERE n.reservation_id = r.reservation_id), '|',
                   (SELECT COUNT(*) FROM gst.stay_rate_change), '|', (SELECT COUNT(*) FROM bill.charge))
              FROM inv.reservation r WHERE r.reservation_id = {0}
            """, Booking.ReservationId), Ct), CultureInfo.InvariantCulture)!;

        public Task<StayRateChangeResult> RateAsync(long rate) => Wire.CommandAsync<StayRateChangeResult>(Staff.Owner, "ChangeStayRate", Change(rate), Ct);

        public ChangeStayRateRequest Change(long rate) => new(Stay.StayId, rate, null, null, "today-next", "Rate corrected (test)");

        /// <summary>One paisa over the company's limit after the rise is refused with nothing saved; exactly at the limit passes.</summary>
        public async Task RiseIsJudgedAsync(long company, long rate, long rise)
        {
            var limit = await UsedAsync(company) + rise;
            var saved = await SavedAsync();
            await LimitAsync(company, limit - 1);
            var over = await Wire.CommandFailsAsync(Staff.Owner, "ChangeStayRate", Change(rate), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
            Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
            Assert.Equal(saved, await SavedAsync());
            await LimitAsync(company, limit);
            await RateAsync(rate);
            Assert.Equal(limit, await UsedAsync(company));
        }
    }

    private static async Task<long> CompanyAsync(EndToEndTests.Staff staff, string name, string gstin)
        => (await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, name, gstin, City: "Latur", CreditLimitPaise: 100_000_000), Ct)).CompanyId;

    /// <summary>Room 202, 24-26 Oct (two nights, none posted), a member of a company-billed group master, checked in, at Rs 3,000.</summary>
    private static async Task<World> WorldAsync(HccServer s, string phone, bool ownCompany = false, bool billedToMaster = false, bool checkIn = true)
    {
        var staff = await EndToEndTests.SignInStaffAsync(s);
        var master = await CompanyAsync(staff, "Master Co (fictional)", "27AAFCD1234L1Z3");
        long? own = ownCompany ? await CompanyAsync(staff, "Own Co (fictional)", "27AABCK5678M1Z9") : billedToMaster ? master : null;
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-26", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation",
            new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput("Member Guest (fictional)", phone), room,
                Company: own is null ? null : new CompanyInput("Own", null, own)), Ct);
        CheckInResult stay = null!;
        if (checkIn)
        {
            var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
            await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
                new GuestDraftDto("Member Guest (fictional)", phone, Address: "8 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: phone[^4..])), Ct);
            details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
            stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        }

        var group = await Wire.CommandAsync<GroupResult>(staff.Owner, "CreateGroup",
            new CreateGroupRequest("Marriage party (fictional)", null, "Organiser (fictional)", "Master Co (fictional)", "Accounts desk", CompanyId: master), Ct);
        var attached = await Wire.CommandAsync<GroupResult>(staff.Owner, "AttachGroupMember", new GroupMemberRequest(group.GroupId, group.Version, booking.ReservationId), Ct);
        var w = new World(s, staff, booking, stay, master, own, group.GroupId, attached.Version);
        Assert.Equal(Rate, Convert.ToInt64(await s.ScalarAsync($"SELECT nightly_rate_paise FROM inv.reservation WHERE reservation_id = {booking.ReservationId}", Ct), CultureInfo.InvariantCulture));
        return w;
    }

    [Fact]
    public async Task A_higher_rate_of_a_group_member_is_judged_against_the_master_companys_limit()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000320");
        Assert.Equal(2 * (Rate + 15_000), await w.UsedAsync(w.Master));
        await w.RiseIsJudgedAsync(w.Master, Rate + Step, 2 * StepWithTax);

        await w.LimitAsync(w.Master, 100); // already over: a lower rate still passes
        await w.RateAsync(Rate);
    }

    /// <summary>Room routed to a second company's folio capped at Rs 2,500: the master carries Rs 500 + 5 % = Rs 525 a night, and the rise above the cap.</summary>
    [Fact]
    public async Task With_the_room_on_a_capped_folio_the_master_company_is_held_for_the_rest_above_the_cap()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000321");
        var capCo = await CompanyAsync(w.Staff, "Cap Co (fictional)", "27AABCK5678M1Z9");
        await Wire.CommandAsync<FolioCommandResult>(w.Staff.Owner, "OpenFolio",
            new OpenFolioRequest(w.Booking.ReservationId, "company", capCo, null, null, null, ["room"], "Company pays the room to a cap", 250_000), Ct);
        Assert.Equal(2 * 52_500, await w.UsedAsync(w.Master));
        Assert.Equal(2 * 262_500, await w.UsedAsync(capCo));

        await w.RiseIsJudgedAsync(w.Master, Rate + Step, 2 * StepWithTax);
        Assert.Equal(2 * 262_500, await w.UsedAsync(capCo));
    }

    /// <summary>A bundled plan follows the room folio: the master carries only the rest of the night, at the slab of rate + add-on (Rs 7,400 + Rs 200 = 18 %).</summary>
    [Fact]
    public async Task With_a_bundled_plan_the_rest_above_the_cap_takes_the_slab_of_rate_and_add_on()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000322");
        await w.RateAsync(740_000);
        var capCo = await CompanyAsync(w.Staff, "Cap Co (fictional)", "27AABCK5678M1Z9");
        await Wire.CommandAsync<FolioCommandResult>(w.Staff.Owner, "OpenFolio",
            new OpenFolioRequest(w.Booking.ReservationId, "company", capCo, null, null, null, ["room"], "Company pays the room to a cap", 250_000), Ct);
        Assert.Equal(2 * 514_500, await w.UsedAsync(w.Master)); // 4,900 + 5 %
        await Wire.CommandAsync<object>(w.Staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, "CPT", "CPT (test)", ["B"], "bundled", null, [new DatedAmount("2026-10-24", 20_000)]), Ct);
        await Wire.CommandAsync<ReservationMealPlanResult>(w.Staff.Owner, "SetReservationMealPlan", new SetReservationMealPlanRequest(w.Booking.ReservationId, "CPT"), Ct);
        Assert.Equal(2 * 578_200, await w.UsedAsync(w.Master)); // 4,900 + 18 %; the plan itself is on the capped folio
    }

    [Fact]
    public async Task A_member_billed_to_its_own_company_holds_each_company_to_its_own_limit()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000323", ownCompany: true);
        var own = w.Own!.Value;
        Assert.Equal(0, await w.UsedAsync(own)); // room and its tax go to the master

        await w.LimitAsync(own, 100); // the member's own company does not carry the room: its limit does not stop the change
        await w.RiseIsJudgedAsync(w.Master, Rate + Step, 2 * StepWithTax);

        // the room of this member is now paid by the member (company Own): the master's limit no longer stops it, Own's does
        await w.LimitAsync(own, 100_000_000);
        await Wire.CommandAsync<GroupResult>(w.Staff.Owner, "SetGroupRouting",
            new SetGroupRoutingRequest(w.Group, w.GroupVersion, w.Booking.ReservationId, "room", "guest"), Ct);
        await w.LimitAsync(w.Master, 0);
        Assert.Equal(2 * (Rate + Step) * 105 / 100, await w.UsedAsync(own));
        await w.RiseIsJudgedAsync(own, Rate + (2 * Step), 2 * StepWithTax);
    }

    // ── audit of DEC-335 (F3, F7) ──

    /// <summary>The member is billed to the master's company and pays nothing through the master for the room: the figure the company holds is then its "stay", not the group.</summary>
    [Fact]
    public async Task F3_a_higher_rate_is_judged_when_the_room_of_a_member_of_the_companys_own_master_is_routed_to_the_guest()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000324", billedToMaster: true);
        await Wire.CommandAsync<GroupResult>(w.Staff.Owner, "SetGroupRouting", new SetGroupRoutingRequest(w.Group, w.GroupVersion, w.Booking.ReservationId, "room", "guest"), Ct);
        Assert.Equal(2 * (Rate + 15_000), await w.UsedAsync(w.Master));
        await w.RiseIsJudgedAsync(w.Master, Rate + Step, 2 * StepWithTax);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task F3_amending_the_dates_of_an_attached_member_is_judged_against_the_master_company(bool billedToMaster)
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000325", billedToMaster: billedToMaster, checkIn: false);
        var limit = await w.UsedAsync(w.Master) + Rate + 15_000; // one night more
        async Task<AmendReservationRequest> AmendAsync()
        {
            var d = await Wire.GetAsync<ReservationDetails>(w.Staff.Reception, $"/reservations/{w.Booking.ReservationId}", Ct);
            var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '202'", Ct);
            return new AmendReservationRequest(w.Booking.ReservationId, d.Version, "2026-10-24", "2026-10-27", room);
        }

        await w.LimitAsync(w.Master, limit - 1);
        var over = await Wire.CommandFailsAsync(w.Staff.Owner, "AmendReservation", await AmendAsync(), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
        await w.LimitAsync(w.Master, limit);
        await Wire.CommandAsync<ReservationResult>(w.Staff.Owner, "AmendReservation", await AmendAsync(), Ct);
        Assert.Equal(limit, await w.UsedAsync(w.Master));
    }

    /// <summary>
    /// F7: a booking locks the company first and then writes nights; a move or extension must take the same order. While another transaction holds the company row, the waiting
    /// extension must not yet have written the reservation's nights (else the two can deadlock).
    /// </summary>
    [Fact]
    public async Task F7_an_extension_with_a_higher_rate_locks_the_company_before_it_writes_the_nights()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000326");
        await using var holder = await s.Platform.Connections.OpenAsync(Ct);
        await using var held = (SqlTransaction)await holder.BeginTransactionAsync(Ct);
        await using (var lockCmd = new SqlCommand($"SELECT name FROM grp.company_account WITH (UPDLOCK, HOLDLOCK) WHERE company_id = {w.Master}", holder, held))
            await lockCmd.ExecuteScalarAsync(Ct);

        var extend = Wire.CommandAsync<ChangeStayDatesResult>(w.Staff.Owner, "ExtendStay",
            new ExtendStayRequest(w.Stay.StayId, w.Stay.StayVersion, "2026-10-27", "Stays on", "change", Rate + Step), Ct);
        for (var i = 0; i < 100 && await s.CountAsync("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0", Ct) == 0; i++)
            await Task.Delay(100, Ct);
        Assert.False(extend.IsCompleted, "the extension did not wait for the company");

        // would raise error 1222 (lock request time out) when the waiting extension already holds the nights it wrote
        var nights = await s.CountAsync($"SET LOCK_TIMEOUT 0; SELECT COUNT(*) FROM inv.reservation_night WITH (UPDLOCK) WHERE reservation_id = {w.Booking.ReservationId}; SET LOCK_TIMEOUT -1;", Ct);
        Assert.Equal(2, nights);

        await held.RollbackAsync(Ct);
        await extend;
    }

    /// <summary>
    /// N4: a revoke of a free stay locks every company that carries the stay in company-id order. While another transaction holds the lower one (the master's),
    /// the waiting revoke must not yet hold the higher one (the company folio's).
    /// </summary>
    [Fact]
    public async Task N4_stopping_a_free_stay_locks_the_companies_in_id_order()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000327");
        var extrasCo = await CompanyAsync(w.Staff, "Extras Co (fictional)", "27AABCK5678M1Z9");
        Assert.True(extrasCo > w.Master);
        await Wire.CommandAsync<FolioCommandResult>(w.Staff.Owner, "OpenFolio",
            new OpenFolioRequest(w.Booking.ReservationId, "company", extrasCo, null, null, null, ["extras"], "Company pays the extras"), Ct);
        await Wire.CommandAsync<StayComplimentaryResult>(w.Staff.Owner, "MarkStayComplimentary", new MarkStayComplimentaryRequest(w.Booking.ReservationId, "guest of the house (test)"), Ct);

        await using var holder = await s.Platform.Connections.OpenAsync(Ct);
        await using var held = (SqlTransaction)await holder.BeginTransactionAsync(Ct);
        await using (var lockCmd = new SqlCommand($"SELECT name FROM grp.company_account WITH (UPDLOCK, HOLDLOCK) WHERE company_id = {w.Master}", holder, held))
            await lockCmd.ExecuteScalarAsync(Ct);

        var revoke = Wire.CommandAsync<StayComplimentaryResult>(w.Staff.Owner, "RevokeStayComplimentary", new RevokeStayComplimentaryRequest(w.Booking.ReservationId, "guest will pay from tonight"), Ct);
        for (var i = 0; i < 100 && await s.CountAsync("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0", Ct) == 0; i++)
            await Task.Delay(100, Ct);
        Assert.False(revoke.IsCompleted, "the revoke did not wait for the company");

        // would raise error 1222 (lock request time out) when the waiting revoke already holds the higher company
        Assert.Equal(1, await s.CountAsync($"SET LOCK_TIMEOUT 0; SELECT COUNT(*) FROM grp.company_account WITH (UPDLOCK) WHERE company_id = {extrasCo}; SET LOCK_TIMEOUT -1;", Ct));

        await held.RollbackAsync(Ct);
        await revoke;
    }

    // ── fix round 10, audit corrections ──

    /// <summary>F2: the child added with the higher rate also eats: the meal plan of the unposted nights is judged with the new guest count.</summary>
    [Fact]
    public async Task R10_F2_a_higher_rate_with_one_child_added_is_judged_with_the_new_guest_count()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000328");
        await Wire.CommandAsync<object>(w.Staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, "MAP", "MAP (test)", ["B", "D"], "separate", null, [new DatedAmount("2026-10-24", 40_000)]), Ct);
        await Wire.CommandAsync<ReservationMealPlanResult>(w.Staff.Owner, "SetReservationMealPlan", new SetReservationMealPlanRequest(w.Booking.ReservationId, "MAP"), Ct);
        await Wire.CommandAsync<object>(w.Staff.Owner, "SetGroupRouting", new SetGroupRoutingRequest(w.Group, w.GroupVersion, w.Booking.ReservationId, "extras", "master"), Ct);

        var rateOnly = await w.UsedAsync(w.Master) + (2 * StepWithTax);
        await w.LimitAsync(w.Master, rateOnly);
        var change = w.Change(Rate + Step) with { Children = 1 };
        var over = await Wire.CommandFailsAsync(w.Staff.Owner, "ChangeStayRate", change, HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
        await w.LimitAsync(w.Master, 100_000_000);
        await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Owner, "ChangeStayRate", change, Ct);
        Assert.True(await w.UsedAsync(w.Master) > rateOnly);
    }

    /// <summary>F4: a rate change locks every company that carries the stay in company-id order, the company folio's after the master's.</summary>
    [Fact]
    public async Task R10_F4_a_rate_change_locks_the_companies_in_id_order()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000329");
        var extrasCo = await CompanyAsync(w.Staff, "Extras Co (fictional)", "27AABCK5678M1Z9");
        await Wire.CommandAsync<FolioCommandResult>(w.Staff.Owner, "OpenFolio",
            new OpenFolioRequest(w.Booking.ReservationId, "company", extrasCo, null, null, null, ["extras"], "Company pays the extras"), Ct);

        await using var holder = await s.Platform.Connections.OpenAsync(Ct);
        await using var held = (SqlTransaction)await holder.BeginTransactionAsync(Ct);
        await using (var lockCmd = new SqlCommand($"SELECT name FROM grp.company_account WITH (UPDLOCK, HOLDLOCK) WHERE company_id = {w.Master}", holder, held))
            await lockCmd.ExecuteScalarAsync(Ct);

        var change = w.RateAsync(Rate + Step);
        for (var i = 0; i < 100 && await s.CountAsync("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0", Ct) == 0; i++)
            await Task.Delay(100, Ct);
        Assert.False(change.IsCompleted, "the rate change did not wait for the company");
        Assert.Equal(1, await s.CountAsync($"SET LOCK_TIMEOUT 0; SELECT COUNT(*) FROM grp.company_account WITH (UPDLOCK) WHERE company_id = {extrasCo}; SET LOCK_TIMEOUT -1;", Ct));

        await held.RollbackAsync(Ct);
        await change;
    }

    /// <summary>F5: Rs 3,000 posted tonight and Rs 3,500 agreed next: Rs 3,400 "tonight and later" is below the current rate but raises the figure from Rs 6,825 to Rs 7,140.</summary>
    [Fact]
    public async Task R10_F5_a_rate_below_the_current_one_but_above_the_posted_night_is_judged()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000330");
        await Wire.CommandAsync<ChargeResult>(w.Staff.Owner, "PostRoomNight", new PostRoomNightRequest(w.Stay.StayId, new DateOnly(2026, 10, 24)), Ct);
        await Wire.CommandAsync<StayRateChangeResult>(w.Staff.Owner, "ChangeStayRate", w.Change(350_000) with { Scope = "next" }, Ct);
        Assert.Equal(682_500, await w.UsedAsync(w.Master));

        await w.LimitAsync(w.Master, 682_500);
        var over = await Wire.CommandFailsAsync(w.Staff.Owner, "ChangeStayRate", w.Change(340_000), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", ReasonOf(over));
        await w.LimitAsync(w.Master, 714_000);
        await w.RateAsync(340_000);
        Assert.Equal(714_000, await w.UsedAsync(w.Master));
    }

    /// <summary>Two companies on one stay: a block member whose room sits on company folio B. The rise is that company's; the master's figure does not move.</summary>
    [Fact]
    public async Task R10_a_block_member_with_the_room_on_company_folio_b_is_judged_against_that_company()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        var w = await WorldAsync(s, "9800000332");
        var roomCo = await CompanyAsync(w.Staff, "Room Co (fictional)", "27AABCK5678M1Z9");
        await Wire.CommandAsync<FolioCommandResult>(w.Staff.Owner, "OpenFolio",
            new OpenFolioRequest(w.Booking.ReservationId, "company", roomCo, null, null, null, ["room"], "Company pays the room"), Ct);
        var master = await w.UsedAsync(w.Master);
        var limit = await w.UsedAsync(roomCo) + (2 * StepWithTax);
        await w.LimitAsync(roomCo, limit - 1);
        await Wire.CommandFailsAsync(w.Staff.Owner, "ChangeStayRate", w.Change(Rate + Step), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        await w.LimitAsync(roomCo, limit);
        await w.RateAsync(Rate + Step);
        Assert.Equal((limit, master), (await w.UsedAsync(roomCo), await w.UsedAsync(w.Master)));
    }
}

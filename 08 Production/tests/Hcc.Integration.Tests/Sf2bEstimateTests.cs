using System.Globalization;
using System.Net;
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
/// [SF2B-ESTIMATE] meals20 audit finding 3, over HTTP on SQL Server: the server's estimate of a company folio (<c>SqlCompanyCreditStore</c> → <c>CompanyCredit</c>) adds the meal-plan line
/// of every night not yet posted, so the posting guard is as strict as the prototype's <c>sfFolioExposure</c>. Stay: room 201, 24-27 Oct 2026 (3 nights of 3,000 + 5 % = 3,150 each,
/// 9,450 in all), a plan priced from 24 Oct. Separate plan SEPX (MAP-like, 200 per guest night, food rate 5 %): only to the folio holding `extras`. Bundled plan CPX (CP-like): with the
/// night, to the folio holding `room`, at the room slab of (rate + add-on). Fictional data; company GSTINs 27AAPFU0939F1ZV and 27AABCM4521K1ZI.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf2bEstimateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string GstinX = "27AAPFU0939F1ZV", GstinY = "27AABCM4521K1ZI";
    private const long ThreeNights = 945_000;

    private sealed record Stay(long ReservationId, CheckInResult CheckIn, long FolioA, long FolioB, long FolioC, long CompanyX, long CompanyY);

    /// <summary>In-house stay; company folio B (company X) takes <paramref name="routesB"/>; optionally a company folio C (company Y) takes <paramref name="routesC"/>. Nothing posted.</summary>
    private static async Task<Stay> OpenAsync(HccServer s, EndToEndTests.Staff staff, string phone, string[] routesB, string? code, string gst, long addOnPaise, string[]? routesC = null, long limitX = 50_000_000)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var guest = "Estimate Guest (fictional)";
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guest, phone), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guest, phone, Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1601")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var x = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Deccan Agro Ltd (fictional)", GstinX, City: "Latur", CreditLimitPaise: limitX), Ct);
        var b = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", x.CompanyId, null, null, null, routesB, "Company X"), Ct);
        long c = 0, yId = 0;
        if (routesC is not null)
        {
            var y = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Marathwada Steels Ltd (fictional)", GstinY, City: "Latur", CreditLimitPaise: 50_000_000), Ct);
            yId = y.CompanyId;
            c = (await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", y.CompanyId, null, null, null, routesC, "Company Y"), Ct)).FolioId;
        }

        if (code is not null)
        {
            await Wire.CommandAsync<object>(staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, code, code + " (test)", ["B"], gst, null, [new DatedAmount("2026-10-24", addOnPaise)]), Ct);
            await Wire.CommandAsync<ReservationMealPlanResult>(staff.Owner, "SetReservationMealPlan", new SetReservationMealPlanRequest(booking.ReservationId, code), Ct);
        }

        return new Stay(booking.ReservationId, stay, stay.FolioId, b.FolioId, c, x.CompanyId, yId);
    }

    private static async Task<long> StaysOfAsync(EndToEndTests.Staff staff, long companyId)
    {
        var book = await Wire.GetAsync<CompanyBookView>(staff.Owner, "/groups/companies", Ct);
        return book.Companies.Single(c => c.CompanyId == companyId).Credit!.OpenStaysPaise;
    }

    [Fact]
    public async Task SF2B_ESTIMATE_separate_plan_with_company_room_and_guest_extras_leaves_the_company_estimate_unchanged()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000601", ["room"], "SEPX", "separate", 20000);
        Assert.Equal(ThreeNights, await StaysOfAsync(staff, st.CompanyX)); // the plan is the guest's (extras stays on A): nothing of it on B
    }

    [Fact]
    public async Task SF2B_ESTIMATE_separate_plan_on_a_company_folio_holding_extras_adds_add_on_x_heads_plus_food_tax_for_every_unposted_night()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000602", ["room", "extras"], "SEPX", "separate", 20000);
        // 1 guest: 3 × (200 + 5 % = 10) = 630
        Assert.Equal(ThreeNights + 63_000, await StaysOfAsync(staff, st.CompanyX));
        // 2 guests: 3 × (2 × 200 = 400 + 20) = 1,260
        await s.ScalarAsync($"UPDATE inv.reservation SET adults = 2 WHERE reservation_id = {st.ReservationId}; SELECT 1;", Ct);
        Assert.Equal(ThreeNights + 126_000, await StaysOfAsync(staff, st.CompanyX));
    }

    [Fact]
    public async Task SF2B_ESTIMATE_bundled_plan_with_company_room_adds_the_add_on_at_the_composite_slab_and_the_night_takes_that_slab_too()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000603", ["room"], "CPX", "bundled", 20000);
        // 3,000 + 200 = 3,200 ≤ 7,500: both at 5 %: 3 × (3,150 + 210) = 10,080
        Assert.Equal(3 * 336_000L, await StaysOfAsync(staff, st.CompanyX));
    }

    [Fact]
    public async Task SF2B_ESTIMATE_bundled_plan_crossing_7500_takes_the_18_percent_slab_for_the_night_and_the_add_on()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000605", ["room"], "CPX", "bundled", 30000);
        await s.ScalarAsync($"UPDATE inv.reservation_night SET rate_paise = 740000 WHERE reservation_id = {st.ReservationId}; SELECT 1;", Ct);
        // 7,400 + 300 = 7,700 > 7,500 → 18 %: night 7,400 + 1,332 and add-on 300 + 54 = 9,086 a night
        Assert.Equal(3 * 908_600L, await StaysOfAsync(staff, st.CompanyX));
        // without the plan the night would sit at its own 5 % snapshot; a plan of 100 keeps 7,500 → 5 %
        await s.ScalarAsync($"UPDATE bill.meal_plan_price SET amount_paise = 10000 WHERE meal_plan_id = (SELECT meal_plan_id FROM bill.meal_plan WHERE code = 'CPX'); SELECT 1;", Ct);
        Assert.Equal(3 * (740_000L + 37_000 + 10_000 + 500), await StaysOfAsync(staff, st.CompanyX)); // 7,400 + 100 = 7,500 → 5 % (the limit is inclusive)
    }

    [Fact]
    public async Task SF2B_ESTIMATE_two_companies_each_company_folio_gets_only_its_own_share_of_the_plan()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000606", ["room"], "SEPX", "separate", 20000, routesC: ["extras"]);
        Assert.Equal(ThreeNights, await StaysOfAsync(staff, st.CompanyX));  // X holds room: the night only
        Assert.Equal(63_000L, await StaysOfAsync(staff, st.CompanyY));      // Y holds extras: the plan only (3 × 210)
    }

    [Fact]
    public async Task SF2B_ESTIMATE_a_posted_night_and_its_posted_plan_line_are_not_counted_again_and_the_fully_posted_stay_equals_its_lines_to_the_paisa()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000607", ["room", "extras"], "SEPX", "separate", 20000);
        var before = await StaysOfAsync(staff, st.CompanyX);
        Assert.Equal(ThreeNights + 63_000, before);
        for (var d = new DateOnly(2026, 10, 24); d < new DateOnly(2026, 10, 27); d = d.AddDays(1))
        {
            await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, d), Ct);
            await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
            // the estimate stays the same as nights and plan lines move from "agreed" to "posted"
            Assert.Equal(before, await StaysOfAsync(staff, st.CompanyX));
            await EndToEndTests.CloseDayAsync(s, staff.Owner, d);
        }

        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{st.ReservationId}/summary", Ct);
        var b = summary.Single(f => f.Letter == "B");
        Assert.Equal(before, b.TotalPaise); // 9,450 + 630 = 10,080 posted
        Assert.Equal(3, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'service'", Ct));
    }

    [Fact]
    public async Task SF2B_ESTIMATE_posting_guard_refuses_a_laundry_charge_that_the_estimate_without_the_plan_would_have_let_through()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        // limit Rs 10,100: estimate 9,450 + plan 630 = 10,080; a laundry of 100 + 18 % = 118 → 10,198 > 10,100 (before: 9,450 + 118 = 9,568, accepted)
        var st = await OpenAsync(s, staff, "9800000608", ["room", "extras"], "SEPX", "separate", 20000, limitX: 1_010_000);
        var refused = await Wire.CommandFailsAsync(staff.Owner, "PostCharge", new PostChargeRequest(st.FolioB, "Laundry", 10_000, "laundry", ExplicitFolio: true), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal("CREDIT_LIMIT", refused.Details!["reason"].GetString());
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioB}", Ct));
        // the same laundry on the guest's folio A is not a company posting: it passes
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(st.FolioA, "Laundry", 10_000, "laundry", ExplicitFolio: true), Ct);
    }
    // ── estimate audit finding 1 / 3: a night POSTED by hand whose plan line the close has not posted yet still counts its plan line ──

    [Fact]
    public async Task SF2B_ESTIMATE_a_night_posted_by_hand_still_counts_its_separate_plan_line_until_PostMealPlanNights_runs()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000611", ["room", "extras"], "SEPX", "separate", 20000);
        Assert.Equal(ThreeNights + 63_000, await StaysOfAsync(staff, st.CompanyX));
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, new DateOnly(2026, 10, 24)), Ct);
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM bill.charge WHERE kind = 'service'", Ct)); // the plan line is not posted yet
        Assert.Equal(1_008_000L, await StaysOfAsync(staff, st.CompanyX));                                      // window: night posted, plan line still counted
        Assert.Equal(1, (await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct)).Posted);
        Assert.Equal(1_008_000L, await StaysOfAsync(staff, st.CompanyX));                                      // after: posted, counted once
    }

    [Fact]
    public async Task SF2B_ESTIMATE_a_night_posted_by_hand_counts_the_bundled_plan_line_on_the_folio_of_its_room_line_and_does_not_reslab_the_posted_night()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000612", ["room"], "CPX", "bundled", 20000);
        Assert.Equal(3 * 336_000L, await StaysOfAsync(staff, st.CompanyX));
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, new DateOnly(2026, 10, 24)), Ct);
        Assert.Equal(3 * 336_000L, await StaysOfAsync(staff, st.CompanyX));   // window: posted night + counted plan line (3,150 + 210) + 2 unposted nights
        await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(3 * 336_000L, await StaysOfAsync(staff, st.CompanyX));
    }

    [Fact]
    public async Task SF2B_ESTIMATE_a_price_gap_adds_no_plan_line_and_a_moved_night_keeps_its_plan_line_on_the_extras_folio()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000614", ["room", "extras"], "SEPX", "separate", 20000);
        // moved night: 24 Oct posted on B, moved to a guest folio C; its plan line is still to be posted to the extras folio B
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, new DateOnly(2026, 10, 24)), Ct);
        var guestC = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(st.ReservationId, "guest", null, null, "Brother (fictional)", null, [], "Brother pays the night"), Ct);
        var night = Convert.ToInt64(await s.ScalarAsync($"SELECT charge_id FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'room' AND reverses_charge_id IS NULL", Ct), CultureInfo.InvariantCulture);
        Assert.Equal("Moved", (await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(st.ReservationId, night, guestC.Seq, "Brother pays the night"), Ct)).Status);
        Assert.Equal(2 * 315_000L + 63_000, await StaysOfAsync(staff, st.CompanyX)); // nights 25, 26 + plan lines of all three nights
        // a price gap (the plan is priced from a later date): no price, no plan line (the poster posts nothing either)
        await s.ScalarAsync("UPDATE bill.meal_plan_price SET effective_from = '2026-11-01'; SELECT 1;", Ct);
        Assert.Equal(2 * 315_000L, await StaysOfAsync(staff, st.CompanyX));
    }

    // ── TN2 (inventory note 4): a SINGLE-folio company stay (reservation.company_id = the company, no company folio) counts the unposted nights' plan lines too ──

    /// <summary>In-house stay of room 201 (24-27 Oct, 3 × 3,000 + 5 % = 3,150) billed to company X by the reservation's own company link: folio A only, no company folio. Nothing posted.</summary>
    private static async Task<(long ReservationId, long CompanyX, CheckInResult CheckIn)> OpenSingleFolioAsync(HccServer s, EndToEndTests.Staff staff, string phone, string code, string gst, long addOnPaise)
    {
        var st = await OpenAsync(s, staff, phone, ["room"], code, gst, addOnPaise);
        // drop the company folio B again: the stay is billed to X through its own company link, the single-folio case of the note
        await s.ScalarAsync($"UPDATE bill.folio SET removed_utc = SYSUTCDATETIME() WHERE folio_id = {st.FolioB}; UPDATE inv.reservation SET company_id = {st.CompanyX} WHERE reservation_id = {st.ReservationId}; SELECT 1;", Ct);
        return (st.ReservationId, st.CompanyX, st.CheckIn);
    }

    [Fact]
    public async Task TN2_ESTIMATE_single_folio_company_stay_counts_a_separate_plan_for_every_unposted_night()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenSingleFolioAsync(s, staff, "9800000621", "SEPX", "separate", 20000);
        // golden by hand: 3 nights × (3,000 + 5 % = 3,150) = 9,450; plan 200 × 1 guest + 5 % food = 210 a night × 3 = 630; 9,450 + 630 = 10,080 (before: 9,450)
        Assert.Equal(ThreeNights + 63_000, await StaysOfAsync(staff, st.CompanyX));
        // 2 guests: 3 × (400 + 20) = 1,260
        await s.ScalarAsync($"UPDATE inv.reservation SET adults = 2 WHERE reservation_id = {st.ReservationId}; SELECT 1;", Ct);
        Assert.Equal(ThreeNights + 126_000, await StaysOfAsync(staff, st.CompanyX));
    }

    [Fact]
    public async Task TN2_ESTIMATE_single_folio_company_stay_counts_a_bundled_plan_at_the_composite_slab_and_a_posted_night_is_not_counted_twice()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenSingleFolioAsync(s, staff, "9800000622", "CPX", "bundled", 20000);
        // golden by hand: 3,000 + 200 = 3,200 ≤ 7,500 → both at 5 %: night 3,150 + add-on 210 = 3,360 a night × 3 = 10,080
        Assert.Equal(3 * 336_000L, await StaysOfAsync(staff, st.CompanyX));
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, new DateOnly(2026, 10, 24)), Ct);
        await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(3 * 336_000L, await StaysOfAsync(staff, st.CompanyX)); // posted night + its plan line + two unposted nights: unchanged
    }
}

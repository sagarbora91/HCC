using System.Globalization;
using System.Net;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Catalogue;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Domain.Billing;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF2B-MEALS20] Over HTTP with the real composition (migration 4961). SFQ-3: a meal plan posted as its own line is routed as extras (the guest's folio), the plan line of
/// the night run is never stopped by the company limit, lines already posted stay. SFQ-20: a discount and a credit note line by line on a split stay's mixed-rate folio with
/// no room night (the golden stay's guest folio A: laundry 18 % + food 5 %): each at its own rate to the paisa, capped per line, typed refusals with the prototype's words,
/// the link carried by the folio read; the move reads the link. Fictional data; company GSTIN 27AAPFU0939F1ZV.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf2bMeals20Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Gstin = "27AAPFU0939F1ZV";

    private static async Task<long> LongAsync(HccServer s, string sql) => Convert.ToInt64(await s.ScalarAsync(sql, Ct), CultureInfo.InvariantCulture);

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    // ── SFQ-3: the plan line ─────────────────────────────────────────────────────────────────────────────────────

    private sealed record PlanStay(long ReservationId, CheckInResult CheckIn, long FolioA, long FolioB, long CompanyId);

    /// <summary>In-house stay with a separate meal plan (₹200 per guest night), a company folio B with the given routes. The night of 24 Oct is posted.</summary>
    private static async Task<PlanStay> OpenPlanStayAsync(HccServer s, EndToEndTests.Staff staff, string guest, string phone, string[] routes, string? plan, string code, string gst = "separate", long addOnPaise = 20000)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guest, phone), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guest, phone, Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1501")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var company = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Deccan Agro Ltd (fictional)", Gstin, City: "Latur", CreditLimitPaise: 5_000_000), Ct);
        var opened = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", company.CompanyId, null, null, null, routes, "Company pays"), Ct);
        if (plan is not null)
        {
            await Wire.CommandAsync<object>(staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, code, plan, ["B"], gst, null, [new DatedAmount("2026-10-24", addOnPaise)]), Ct);
            await Wire.CommandAsync<ReservationMealPlanResult>(staff.Owner, "SetReservationMealPlan", new SetReservationMealPlanRequest(booking.ReservationId, code), Ct);
        }

        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, new DateOnly(2026, 10, 24)), Ct);
        return new PlanStay(booking.ReservationId, stay, stay.FolioId, opened.FolioId, company.CompanyId);
    }

    [Fact]
    public async Task SF2B_MEALS20_the_plan_line_of_the_night_run_goes_to_the_extras_folio_A_the_night_stays_on_the_company_folio_B()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan A Guest (fictional)", "9800000501", ["room"], "Separate plan (test)", "SEPX");
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(1, run.Posted);
        var line = run.ChargeIds[0];
        Assert.Equal(st.FolioA, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {line}")); // the guest pays the plan
        Assert.Equal(20000L, await LongAsync(s, $"SELECT amount_paise FROM bill.charge WHERE charge_id = {line}"));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'room'", Ct));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'service'", Ct));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM bill.meal_plan_night WHERE folio_id = {st.FolioB}", Ct)); // the night's own folio still keys the idempotency row
        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{st.ReservationId}/summary", Ct);
        var a = summary.Single(f => f.Letter == "A");
        var b = summary.Single(f => f.Letter == "B");
        Assert.Equal(20000L, a.NetPaise);
        Assert.Equal(300000L, b.NetPaise);
        Assert.Equal(a.TaxPaise, (long)Math.Round(20000 * (decimal)(await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {line}")) / 10000, MidpointRounding.AwayFromZero)); // GST stays with its line
        // a night run repeated posts nothing twice
        Assert.Equal(0, (await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct)).Posted);
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM bill.charge WHERE kind = 'service'", Ct));
    }

    [Fact]
    public async Task SF2B_MEALS20_with_extras_routed_to_the_company_folio_too_the_plan_line_follows_extras_to_B()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan B Guest (fictional)", "9800000502", ["room", "extras"], "Separate plan (test)", "SEPX");
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(st.FolioB, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {run.ChargeIds[0]}"));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioA}", Ct));
    }

    [Fact]
    public async Task SF2B_MEALS20_a_company_extras_folio_over_its_limit_stops_a_laundry_charge_but_not_the_plan_line_of_the_night_run()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan C Guest (fictional)", "9800000503", ["room", "extras"], "Separate plan (test)", "SEPX");
        await Wire.CommandAsync<CompanyResult>(staff.Owner, "SetCompanyLimit", new SetCompanyLimitRequest(st.CompanyId, 100, "Limit far below the folio"), Ct);
        // any other posting onto the company folio is refused by the D7 posting guard …
        var refused = await Wire.CommandFailsAsync(staff.Owner, "PostCharge", new PostChargeRequest(st.FolioB, "Laundry", 50000, "laundry", ExplicitFolio: true), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains("Credit limit exceeded", refused.Message, StringComparison.Ordinal);
        // … the plan line of the night run is posted like the night itself: nothing stops it
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(1, run.Posted);
        Assert.Equal(st.FolioB, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {run.ChargeIds[0]}"));
        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{st.ReservationId}/summary", Ct);
        Assert.True(summary.Single(f => f.Letter == "B").TotalPaise > 100, "the company folio is over its limit (shown red; company credit refused at check-out)");
    }

    [Fact]
    public async Task SF2B_MEALS20_a_plan_line_already_posted_stays_when_the_routing_changes_and_its_reversal_sits_on_its_own_folio()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan D Guest (fictional)", "9800000504", ["room"], "Separate plan (test)", "SEPX");
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        var line = run.ChargeIds[0];
        Assert.Equal(st.FolioA, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {line}"));
        // extras are routed to B afterwards: the posted plan line stays on A (routing applies to later postings only)
        await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "SetFolioRouting", new SetFolioRoutingRequest(st.ReservationId, 2, ["room", "extras"], "Company pays the extras too"), Ct);
        Assert.Equal(st.FolioA, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {line}"));
        // a reversal (correction) of it sits on its own folio A, not on the folio extras now go to (SF-CONTRACT I4)
        var va = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{st.FolioA}", Ct);
        var req = await Wire.CommandAsync<AdjustmentResult>(staff.Reception, "RequestAdjustment", new RequestAdjustmentRequest("correction", st.FolioA, line, 20000, "Plan not served (test)", va.Version), Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(req.ApprovalId!.Value, true, "ok", req.ApprovalVersion!), Ct);
        Assert.Equal(st.FolioA, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE reverses_charge_id = {line}"));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'service'", Ct));
    }

    [Fact]
    public async Task SF2B_MEALS20_a_stay_without_a_plan_posts_no_plan_line_and_its_night_stays_on_the_company_folio()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan E Guest (fictional)", "9800000505", ["room"], null, "");
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(0, run.Posted);
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioA}", Ct));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'room'", Ct));
    }

    // ── fix round 1 · finding 1: a BUNDLED plan (CP) stays with its night (owner SFQ-3: the CP rate stays whole on the company's folio) ──

    [Fact]
    public async Task SF2B_MEALS20_FIX1_a_bundled_CP_plan_line_stays_with_its_night_on_the_company_folio_both_at_the_composite_slab_nothing_on_the_guest_folio()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        // night 3,000 + a 5,000 add-on = 8,000 > 7,500: the composite supply is taxed at 18 % (the night alone would be 5 %)
        var st = await OpenPlanStayAsync(s, staff, "Plan CP Guest (fictional)", "9800000511", ["room"], "Bundled plan (test)", "CPX", "bundled", 500000);
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(1, run.Posted);
        var line = run.ChargeIds[0];
        Assert.Equal(st.FolioB, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {line}")); // the CP add-on rides with its night
        Assert.Equal(1800L, await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {line}"));
        Assert.Equal(1800L, await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'room'"));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioA}", Ct));
        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{st.ReservationId}/summary", Ct);
        var a = summary.Single(f => f.Letter == "A");
        var b = summary.Single(f => f.Letter == "B");
        Assert.Equal((0L, 0L), (a.NetPaise, a.TaxPaise));
        Assert.Equal((300000L + 500000, 54000L + 90000), (b.NetPaise, b.TaxPaise)); // the unsplit control: one composite supply, 18 % of 8,000, to the paisa, on one folio / invoice
        // repeated plan nights post nothing twice
        Assert.Equal(0, (await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct)).Posted);
    }

    [Fact]
    public async Task SF2B_MEALS20_FIX1_a_separate_plan_at_the_same_figures_goes_to_the_guest_folio_each_line_at_its_own_rate_a_MAP_style_plan_is_still_the_guests()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan MAP Guest (fictional)", "9800000512", ["room"], "Separate plan (test)", "MAPX", "separate", 500000);
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(st.FolioA, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {run.ChargeIds[0]}"));
        Assert.Equal(500L, await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {run.ChargeIds[0]}")); // food rate
        Assert.Equal(500L, await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'room'")); // the night alone: 5 %
    }

    // ── fix round 1 · finding 4: the plan night is keyed by reservation + date ──

    [Fact]
    public async Task SF2B_MEALS20_FIX4_after_a_night_moves_to_another_folio_running_the_plan_nights_again_posts_no_second_plan_line()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan Move Guest (fictional)", "9800000513", ["room"], "Separate plan (test)", "SEPX");
        Assert.Equal(1, (await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct)).Posted);
        var guestC = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(st.ReservationId, "guest", null, null, "Brother (fictional)", null, [], "Brother pays the night"), Ct);
        var night = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'room' AND reverses_charge_id IS NULL");
        var mv = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(st.ReservationId, night, guestC.Seq, "Brother pays the night"), Ct);
        Assert.Equal("Moved", mv.Status);
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {guestC.FolioId} AND kind = 'room'", Ct)); // the night now lives on C
        Assert.Equal(0, (await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct)).Posted);
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM bill.charge WHERE kind = 'service' AND reverses_charge_id IS NULL", Ct)); // still one plan line
        Assert.Equal(st.ReservationId, await LongAsync(s, "SELECT TOP 1 reservation_id FROM bill.meal_plan_night"));
    }

    [Fact]
    public async Task SF2B_FIX2_5_a_night_posted_before_the_plan_was_chosen_and_then_moved_gets_no_first_plan_line()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Plan Late Guest (fictional)", "9800000514", ["room"], null, ""); // the night of 24 Oct is posted with no plan
        await Wire.CommandAsync<object>(staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, "SEPX", "Separate plan (test)", ["B"], "separate", null, [new DatedAmount("2026-10-24", 20000)]), Ct);
        await Wire.CommandAsync<ReservationMealPlanResult>(staff.Owner, "SetReservationMealPlan", new SetReservationMealPlanRequest(st.ReservationId, "SEPX"), Ct);
        var guestC = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(st.ReservationId, "guest", null, null, "Brother (fictional)", null, [], "Brother pays the night"), Ct);
        var night = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'room' AND reverses_charge_id IS NULL");
        Assert.Equal("Moved", (await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(st.ReservationId, night, guestC.Seq, "Brother pays the night"), Ct)).Status);
        // the new room row on C is newer than the plan, but the night was first posted before the plan: no plan line, as in the prototype
        Assert.Equal(0, (await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct)).Posted);
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM bill.charge WHERE kind = 'service'", Ct));
    }

    [Fact]
    public async Task SF2B_FIX2_8a_an_unnamed_reasoned_discount_posts_on_the_requested_folio_A_and_not_on_the_folio_of_room()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenPlanStayAsync(s, staff, "Reasoned Guest (fictional)", "9800000515", ["room"], null, ""); // night 24 Oct on company folio B (room routed there)
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(st.FolioA, "Laundry", 50000, "laundry", ExplicitFolio: true), Ct); // A: one rate (18 %), no night
        await Wire.CommandAsync<object>(staff.Owner, "SaveDiscountReason", new SaveDiscountReasonRequest(null, "GOODWILL", "Goodwill (test)", 2000, null, [], null, null), Ct);
        var v = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{st.FolioA}", Ct);
        var d = await Wire.CommandAsync<AdjustmentResult>(staff.Owner, "RequestReasonedDiscount", new RequestReasonedDiscountRequest(st.FolioA, 10000, "GOODWILL", null, v.Version), Ct);
        Assert.Equal("Posted", d.Outcome);
        Assert.Equal(st.FolioA, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {d.ChargeId}")); // not routed to B
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {st.FolioB} AND kind = 'discount'", Ct));
        Assert.Equal(-10000L, await LongAsync(s, $"SELECT amount_paise FROM bill.charge WHERE charge_id = {d.ChargeId}")); // the rate of an unnamed discount is the folio rule's business (unchanged by this fix)
    }

    // ── SFQ-20: line by line ─────────────────────────────────────────────────────────────────────────────────────

    private sealed record Golden(SfGoldenTests.Run Run, long Laundry, long Food);

    private static async Task<Golden> InHouseGoldenAsync(HccServer s, EndToEndTests.Staff staff)
    {
        var run = await SfGoldenTests.RunAsync(s, staff, SfGoldenTests.Fixture(), checkout: false);
        var laundry = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {run.FolioA} AND label = N'Laundry'");
        var food = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {run.FolioA} AND label = N'Room service food'");
        return new Golden(run, laundry, food);
    }

    private static async Task<AdjustmentResult> DiscountAsync(HttpClient c, HccServer s, long folio, long amount, long? line, string reason = "Goodwill (test)")
    {
        var v = await Wire.GetAsync<FolioView>(c, $"/folios/{folio}", Ct);
        return await Wire.CommandAsync<AdjustmentResult>(c, "RequestAdjustment", new RequestAdjustmentRequest("discount", folio, null, amount, reason, v.Version, line), Ct);
    }

    private static async Task<ErrorResponse> DiscountFailsAsync(HttpClient c, long folio, long amount, long? line)
    {
        var v = await Wire.GetAsync<FolioView>(c, $"/folios/{folio}", Ct);
        return await Wire.CommandFailsAsync(c, "RequestAdjustment", new RequestAdjustmentRequest("discount", folio, null, amount, "Goodwill (test)", v.Version, line), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
    }

    [Fact]
    public async Task SF2B_MEALS20_discount_on_a_named_18_percent_line_and_a_named_5_percent_line_of_the_no_night_folio_each_at_its_own_rate_to_the_paisa()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var g = await InHouseGoldenAsync(s, staff);
        var d1 = await DiscountAsync(staff.Owner, s, g.Run.FolioA, 33333, g.Laundry);
        Assert.Equal("Posted", d1.Outcome);
        Assert.Equal((-33333L, 1800L, -6000L, g.Run.FolioA), (await LongAsync(s, $"SELECT amount_paise FROM bill.charge WHERE charge_id = {d1.ChargeId}"),
            await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {d1.ChargeId}"), await LongAsync(s, $"SELECT tax_paise FROM bill.charge WHERE charge_id = {d1.ChargeId}"),
            await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {d1.ChargeId}"))); // 33333 × 18 % = 5999.94 → 6000
        Assert.Equal(g.Laundry, await LongAsync(s, $"SELECT adjusts_charge_id FROM bill.charge WHERE charge_id = {d1.ChargeId}"));
        var d2 = await DiscountAsync(staff.Owner, s, g.Run.FolioA, 33333, g.Food);
        Assert.Equal((500L, -1667L), (await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {d2.ChargeId}"), await LongAsync(s, $"SELECT tax_paise FROM bill.charge WHERE charge_id = {d2.ChargeId}"))); // 5 %: 1666.65 → 1667
        var a = (await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{g.Run.ReservationId}/summary", Ct)).Single(f => f.Letter == "A");
        Assert.Equal((170000L - 66666, 15000L - 6000 - 1667), (a.NetPaise, a.TaxPaise)); // tax per line, never on the folio sum
        // the folio read carries the link
        var view = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{g.Run.FolioA}", Ct);
        Assert.Equal(g.Laundry, view.Lines.Single(l => l.ChargeId == d1.ChargeId).AdjustsChargeId);
        Assert.Equal(g.Food, view.Lines.Single(l => l.ChargeId == d2.ChargeId).AdjustsChargeId);
        Assert.Null(view.Lines.Single(l => l.ChargeId == g.Laundry).AdjustsChargeId);
    }

    [Fact]
    public async Task SF2B_MEALS20_no_line_named_on_the_mixed_rate_no_night_folio_is_refused_with_one_reason_and_the_prototype_words_on_both_discount_paths()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var g = await InHouseGoldenAsync(s, staff);
        var e = await DiscountFailsAsync(staff.Owner, g.Run.FolioA, 10000, null);
        Assert.Equal(LineAdjustmentRules.PickLine, ReasonOf(e));
        Assert.Equal(LineAdjustmentRules.PickLineText, e.Message);
        Assert.Contains("pick the line", e.Message, StringComparison.Ordinal);
        // the reasoned-discount command (catalogue) says the same
        await Wire.CommandAsync<object>(staff.Owner, "SaveDiscountReason", new SaveDiscountReasonRequest(null, "GOODWILL", "Goodwill (test)", 10000, null, [], null, null), Ct);
        var v = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{g.Run.FolioA}", Ct);
        var e2 = await Wire.CommandFailsAsync(staff.Owner, "RequestReasonedDiscount", new RequestReasonedDiscountRequest(g.Run.FolioA, 10000, "GOODWILL", null, v.Version), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal((LineAdjustmentRules.PickLine, LineAdjustmentRules.PickLineText), (ReasonOf(e2), e2.Message));
        // folio B (a room night) is unchanged: no line named, the room-night rate, no link
        var db = await DiscountAsync(staff.Owner, s, g.Run.FolioB, 30000, null);
        Assert.Equal((500L, true), (await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {db.ChargeId}"), await s.ScalarAsync($"SELECT adjusts_charge_id FROM bill.charge WHERE charge_id = {db.ChargeId}", Ct) is DBNull));
    }

    [Fact]
    public async Task SF2B_MEALS20_a_named_line_that_cannot_be_reduced_and_the_cap_per_line_have_their_own_typed_reasons()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var g = await InHouseGoldenAsync(s, staff);
        var night = await LongAsync(s, $"SELECT TOP 1 charge_id FROM bill.charge WHERE folio_id = {g.Run.FolioB} AND kind = 'room'");
        var e = await DiscountFailsAsync(staff.Owner, g.Run.FolioA, 1000, night); // a line of another folio
        Assert.Equal((LineAdjustmentRules.LineReason, LineAdjustmentRules.LineText), (ReasonOf(e), e.Message));
        var d = await DiscountAsync(staff.Owner, s, g.Run.FolioA, 30000, g.Laundry);
        Assert.Equal(LineAdjustmentRules.LineReason, ReasonOf(await DiscountFailsAsync(staff.Owner, g.Run.FolioA, 1000, d.ChargeId))); // a discount cannot be reduced
        var cap = await DiscountFailsAsync(staff.Owner, g.Run.FolioA, 30000, g.Laundry);
        Assert.Equal((LineAdjustmentRules.Cap, LineAdjustmentRules.CapText), (ReasonOf(cap), cap.Message)); // only 20,000 is left of the 50,000 laundry line
        await DiscountAsync(staff.Owner, s, g.Run.FolioA, 20000, g.Laundry);
        Assert.Equal(LineAdjustmentRules.Cap, ReasonOf(await DiscountFailsAsync(staff.Owner, g.Run.FolioA, 1, g.Laundry)));
        await DiscountAsync(staff.Owner, s, g.Run.FolioA, 120000, g.Food); // the food line is untouched by the laundry line's cap
    }

    [Fact]
    public async Task SF2B_MEALS20_a_discount_above_the_requesters_limit_names_its_charge_in_the_approval_and_posts_at_that_charges_rate_when_approved()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var g = await InHouseGoldenAsync(s, staff);
        var r = await DiscountAsync(staff.Reception, s, g.Run.FolioA, 30000, g.Laundry, "Service recovery (test)");
        Assert.Equal("PendingApproval", r.Outcome);
        Assert.Equal("charge", Convert.ToString(await s.ScalarAsync($"SELECT target_kind FROM bill.approval WHERE approval_id = {r.ApprovalId}", Ct), CultureInfo.InvariantCulture));
        Assert.Equal(g.Laundry, await LongAsync(s, $"SELECT target_id FROM bill.approval WHERE approval_id = {r.ApprovalId}"));
        // a request without a line is not even filed on this folio
        var v = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{g.Run.FolioA}", Ct);
        var e = await Wire.CommandFailsAsync(staff.Reception, "RequestAdjustment", new RequestAdjustmentRequest("discount", g.Run.FolioA, null, 30000, "No line (test)", v.Version), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal(LineAdjustmentRules.PickLine, ReasonOf(e));
        var done = await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(r.ApprovalId!.Value, true, "ok", r.ApprovalVersion!), Ct);
        var charge = (long)done.ResultId!;
        Assert.Equal((-30000L, 1800L, g.Laundry), (await LongAsync(s, $"SELECT amount_paise FROM bill.charge WHERE charge_id = {charge}"), await LongAsync(s, $"SELECT tax_bps FROM bill.charge WHERE charge_id = {charge}"),
            await LongAsync(s, $"SELECT adjusts_charge_id FROM bill.charge WHERE charge_id = {charge}")));
    }

    private static async Task<(HccServer S, EndToEndTests.Staff Staff, SfGoldenTests.Run Run, long Laundry, long Food, long InvoiceA, long InvoiceB)> DepartedGoldenAsync()
    {
        var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        var staff = await EndToEndTests.SignInStaffAsync(s);
        var run = await SfGoldenTests.RunAsync(s, staff, SfGoldenTests.Fixture(), checkout: true);
        var laundry = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {run.FolioA} AND label = N'Laundry'");
        var food = await LongAsync(s, $"SELECT charge_id FROM bill.charge WHERE folio_id = {run.FolioA} AND label = N'Room service food'");
        var ia = await LongAsync(s, $"SELECT invoice_id FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {run.FolioA}");
        var ib = await LongAsync(s, $"SELECT invoice_id FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {run.FolioB}");
        return (s, staff, run, laundry, food, ia, ib);
    }

    [Fact]
    public async Task SF2B_MEALS20_credit_note_over_two_lines_at_two_rates_posts_one_credit_line_per_named_line_each_at_its_own_rate_linked_to_its_charge()
    {
        var (s, staff, run, laundry, food, invA, _) = await DepartedGoldenAsync();
        await using var _s = s;
        using var _staff = staff;
        var r = await Wire.CommandAsync<CreditNoteRequestResult>(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "lines", "Service recovery after departure (test)",
            Lines: [new CreditLineRequest(0, 33333, laundry), new CreditLineRequest(0, 20000, food)]), Ct);
        Assert.Equal("Issued", r.Outcome);
        // the credit note: one line per named invoice line, each at its own rate (tax half away from zero per line)
        Assert.Equal(2, await s.CountAsync($"SELECT COUNT(*) FROM ivc.credit_note_line WHERE credit_note_id = {r.CreditNoteId}", Ct));
        Assert.Equal((1800L, 33333L, 6000L), (await LongAsync(s, $"SELECT tax_bps FROM ivc.credit_note_line WHERE credit_note_id = {r.CreditNoteId} AND taxable_paise = 33333"),
            await LongAsync(s, $"SELECT taxable_paise FROM ivc.credit_note_line WHERE credit_note_id = {r.CreditNoteId} AND tax_bps = 1800"), await LongAsync(s, $"SELECT tax_paise FROM ivc.credit_note_line WHERE credit_note_id = {r.CreditNoteId} AND tax_bps = 1800")));
        Assert.Equal((500L, 1000L), (await LongAsync(s, $"SELECT tax_bps FROM ivc.credit_note_line WHERE credit_note_id = {r.CreditNoteId} AND taxable_paise = 20000"),
            await LongAsync(s, $"SELECT tax_paise FROM ivc.credit_note_line WHERE credit_note_id = {r.CreditNoteId} AND tax_bps = 500")));
        // the folio carries one credit line per named line, at that charge's rate, linked to it
        Assert.Equal(2, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {run.FolioA} AND kind = 'correction' AND adjusts_charge_id IN ({laundry}, {food})", Ct));
        Assert.Equal(-6000L, await LongAsync(s, $"SELECT tax_paise FROM bill.charge WHERE folio_id = {run.FolioA} AND adjusts_charge_id = {laundry}"));
        Assert.Equal(-1000L, await LongAsync(s, $"SELECT tax_paise FROM bill.charge WHERE folio_id = {run.FolioA} AND adjusts_charge_id = {food}"));
        // cap per line: 16,667 is left of the laundry line
        var over = await Wire.CommandFailsAsync(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "lines", "Too much (test)", Lines: [new CreditLineRequest(0, 16668, laundry)]),
            HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal((LineAdjustmentRules.Cap, LineAdjustmentRules.CapText), (ReasonOf(over), over.Message));
        var twice = await Wire.CommandFailsAsync(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "lines", "Twice (test)", Lines: [new CreditLineRequest(0, 100, laundry), new CreditLineRequest(0, 100, laundry)]),
            HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal((LineAdjustmentRules.Twice, LineAdjustmentRules.TwiceText), (ReasonOf(twice), twice.Message));
        var notALine = await Wire.CommandFailsAsync(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "lines", "Wrong charge (test)", Lines: [new CreditLineRequest(0, 100, 999999)]),
            HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal(LineAdjustmentRules.LineReason, ReasonOf(notALine));
    }

    [Fact]
    public async Task SF2B_MEALS20_credit_note_by_amount_on_the_mixed_rate_no_night_folio_is_refused_with_the_pick_line_reason_while_folio_B_with_a_night_keeps_the_amount_credit()
    {
        var (s, staff, _, _, _, invA, invB) = await DepartedGoldenAsync();
        await using var _s = s;
        using var _staff = staff;
        var e = await Wire.CommandFailsAsync(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "amount", "By amount (test)", AmountPaise: 10000), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal((LineAdjustmentRules.PickLine, LineAdjustmentRules.PickLineText), (ReasonOf(e), e.Message));
        var ok = await Wire.CommandAsync<CreditNoteRequestResult>(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invB, "amount", "Rate dispute (test)", AmountPaise: 100000), Ct);
        Assert.Equal("Issued", ok.Outcome);
        // a whole-invoice credit note names every line implicitly: each line at its own rate
        var full = await Wire.CommandAsync<CreditNoteRequestResult>(staff.Owner, "RequestCreditNote", new RequestCreditNoteRequest(invA, "full", "Whole bill (test)"), Ct);
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.credit_note_line WHERE credit_note_id = {full.CreditNoteId} AND tax_bps = 500", Ct));
        Assert.Equal(1, await s.CountAsync($"SELECT COUNT(*) FROM ivc.credit_note_line WHERE credit_note_id = {full.CreditNoteId} AND tax_bps = 1800", Ct));
    }

    [Fact]
    public async Task SF2B_MEALS20_a_charge_moves_with_its_named_discount_the_link_follows_to_the_new_line_and_without_it_the_move_is_refused()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var g = await InHouseGoldenAsync(s, staff);
        var guestC = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(g.Run.ReservationId, "guest", null, null, "Brother (fictional)", null, [], "Brother pays his laundry"), Ct);
        var dl = await DiscountAsync(staff.Owner, s, g.Run.FolioA, 10000, g.Laundry);
        var df = await DiscountAsync(staff.Owner, s, g.Run.FolioA, 20000, g.Food);
        var e = await Wire.CommandFailsAsync(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(g.Run.ReservationId, g.Laundry, guestC.Seq, "Brother pays his laundry"), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal(SplitFolioRules.MoveLeavesDiscount, ReasonOf(e));
        var other = await Wire.CommandFailsAsync(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(g.Run.ReservationId, g.Laundry, guestC.Seq, "Brother pays his laundry", [df.ChargeId!.Value]), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Equal(SplitFolioRules.MoveLine, ReasonOf(other)); // the discount of the food line cannot ride along
        var mv = await Wire.CommandAsync<MoveFolioChargeResult>(staff.Owner, "MoveFolioCharge", new MoveFolioChargeRequest(g.Run.ReservationId, g.Laundry, guestC.Seq, "Brother pays his laundry", [dl.ChargeId!.Value]), Ct);
        Assert.Equal("Moved", mv.Status);
        var newLaundry = mv.Moves.Single(m => m.OriginalChargeId == g.Laundry).NewChargeId;
        var newDiscount = mv.Moves.Single(m => m.OriginalChargeId == dl.ChargeId).NewChargeId;
        Assert.Equal(newLaundry, await LongAsync(s, $"SELECT adjusts_charge_id FROM bill.charge WHERE charge_id = {newDiscount}")); // the moved discount names the moved charge
        Assert.Equal(guestC.FolioId, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {newDiscount}"));
        Assert.True(await s.ScalarAsync($"SELECT adjusts_charge_id FROM bill.charge WHERE reverses_charge_id = {dl.ChargeId}", Ct) is DBNull, "a reversal never carries the link");
        // the cap on the new line is its net less the moved discount (another charge on the folio keeps the folio's own net cap from answering first)
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(guestC.FolioId, "Taxi", 100000, "other", ExplicitFolio: true), Ct);
        Assert.Equal(LineAdjustmentRules.Cap, ReasonOf(await DiscountFailsAsync(staff.Owner, guestC.FolioId, 40001, newLaundry)));
        await DiscountAsync(staff.Owner, s, guestC.FolioId, 40000, newLaundry);
    }
}

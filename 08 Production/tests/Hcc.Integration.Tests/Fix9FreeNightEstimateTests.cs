using System.Globalization;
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
/// FIX9 D31-3 (APK v31): the company estimate (<c>SqlCompanyCreditStore</c> → <c>CompanyCredit</c>) counted every night not yet posted at the full rate, also a night that will post FREE (the LAST complimentary
/// record whose from-date has come is "set": the rule of the night posting). A free night adds no room money; its meal plan is still charged (a bundled plan as its own food line at the restaurant slab, on the extras
/// route). Same stay as <see cref="Sf2bEstimateTests"/>: room 201, 24-27 Oct 2026, 3 × (3,000 + 5 %) = 9,450 when charged. Prototype twin: 03 Prototype/tests/sync-zz-fix9.mjs. Fictional data.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Fix9FreeNightEstimateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Gstin = "27AAPFU0939F1ZV";

    private sealed record Stay(long ReservationId, long FolioA, long FolioB, long Company, int SeqB);

    private static async Task<Stay> OpenAsync(HccServer s, EndToEndTests.Staff staff, string phone, string[] routesB, string? code, string gst, bool free, long? cap = null, long limit = 50_000_000, string? scope = null)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var guest = "Free Estimate Guest (fictional)";
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guest, phone), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guest, phone, Address: "5 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1701")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        if (code is not null)
        {
            await Wire.CommandAsync<object>(staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, code, code + " (test)", ["B"], gst, null, [new DatedAmount("2026-10-24", 20000)]), Ct);
            await Wire.CommandAsync<ReservationMealPlanResult>(staff.Owner, "SetReservationMealPlan", new SetReservationMealPlanRequest(booking.ReservationId, code), Ct);
        }

        if (free)
        {
            var mark = await Wire.CommandAsync<StayComplimentaryResult>(staff.Reception, "MarkStayComplimentary", new MarkStayComplimentaryRequest(booking.ReservationId, "owner's guest", scope), Ct);
            var apr = (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{stay.FolioId}", Ct)).Approvals.Single(a => a.ApprovalId == mark.ApprovalId);
            await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "seen", apr.Version), Ct);
        }

        var x = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Deccan Agro Ltd (fictional)", Gstin, City: "Latur", CreditLimitPaise: limit), Ct);
        var b = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", x.CompanyId, null, null, null, routesB, "Company pays", cap), Ct);
        return new Stay(booking.ReservationId, stay.FolioId, b.FolioId, x.CompanyId, b.Seq);
    }

    private static async Task<long> EstimateAsync(EndToEndTests.Staff staff, long companyId) =>
        (await Wire.GetAsync<CompanyBookView>(staff.Owner, "/groups/companies", Ct)).Companies.Single(c => c.CompanyId == companyId).Credit!.OpenStaysPaise;

    [Fact]
    public async Task D313_a_free_stay_adds_no_room_money_to_the_company_estimate_an_ordinary_stay_keeps_its_figure()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var ord = await OpenAsync(s, staff, "9800000701", ["room"], null, "separate", free: false);
        Assert.Equal(945_000L, await EstimateAsync(staff, ord.Company));                    // ordinary: 3 × 3,150, unchanged to the paisa
        await using var s2 = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff2 = await EndToEndTests.SignInStaffAsync(s2);
        var free = await OpenAsync(s2, staff2, "9800000702", ["room"], null, "separate", free: true);
        Assert.Equal(0L, await EstimateAsync(staff2, free.Company));                        // before the fix: 945,000
        // the figure does not move when the first night posts (free)
        await Wire.CommandAsync<ChargeResult>(staff2.Owner, "PostRoomNight", new PostRoomNightRequest((await s2.CountAsync($"SELECT stay_id FROM gst.stay WHERE reservation_id = {free.ReservationId}", Ct)), new DateOnly(2026, 10, 24)), Ct);
        Assert.Equal(0L, await EstimateAsync(staff2, free.Company));
    }

    [Fact]
    public async Task D313_a_separate_plan_and_a_bundled_plan_are_still_charged_on_a_free_night_both_as_food_at_the_restaurant_slab()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var sep = await OpenAsync(s, staff, "9800000703", ["room", "extras"], "SEPX", "separate", free: true);
        Assert.Equal(63_000L, await EstimateAsync(staff, sep.Company));                     // 3 × (200 + 5 % food) = 630; before the fix 945,000 + 63,000
        await using var s2 = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff2 = await EndToEndTests.SignInStaffAsync(s2);
        var cp = await OpenAsync(s2, staff2, "9800000704", ["room"], "CPX", "bundled", free: true);
        // a bundled plan on a free night is its own food line on the EXTRAS route: folio B holds only room, so the company estimate is 0; the plan is the guest's (folio A)
        Assert.Equal(0L, await EstimateAsync(staff2, cp.Company));
        await using var s3 = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff3 = await EndToEndTests.SignInStaffAsync(s3);
        var cp2 = await OpenAsync(s3, staff3, "9800000705", ["room", "extras"], "CPX", "bundled", free: true);
        Assert.Equal(63_000L, await EstimateAsync(staff3, cp2.Company));                    // extras on B: 3 × (200 + 5 %) at the restaurant slab
    }

    [Fact]
    public async Task D313_a_capped_company_folio_counts_nothing_for_a_free_night_and_a_charge_that_fits_the_limit_is_accepted()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000706", ["room", "extras"], null, "separate", free: true, cap: 200_000, limit: 100_000);   // limit Rs 1,000
        Assert.Equal(0L, await EstimateAsync(staff, st.Company));
        // a laundry charge of Rs 500 + 18 % = Rs 590 on the company folio fits the Rs 1,000 limit (before the fix the free nights counted 9,450 and the charge was refused)
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostCharge", new PostChargeRequest(st.FolioB, "Laundry service", 50_000, "laundry", null, true), Ct);
        Assert.Equal(59_000L, await EstimateAsync(staff, st.Company));
    }
}

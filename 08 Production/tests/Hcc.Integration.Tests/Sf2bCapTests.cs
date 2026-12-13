using System.Globalization;
using System.Text.Json.Nodes;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Catalogue;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;
using Microsoft.Extensions.DependencyInjection;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF2B-CAP] audit 3, over HTTP on SQL Server: stay room 201, 24-27 Oct 2026, 3 nights of 3,000 (+ 5 % = 3,150), company X pays the room on folio B with a cap of 2,000 a night.
/// A capped night is two room lines (cap line on B, guest share on A); every reader counts it once. Exposure of the company folio = min(rate, cap) + tax; a bundled plan takes the
/// composite slab and its add-on goes to the folio holding room; the three-night stay equals an uncapped control in revenue, tax and invoices (company folio first, DEC-294).
/// Fictional data; GSTIN 27AAPFU0939F1ZV.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf2bCapTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Gstin = "27AAPFU0939F1ZV";
    private static readonly DateOnly Day1 = new(2026, 10, 24);

    private static async Task<long> LongAsync(HccServer s, string sql) => Convert.ToInt64(await s.ScalarAsync(sql, Ct), CultureInfo.InvariantCulture);

    private sealed record Stay(long ReservationId, CheckInResult CheckIn, long FolioA, long FolioB, long CompanyId);

    private static async Task<Stay> OpenAsync(HccServer s, EndToEndTests.Staff staff, string phone, long? cap, string? planCode = null, long addOn = 0)
    {
        var room = await s.CountAsync("SELECT room_id FROM inv.room WHERE room_no = '201'", Ct);
        var guest = "Cap Guest (fictional)";
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guest, phone), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guest, phone, Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1701")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        var company = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Deccan Agro Ltd (fictional)", Gstin, City: "Latur", CreditLimitPaise: 500_000_000), Ct);
        var b = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", company.CompanyId, null, null, null, ["room"], "Company pays the room", cap), Ct);
        if (planCode is not null)
        {
            await Wire.CommandAsync<object>(staff.Owner, "SaveMealPlan", new SaveMealPlanRequest(null, planCode, planCode + " (test)", ["B"], "bundled", null, [new DatedAmount("2026-10-24", addOn)]), Ct);
            await Wire.CommandAsync<ReservationMealPlanResult>(staff.Owner, "SetReservationMealPlan", new SetReservationMealPlanRequest(booking.ReservationId, planCode), Ct);
        }

        return new Stay(booking.ReservationId, stay, stay.FolioId, b.FolioId, company.CompanyId);
    }

    private static async Task PostThreeNightsAsync(HccServer s, EndToEndTests.Staff staff, Stay st)
    {
        for (var d = Day1; d < new DateOnly(2026, 10, 27); d = d.AddDays(1))
        {
            await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, d), Ct);
            await EndToEndTests.CloseDayAsync(s, staff.Owner, d);
        }
    }

    private static async Task<CheckoutStayResult> CheckoutAsync(EndToEndTests.Staff staff, Stay st)
    {
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500000), Ct);
        var a = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{st.FolioA}", Ct);
        if (a.Totals.BalancePaise > 0)
            await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(st.FolioA, "payment", "Cash", a.Totals.BalancePaise, null, till.TillId), Ct);
        var b = await Wire.GetAsync<FolioView>(staff.Reception, $"/folios/{st.FolioB}", Ct);
        var req = await Wire.CommandAsync<AdjustmentResult>(staff.Reception, "RequestAdjustment", new RequestAdjustmentRequest("credit", st.FolioB, null, b.Totals.BalancePaise, "Bill to Deccan Agro (fictional)", b.Version), Ct);
        await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(req.ApprovalId!.Value, true, "Company account", req.ApprovalVersion!), Ct);
        return await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(st.CheckIn.StayId, st.CheckIn.StayVersion, CreditApprovalIds: [req.ApprovalId.Value]), Ct);
    }

    private static async Task<long> StaysOfAsync(EndToEndTests.Staff staff, long companyId)
    {
        var book = await Wire.GetAsync<CompanyBookView>(staff.Owner, "/groups/companies", Ct);
        return book.Companies.Single(c => c.CompanyId == companyId).Credit!.OpenStaysPaise;
    }

    [Fact]
    public async Task SF2B_CAP_exposure_of_the_company_folio_is_min_rate_cap_plus_tax_before_and_after_each_night()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "9800000701", 200_000);
        Assert.Equal(3 * 210_000L, await StaysOfAsync(staff, st.CompanyId)); // 3 × (2,000 + 5 %); the guest's 1,000 a night is never the company's
        for (var d = Day1; d < new DateOnly(2026, 10, 27); d = d.AddDays(1))
        {
            await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, d), Ct);
            Assert.Equal(3 * 210_000L, await StaysOfAsync(staff, st.CompanyId)); // after each night: posted + estimate of the rest, unchanged
            await EndToEndTests.CloseDayAsync(s, staff.Owner, d);
        }

        var b = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{st.FolioB}", Ct);
        var a = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{st.FolioA}", Ct);
        Assert.Equal(3 * 210_000L, b.Totals.TotalPaise);
        Assert.Equal(3 * 105_000L, a.Totals.TotalPaise);
        // audit 4: what the production sync reads back — the cap on the folio summary, the rest line's link to its cap line on the folio read
        var summary = await Wire.GetAsync<List<FolioSummaryDto>>(staff.Owner, $"/folios/by-reservation/{st.ReservationId}/summary", Ct);
        Assert.Equal(200_000L, summary.Single(f => f.Letter == "B").NightCapPaise);
        Assert.Null(summary.Single(f => f.Letter == "A").NightCapPaise);
        var rests = a.Lines.Where(l => l.NightRestOfChargeId is not null).ToList();
        Assert.Equal(3, rests.Count);
        Assert.All(rests, r => Assert.Contains(b.Lines, c => c.ChargeId == r.NightRestOfChargeId && c.ServiceDate == r.ServiceDate && c.NightRestOfChargeId is null));
    }

    [Fact]
    public async Task SF2B_CAP_bundled_plan_on_a_capped_night_one_candidate_composite_slab_on_both_lines_add_on_on_the_company_folio()
    {
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        // night 3,000 + add-on 5,000 = 8,000 > 7,500: the composite slab is 18 %
        var st = await OpenAsync(s, staff, "9800000702", 200_000, "CPCAP", 500_000);
        // exposure per night on B: cap line 2,000 + 18 % and the add-on 5,000 + 18 % = 8,260; three nights
        Assert.Equal(3 * 826_000L, await StaysOfAsync(staff, st.CompanyId));
        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(st.CheckIn.StayId, Day1), Ct);
        var run = await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct);
        Assert.Equal(1, run.Posted); // one candidate per night, not one per room line
        var rooms = await s.CountAsync($"SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {st.ReservationId} AND c.kind = 'room' AND c.tax_bps = 1800", Ct);
        Assert.Equal(2, rooms); // both lines of the pair at the composite slab
        Assert.Equal(st.FolioB, await LongAsync(s, $"SELECT folio_id FROM bill.charge WHERE charge_id = {run.ChargeIds[0]}")); // the add-on follows the cap line's folio
        Assert.Equal(500_000L, await LongAsync(s, $"SELECT amount_paise FROM bill.charge WHERE charge_id = {run.ChargeIds[0]}")); // outside the cap
        Assert.Equal(0, (await Wire.CommandAsync<MealPlanNightsResult>(staff.Owner, "PostMealPlanNights", new PostMealPlanNightsRequest(), Ct)).Posted);
    }

    [Fact]
    public async Task SF2B_CAP_three_night_capped_stay_equals_the_uncapped_control_in_revenue_tax_and_invoices_company_folio_first()
    {
        (string[] Nos, long Taxable, long Cgst, long Sgst, long Total) capped, control;
        string[] nosCapped;
        await using (var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct))
        {
            using var staff = await EndToEndTests.SignInStaffAsync(s);
            var st = await OpenAsync(s, staff, "9800000703", 200_000);
            await PostThreeNightsAsync(s, staff, st);
            var co = await CheckoutAsync(staff, st);
            nosCapped = [.. co.InvoiceNos!];
            Assert.Equal(2, nosCapped.Length);
            var noB = (string)(await s.ScalarAsync($"SELECT invoice_no FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {st.FolioB}", Ct))!;
            Assert.Equal(noB, nosCapped[0]); // DEC-294: the company folio is numbered first
            capped = (nosCapped, await LongAsync(s, "SELECT SUM(taxable_paise) FROM ivc.invoice"), await LongAsync(s, "SELECT SUM(cgst_paise) FROM ivc.invoice"),
                await LongAsync(s, "SELECT SUM(sgst_paise) FROM ivc.invoice"), await LongAsync(s, "SELECT SUM(total_paise) FROM ivc.invoice"));
            Assert.Equal(6, await s.CountAsync("SELECT COUNT(*) FROM bill.charge WHERE kind = 'room'", Ct)); // 3 nights × (cap line + rest line)
            Assert.Equal(900_000L, await LongAsync(s, "SELECT SUM(amount_paise) FROM bill.charge WHERE kind = 'room'")); // 9,000 room revenue: the pair of a night is the night
            // the readers count 3 nights, bill the stay once
            var src = s.Services.GetRequiredService<Hcc.Reporting.Analytics.SqlAnalyticsInputSource>();
            var input = await src.LoadAsync(s.PropertyId, new DateOnly(2026, 10, 27), Ct);
            var bill = Assert.Single(input.Bills, b => !b.Legacy);
            Assert.Equal(3, bill.ChargedNights);
            Assert.Equal(900_000L, bill.RoomChargePaise);
            var facts = s.Services.GetRequiredService<Hcc.Reporting.Reports.StudyPack.IStudyPackFacts>();
            var nights = await facts.RoomNightsAsync(s.PropertyId, Day1, new DateOnly(2026, 10, 26), Ct);
            Assert.Equal(3, nights.Count);
            Assert.Equal(900_000L, nights.Sum(n => n.AmountPaise));
            // the unit tariff of a capped night is the pair's sum, never a part
            var gstStore = s.Services.GetRequiredService<Hcc.Infrastructure.SqlServer.Tax.SqlGstMasterStore>();
            Assert.Equal(300_000L, await gstStore.MaxUnitTariffAsync(null, s.PropertyId, Day1, new DateOnly(2026, 10, 26), Ct));
            // company business: only the company folio's cap lines (R8), 3 nights
            using var resp = await staff.Owner.GetAsync(ApiConventions.BasePath + "/reports/rpt.guests.company-business?from=2026-10-24&to=2026-10-27&all=true", Ct);
            var body = await resp.Content.ReadAsStringAsync(Ct);
            Assert.True(resp.IsSuccessStatusCode, body);
            var row = Assert.Single(JsonNode.Parse(body)!["rows"]!.AsArray(), x => (string?)x!["cells"]!["company"] == "Deccan Agro Ltd (fictional)")!["cells"]!;
            Assert.Equal(3L, row["roomNights"]!.GetValue<long>());
            Assert.Equal(600_000L, row["tariff"]!.GetValue<long>());
        }

        await using (var s2 = await HccServer.StartAsync(SfGoldenTests.Seed, Ct))
        {
            using var staff = await EndToEndTests.SignInStaffAsync(s2);
            var st = await OpenAsync(s2, staff, "9800000704", null);
            await PostThreeNightsAsync(s2, staff, st);
            var co = await CheckoutAsync(staff, st);
            Assert.Equal(3, await s2.CountAsync("SELECT COUNT(*) FROM bill.charge WHERE kind = 'room'", Ct));
            control = ([.. co.InvoiceNos!], await LongAsync(s2, "SELECT SUM(taxable_paise) FROM ivc.invoice"), await LongAsync(s2, "SELECT SUM(cgst_paise) FROM ivc.invoice"),
                await LongAsync(s2, "SELECT SUM(sgst_paise) FROM ivc.invoice"), await LongAsync(s2, "SELECT SUM(total_paise) FROM ivc.invoice"));
        }

        Assert.Equal((control.Taxable, control.Cgst, control.Sgst, control.Total), (capped.Taxable, capped.Cgst, capped.Sgst, capped.Total)); // same revenue, same tax, same bill
    }
}

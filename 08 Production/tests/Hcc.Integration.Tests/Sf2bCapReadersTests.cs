using System.Globalization;
using System.Text.Json.Nodes;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Customers;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF2B-FU] cap audit finding 3, over HTTP on SQL Server: three night readers read a CAPPED 3-night stay (room 201, Rs 3,000 a night, company folio B cap Rs 2,000, guest folio A pays the rest)
/// next to an UNCAPPED control stay (room 202, same dates and rate, one folio). A capped night is two room lines, so a reader that counts room lines would see 6 nights instead of 3 (ADR halves).
/// One test per reader: manager's flash (MeasDailyReportsA), room-wise revenue (RoomWiseRevenueReport), customer average rate (SqlCustomerStore). Fictional data; GSTIN 27AAPFU0939F1ZV.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf2bCapReadersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Gstin = "27AAPFU0939F1ZV";
    private static readonly DateOnly Day1 = new(2026, 10, 24);

    private const string Seed = """
        INSERT inv.property(code, name, time_zone, business_date) VALUES ('DEMO', N'HCC Demo Residency (fictional)', 'Asia/Kolkata', '2026-10-24');
        DECLARE @p INT = SCOPE_IDENTITY();
        UPDATE inv.property SET gstin = '27AAAAA0000A1Z2', address = N'12 Station Road, Latur (fictional)' WHERE property_id = @p;
        INSERT inv.room_type(property_id, code, max_occupancy, name, rack_rate_paise, sort_order) VALUES (@p, 'Deluxe', 3, N'Deluxe', 300000, 1);
        DECLARE @t INT = SCOPE_IDENTITY();
        INSERT inv.room(property_id, room_no, room_type_id) VALUES (@p, '201', @t), (@p, '202', @t);
        EXEC inv.usp_rebuild_type_night_count @p, '2026-10-01', '2027-01-01';
        SELECT @p;
        """;

    private sealed record World(HccServer Server, EndToEndTests.Staff Staff, long CappedReservation, long CappedStay, long ControlReservation, long ControlStay, string CappedPhone, string ControlPhone) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Staff.Dispose();
            await Server.DisposeAsync();
        }
    }

    /// <summary>Opens one in-house stay in `roomNo`, 24-27 Oct at Rs 3,000; when `cap` is given a company pays the room on folio B with that cap.</summary>
    private static async Task<(long Reservation, long Stay)> OpenAsync(HccServer s, EndToEndTests.Staff staff, string roomNo, string guest, string phone, long? cap)
    {
        var room = await s.CountAsync($"SELECT room_id FROM inv.room WHERE room_no = '{roomNo}'", Ct);
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-27", 1, 0, room), Ct);
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guest, phone), room), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guest, phone, Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1701")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        if (cap is not null)
        {
            var company = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, "Deccan Agro Ltd (fictional)", Gstin, City: "Latur", CreditLimitPaise: 500_000_000), Ct);
            await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", company.CompanyId, null, null, null, ["room"], "Company pays the room", cap), Ct);
        }

        return (booking.ReservationId, stay.StayId);
    }

    /// <summary>The capped stay (room 201) and the control (room 202), three nights posted for both and each day closed.</summary>
    private static async Task<World> BuildAsync(string cappedPhone, string controlPhone)
    {
        var s = await HccServer.StartAsync(Seed, Ct);
        var staff = await EndToEndTests.SignInStaffAsync(s);
        var capped = await OpenAsync(s, staff, "201", "Cap Guest (fictional)", cappedPhone, 200_000);
        var control = await OpenAsync(s, staff, "202", "Control Guest (fictional)", controlPhone, null);
        for (var d = Day1; d < new DateOnly(2026, 10, 27); d = d.AddDays(1))
        {
            await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(capped.Stay, d), Ct);
            await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(control.Stay, d), Ct);
            await EndToEndTests.CloseDayAsync(s, staff.Owner, d);
        }

        return new World(s, staff, capped.Reservation, capped.Stay, control.Reservation, control.Stay, cappedPhone, controlPhone);
    }

    private static async Task<JsonNode> ReportAsync(World w, string path)
    {
        using var resp = await w.Staff.Owner.GetAsync(ApiConventions.BasePath + path, Ct);
        var body = await resp.Content.ReadAsStringAsync(Ct);
        Assert.True(resp.IsSuccessStatusCode, body);
        return JsonNode.Parse(body)!;
    }

    [Fact]
    public async Task SF2B_FU_manager_flash_adr_counts_a_capped_pair_as_one_night()
    {
        await using var w = await BuildAsync("9800000801", "9800000802");
        Assert.Equal(9, await w.Server.CountAsync("SELECT COUNT(*) FROM bill.charge WHERE kind = 'room'", Ct)); // 3 capped nights x 2 lines + 3 control nights
        // one day: the capped pair (2,000 + 1,000) and the control night (3,000) = Rs 6,000 over TWO charged nights; a reader counting room lines would see three and give Rs 2,000
        var body = await ReportAsync(w, "/reports/rpt.guests.manager-flash?from=2026-10-25&compare=budget&all=true");
        var adr = Assert.Single(body["rows"]!.AsArray(), x => (string?)x!["cells"]!["kpi"] == "ADR")!["cells"]!;
        Assert.Equal(300_000L, adr["amtActual"]!.GetValue<long>());
        // the report has no charged-night cell: the count is pinned by the two numbers ADR is made of. Room revenue of the day is Rs 6,000, so ADR 3,000 can only come from exactly TWO charged nights (not three lines)
        Assert.Equal(600_000L, await w.Server.CountAsync("SELECT ISNULL(SUM(amount_paise), 0) FROM bill.charge WHERE kind = 'room' AND service_date = '2026-10-25' AND reverses_charge_id IS NULL", Ct));
    }

    [Fact]
    public async Task SF2B_FU_room_wise_revenue_counts_three_nights_and_sums_cap_and_rest_lines()
    {
        await using var w = await BuildAsync("9800000803", "9800000804");
        var body = await ReportAsync(w, "/reports/rpt.rooms.room-wise-revenue?from=2026-10-24&to=2026-10-26&groupBy=room&all=true");
        var rows = body["rows"]!.AsArray();
        var capped = Assert.Single(rows, x => (string?)x!["cells"]!["name"] == "201")!["cells"]!;
        var control = Assert.Single(rows, x => (string?)x!["cells"]!["name"] == "202")!["cells"]!;
        Assert.Equal(3L, capped["nights"]!.GetValue<long>()); // 3 nights, not 6 lines
        Assert.Equal(900_000L, capped["tariff"]!.GetValue<long>()); // cap lines (3 x 2,000) + rest lines (3 x 1,000)
        Assert.Equal(900_000L, capped["total"]!.GetValue<long>());
        Assert.Equal(300_000L, capped["avg"]!.GetValue<long>());
        foreach (var k in new[] { "nights", "tariff", "extra", "other", "total", "avg" })
            Assert.Equal(control[k]!.GetValue<long>(), capped[k]!.GetValue<long>()); // equal to the uncapped control
    }

    [Fact]
    public async Task SF2B_FU_customer_average_rate_is_per_night_not_per_line()
    {
        await using var w = await BuildAsync("9800000805", "9800000806");
        // the guests have stayed: the profile's average rate reads the departed stays
        await w.Server.ScalarAsync($"UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id IN ({w.CappedReservation}, {w.ControlReservation});", Ct);
        async Task<CustomerProfile> ProfileAsync(string phone)
        {
            var list = await Wire.GetAsync<CustomerList>(w.Staff.Owner, "/customers?q=" + phone, Ct);
            var c = Assert.Single(list.Customers);
            return await Wire.GetAsync<CustomerProfile>(w.Staff.Owner, "/customers/profile?key=" + Uri.EscapeDataString(c.Key), Ct);
        }

        var capped = await ProfileAsync(w.CappedPhone);
        var control = await ProfileAsync(w.ControlPhone);
        Assert.Equal(3, control.Nights);
        Assert.Equal(3, capped.Nights);
        Assert.NotNull(control.AvgRatePaise);
        Assert.Equal(control.AvgRatePaise, capped.AvgRatePaise); // per night, equal to the uncapped control, not half
        Assert.Equal(control.LifetimePaise, capped.LifetimePaise);
    }
}

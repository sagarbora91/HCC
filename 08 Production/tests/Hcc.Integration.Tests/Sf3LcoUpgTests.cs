using System.Globalization;
using System.Net;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Inventory;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Meas;
using Hcc.Contracts.Reservations;
using Hcc.Contracts.Stays;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF3-LCOUPG] over HTTP on SQL Server: a paid upgrade / late check-out is a real folio SERVICE line at the ROOM slab of the stay's night (MEAS_CHARGE_NOT_WIRED is gone). Golden (twin of the prototype):
/// night Rs 1,904.76 (5 %): upgrade net 190,476 -> tax 9,524 (CGST 4,762 + SGST 4,762), line Rs 2,000.00; night Rs 8,000.00 (18 %): late check-out Rs 1,000.00 -> tax 18,000; exactly Rs 7,500.00 is 5 %,
/// one paisa more 18 %; a capped night (Rs 8,000, cap Rs 5,000) is decided by the pair sum (18 %) and lands on folio A (extras route); the company guard refuses a charge on a company folio over its limit.
/// The fee masters are empty: nothing typed = refused (VALIDATION, the same words as the prototype). Fictional data, one-night stays on 24 Oct 2026; GSTIN 27AAPFU0939F1ZV.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3LcoUpgTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Gstin = "27AAPFU0939F1ZV";
    private static readonly DateOnly Day1 = new(2026, 10, 24);

    private const string Seed = """
        INSERT inv.property(code, name, time_zone, business_date) VALUES ('DEMO', N'HCC Demo Residency (fictional)', 'Asia/Kolkata', '2026-10-24');
        DECLARE @p INT = SCOPE_IDENTITY();
        UPDATE inv.property SET gstin = '27AAAAA0000A1Z2', address = N'12 Station Road, Latur (fictional)' WHERE property_id = @p;
        INSERT inv.room_type(property_id, code, max_occupancy, name, rack_rate_paise, sort_order) VALUES
          (@p, 'STD', 3, N'Standard', 190476, 1), (@p, 'SUI', 3, N'Suite', 800000, 2), (@p, 'EDG', 3, N'Edge', 750000, 3), (@p, 'EDH', 3, N'Edge plus', 750001, 4), (@p, 'DLX', 3, N'Deluxe', 300000, 5);
        INSERT inv.room(property_id, room_no, room_type_id)
          SELECT @p, r.no, t.room_type_id FROM (VALUES ('201','STD'),('202','SUI'),('203','EDG'),('204','EDH'),('205','DLX'),('206','DLX'),('207','DLX'),('212','SUI'),('213','SUI'),('214','SUI'),('215','STD')) r(no, code)
          JOIN inv.room_type t ON t.property_id = @p AND t.code = r.code;
        EXEC inv.usp_rebuild_type_night_count @p, '2026-10-01', '2027-01-01';
        SELECT @p;
        """;

    private sealed record Stay(long ReservationId, CheckInResult CheckIn, long FolioA, long FolioB);

    private static long Phone;

    private static async Task<Stay> OpenAsync(HccServer s, EndToEndTests.Staff staff, string room, long rate, string? company = null, long? cap = null, bool extras = false, long limit = 500_000_000)
    {
        var roomId = await s.CountAsync($"SELECT room_id FROM inv.room WHERE room_no = '{room}'", Ct);
        var phone = "98000" + Interlocked.Increment(ref Phone).ToString("D5", CultureInfo.InvariantCulture);
        var guest = $"Lcoupg Guest {room} (fictional)";
        var quote = await Wire.CommandAsync<QuoteResult>(staff.Reception, "QuoteStay", new QuoteStayRequest("2026-10-24", "2026-10-25", 1, 0, roomId), Ct);
        Assert.Equal(rate, quote.NetPaise); // the stay's night tariff is the room type's rack rate in this fixture
        var booking = await Wire.CommandAsync<ReservationResult>(staff.Reception, "CreateReservation", new CreateReservationRequest(quote.QuoteId, quote.Version, new GuestInput(guest, phone), roomId), Ct);
        var details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        await Wire.CommandAsync<RegisterGuestResult>(staff.Reception, "RegisterGuest", new RegisterGuestRequest(booking.ReservationId, details.Version,
            new GuestDraftDto(guest, phone, Address: "4 Ganj Golai, Latur (fictional)", Nationality: "Indian", IdType: "Aadhaar", IdLast4: "1701")), Ct);
        details = await Wire.GetAsync<ReservationDetails>(staff.Reception, $"/reservations/{booking.ReservationId}", Ct);
        var stay = await Wire.CommandAsync<CheckInResult>(staff.Reception, "CheckIn", new CheckInRequest(booking.ReservationId, details.Version), Ct);
        long folioB = 0;
        if (company is not null)
        {
            var co = await Wire.CommandAsync<CompanyResult>(staff.Owner, "SaveCompany", new SaveCompanyRequest(null, null, company, Gstin, City: "Latur", CreditLimitPaise: limit), Ct);
            var b = await Wire.CommandAsync<FolioCommandResult>(staff.Owner, "OpenFolio", new OpenFolioRequest(booking.ReservationId, "company", co.CompanyId, null, null, null, extras ? ["room", "extras"] : ["room"], "Company pays", cap), Ct);
            folioB = b.FolioId;
        }

        await Wire.CommandAsync<ChargeResult>(staff.Owner, "PostRoomNight", new PostRoomNightRequest(stay.StayId, Day1), Ct);
        return new Stay(booking.ReservationId, stay, stay.FolioId, folioB);
    }

    private static Task<MeasCaptureResult> UpgradeAsync(EndToEndTests.Staff staff, Stay st, long? amount) =>
        Wire.CommandAsync<MeasCaptureResult>(staff.Reception, "SetBookingExtra", new SetBookingExtraRequest(st.ReservationId, "DLX", "UPG", "paid", amount, null, null, null, null), Ct);

    private static Task<MeasCaptureResult> LateAsync(EndToEndTests.Staff staff, Stay st, long? amount, string item = "LCO2", string time = "19:00") =>
        Wire.CommandAsync<MeasCaptureResult>(staff.Reception, "SetBookingExtra", new SetBookingExtraRequest(st.ReservationId, null, item, null, amount, time, null, null, null), Ct);

    private static async Task<FolioLineView> UpsellLineAsync(EndToEndTests.Staff staff, long folioId, string prefix)
    {
        var f = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{folioId}", Ct);
        return f.Lines.Single(l => l.Label.StartsWith(prefix, StringComparison.Ordinal) && l.ReversesChargeId is null);
    }

    private static async Task<int> CountLinesAsync(HccServer s, long reservationId, string prefix) =>
        (int)await s.CountAsync($"SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {reservationId} AND c.label LIKE '{prefix}%'", Ct);

    [Fact]
    public async Task SF3_LCOUPG_golden_upgrade_on_a_Rs_1904_76_night_is_5_percent_tax_9524_CGST_4762_SGST_4762_line_Rs_2000_log_linked_invoice_at_5_percent()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "201", 190_476);
        await UpgradeAsync(staff, st, 190_476);
        var line = await UpsellLineAsync(staff, st.FolioA, "UPG");
        Assert.Equal(("service", 190_476L, 500, 9_524L), (line.Kind, line.AmountPaise, line.TaxBps, line.TaxPaise));
        Assert.Equal(200_000L, line.AmountPaise + line.TaxPaise);
        Assert.NotEqual(34_286L, line.TaxPaise); // the old 18 % "other services" figure
        var f = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{st.FolioA}", Ct);
        Assert.Equal(2 * 200_000L, f.Totals.TotalPaise); // the night 190,476 + 9,524 and the upgrade 190,476 + 9,524
        // the append-only log row links the posted charge and the typed net amount
        Assert.Equal(line.ChargeId, await LongAsync(s, $"SELECT charge_id FROM meas.booking_extra_log WHERE reservation_id = {st.ReservationId} AND item = 'UPG'"));
        Assert.Equal(190_476L, await LongAsync(s, $"SELECT amount_paise FROM meas.booking_extra_log WHERE reservation_id = {st.ReservationId} AND item = 'UPG'"));
        // check-out: the tax invoice shows the line at 5 %, taxable 190,476, CGST 4,762 + SGST 4,762 (SAC 996311 accommodation: the line carries the room-slab snapshot, category room; CA to confirm)
        var till = await Wire.CommandAsync<TillResult>(staff.Owner, "CreateTill", new CreateTillRequest("FD-1", "Front desk"), Ct);
        await Wire.CommandAsync<ShiftResult>(staff.Reception, "OpenShift", new OpenShiftRequest(till.TillId, 500000), Ct);
        await Wire.CommandAsync<ReceiptResult>(staff.Reception, "RecordReceipt", new RecordReceiptRequest(st.FolioA, "payment", "Cash", f.Totals.BalancePaise, null, till.TillId), Ct);
        await Wire.CommandAsync<CheckoutStayResult>(staff.Reception, "CheckoutStay", new CheckoutStayRequest(st.CheckIn.StayId, st.CheckIn.StayVersion), Ct);
        await Wire.CommandAsync<Hcc.Contracts.Invoices.IssueInvoiceResult>(staff.Reception, "IssueInvoice", new Hcc.Contracts.Invoices.IssueInvoiceRequest("folio", st.FolioA), Ct);
        var inv = $"FROM ivc.invoice_line l JOIN ivc.invoice i ON i.invoice_id = l.invoice_id WHERE i.source_kind = 'folio' AND i.source_id = {st.FolioA} AND l.description LIKE 'UPG%'";
        Assert.Equal(1L, await LongAsync(s, $"SELECT COUNT(*) FROM ivc.invoice WHERE source_kind = 'folio' AND source_id = {st.FolioA}"));
        Assert.Equal((190_476L, 500L, 4_762L, 4_762L, 9_524L), (await LongAsync(s, $"SELECT l.taxable_paise {inv}"), await LongAsync(s, $"SELECT l.tax_bps {inv}"),
            await LongAsync(s, $"SELECT l.cgst_paise {inv}"), await LongAsync(s, $"SELECT l.sgst_paise {inv}"), await LongAsync(s, $"SELECT l.tax_paise {inv}")));
        Assert.Equal("996311", (string)(await s.ScalarAsync($"SELECT l.sac {inv}", Ct))!);
        Assert.Equal(1L, await LongAsync(s, $"SELECT COUNT(*) {inv}")); // once on the document
    }

    private static async Task<long> LongAsync(HccServer s, string sql) => Convert.ToInt64(await s.ScalarAsync(sql, Ct), CultureInfo.InvariantCulture);

    [Fact]
    public async Task SF3_LCOUPG_golden_late_checkout_on_a_Rs_8000_night_is_18_percent_Rs_1000_net_tax_Rs_180_total_Rs_1180()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "202", 800_000);
        await LateAsync(staff, st, 100_000);
        var line = await UpsellLineAsync(staff, st.FolioA, "LCO2");
        Assert.Equal(("service", 100_000L, 1800, 18_000L, 118_000L), (line.Kind, line.AmountPaise, line.TaxBps, line.TaxPaise, line.AmountPaise + line.TaxPaise));
        Assert.StartsWith("LCO2 · Late check-out (after 18:00)", line.Label, StringComparison.Ordinal);
        await LateAsync(staff, st, 100_000, "LCO1", "15:00");
        Assert.Equal(2, await CountLinesAsync(s, st.ReservationId, "LCO"));
    }

    [Theory]
    [InlineData("203", 750_000L, 500)] // exactly Rs 7,500.00 is 5 %
    [InlineData("204", 750_001L, 1800)] // one paisa more is 18 %
    [InlineData("215", 190_476L, 500)]
    public async Task SF3_LCOUPG_the_tariff_decides_the_slab_not_the_size_of_the_charge(string room, long rate, int bps)
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, room, rate);
        await UpgradeAsync(staff, st, 100); // first: it records the booked type (a late check-out first would keep the assigned type as booked)
        Assert.Equal(bps, (await UpsellLineAsync(staff, st.FolioA, "UPG")).TaxBps);
        await LateAsync(staff, st, 99_999_999); // a Rs 10 lakh late check-out does not change the room's slab
        Assert.Equal(bps, (await UpsellLineAsync(staff, st.FolioA, "LCO2")).TaxBps);
    }

    [Fact]
    public async Task SF3_LCOUPG_capped_night_Rs_8000_cap_Rs_5000_the_PAIR_SUM_decides_18_percent_tax_Rs_180_and_the_line_goes_to_folio_A_not_the_company_folio()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "212", 800_000, "Deccan Agro Ltd (fictional)", 500_000);
        Assert.Equal(2L, await s.CountAsync($"SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {st.ReservationId} AND c.kind = 'room'", Ct));
        await LateAsync(staff, st, 100_000);
        var line = await UpsellLineAsync(staff, st.FolioA, "LCO2");
        Assert.Equal((100_000L, 1800, 18_000L), (line.AmountPaise, line.TaxBps, line.TaxPaise));
        Assert.Equal(0, (await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{st.FolioB}", Ct)).Lines.Count(l => l.Label.StartsWith("LCO", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task SF3_LCOUPG_a_capped_night_whose_pair_sum_is_under_the_boundary_stays_5_percent()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "205", 300_000, "Deccan Agro Ltd (fictional)", 100_000);
        await LateAsync(staff, st, 100_000);
        Assert.Equal(500, (await UpsellLineAsync(staff, st.FolioA, "LCO2")).TaxBps);
    }

    [Fact]
    public async Task SF3_LCOUPG_extras_routed_to_the_company_folio_takes_the_line_there_and_the_company_limit_guard_refuses_over_the_limit_with_nothing_posted()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var roomy = await OpenAsync(s, staff, "206", 300_000, "Roomy Co (fictional)", null, extras: true);
        await LateAsync(staff, roomy, 50_000);
        var onB = await UpsellLineAsync(staff, roomy.FolioB, "LCO2");
        Assert.Equal((500, 2_500L), (onB.TaxBps, onB.TaxPaise));
        // limit Rs 3,300: the night (Rs 3,150) fits, the late check-out (Rs 525) takes the company over -> refused, no override
        var tight = await OpenAsync(s, staff, "207", 300_000, "Tight Co (fictional)", null, extras: true, limit: 330_000);
        var before = await CountLinesAsync(s, tight.ReservationId, "LCO");
        var err = await Wire.CommandFailsAsync(staff.Reception, "SetBookingExtra", new SetBookingExtraRequest(tight.ReservationId, null, "LCO2", null, 50_000, "19:00", null, null, null), HttpStatusCode.Conflict, "INVALID_TRANSITION", Ct);
        Assert.Contains("this split folio needs", err.Message, StringComparison.Ordinal);
        Assert.Equal(before, await CountLinesAsync(s, tight.ReservationId, "LCO"));
        Assert.Equal(0L, await s.CountAsync($"SELECT COUNT(*) FROM meas.booking_extra_log WHERE reservation_id = {tight.ReservationId}", Ct)); // the capture rolled back with the charge
    }

    [Fact]
    public async Task SF3_LCOUPG_with_the_fee_master_empty_nothing_typed_is_refused_VALIDATION_with_the_prototype_words_and_posts_nothing_a_waiver_still_needs_no_amount()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "213", 800_000);
        var a = await Wire.CommandFailsAsync(staff.Reception, "SetBookingExtra", new SetBookingExtraRequest(st.ReservationId, "DLX", "UPG", "paid", null, null, null, null, null), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("Enter the upgrade charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.", a.Message);
        var b = await Wire.CommandFailsAsync(staff.Reception, "SetBookingExtra", new SetBookingExtraRequest(st.ReservationId, null, "LCO2", null, null, "19:00", null, null, null), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("Enter the late check-out charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.", b.Message);
        var zero = await Wire.CommandFailsAsync(staff.Reception, "SetBookingExtra", new SetBookingExtraRequest(st.ReservationId, null, "LCO2", null, 0, "19:00", null, null, null), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("Enter the late check-out charge in paise.", zero.Message);
        Assert.Equal(0, await CountLinesAsync(s, st.ReservationId, "UPG") + await CountLinesAsync(s, st.ReservationId, "LCO"));
        // the waiver (Manager) posts nothing and needs no amount
        await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "SetBookingExtra", new SetBookingExtraRequest(st.ReservationId, null, "LCO1", null, null, "15:00", true, "Guest is a VIP", null), Ct);
        Assert.Equal(0, await CountLinesAsync(s, st.ReservationId, "LCO"));
        Assert.Equal(1L, await s.CountAsync($"SELECT COUNT(*) FROM meas.booking_extra_log WHERE reservation_id = {st.ReservationId} AND waived = 1 AND charge_id IS NULL", Ct));
    }

    [Fact]
    public async Task SF3_LCOUPG_the_idempotency_key_posts_the_paid_late_check_out_once()
    {
        await using var s = await HccServer.StartAsync(Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var st = await OpenAsync(s, staff, "214", 800_000);
        var key = Wire.NewKey("lco-once");
        var req = new SetBookingExtraRequest(st.ReservationId, null, "LCO2", null, 100_000, "19:00", null, null, null);
        await Wire.CommandAsync<MeasCaptureResult>(staff.Reception, "SetBookingExtra", req, Ct, key);
        await Wire.CommandAsync<MeasCaptureResult>(staff.Reception, "SetBookingExtra", req, Ct, key);
        Assert.Equal(1, await CountLinesAsync(s, st.ReservationId, "LCO"));
    }
}

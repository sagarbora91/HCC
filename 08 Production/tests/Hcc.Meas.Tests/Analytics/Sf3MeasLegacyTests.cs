// SF3 lane A2 `measlegacy` (contract section 7, A2): the server twins of the prototype tests in tests/stream-sf3-measlegacy.mjs.
// Part 1: pure selectors on a synthetic AnInput (fictional rows). Part 2: the SQL loader (SqlAnalyticsInputSource) on a fresh .\SQLEXPRESS database:
// a hall bill becomes an AnHall (not a rooms bill), a legacy bill carries lgc.bill.legacy_fy, "Rate changed A -> B" stay notes become rate-change events.
using System.Globalization;
using Hcc.Application.Reporting.Rpt;
using Hcc.Inventory.Tests.Harness;
using Hcc.Reporting.Analytics;

namespace Hcc.Meas.Tests.Analytics;

public sealed class Sf3MeasLegacyFixture : IAsyncLifetime
{
    private InventoryDatabase? _db;
    public InventoryDatabase Db => _db ?? throw new InvalidOperationException("Fixture not initialized.");
    public int P { get; private set; }

    private async Task<long> IdAsync(string sql) => Convert.ToInt64(await Db.ScalarAsync(sql), CultureInfo.InvariantCulture);

    public async ValueTask InitializeAsync()
    {
        _db = await InventoryDatabase.CreateAsync();
        P = (int)await IdAsync("INSERT inv.property(code, name, time_zone, business_date) OUTPUT INSERTED.property_id VALUES ('SA2', N'SF3 A2 test (fictional)', 'Asia/Kolkata', '2026-11-05');");
        var s1 = await IdAsync($"""
            INSERT lgc.stay(property_id, legacy_fy, legacy_booking_id, legacy_guest_id, customer_key, guest_name_snapshot, arrival_date, arrival_utc, departure_date, departure_utc,
                            nights, adults, children, room_no, room_count, status, notes)
            OUTPUT INSERTED.stay_id VALUES ({P}, '2024-25', 1, 9001, 'CKA2', N'Legacy guest (fictional)', '2025-04-01', '2025-04-01', '2025-04-03', '2025-04-03',
                            2, 2, 0, '101', 1, 'CheckedOut', N'Rate changed 3200 -> 3000, reason negotiated; Rate changed 3000 -> 0');
            """);
        await Db.ExecAsync($"INSERT lgc.room_segment(stay_id, seq, room_no, room_type_code, rate_paise, kind) VALUES ({s1}, 1, '101', 'DELUXE', 320000, 'booked');");
        var h1 = await IdAsync($"""
            INSERT lgc.stay(property_id, legacy_fy, legacy_booking_id, legacy_guest_id, customer_key, guest_name_snapshot, arrival_date, arrival_utc, departure_date, departure_utc,
                            nights, adults, children, room_no, room_count, status)
            OUTPUT INSERTED.stay_id VALUES ({P}, '2025-26', 2, 9002, 'CKA2H', N'Hall client (fictional)', '2025-06-10', '2025-06-10', '2025-06-10', '2025-06-10', 1, 2, 0, 'CONAC', 1, 'CheckedOut');
            """);
        await Db.ExecAsync($"INSERT lgc.room_segment(stay_id, seq, room_no, room_type_code, rate_paise, kind) VALUES ({h1}, 1, 'CONAC', 'CONF', 900000, 'booked');");
        // rooms bill: number year 2024-25, dated 3 Apr 2025 (2025-26 by date), unpaid, Rs 40,000.00
        await Db.ExecAsync($"""
            INSERT lgc.bill(property_id, legacy_fy, legacy_bill_no, legacy_transaction_id, stay_id, legacy_guest_id, customer_key, bill_date, bill_utc, room_no, nights,
                            room_charge_paise, extra_paise, fb_paise, laundry_paise, other_paise, discount_paise, room_gst_bps, room_gst_paise, fb_gst_paise, laundry_gst_paise,
                            other_gst_paise, advance_paise, net_paise, balance_paise, refund_paise, data_flag, paid_flag, b2b, out_of_fy)
            VALUES ({P}, '2024-25', 11, 11, {s1}, 9001, 'CKA2', '2025-04-03', '2025-04-03', '101', 2, 3800000, 0, 0, 0, 0, 0, 500, 200000, 0, 0, 0, 0, 4000000, 4000000, 0, 'C', 'N', 0, 0);
            """);
        // hall bill Rs 1,18,000.00 (net 1,00,000 + GST 18,000), Rs 18,000.00 unpaid
        await Db.ExecAsync($"""
            INSERT lgc.bill(property_id, legacy_fy, legacy_bill_no, legacy_transaction_id, stay_id, legacy_guest_id, customer_key, bill_date, bill_utc, room_no, nights,
                            room_charge_paise, extra_paise, fb_paise, laundry_paise, other_paise, discount_paise, room_gst_bps, room_gst_paise, fb_gst_paise, laundry_gst_paise,
                            other_gst_paise, advance_paise, net_paise, balance_paise, refund_paise, data_flag, paid_flag, b2b, out_of_fy)
            VALUES ({P}, '2025-26', 12, 12, {h1}, 9002, 'CKA2H', '2025-06-10', '2025-06-10', 'CONAC', 1, 10000000, 0, 0, 0, 0, 0, 1800, 1800000, 0, 0, 0, 0, 11800000, 1800000, 0, 'C', 'N', 0, 0);
            """);
    }

    public async ValueTask DisposeAsync() { if (_db is not null) await _db.DisposeAsync(); }
}

public sealed class Sf3MeasLegacyTests(Sf3MeasLegacyFixture f) : IClassFixture<Sf3MeasLegacyFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly AnParams NoParams = new();

    private static ReportRow? FyRow(ReportResult r, string section, string fy) =>
        r.Sections!.First(s => s.Key == section).Rows.FirstOrDefault(x => (string?)x.Cells["fy"] == "FY " + fy);
    private static long L(ReportRow row, string col) => Convert.ToInt64(row.Cells[col], CultureInfo.InvariantCulture);

    private static AnInput Mini(IReadOnlyList<AnBill>? bills = null, IReadOnlyList<AnHall>? halls = null, IReadOnlyList<AnRateChange>? rc = null, IReadOnlyList<AnStay>? stays = null) =>
        new([new AnRoom("101", "Deluxe", "2000-01-01")], stays ?? [], bills ?? [], [], "2026-10-24", "2026-10-30", "2020-03-01", "2021-03-31") { Halls = halls ?? [], RateChanges = rc };

    private static AnBill Bill(string id, string stay, string date, long room, long total, long paid, string? fy) =>
        new(id, stay, date, room, 0, 0, 0, total - room, total, 1, paid, true) { LegacyFy = fy };

    [Fact]
    public void SF3_A2_halls_are_their_own_billed_and_bad_debt_line_and_rooms_do_not_move()
    {
        AnBill[] bills = [Bill("LB1", "S1", "2025-05-02", 200000, 210000, 210000, "2025-26"), Bill("LB2", "S2", "2025-04-03", 3800000, 4000000, 0, "2024-25")];
        AnHall[] halls = [new("LH1", "2025-06-10", 10000000, 1800000, 11800000, 10000000, "2025-26", true)];
        var a = Mini(bills); var b = Mini(bills, halls);
        var fa = FyRow(LegacyRevenue.RevenueMonthly(a, new AnParams(Fy: "2025-26")), "fy-summary", "2025-26")!;
        var fb = FyRow(LegacyRevenue.RevenueMonthly(b, new AnParams(Fy: "2025-26")), "fy-summary", "2025-26")!;
        foreach (var k in new[] { "bills", "netBilled", "gst", "billed", "chargedNights", "adr", "received" }) Assert.Equal(fa.Cells[k], fb.Cells[k]);
        Assert.Equal(0L, L(fa, "hallsBilled")); Assert.Equal(11800000L, L(fb, "hallsBilled")); Assert.Equal(L(fb, "billed") + 11800000L, L(fb, "billedAll"));
        var da = LegacyZero.ReceivablesBadDebt(a, NoParams); var db = LegacyZero.ReceivablesBadDebt(b, NoParams);
        var sb = FyRow(db, "bad-debt-schedule", "2025-26")!;
        Assert.Equal(FyRow(da, "bad-debt-schedule", "2025-26") is { } sa ? L(sa, "due") : 0L, L(sb, "due"));
        Assert.Equal(1800000L, L(sb, "hallsDue")); Assert.Equal(L(sb, "due") + 1800000L, L(sb, "totalDue"));
        // fix round: Summary by FY lists the halls after the rooms Total, with a subtotal and a Total incl. halls (as the Bad Debt Schedule)
        var sm = db.Sections!.First(s => s.Key == "summary").Rows.ToList();
        var iTot = sm.FindIndex(x => (string?)x.Cells["fy"] == "Total"); var iHall = sm.FindIndex(x => (string?)x.Cells["kind"] == "Bad debt (legacy halls)");
        Assert.True(iTot >= 0 && iHall > iTot); Assert.Equal(4000000L, L(sm[iTot], "due")); Assert.Equal(100.0, Convert.ToDouble(sm[iHall].Cells["share"], CultureInfo.InvariantCulture));
        Assert.Equal(1800000L, L(sm.First(x => (string?)x.Cells["fy"] == "Halls total"), "due")); Assert.Equal("Total incl. halls", (string?)sm[^1].Cells["fy"]); Assert.Equal(5800000L, L(sm[^1], "due"));
        Assert.DoesNotContain(da.Sections!.First(s => s.Key == "summary").Rows, x => ((string?)x.Cells["fy"] ?? "").Contains("halls", StringComparison.OrdinalIgnoreCase));
    }

    private static AnStay Stay(string id, string from, string to, int nights, long rate) => new(id, "g" + id, "101", from, to, nights, rate, "Walk-in", null, null, null, "Departed", false, true);

    [Fact]
    public void SF3_A2_one_stay_with_a_zero_bill_and_a_to_zero_note_is_one_stay_row_and_one_expected_charge()
    {
        var bill = new AnBill("LB1", "S1", "2025-05-03", 0, 0, 0, 0, 0, 0, 2, 0, true);
        var r = LegacyZero.ZeroRateComplimentary(Mini([bill], null, [new("S1", "2025-05-03", "101", 200000, 0, null)], [Stay("S1", "2025-05-01", "2025-05-03", 2, 200000)]), new AnParams(Fy: "2025-26"));
        Assert.Single(r.Sections!.First(s => s.Key == "zero-events").Rows);
        var c = FyRow(r, "zero-by-fy-category", "2025-26")!; Assert.Equal((1L, 1L), (L(c, "c_Zero room charge"), L(c, "c_Zero rate")));   // the note still counts in the Zero rate count
        var g = r.Sections!.First(s => s.Key == "revenue-given-up").Rows; Assert.Equal(400000L, L(g[0], "amount")); Assert.Equal(400000L, L(g[2], "amount"));   // Rs 4,000.00, not Rs 8,000.00
    }

    [Fact]
    public void SF3_A2_a_stay_with_its_own_rate_0_takes_the_first_non_zero_A_of_its_to_zero_notes()
    {
        var bill = new AnBill("LB1", "S1", "2025-05-03", 0, 0, 0, 0, 0, 0, 2, 0, true);
        var r = LegacyZero.ZeroRateComplimentary(Mini([bill], null, [new("S1", "2025-05-03", "101", 200000, 0, null)], [Stay("S1", "2025-05-01", "2025-05-03", 2, 0)]), new AnParams(Fy: "2025-26"));
        Assert.Equal(400000L, L(r.Sections!.First(s => s.Key == "zero-events").Rows.Single(), "expected"));
        var g = r.Sections!.First(s => s.Key == "revenue-given-up").Rows; Assert.Equal((400000L, 400000L, 400000L), (L(g[0], "amount"), L(g[1], "amount"), L(g[2], "amount")));
    }

    [Fact]
    public void SF3_A2_a_note_row_whose_stay_has_a_bill_has_a_shortfall_in_estimate_B()
    {
        AnBill[] bills = [new("LB1", "S1", "2025-05-03", 100000, 0, 0, 0, 5000, 105000, 2, 105000, true), new("LB2", "S2", "2025-06-03", 900000, 0, 0, 0, 45000, 945000, 2, 945000, true)];
        AnRateChange[] rc = [new("S1", "2025-05-03", "101", 200000, 0, null), new("S2", "2025-06-03", "101", 200000, 0, null)];
        var r = LegacyZero.ZeroRateComplimentary(Mini(bills, null, rc, [Stay("S1", "2025-05-01", "2025-05-03", 2, 200000), Stay("S2", "2025-06-01", "2025-06-03", 2, 200000)]), new AnParams(Fy: "2025-26"));
        var g = r.Sections!.First(s => s.Key == "revenue-given-up").Rows; Assert.Equal((800000L, 300000L, 0L), (L(g[0], "amount"), L(g[1], "amount"), L(g[2], "amount")));
    }

    [Fact]
    public void SF3_A2_one_stay_with_two_to_zero_notes_counts_twice_and_its_expected_charge_enters_once()
    {
        var bill = new AnBill("LB1", "S1", "2025-05-03", 400000, 0, 0, 0, 20000, 420000, 2, 420000, true);
        var r = LegacyZero.ZeroRateComplimentary(Mini([bill], null, [new("S1", "2025-05-03", "101", 200000, 0, null), new("S1", "2025-05-03", "101", 150000, 0, null)], [Stay("S1", "2025-05-01", "2025-05-03", 2, 200000)]), new AnParams(Fy: "2025-26"));
        Assert.Equal(2L, L(FyRow(r, "zero-by-fy-category", "2025-26")!, "c_Zero rate")); Assert.Single(r.Sections!.First(s => s.Key == "zero-events").Rows);
        Assert.Equal(400000L, L(r.Sections!.First(s => s.Key == "revenue-given-up").Rows[0], "amount"));
    }

    [Fact]
    public void SF3_A2_bad_debt_is_filed_under_the_bill_number_year_not_the_bill_date()
    {
        AnBill[] bills = [Bill("LB2", "S2", "2025-04-03", 3800000, 4000000, 0, "2024-25")];
        var r = LegacyZero.ReceivablesBadDebt(Mini(bills), NoParams);
        Assert.Equal(4000000L, L(FyRow(r, "bad-debt-schedule", "2024-25")!, "due"));
        Assert.Null(FyRow(r, "bad-debt-schedule", "2025-26"));
        var nofy = LegacyZero.ReceivablesBadDebt(Mini([Bill("LB2", "S2", "2025-04-03", 3800000, 4000000, 0, null)]), NoParams);
        Assert.Equal(4000000L, L(FyRow(nofy, "bad-debt-schedule", "2025-26")!, "due"));       // no legacy_fy: the bill date decides, as before
    }

    [Fact]
    public void SF3_A2_rate_changed_from_A_to_B_events_feed_the_zero_rate_study()
    {
        AnStay Stay(string id, string from, string to, long rate) => new(id, "g" + id, "101", from, to, 2, rate, "Walk-in", null, null, null, "Departed", false, true);
        AnStay[] stays = [Stay("S1", "2025-05-01", "2025-05-03", 200000), Stay("S2", "2025-06-01", "2025-06-02", 0), Stay("S3", "2025-07-01", "2025-07-02", 150000)];
        AnBill[] bills = [Bill("LB1", "S1", "2025-05-03", 400000, 420000, 420000, null), Bill("LB2", "S2", "2025-06-02", 100000, 105000, 105000, null), Bill("LB3", "S3", "2025-07-02", 150000, 157500, 157500, null)];
        AnRateChange[] rc = [new("S1", "2025-05-03", "101", 200000, 150000, "negotiated"), new("S3", "2025-07-02", "101", 150000, 0, null)];
        var r = LegacyZero.ZeroRateComplimentary(Mini(bills, null, rc, stays), new AnParams(Fy: "2025-26"));
        var ev = r.Sections!.First(s => s.Key == "rate-change-events").Rows;
        Assert.Equal(2, ev.Count); Assert.Equal((200000L, 150000L), (L(ev[0], "from"), L(ev[0], "to")));
        var y = FyRow(r, "rate-changes-by-fy", "2025-26")!; Assert.Equal((2L, 1L, 1L), (L(y, "events"), L(y, "toZero"), L(y, "down")));
        Assert.Equal(1L, L(FyRow(r, "zero-by-fy-category", "2025-26")!, "c_Zero rate"));       // only the "-> 0" edit; legacy stay S2 (rate 0) is not counted by the old proxy
        var none = LegacyZero.ZeroRateComplimentary(Mini(bills, null, [], stays), new AnParams(Fy: "2025-26"));
        Assert.Equal(0L, L(FyRow(none, "zero-by-fy-category", "2025-26")!, "c_Zero rate"));
    }

    [Fact]
    public async Task SF3_A2_sql_loader_emits_halls_legacy_fy_and_rate_change_events()
    {
        var inp = await new SqlAnalyticsInputSource(f.Db.Platform).LoadAsync(f.P, new DateOnly(2026, 12, 31), Ct);
        Assert.Single(inp.Bills);                                                             // the hall bill is not a rooms bill
        Assert.Equal("2024-25", inp.Bills[0].LegacyFy);
        var h = Assert.Single(inp.Halls);
        Assert.Equal((11800000L, 10000000L, 1800000L, "2025-26"), (h.TotalPaise, h.NetPaise, h.GstPaise, h.LegacyFy));
        Assert.Equal(11800000L - 1800000L, h.PaidPaise);                                      // Rs 18,000.00 unpaid
        Assert.NotNull(inp.RateChanges); Assert.Equal(2, inp.RateChanges!.Count);
        Assert.Equal((320000L, 300000L, "negotiated"), (inp.RateChanges[0].FromPaise, inp.RateChanges[0].ToPaise, inp.RateChanges[0].Reason));
        Assert.Equal((300000L, 0L), (inp.RateChanges[1].FromPaise, inp.RateChanges[1].ToPaise));
        Assert.Equal("2025-04-03", inp.RateChanges[0].Date);                                  // check-out date
        var bad = LegacyZero.ReceivablesBadDebt(inp, NoParams);
        Assert.Equal(4000000L, L(FyRow(bad, "bad-debt-schedule", "2024-25")!, "due"));
        Assert.Equal(1800000L, L(FyRow(bad, "bad-debt-schedule", "2025-26")!, "hallsDue"));
    }
}

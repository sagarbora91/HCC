using System.Data;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Application.Meas;
using Hcc.Application.Reservations;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Tax;

namespace Hcc.Billing.Tests.Sql;

/// <summary>[SF3-LCOUPG] BillingService.PostUpsellChargeAsync on SQL Server: the paid upgrade / late check-out is a SERVICE line at the ROOM slab of the stay's night (dated GST master, tariff = the live room
/// lines of that night summed over every folio), CGST + SGST half away from zero, snapshot on the line, extras routing, the company posting guard, the half-day guard and the permission. Golden: night 190,476 (5 %) -> tax 9,524;
/// night 800,000 (18 %) -> late check-out 100,000 -> tax 18,000; exactly 750,000 is 5 %, 750,001 is 18 %; capped pair 500,000 + 300,000 -> 18 %.</summary>
[Trait("Category", "Sql")]
public class LcoUpgSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class LimitGuard(long limit) : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Upsell Co", null, null, null, null, null, new Dictionary<string, long>(), limit, "v", true));

        public Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyExposure(Paise.Zero, Paise.Zero, Paise.Zero, []));
    }

    private sealed class FakeBundle(long addOn) : IRoomNightBundle
    {
        public Task<Paise> BundledAddOnAsync(ICommandTransaction tx, long folioId, DateOnly serviceDate, CancellationToken ct = default) => Task.FromResult(new Paise(addOn));
    }

    /// <summary>A per-night agreed rate (inv.reservation_night in production); a night not in the table has none.</summary>
    private sealed class FakeAgreed(Dictionary<DateOnly, long> rates) : IAgreedNightRateSource
    {
        public Task<Hcc.Application.Reservations.AgreedNight?> GetAsync(ICommandTransaction tx, int propertyId, long reservationId, DateOnly night, CancellationToken ct = default) =>
            Task.FromResult<Hcc.Application.Reservations.AgreedNight?>(rates.TryGetValue(night, out var r) ? new Hcc.Application.Reservations.AgreedNight(reservationId, night, r, 0, 0) : null);
    }

    private sealed record Rig(SplitFolioService Folios, BillingService Billing);

    private Rig NewRig(long limit = 900_000_000, long bundle = 0, Dictionary<DateOnly, long>? agreed = null)
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var guard = new LimitGuard(limit);
        var store = new SqlSplitFolioStore(cf, billingStore, guard);
        var mover = new FolioChargeMoveService(db.Runner, db.Policy, store, billingStore, db.Clock, gst);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, lf: new LfApprovalDecisions([mover]), split: store, credit: guard, bundles: bundle > 0 ? new FakeBundle(bundle) : null, agreed: agreed is null ? null : new FakeAgreed(agreed));
        return new Rig(new SplitFolioService(db.Runner, db.Policy, store, db.Clock), billing);
    }

    private CommandContext Ctx(string op, int who = Who.Manager) => new(db.PropertyId, who, op, BillingDb.Key());

    private async Task<long> CompanyAsync() => await db.LongAsync("""
        INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
        OUTPUT INSERTED.company_id VALUES (@p, @n, '27AAACD1111A1Z1', 900000000, 1, SYSUTCDATETIME());
        """, ("@p", SqlDbType.Int, db.PropertyId), ("@n", SqlDbType.NVarChar, "Upsell Co " + Guid.NewGuid().ToString("N")[..6]));

    /// <summary>A one-night in-house stay at <paramref name="rate"/> with its night posted; a company folio B (room, optionally extras) with <paramref name="cap"/> when <paramref name="company"/>.</summary>
    private async Task<(long Rid, long FolioA, long FolioB)> StayAsync(Rig rig, long rate, bool company = false, long? cap = null, bool extras = false, int nights = 1, bool postNight = true, long? reservationRate = null)
    {
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(nights));
        if (reservationRate is { } rr) await db.LongAsync("UPDATE inv.reservation SET nightly_rate_paise = @n OUTPUT INSERTED.reservation_id WHERE reservation_id = @r;", ("@n", SqlDbType.BigInt, rr), ("@r", SqlDbType.BigInt, rid));
        db.Stays[rid] = (fa, rate);
        long fb = 0;
        if (company)
        {
            var co = await CompanyAsync();
            fb = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", co, null, null, null, extras ? ["room", "extras"] : ["room"], "Company pays", cap), Ct)).Value.FolioId;
        }

        if (postNight) await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct);
        return (rid, fa, fb);
    }

    private async Task<UpsellPosted> PostAsync(Rig rig, long rid, string item, long amount, int who = Who.Reception) =>
        (await db.Runner.RunAsync(Ctx("PostUpsell", who), new { rid, item, amount }, (tx, ct) => rig.Billing.PostUpsellChargeAsync(tx, db.As(who), rid, item, item + " · test", amount, ct), Ct)).Value;

    private async Task<(long Folio, long Amount, int Bps, long Tax, string Kind)> RowAsync(long chargeId)
    {
        await using var conn = await new SqlConnectionFactory(db.Options).OpenAsync(Ct);
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("SELECT folio_id, amount_paise, tax_bps, tax_paise, kind FROM bill.charge WHERE charge_id = @c", conn);
        cmd.Parameters.Add("@c", SqlDbType.BigInt).Value = chargeId;
        await using var rd = await cmd.ExecuteReaderAsync(Ct);
        Assert.True(await rd.ReadAsync(Ct));
        return (rd.GetInt64(0), rd.GetInt64(1), rd.GetInt32(2), rd.GetInt64(3), rd.GetString(4));
    }

    [Fact]
    public async Task SF3_LCOUPG_golden_190476_at_5_percent_tax_9524_and_the_old_18_percent_would_be_34286()
    {
        var rig = NewRig();
        var (rid, fa, _) = await StayAsync(rig, 190_476);
        var p = await PostAsync(rig, rid, "UPG", 190_476);
        Assert.Equal((500, 9_524L, new DateOnly(2026, 10, 24), 190_476L, fa), (p.TaxBps, p.TaxPaise, p.Night, p.TariffPaise, p.FolioId));
        Assert.Equal((fa, 190_476L, 500, 9_524L, "service"), await RowAsync(p.ChargeId));
        Assert.Equal(9_524L, GstMath.LineTax(new Paise(190_476), 500).Value);
        Assert.Equal(34_286L, GstMath.LineTax(new Paise(190_476), 1800).Value);
    }

    [Fact]
    public async Task SF3_LCOUPG_golden_800000_night_late_checkout_100000_is_18_percent_tax_18000()
    {
        var rig = NewRig();
        var (rid, fa, _) = await StayAsync(rig, 800_000);
        var p = await PostAsync(rig, rid, "LCO2", 100_000);
        Assert.Equal((fa, 100_000L, 1800, 18_000L, "service"), await RowAsync(p.ChargeId));
        Assert.Equal(118_000L, 100_000 + p.TaxPaise);
    }

    [Theory]
    [InlineData(749_999L, 500)]
    [InlineData(750_000L, 500)]
    [InlineData(750_001L, 1800)]
    [InlineData(100_000L, 500)]
    [InlineData(2_000_000L, 1800)]
    public async Task SF3_LCOUPG_boundary_the_tariff_of_the_night_decides_not_the_size_of_the_charge(long rate, int bps)
    {
        var rig = NewRig();
        var (rid, _, _) = await StayAsync(rig, rate);
        Assert.Equal(bps, (await PostAsync(rig, rid, "LCO1", 99_999_999)).TaxBps);
        Assert.Equal(bps, (await PostAsync(rig, rid, "UPG", 100)).TaxBps);
    }

    [Fact]
    public async Task SF3_LCOUPG_capped_night_the_pair_sum_800000_decides_18_percent_and_the_charge_goes_to_folio_A_the_extras_route()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayAsync(rig, 800_000, company: true, cap: 500_000, reservationRate: 500_000); // the reservation's headline rate would say 5 %: only the posted pair (800,000) gives 18 %
        var p = await PostAsync(rig, rid, "LCO2", 100_000);
        Assert.Equal((800_000L, 1800, 18_000L, fa), (p.TariffPaise, p.TaxBps, p.TaxPaise, p.FolioId));
        Assert.NotEqual(fb, (await RowAsync(p.ChargeId)).Folio);
    }

    [Fact]
    public async Task SF3_LCOUPG_extras_routed_to_the_company_folio_lands_there_at_the_room_slab_the_company_limit_refusal_is_proved_over_HTTP_with_the_real_exposure()
    {
        // The guard here is a fake exposure source (zero); the refusal over the limit with the REAL exposure is Hcc.Integration.Tests Sf3LcoUpgTests (extras_routed_to_the_company_folio...).
        var rig = NewRig();
        var (rid, _, fb) = await StayAsync(rig, 300_000, company: true, extras: true);
        var p = await PostAsync(rig, rid, "LCO2", 50_000);
        Assert.Equal((fb, 500, 2_500L), (p.FolioId, p.TaxBps, p.TaxPaise));
    }

    [Fact]
    public async Task SF3_LCOUPG_the_half_day_check_out_line_blocks_a_paid_late_check_out_but_not_an_upgrade()
    {
        var rig = NewRig();
        var (rid, fa, _) = await StayAsync(rig, 190_476);
        await db.Runner.RunAsync(Ctx("Half"), new { rid }, async (tx, ct) => { await rig.Billing.PostLateCheckoutAsync(tx, db.As(Who.Manager), fa, BillingDb.Day, 190_476, 95_238, MeasUpsellRules.HalfDayLabel, ct); return new { posted = true }; }, Ct);
        var e = await Assert.ThrowsAsync<HccException>(() => PostAsync(rig, rid, "LCO2", 5_000));
        Assert.Equal((HccErrorCode.INVALID_TRANSITION, MeasUpsellRules.HalfDayAlreadyPosted), (e.Code, e.Message));
        Assert.Equal(500, (await PostAsync(rig, rid, "UPG", 5_000)).TaxBps);
    }

    [Fact]
    public async Task SF3_LCOUPG_the_line_needs_the_charge_posting_right_a_housekeeper_is_refused_and_a_zero_amount_never_posts()
    {
        var rig = NewRig();
        var (rid, _, _) = await StayAsync(rig, 190_476);
        Assert.Equal(HccErrorCode.FORBIDDEN, (await Assert.ThrowsAsync<HccException>(() => PostAsync(rig, rid, "LCO2", 5_000, Who.Housekeeper))).Code);
        Assert.Equal(HccErrorCode.VALIDATION, (await Assert.ThrowsAsync<HccException>(() => PostAsync(rig, rid, "LCO2", 0))).Code);
        Assert.Equal(0L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r AND c.label LIKE 'LCO2%'", ("@r", SqlDbType.BigInt, rid)));
    }

    [Fact]
    public async Task SF3_LCOUPG_audit2_a_bundled_plan_night_is_taxed_at_18_percent_and_so_is_the_charge_not_5_percent_on_the_room_tariff()
    {
        var rig = NewRig(bundle: 60_000);
        var (rid, _, _) = await StayAsync(rig, 730_000);
        Assert.Equal(1800, (await RoomRowAsync(rid)).Bps); // 7,300 + 600 = 7,900 > 7,500: the night itself is at the composite slab
        var p = await PostAsync(rig, rid, "LCO2", 100_000);
        Assert.Equal((1800, 18_000L, 730_000L), (p.TaxBps, p.TaxPaise, p.TariffPaise));
        var plain = NewRig();
        var (rid2, _, _) = await StayAsync(plain, 730_000);
        Assert.Equal(500, (await PostAsync(plain, rid2, "LCO2", 100_000)).TaxBps); // control: no plan = 5 %
    }

    private async Task<(int Bps, long Amount)> RoomRowAsync(long rid)
    {
        await using var conn = await new SqlConnectionFactory(db.Options).OpenAsync(Ct);
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("SELECT TOP 1 c.tax_bps, c.amount_paise FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r AND c.kind = 'room' ORDER BY c.charge_id", conn);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = rid;
        await using var rd = await cmd.ExecuteReaderAsync(Ct);
        Assert.True(await rd.ReadAsync(Ct));
        return (rd.GetInt32(0), rd.GetInt64(1));
    }

    [Fact]
    public async Task SF3_LCOUPG_audit3_after_the_early_departure_command_the_night_departed_is_the_last_night_and_before_it_the_planned_last_night()
    {
        var rig = NewRig(agreed: new Dictionary<DateOnly, long> { [BillingDb.Day.AddDays(1)] = 100_000, [BillingDb.Day.AddDays(2)] = 100_000 });
        // booked 3 nights; night 1 posted at Rs 8,000 (18 %), nights 2-3 are Rs 1,000 (5 %); headline Rs 1,000
        var (rid, _, _) = await StayAsync(rig, 800_000, nights: 3, reservationRate: 100_000);
        try
        {
            await db.SetBusinessDateAsync(BillingDb.Day.AddDays(1));
            var before = await PostAsync(rig, rid, "LCO2", 100_000);
            Assert.Equal((BillingDb.Day.AddDays(2), 500), (before.Night, before.TaxBps)); // early departure not recorded yet: the planned last night
            await db.LongAsync("UPDATE inv.reservation SET departure = @d OUTPUT INSERTED.reservation_id WHERE reservation_id = @r;", ("@d", SqlDbType.Date, BillingDb.Day.AddDays(1).ToDateTime(TimeOnly.MinValue)), ("@r", SqlDbType.BigInt, rid)); // what EarlyDeparture does
            var after = await PostAsync(rig, rid, "LCO1", 100_000);
            Assert.Equal((BillingDb.Day, 1800, 800_000L), (after.Night, after.TaxBps, after.TariffPaise));
        }
        finally { await db.SetBusinessDateAsync(BillingDb.Day); }
    }

    [Fact]
    public async Task SF3_LCOUPG_reaudit_A_a_late_checkout_recorded_before_the_departure_day_takes_the_LAST_night_slab_18_percent_not_the_current_nights_5_percent()
    {
        // 3 nights; night 1 posted at Rs 7,000 (5 %); the last night has an agreed rate of Rs 8,000 (18 %); recorded on day 0 (and on day 1: nothing changes)
        var rig = NewRig(agreed: new Dictionary<DateOnly, long> { [BillingDb.Day.AddDays(2)] = 800_000 });
        var (rid, _, _) = await StayAsync(rig, 700_000, nights: 3);
        var p = await PostAsync(rig, rid, "LCO2", 100_000);
        Assert.Equal((BillingDb.Day.AddDays(2), 1800, 800_000L), (p.Night, p.TaxBps, p.TariffPaise));
        try
        {
            await db.SetBusinessDateAsync(BillingDb.Day.AddDays(1));
            Assert.Equal(1800, (await PostAsync(rig, rid, "LCO1", 100_000)).TaxBps);
        }
        finally { await db.SetBusinessDateAsync(BillingDb.Day); }
        Assert.Equal(500, (await PostAsync(rig, rid, "UPG", 100_000)).TaxBps); // control: an upgrade is for tonight (Rs 7,000)
    }

    [Fact]
    public async Task SF3_LCOUPG_audit3_a_night_not_posted_yet_uses_that_nights_agreed_rate_plus_the_bundled_add_on_not_the_headline_rate()
    {
        var agreed = new Dictionary<DateOnly, long> { [BillingDb.Day] = 730_000 };
        var rig = NewRig(bundle: 60_000, agreed: agreed);
        var (rid, _, _) = await StayAsync(rig, 100_000, nights: 2, postNight: false, reservationRate: 100_000); // headline Rs 1,000 would say 5 %
        var p = await PostAsync(rig, rid, "UPG", 100_000);
        Assert.Equal((BillingDb.Day, 1800, 730_000L), (p.Night, p.TaxBps, p.TariffPaise)); // 7,300 + 600 = 7,900 > 7,500
        var none = NewRig();
        var (rid2, _, _) = await StayAsync(none, 100_000, nights: 2, postNight: false);
        var e = await Assert.ThrowsAsync<HccException>(() => PostAsync(none, rid2, "UPG", 100_000));
        Assert.Equal((HccErrorCode.INVALID_TRANSITION, "This stay has no agreed rate for that night. Amend the reservation to price it."), (e.Code, e.Message));
    }
}

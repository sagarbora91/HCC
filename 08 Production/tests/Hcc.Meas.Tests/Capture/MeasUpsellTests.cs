// SF3 B2 lcoupg · paid upgrade / late check-out through MeasCaptureService with in-memory fakes: the amount rule (typed, Master default, empty = refused, never Rs 0), the waiver path,
// the band rule, the link row, the pure night / tariff / slab-input rules, and the words pinned equal to the prototype's (03 Prototype/src/domain/streams/turnaway.ts).
// The money (slab, tax, folio, guard) is proved on SQL: Hcc.Billing.Tests/Sql/LcoUpgSqlTests.cs and Hcc.Integration.Tests/Sf3LcoUpgTests.cs.
using System.Text.RegularExpressions;
using Hcc.Application.Access;
using Hcc.Application.Commands;
using Hcc.Application.Configuration;
using Hcc.Application.Meas;
using Hcc.Contracts;
using Hcc.Contracts.Meas;
using Hcc.Domain.Billing;
using Hcc.Domain.Configuration;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Operations.Meas;

namespace Hcc.Meas.Tests.Capture;

internal sealed class UpsellDesk : IMeasCaptureCommon, IMeasDeskStore
{
    public Dictionary<int, string[]> Roles { get; } = new() { [1] = ["OWN"], [2] = ["REC"], [5] = ["MGR"], [6] = ["CSH"] };
    public string? Assigned { get; set; } = "Suite";
    public List<(string Client, long Res, string? Item, bool Waived, string? Reason, long? Charge, long? Amount)> Log { get; } = [];
    public List<(long Res, string? Booked, string? Upgrade, int? Approver)> Upserts { get; } = [];
    public Task<IReadOnlyList<string>> RoleCodesAsync(int propertyId, int principalId, DateTime utcNow, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(Roles.TryGetValue(principalId, out var r) ? r : []);
    public Task<DateOnly> BusinessDateAsync(int propertyId, CancellationToken ct = default) => Task.FromResult(new DateOnly(2026, 10, 24));
    public Task<bool> ReservationExistsAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default) => Task.FromResult(true);
    public Task<string?> ReservationRoomTypeAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default) => Task.FromResult(Assigned);
    public Task<bool> RoomTypeExistsAsync(ICommandTransaction tx, string code, CancellationToken ct = default) => Task.FromResult(true);
    public Task<MeasBookingExtraView?> BookingExtraAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default) => Task.FromResult<MeasBookingExtraView?>(null);
    public Task UpsertBookingExtraAsync(ICommandTransaction tx, long reservationId, string? bookedType, string? upgrade, int? approver, CancellationToken ct = default) { Upserts.Add((reservationId, bookedType, upgrade, approver)); return Task.CompletedTask; }
    public Task<bool> InsertBookingExtraLogAsync(ICommandTransaction tx, string clientId, long reservationId, string? item, bool waived, string? waiveReason, long? chargeId = null, long? amountPaise = null, CancellationToken ct = default)
    { Log.Add((clientId, reservationId, item, waived, waiveReason, chargeId, amountPaise)); return Task.FromResult(true); }
    private static T No<T>() => throw new NotSupportedException();
    public Task<(long Id, bool Existed)> InsertTurnawayAsync(ICommandTransaction tx, string clientId, MeasTurnawayRow row, CancellationToken ct = default) => No<Task<(long, bool)>>();
    public Task<(long Id, bool Existed)> InsertWalkedAsync(ICommandTransaction tx, string clientId, long reservationId, DateOnly night, string reason, long? costPaise, int approvedBy, CancellationToken ct = default) => No<Task<(long, bool)>>();
    public Task<MeasAllowanceReasonView?> AllowanceReasonAsync(ICommandTransaction tx, string code, CancellationToken ct = default) => No<Task<MeasAllowanceReasonView?>>();
    public Task UpsertAllowanceReasonAsync(ICommandTransaction tx, string code, string label, bool active, CancellationToken ct = default) => No<Task>();
    public Task<MeasPreferenceRow?> PreferenceAsync(ICommandTransaction tx, string customerKey, CancellationToken ct = default) => No<Task<MeasPreferenceRow?>>();
    public Task UpsertPreferenceAsync(ICommandTransaction tx, string customerKey, MeasPreferenceRow row, CancellationToken ct = default) => No<Task>();
    public Task<bool> InsertPreferenceLogAsync(ICommandTransaction tx, string clientId, string customerKey, string action, string? detail, int? approvedBy, CancellationToken ct = default) => No<Task<bool>>();
    public Task<IReadOnlyList<string>> ApproverRolesAsync(ICommandTransaction tx, int userId, DateTime utcNow, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(Roles.TryGetValue(userId, out var r) ? r : []);
}

internal sealed class FakeUpsellPort : IMeasUpsellCharges
{
    public List<(long Res, string Item, string Label, long Amount)> Posted { get; } = [];
    public Task<UpsellPosted> PostAsync(ICommandTransaction tx, long reservationId, string item, string label, long amountPaise, CancellationToken ct = default)
    {
        Posted.Add((reservationId, item, label, amountPaise));
        return Task.FromResult(new UpsellPosted(900 + Posted.Count, 7, 500, amountPaise * 5 / 100, new DateOnly(2026, 10, 24), 190476, "v1"));
    }
}

internal sealed class UpsellSettings : ISettingsReader
{
    public Dictionary<string, long> Fees { get; } = new(StringComparer.Ordinal);
    public Task<ConfigValue> GetAsync(int propertyId, string key, DateOnly? on = null, CancellationToken ct = default) => Task.FromResult(Get(key));
    public Task<ConfigValue> GetAsync(ICommandTransaction tx, int propertyId, string key, DateOnly? on = null, CancellationToken ct = default) => Task.FromResult(Get(key));
    private ConfigValue Get(string key) => key is MeasUpsellRules.UpgFeeKey or MeasUpsellRules.LcoFeeKey ? (Fees.TryGetValue(key, out var v) ? ConfigValue.Of(v) : ConfigValue.Null) : ConfigValue.Of(true);
}

public sealed class MeasUpsellTests
{
    private const int Owner = 1, Reception = 2, Manager = 5, Cashier = 6;
    private readonly UpsellDesk _desk = new();
    private readonly FakeUpsellPort _port = new();
    private readonly UpsellSettings _settings = new();
    private readonly FakeRunner _runner = new();
    private readonly MeasCaptureService _svc;

    public MeasUpsellTests()
    {
        var other = new FakeStore();
        _svc = new MeasCaptureService(_runner, new FakePolicy(), new MeasurementGate(_settings, new FakeModules()), _desk, _desk, other, other, other, other, other, TimeProvider.System, _port, _settings);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static CommandContext Ctx(int who, string key = "k-1") => new(1, who, "x", key);
    private static SetBookingExtraRequest Upg(long? amount, string? type = "Deluxe") => new(41, type, "UPG", "paid", amount, null, null, null, null);
    private static SetBookingExtraRequest Lco(string item, string time, long? amount, bool? waive = null, string? reason = null) => new(41, null, item, null, amount, time, waive, reason, null);
    private async Task<HccException> RefusedAsync(Func<Task> f) => await Assert.ThrowsAsync<HccException>(f);

    [Fact]
    public async Task SF3_LCOUPG_empty_master_and_nothing_typed_is_refused_with_the_words_and_posts_nothing()
    {
        var a = await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception), Upg(null), Ct));
        Assert.Equal(HccErrorCode.VALIDATION, a.Code);
        Assert.Equal(MeasUpsellRules.NoFeeUpgrade, a.Message);
        Assert.Equal("Enter the upgrade charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.", a.Message);
        var b = await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception, "k-2"), Lco("LCO2", "19:00", null), Ct));
        Assert.Equal("Enter the late check-out charge in paise. No default fee is set in Master configuration › Front desk, so the amount must be typed.", b.Message);
        Assert.Empty(_port.Posted); Assert.Empty(_desk.Log); Assert.Empty(_desk.Upserts);
        foreach (var bad in new long[] { 0, -100 })
        {
            Assert.Equal("Enter the upgrade charge in paise.", (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception, "k-3" + bad), Upg(bad), Ct))).Message);
            Assert.Equal("Enter the late check-out charge in paise.", (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception, "k-4" + bad), Lco("LCO1", "15:00", bad), Ct))).Message);
        }

        Assert.Empty(_port.Posted);
    }

    [Fact]
    public async Task SF3_LCOUPG_typed_amount_posts_and_the_log_row_links_the_charge_and_the_net_amount()
    {
        var r = await _svc.SetBookingExtraAsync(Ctx(Reception), Upg(190476), Ct);
        var p = Assert.Single(_port.Posted);
        Assert.Equal((41L, "UPG", "UPG · Room upgrade Deluxe to Suite", 190476L), p);
        Assert.Contains("GST 5 % (room slab, night 2026-10-24, tariff", r.Value.Message);
        var log = Assert.Single(_desk.Log);
        Assert.Equal(("UPG", false, 901L, 190476L), (log.Item, log.Waived, log.Charge, log.Amount));
        Assert.Equal("paid", _desk.Upserts.Single().Upgrade);
        await _svc.SetBookingExtraAsync(Ctx(Reception, "k-2"), Lco("LCO2", "19:00", 100000), Ct);
        Assert.Equal(("LCO2", "LCO2 · Late check-out (after 18:00)", 100000L), (_port.Posted[1].Item, _port.Posted[1].Label, _port.Posted[1].Amount));
        await _svc.SetBookingExtraAsync(Ctx(Reception, "k-3"), Lco("LCO1", "15:00", 50000), Ct);
        Assert.Equal("LCO1 · Late check-out (after 14:00)", _port.Posted[2].Label);
    }

    [Fact]
    public async Task SF3_LCOUPG_master_default_is_used_when_nothing_is_typed_a_typed_amount_wins_and_a_typed_zero_is_not_the_default()
    {
        _settings.Fees[MeasUpsellRules.LcoFeeKey] = 50000; _settings.Fees[MeasUpsellRules.UpgFeeKey] = 70000;
        await _svc.SetBookingExtraAsync(Ctx(Reception), Lco("LCO1", "15:00", null), Ct);
        await _svc.SetBookingExtraAsync(Ctx(Reception, "k-2"), Upg(null), Ct);
        await _svc.SetBookingExtraAsync(Ctx(Reception, "k-3"), Lco("LCO1", "15:00", 12300), Ct);
        Assert.Equal(new long[] { 50000, 70000, 12300 }, _port.Posted.Select(x => x.Amount).ToArray());
        Assert.Equal("Enter the late check-out charge in paise.", (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception, "k-4"), Lco("LCO1", "15:00", 0), Ct))).Message);
        Assert.Equal(3, _port.Posted.Count);
    }

    [Fact]
    public async Task SF3_LCOUPG_waiver_posts_nothing_needs_a_Manager_and_a_reason_and_logs_without_a_charge()
    {
        Assert.Equal(HccErrorCode.VALIDATION, (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception), Lco("LCO1", "15:00", null, true, "Guest is a VIP"), Ct))).Code);
        Assert.Equal(HccErrorCode.VALIDATION, (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Manager, "k-2"), Lco("LCO1", "15:00", null, true, ""), Ct))).Code);
        var r = await _svc.SetBookingExtraAsync(Ctx(Manager, "k-3"), Lco("LCO1", "15:00", null, true, "Guest is a VIP"), Ct);
        Assert.Empty(_port.Posted);
        Assert.Contains("LCO1 waived: Guest is a VIP", r.Value.Message);
        var log = Assert.Single(_desk.Log);
        Assert.Equal((true, (long?)null, (long?)null), (log.Waived, log.Charge, log.Amount));
    }

    [Fact]
    public async Task SF3_LCOUPG_band_rule_roles_and_free_upgrade_are_unchanged()
    {
        Assert.Equal("Late check-out item LCO2 applies from 18:00.", (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception), Lco("LCO2", "15:00", 5000), Ct))).Message);
        Assert.Equal("Late check-out item LCO1 applies from 14:00 up to 18:00.", (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception, "k-2"), Lco("LCO1", "12:00", 5000), Ct))).Message);
        Assert.Equal(HccErrorCode.FORBIDDEN, (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Cashier, "k-3"), Upg(5000), Ct))).Code);
        var free = await _svc.SetBookingExtraAsync(Ctx(Manager, "k-4"), new SetBookingExtraRequest(41, "Deluxe", "UPG", "free", null, null, null, null, null), Ct);
        Assert.Contains("free upgrade approved by 5", free.Value.Message);
        Assert.Empty(_port.Posted);
        _desk.Assigned = "Deluxe";
        Assert.Equal("The assigned room type is the same as the booked type: nothing to upgrade.", (await RefusedAsync(() => _svc.SetBookingExtraAsync(Ctx(Reception, "k-5"), Upg(5000), Ct))).Message);
    }

    [Fact]
    public async Task SF3_LCOUPG_replay_of_the_same_key_posts_once()
    {
        await _svc.SetBookingExtraAsync(Ctx(Reception, "same"), Upg(190476), Ct);
        var again = await _svc.SetBookingExtraAsync(Ctx(Reception, "same"), Upg(190476), Ct);
        Assert.True(again.Replayed);
        Assert.Single(_port.Posted);
    }

    [Fact]
    public void SF3_LCOUPG_night_rule_late_checkout_is_the_last_night_upgrade_is_the_business_night_clamped_into_the_stay()
    {
        var arr = new DateOnly(2026, 10, 24); var dep = new DateOnly(2026, 10, 27);
        Assert.Equal(arr, MeasUpsellRules.Night("LCO2", arr, arr, dep)); // recorded on the arrival day: the night before is not in the stay, so the first night
        Assert.Equal(arr, MeasUpsellRules.Night("LCO2", new DateOnly(2026, 10, 25), arr, dep)); // EARLY departure on 25 Oct of a stay booked to 27 Oct: the night actually departed is 24 Oct, not the planned last night
        Assert.Equal(new DateOnly(2026, 10, 25), MeasUpsellRules.Night("LCO2", new DateOnly(2026, 10, 26), arr, dep));
        Assert.Equal(new DateOnly(2026, 10, 26), MeasUpsellRules.Night("LCO2", new DateOnly(2026, 11, 3), arr, dep)); // overstay: still the last planned night
        Assert.Equal(new DateOnly(2026, 10, 26), MeasUpsellRules.Night("LCO1", new DateOnly(2026, 10, 27), arr, dep));
        Assert.Equal(arr, MeasUpsellRules.Night("UPG", arr, arr, dep));
        Assert.Equal(new DateOnly(2026, 10, 25), MeasUpsellRules.Night("UPG", new DateOnly(2026, 10, 25), arr, dep));
        Assert.Equal(arr, MeasUpsellRules.Night("UPG", new DateOnly(2026, 10, 20), arr, dep)); // not arrived yet: the first night
        Assert.Equal(new DateOnly(2026, 10, 26), MeasUpsellRules.Night("UPG", new DateOnly(2026, 11, 2), arr, dep)); // past the stay: the last night
        Assert.Equal(arr, MeasUpsellRules.Night("LCO1", arr, arr, arr)); // same-day stay
    }

    private static PostedLine Room(long id, DateOnly d, long amount, long? reverses = null) =>
        new(id, reverses is null ? ChargeKind.Room : ChargeKind.Correction, d, "Room night", new Paise(amount), 500, new Paise(0), reverses);

    [Fact]
    public void SF3_LCOUPG_tariff_of_a_night_is_the_live_room_lines_summed_a_capped_pair_counts_whole_a_reversed_line_does_not()
    {
        var d = new DateOnly(2026, 10, 24); var e = d.AddDays(1);
        var lines = new[] { Room(1, d, 500000), Room(2, d, 300000), Room(3, e, 111111) };
        Assert.Equal(800000, MeasUpsellRules.NightTariff(lines, d)); // company share + guest share
        Assert.Equal(111111, MeasUpsellRules.NightTariff(lines, e));
        Assert.Null(MeasUpsellRules.NightTariff(lines, d.AddDays(5)));
        var reposted = new[] { Room(1, d, 700000), Room(9, d, -700000, 1), Room(10, d, 800000) };
        Assert.Equal(800000, MeasUpsellRules.NightTariff(reposted, d));
        var service = new PostedLine(4, ChargeKind.Service, d, "Laundry", new Paise(99999), 1800, new Paise(0), null);
        Assert.Equal(500000, MeasUpsellRules.NightTariff([Room(1, d, 500000), service], d));
    }

    private static PostedLine RoomAt(long id, DateOnly d, long amount, int bps) =>
        new(id, ChargeKind.Room, d, "Room night", new Paise(amount), bps, new Paise(0), null);

    [Fact]
    public void SF3_LCOUPG_the_slab_is_the_one_the_night_itself_was_taxed_at_a_bundled_plan_night_a_pair_and_a_booking_rate_that_differs()
    {
        var d = new DateOnly(2026, 10, 24);
        // CP stay Rs 7,000 + bundled Rs 600: the night line carries the composite 18 % although its own amount is under Rs 7,500
        Assert.Equal((700000L, 1800), MeasUpsellRules.NightSlab([RoomAt(1, d, 700000, 1800)], d));
        // capped pair: both lines carry the full-night slab; the tariff is their sum
        Assert.Equal((800000L, 1800), MeasUpsellRules.NightSlab([RoomAt(1, d, 500000, 1800), RoomAt(2, d, 300000, 1800)], d));
        Assert.Null(MeasUpsellRules.NightSlab([RoomAt(1, d, 500000, 500)], d.AddDays(1)));
        var reposted = new[] { RoomAt(1, d, 800000, 1800), new PostedLine(9, ChargeKind.Correction, d, "rev", new Paise(-800000), 1800, new Paise(0), 1), RoomAt(10, d, 700000, 500) };
        Assert.Equal((700000L, 500), MeasUpsellRules.NightSlab(reposted, d));
    }

    [Fact]
    public void SF3_LCOUPG_half_day_line_is_found_only_when_live()
    {
        var d = new DateOnly(2026, 10, 24);
        var half = new PostedLine(5, ChargeKind.Service, d, MeasUpsellRules.HalfDayLabel, new Paise(95238), 500, new Paise(0), null);
        Assert.True(MeasUpsellRules.HalfDayPosted([half]));
        Assert.False(MeasUpsellRules.HalfDayPosted([half, Room(6, d, -95238, 5)]));
        Assert.False(MeasUpsellRules.HalfDayPosted([Room(1, d, 500000)]));
    }

    [Fact]
    public void SF3_LCOUPG_the_fee_masters_are_registered_in_the_front_desk_group_Owner_only_money_and_EMPTY()
    {
        var defs = MeasUpsellRules.Settings.Definitions;
        Assert.Equal([MeasUpsellRules.UpgFeeKey, MeasUpsellRules.LcoFeeKey], defs.Select(d => d.Key).ToArray());
        Assert.Equal(ConfigGroupIds.FrontDesk, MeasUpsellRules.Settings.Group);
        Assert.All(defs, d => { Assert.Equal(SettingType.Money, d.Type); Assert.True(d.Money); Assert.Equal(ConfigValueKind.Null, d.Default.Kind); Assert.True(d.Min >= 1); });
    }

    [Fact]
    public void SF3_LCOUPG_words_and_keys_equal_the_prototype()
    {
        var src = File.ReadAllText(Path.Combine(Root(), "03 Prototype", "src", "domain", "streams", "turnaway.ts"));
        string Lit(string name) => Regex.Match(src, "export const " + name + "='([^']*)'").Groups[1].Value;
        Assert.Equal(MeasUpsellRules.NoFeeUpgrade, Lit("MD_NO_FEE_UPG"));
        Assert.Equal(MeasUpsellRules.NoFeeLateCheckout, Lit("MD_NO_FEE_LCO"));
        Assert.Equal(MeasUpsellRules.HalfDayAlreadyPosted, Lit("MD_LCO_HALF_DAY_MSG"));
        Assert.Equal(MeasUpsellRules.PaidLateAlreadyPosted, Lit("MD_LCO_PAID_MSG"));
        Assert.Contains($"UPG:'{MeasUpsellRules.UpgFeeKey}'", src);
        Assert.Contains($"LCO:'{MeasUpsellRules.LcoFeeKey}'", src);
        Assert.Contains("'Late check-out · half day'", File.ReadAllText(Path.Combine(Root(), "03 Prototype", "src", "domain", "streams", "desk-fields.ts")));
        Assert.Equal("Late check-out · half day", MeasUpsellRules.HalfDayLabel);
        Assert.Contains($"\"{MeasUpsellRules.HalfDayLabel}\"", File.ReadAllText(Path.Combine(Root(), "08 Production", "src", "Hcc.Application", "Stays", "DeskFieldService.cs")));
    }

    private static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "03 Prototype"))) return d.FullName;
        throw new DirectoryNotFoundException("repository root not found above " + AppContext.BaseDirectory);
    }
}

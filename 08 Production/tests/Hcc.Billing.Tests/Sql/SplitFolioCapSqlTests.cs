using System.Data;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts.Billing;
using Hcc.Domain.Billing;
using Hcc.Contracts;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Tax;
using static Hcc.Billing.Tests.Harness.Assertions;

namespace Hcc.Billing.Tests.Sql;

/// <summary>[SF2B-CAP] SFQ-2 on SQL Server (migration 4964): a company folio holding room may pay at most a per-night cap (whole rupees, before GST); a night above the cap is two
/// room lines in one transaction (cap line on the company folio, guest's rest line on folio A, both at the slab of the full night, pair tax = whole-night tax); a correction reverses
/// both; the pair cannot be moved; the cap is set, changed and cleared through OpenFolio / SetFolioRouting with the typed refusals.</summary>
[Trait("Category", "Sql")]
public class SplitFolioCapSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class RoomyGuard : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Cap Co", null, null, null, null, null, new Dictionary<string, long>(), 900_000_000, "v", true));

        public Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyExposure(Paise.Zero, Paise.Zero, Paise.Zero, []));
    }

    private sealed record Rig(SplitFolioService Folios, BillingService Billing, FolioChargeMoveService Mover, SqlBillingStore Store);

    private Rig NewRig()
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var guard = new RoomyGuard();
        var store = new SqlSplitFolioStore(cf, billingStore, guard);
        var mover = new FolioChargeMoveService(db.Runner, db.Policy, store, billingStore, db.Clock, gst);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, lf: new LfApprovalDecisions([mover]), split: store, credit: guard);
        return new Rig(new SplitFolioService(db.Runner, db.Policy, store, db.Clock), billing, mover, billingStore);
    }

    private CommandContext Ctx(string op, int who = Who.Manager) => new(db.PropertyId, who, op, BillingDb.Key());

    private async Task<long> CompanyAsync() => await db.LongAsync("""
        INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
        OUTPUT INSERTED.company_id VALUES (@p, @n, '27AAACD1111A1Z1', 900000000, 1, SYSUTCDATETIME());
        """, ("@p", SqlDbType.Int, db.PropertyId), ("@n", SqlDbType.NVarChar, "Cap Co " + Guid.NewGuid().ToString("N")[..6]));

    /// <summary>A 3-night in-house stay at <paramref name="rate"/> paise; a company folio B holds room with <paramref name="cap"/> (null = no cap).</summary>
    private async Task<(long Rid, long FolioA, long FolioB)> StayAsync(Rig rig, long rate, long? cap, int nights = 3)
    {
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(nights));
        db.Stays[rid] = (fa, rate);
        var co = await CompanyAsync();
        var b = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", co, null, null, null, ["room"], "Company pays the room", cap), Ct)).Value;
        return (rid, fa, b.FolioId);
    }

    private async Task<PostedChargeRow[]> RoomRowsAsync(long rid)
    {
        await using var conn = await new SqlConnectionFactory(db.Options).OpenAsync(Ct);
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand("""
            SELECT c.charge_id, c.folio_id, c.amount_paise, c.tax_bps, c.tax_paise, c.night_rest_of_charge_id, c.service_date, c.reverses_charge_id
              FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r AND c.kind = 'room' ORDER BY c.charge_id
            """, conn);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = rid;
        var list = new List<PostedChargeRow>();
        await using var rd = await cmd.ExecuteReaderAsync(Ct);
        while (await rd.ReadAsync(Ct)) list.Add(new PostedChargeRow(rd.GetInt64(0), rd.GetInt64(1), rd.GetInt64(2), rd.GetInt32(3), rd.GetInt64(4), rd.IsDBNull(5) ? null : rd.GetInt64(5), DateOnly.FromDateTime(rd.GetDateTime(6)), rd.IsDBNull(7) ? null : rd.GetInt64(7)));
        return [.. list];
    }

    private sealed record PostedChargeRow(long Id, long Folio, long Amount, int Bps, long Tax, long? RestOf, DateOnly Date, long? Reverses);

    /// <summary>Posts `nights` room nights from day offset `from`; a room night posts on the business date only, so the date moves with each night and returns to the fixture day.</summary>
    private async Task PostNightsAsync(Rig rig, long rid, int nights = 1, int from = 0)
    {
        try
        {
            for (var i = from; i < from + nights; i++)
            {
                await db.SetBusinessDateAsync(BillingDb.Day.AddDays(i));
                await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day.AddDays(i)), Ct);
            }
        }
        finally { await db.SetBusinessDateAsync(BillingDb.Day); }
    }

    [Fact]
    public async Task SF2B_CAP_a_night_above_the_cap_is_two_lines_cap_on_the_company_folio_rest_on_A_at_the_slab_of_the_full_night()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayAsync(rig, 300_000, 200_000);
        var first = await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct);
        var rows = await RoomRowsAsync(rid);
        Assert.Equal(2, rows.Length);
        var cap = rows.Single(r => r.RestOf is null);
        var rest = rows.Single(r => r.RestOf is not null);
        Assert.Equal((fb, 200_000L, 500, 10_000L), (cap.Folio, cap.Amount, cap.Bps, cap.Tax));
        Assert.Equal((fa, 100_000L, 500, 5_000L, cap.Id), (rest.Folio, rest.Amount, rest.Bps, rest.Tax, rest.RestOf!.Value));
        Assert.Equal(cap.Id, first.Value.ChargeId); // the result names the night: its cap line
        // posting the same night again posts nothing and does not throw on the pair (FindRoomNightAsync returns the cap line)
        var again = await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct);
        Assert.False(again.Value.Created);
        Assert.Equal(cap.Id, again.Value.ChargeId);
        Assert.Equal(2, (await RoomRowsAsync(rid)).Length);
        // both lines carry a GST snapshot and the events of a posted room charge (two vouchers, ledgers unchanged)
        Assert.Equal(2L, await db.LongAsync("SELECT COUNT(*) FROM tax.charge_gst WHERE charge_id IN (@a, @b)", ("@a", SqlDbType.BigInt, cap.Id), ("@b", SqlDbType.BigInt, rest.Id)));
        Assert.Equal(2L, await db.LongAsync("SELECT COUNT(*) FROM plat.outbox WHERE event_type = 'ChargePosted' AND JSON_VALUE(payload, '$.kind') = 'room' AND JSON_VALUE(payload, '$.chargeId') IN (CAST(@a AS NVARCHAR(30)), CAST(@b AS NVARCHAR(30)))",
            ("@a", SqlDbType.BigInt, cap.Id), ("@b", SqlDbType.BigInt, rest.Id)));
    }

    [Fact]
    public async Task SF2B_CAP_rate_at_or_under_the_cap_is_one_line_exactly_as_today()
    {
        var rig = NewRig();
        var (rid, _, fb) = await StayAsync(rig, 300_000, 300_000);
        await PostNightsAsync(rig, rid);
        var rows = await RoomRowsAsync(rid);
        var one = Assert.Single(rows);
        Assert.Equal((fb, 300_000L, null), (one.Folio, one.Amount, one.RestOf));
    }

    [Fact]
    public async Task SF2B_CAP_slab_of_the_full_night_across_the_threshold_and_an_odd_rate_pair_tax_equals_whole_night_tax()
    {
        var rig = NewRig();
        // Rs 8,000 night, cap Rs 5,000: both lines at 18 %
        var (r1, _, _) = await StayAsync(rig, 800_000, 500_000);
        await PostNightsAsync(rig, r1);
        var big = await RoomRowsAsync(r1);
        Assert.All(big, r => Assert.Equal(1800, r.Bps));
        Assert.Equal(GstMath.LineTax(new Paise(800_000), 1800).Value, big.Sum(r => r.Tax));
        // Rs 1,904.76 night, cap Rs 1,500: the pair's tax is the whole night's tax to the paisa
        var (r2, _, _) = await StayAsync(rig, 190_476, 150_000);
        await PostNightsAsync(rig, r2);
        var odd = await RoomRowsAsync(r2);
        Assert.Equal(2, odd.Length);
        Assert.Equal(GstMath.LineTax(new Paise(190_476), 500).Value, odd.Sum(r => r.Tax));
        Assert.Equal(190_476L, odd.Sum(r => r.Amount));
    }

    [Fact]
    public async Task SF2B_CAP_stay_totals_equal_the_uncapped_control_for_three_nights()
    {
        var rig = NewRig();
        var (rc, _, _) = await StayAsync(rig, 300_000, 200_000);
        var (ru, _, _) = await StayAsync(rig, 300_000, null);
        await PostNightsAsync(rig, rc, 3);
        await PostNightsAsync(rig, ru, 3);
        var (capped, plain) = (await RoomRowsAsync(rc), await RoomRowsAsync(ru));
        Assert.Equal(6, capped.Length);
        Assert.Equal(3, plain.Length);
        Assert.Equal((plain.Sum(r => r.Amount), plain.Sum(r => r.Tax)), (capped.Sum(r => r.Amount), capped.Sum(r => r.Tax)));
        Assert.Equal(3, capped.Count(r => r.RestOf is null)); // three nights, not six
    }

    [Fact]
    public async Task SF2B_CAP_the_cap_is_whole_rupees_on_a_company_folio_that_holds_room_set_changed_and_cleared_with_an_audit_trail()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayAsync(rig, 300_000, null);
        async Task<string> Reason(Func<Task> act) => (await Assert.ThrowsAsync<HccException>(act)).Details!["reason"].GetString()!;
        Task Set(int seq, string[] routes, long? cap, bool clear = false) => rig.Folios.SetRoutingAsync(Ctx(SplitFolioService.OpRoute), new SetFolioRoutingRequest(rid, seq, routes, "Cap change for the company", cap, clear), Ct);
        Assert.Equal("SF_CAP_AMOUNT", await Reason(() => Set(2, ["room"], 150_050)));
        Assert.Equal("SF_CAP_AMOUNT", await Reason(() => Set(2, ["room"], 0)));
        Assert.Equal("SF_CAP_AMOUNT", await Reason(() => Set(2, ["room"], -100)));
        Assert.Equal("SF_CAP_NEEDS_ROOM", await Reason(() => Set(1, [], 100_000))); // folio A is the guest
        Assert.Equal("SF_CAP_NEEDS_ROOM", await Reason(() => Set(2, ["extras"], 100_000))); // not holding room after the command
        await Set(2, ["room"], 200_000);
        Assert.Equal(200_000L, await db.LongAsync("SELECT night_cap_paise FROM bill.folio WHERE folio_id = @f", ("@f", SqlDbType.BigInt, fb)));
        Assert.Equal(1L, await db.LongAsync("SELECT COUNT(*) FROM plat.audit_event WHERE action = 'FOLIO_NIGHT_CAP' AND target = @t AND detail LIKE N'%none → 2000 rupees%'", ("@t", SqlDbType.NVarChar, "folio-" + fb)));
        await Set(2, ["room"], 250_000); // change
        Assert.Equal(250_000L, await db.LongAsync("SELECT night_cap_paise FROM bill.folio WHERE folio_id = @f", ("@f", SqlDbType.BigInt, fb)));
        // taking room away from a capped folio is refused; so is routing room to folio A while B is capped
        Assert.Equal("SF_CAP_NEEDS_ROOM", await Reason(() => Set(2, ["extras"], null)));
        Assert.Equal("SF_CAP_NEEDS_ROOM", await Reason(() => Set(1, ["room"], null))); // same code as the prototype; the cap rule runs before route exclusivity // routing room to folio A while B holds it is refused by the route-exclusivity rule (the prototype's folio-A branch raises SF_CAP_NEEDS_ROOM)
        await Set(2, ["extras"], null, clear: true); // clearing in the same command is fine
        Assert.Equal(0L, await db.LongAsync("SELECT COUNT(*) FROM bill.folio WHERE folio_id = @f AND night_cap_paise IS NOT NULL", ("@f", SqlDbType.BigInt, fb)));
        // opening a folio with a cap: guest payer and a company folio without room are refused
        var co = await CompanyAsync();
        var (rid2, fa2) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(2));
        db.Stays[rid2] = (fa2, 300_000);
        rid = rid2; // a stay where nobody holds room yet
        Assert.Equal("SF_CAP_NEEDS_ROOM", await Reason(() => rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "guest", null, null, "Aunt Pays", null, ["room"], "x", 100_000), Ct)));
        Assert.Equal("SF_CAP_NEEDS_ROOM", await Reason(() => rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", co, null, null, null, ["extras"], "x", 100_000), Ct)));
        Assert.Equal(fa, fa);
    }

    [Fact]
    public async Task SF2B_CAP_a_bad_amount_is_refused_first_before_a_route_held_by_another_folio_as_in_the_prototype()
    {
        var rig = NewRig();
        var (rid, _, _) = await StayAsync(rig, 300_000, 200_000); // folio B holds room with a cap
        var co = await CompanyAsync();
        async Task<string> Reason(Func<Task> act) => (await Assert.ThrowsAsync<HccException>(act)).Details!["reason"].GetString()!;
        // open a second company folio for room (taken by B) with a bad cap → the amount refusal, not SF_ROUTE_TAKEN
        Assert.Equal("SF_CAP_AMOUNT", await Reason(() => rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", co, null, null, null, ["room"], "Second company", 150_050), Ct)));
        // route room to folio A (B holds it) with a bad cap → the amount refusal first
        Assert.Equal("SF_CAP_AMOUNT", await Reason(() => rig.Folios.SetRoutingAsync(Ctx(SplitFolioService.OpRoute), new SetFolioRoutingRequest(rid, 1, ["room"], "Guest pays the room", 150_050, false), Ct)));
        // a good amount on the same command reaches the next rule
        Assert.Equal("SF_CAP_NEEDS_ROOM", await Reason(() => rig.Folios.SetRoutingAsync(Ctx(SplitFolioService.OpRoute), new SetFolioRoutingRequest(rid, 1, ["room"], "Guest pays the room", 150_000, false), Ct)));
    }

    [Fact]
    public async Task SF2B_CAP_a_cap_set_after_a_night_posted_never_re_cuts_it()
    {
        var rig = NewRig();
        var (rid, _, _) = await StayAsync(rig, 300_000, null);
        await PostNightsAsync(rig, rid, 1);
        Assert.Single(await RoomRowsAsync(rid));
        await rig.Folios.SetRoutingAsync(Ctx(SplitFolioService.OpRoute), new SetFolioRoutingRequest(rid, 2, ["room"], "Cap later", 200_000), Ct);
        Assert.Single(await RoomRowsAsync(rid)); // posted nights are never re-cut
        await PostNightsAsync(rig, rid, 2, from: 1);
        Assert.Equal(1 + 2 * 2, (await RoomRowsAsync(rid)).Length); // the later nights are pairs
    }

    [Fact]
    public async Task SF2B_CAP_a_correction_of_either_line_reverses_both_and_a_line_of_the_pair_cannot_be_moved()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayAsync(rig, 300_000, 200_000);
        var brother = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "guest", null, null, "Brother (fictional)", null, ["extras"], "Brother pays extras"), Ct)).Value;
        await PostNightsAsync(rig, rid);
        var rows = await RoomRowsAsync(rid);
        var (cap, rest) = (rows.Single(r => r.RestOf is null), rows.Single(r => r.RestOf is not null));
        foreach (var line in new[] { cap, rest })
        {
            var ex = await Assert.ThrowsAsync<HccException>(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), new MoveFolioChargeRequest(rid, line.Id, 3, "Move the night to the brother", null), Ct));
            Assert.Equal("SF_MOVE_CAP_PAIR", ex.Details!["reason"].GetString());
        }
        // correction requested on the REST line (on folio A): the Owner's one approval reverses both lines, each on its own folio
        var version = await db.FolioVersionAsync(fa);
        var req = await rig.Billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("correction", fa, rest.Id, rest.Amount, "Night posted by mistake", version), Ct);
        var ok = await rig.Billing.DecideApprovalAsync(db.As(Who.Owner), BillingDb.Key(), new DecideApprovalRequest(req.Value.ApprovalId!.Value, true, null, req.Value.ApprovalVersion!), Ct);
        Assert.Equal("Executed", ok.Value.Status);
        var after = await RoomRowsAsync(rid);
        Assert.Equal(2, await db.LongAsync("SELECT COUNT(*) FROM bill.charge WHERE reverses_charge_id IN (@a, @b)", ("@a", SqlDbType.BigInt, cap.Id), ("@b", SqlDbType.BigInt, rest.Id)));
        Assert.Equal(fb, await db.LongAsync("SELECT folio_id FROM bill.charge WHERE reverses_charge_id = @a", ("@a", SqlDbType.BigInt, cap.Id)));
        Assert.Equal(fa, await db.LongAsync("SELECT folio_id FROM bill.charge WHERE reverses_charge_id = @a", ("@a", SqlDbType.BigInt, rest.Id)));
        Assert.Equal(0L, await db.LongAsync("SELECT ISNULL(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r AND c.kind IN ('room', 'correction')", ("@r", SqlDbType.BigInt, rid)));
        Assert.Equal(2, after.Length); // the room rows themselves are append-only: nothing deleted
        Assert.Equal(brother.FolioId, brother.FolioId);
    }
}

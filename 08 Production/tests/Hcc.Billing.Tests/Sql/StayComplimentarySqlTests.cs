using System.Data;
using Hcc.Application.Access;
using Hcc.Application.Accounting;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Application.Meas;
using Hcc.Application.Stays;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Stays;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Domain.Stays;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Stays;
using Hcc.Infrastructure.SqlServer.Tax;
using Microsoft.Data.SqlClient;

namespace Hcc.Billing.Tests.Sql;

/// <summary>
/// [SF3-C1] The complimentary stay (DEC-266; owner 19 Dec 2026) on SQL Server (migrations 4982-4985), through the real command runner. Golden (design note 9.1): a 3-night stay at Rs 3,000.00 marked complimentary
/// on night 1 by the Manager (reason "owner's guest"): nights 1-3 post Rs 0.00, tax_bps 0, tax 0.00, a memo of Rs 3,000.00 each (Rs 9,000.00 in all, never revenue); a Rs 500.00 laundry charge at 18 % makes the stay total
/// Rs 590.00; a control stay at Rs 2,000.00 (5 %) is untouched. The reason codes and the words are the prototype's (03 Prototype/tests/stream-sf3-compstay.mjs pins the same literal strings).
/// PART 2: BillingService.PostRoomNightAsync calls the posting helper, and a paid upgrade / late check-out on a free night takes the slab of the night's agreed rate (its memo).
/// </summary>
[Trait("Category", "Sql")]
public class StayComplimentarySqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Why = "owner's guest";

    private sealed class RoomyGuard : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Comp Co", null, null, null, null, null, new Dictionary<string, long>(), 900_000_000, "v", true));

        public Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyExposure(Paise.Zero, Paise.Zero, Paise.Zero, []));
    }

    /// <summary>The Manager holds PERM-APR-001 as a REQUEST-ONLY grant (a custom role narrowed to Request): everything else is the fake policy's.</summary>
    private sealed class ManagerNarrowedPolicy(IAccessPolicy inner) : IAccessPolicy
    {
        public Task RequireAsync(int propertyId, int principalId, string permissionId, AccessScope? scope = null, long? amountPaise = null, CancellationToken ct = default)
            => principalId == Who.Manager && permissionId == BillingPermissions.ApprovalDecide
                ? throw new HccException(HccErrorCode.APPROVAL_REQUIRED, "Request only: another user approves.")
                : inner.RequireAsync(propertyId, principalId, permissionId, scope, amountPaise, ct);

        public Task<bool> HasAsync(int propertyId, int principalId, string permissionId, AccessScope? scope = null, CancellationToken ct = default) => inner.HasAsync(propertyId, principalId, permissionId, scope, ct);
    }

    private sealed class LockedDay(DateOnly locked) : IAccountingDayHooks
    {
        public Task<bool> IsLockedAsync(ICommandTransaction tx, int propertyId, DateOnly date, CancellationToken ct) => Task.FromResult(date == locked);

        public Task<bool> WasExportedToTallyAsync(ICommandTransaction tx, int propertyId, DateOnly date, CancellationToken ct) => Task.FromResult(false);

        public Task MarkChangedForTallyAsync(ICommandTransaction tx, int propertyId, DateOnly date, long reopenId, string reason, DateTime nowUtc, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed record Rig(StayComplimentaryService Svc, ComplimentaryNightPosting Posting, BillingService Billing, SqlBillingStore Store, SplitFolioService Folios, SqlStayComplimentaryStore Comp, BillingQueries Queries);

    private sealed class FakeBundle(long addOn) : IRoomNightBundle
    {
        public Task<Paise> BundledAddOnAsync(ICommandTransaction tx, long folioId, DateOnly serviceDate, CancellationToken ct = default) => Task.FromResult(new Paise(addOn));
    }

    private Rig NewRig(IAccessPolicy? policy = null, IAccountingDayHooks? hooks = null, long bundle = 0)
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var guard = new RoomyGuard();
        var split = new SqlSplitFolioStore(cf, billingStore, guard);
        var comp = new SqlStayComplimentaryStore(cf);
        var posting = new ComplimentaryNightPosting(comp, billingStore, gst);
        var resolver = new Hcc.Application.Tax.GstRateResolver(gst);
        var pol = policy ?? db.Policy;
        var svc = new StayComplimentaryService(db.Runner, pol, billingStore, comp, posting, resolver, db.Clock, gst, dayHooks: hooks, split: split);
        var billing = new BillingService(db.Runner, billingStore, pol, db.Stays, resolver, db.Clock, gst, lf: new LfApprovalDecisions([svc]), split: split, credit: guard, bundles: bundle > 0 ? new FakeBundle(bundle) : null, complimentary: posting); // PART 2: PostRoomNightAsync calls the posting helper
        return new Rig(svc, posting, billing, billingStore, new SplitFolioService(db.Runner, pol, split, db.Clock), comp, new BillingQueries(billingStore, pol, db.Clock, comp));
    }

    private CommandContext Ctx(string op, int who = Who.Manager, string? key = null) => new(db.PropertyId, who, op, key ?? BillingDb.Key());

    private static MarkStayComplimentaryRequest Mark(long rid, string reason = Why, string? scope = null) => new(rid, reason, scope);

    private static async Task<string> ReasonOf(Func<Task> f) => (await Assert.ThrowsAsync<HccException>(f)).Details!["reason"].GetString()!;

    /// <summary>A fictional stay: 3 nights from the fixture day by default, the booked rate in paise on the reservation and in the night source.</summary>
    private async Task<(long Rid, long Folio)> StayAsync(long rate = 300_000, int nights = 3, string status = "InHouse", DateOnly? arrival = null)
    {
        var (rid, folio) = await db.NewFolioAsync(status, arrival ?? BillingDb.Day, (arrival ?? BillingDb.Day).AddDays(nights));
        await db.ScalarAsync("UPDATE inv.reservation SET nightly_rate_paise = @r WHERE reservation_id = @x;", ("@r", SqlDbType.BigInt, rate), ("@x", SqlDbType.BigInt, rid));
        db.Stays[rid] = (folio, rate);
        return (rid, folio);
    }

    private sealed record Row(long Id, long Folio, string Kind, long Amount, int Bps, long Tax, long? RestOf, DateOnly Date, long? Reverses, long? ReversedBy, string Label, long? Memo);

    private async Task<Row[]> RowsAsync(long rid)
    {
        await using var conn = await new SqlConnectionFactory(db.Options).OpenAsync(Ct);
        await using var cmd = new SqlCommand("""
            SELECT c.charge_id, c.folio_id, c.kind, c.amount_paise, c.tax_bps, c.tax_paise, c.night_rest_of_charge_id, c.service_date, c.reverses_charge_id, c.reversed_by_charge_id, c.label, m.memo_paise
              FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id LEFT JOIN bill.charge_memo m ON m.charge_id = c.charge_id
             WHERE f.reservation_id = @r ORDER BY c.charge_id
            """, conn);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = rid;
        var list = new List<Row>();
        await using var rd = await cmd.ExecuteReaderAsync(Ct);
        while (await rd.ReadAsync(Ct))
            list.Add(new Row(rd.GetInt64(0), rd.GetInt64(1), rd.GetString(2), rd.GetInt64(3), rd.GetInt32(4), rd.GetInt64(5), rd.IsDBNull(6) ? null : rd.GetInt64(6), DateOnly.FromDateTime(rd.GetDateTime(7)),
                rd.IsDBNull(8) ? null : rd.GetInt64(8), rd.IsDBNull(9) ? null : rd.GetInt64(9), rd.GetString(10), rd.IsDBNull(11) ? null : rd.GetInt64(11)));
        return [.. list];
    }

    /// <summary>The live room lines of a stay (neither a reversal nor reversed), cap pairs included, by date.</summary>
    private async Task<Row[]> LiveRoomAsync(long rid) => [.. (await RowsAsync(rid)).Where(r => r.Kind == "room" && r.Reverses is null && r.ReversedBy is null).OrderBy(r => r.Date).ThenBy(r => r.Id)];

    private Task<long> RecordsAsync(long rid) => db.LongAsync("SELECT COUNT(*) FROM gst.stay_complimentary WHERE reservation_id = @r;", ("@r", SqlDbType.BigInt, rid));

    private Task<long> ChargeCountAsync(long rid) => db.LongAsync("SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r;", ("@r", SqlDbType.BigInt, rid));

    /// <summary>Posts one room night the normal way (on the business date it belongs to) and returns the business date to the fixture day.</summary>
    private async Task PostNightAsync(Rig rig, long rid, int dayOffset)
    {
        try
        {
            await db.SetBusinessDateAsync(BillingDb.Day.AddDays(dayOffset));
            await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day.AddDays(dayOffset)), Ct);
        }
        finally { await db.SetBusinessDateAsync(BillingDb.Day); }
    }

    /// <summary>Posts one night as the closing run will once part 2 hooks PostRoomNightAsync: through the posting helper, in a command transaction.</summary>
    private async Task<ChargeResult?> CompNightAsync(Rig rig, long rid, int dayOffset, long rate = 300_000)
    {
        var date = BillingDb.Day.AddDays(dayOffset);
        return (await db.Runner.RunAsync(Ctx("TestPostCompNight"), new { rid, date }, async (tx, c) =>
        {
            var folio = await rig.Store.FolioIdForReservationAsync(tx, rid, c) ?? throw new InvalidOperationException("no folio");
            var header = (await rig.Store.LockFolioAsync(tx, folio, c))!;
            return await rig.Posting.TryPostNightAsync(tx, db.As(Who.Manager), header, date, new Paise(rate), db.Clock.GetUtcNow().UtcDateTime, c);
        }, Ct)).Value;
    }

    // ── The golden ──

    [Fact]
    public async Task SF3_COMPSTAY_golden_a_3_night_stay_marked_free_on_night_1_posts_Rs_0_nights_no_GST_a_memo_and_the_laundry_still_pays_its_18_percent()
    {
        var rig = NewRig();
        var (rid, fa) = await StayAsync(300_000);
        var (kid, kf) = await StayAsync(200_000);   // the control: Rs 2,000.00 at 5 %, never marked

        var res = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid), Ct)).Value;
        Assert.Equal(("Applied", 3, 900_000L), (res.Status, res.Nights, res.MemoPaise)); // 3 nights x Rs 3,000.00 = Rs 9,000.00 memo
        Assert.Equal(0, await ChargeCountAsync(rid)); // night 1 is not posted yet (the day's close posts it): nothing to reverse

        // the three nights post as the closing run does once part 2 hooks the posting: a Rs 0.00 room line on folio A, no tax, a memo of Rs 3,000.00
        for (var i = 0; i < 3; i++)
        {
            var r = await CompNightAsync(rig, rid, i);
            Assert.NotNull(r);
            Assert.Equal((0L, 0, 0L, "room"), (r!.AmountPaise, r.TaxBps, r.TaxPaise, r.Kind));
        }

        var nights = await LiveRoomAsync(rid);
        Assert.Equal(3, nights.Length);
        Assert.All(nights, n => Assert.Equal((fa, 0L, 0, 0L, 300_000L), (n.Folio, n.Amount, n.Bps, n.Tax, n.Memo!.Value)));
        Assert.Equal(["Room night · 2026-10-24 · Complimentary", "Room night · 2026-10-25 · Complimentary", "Room night · 2026-10-26 · Complimentary"], nights.Select(n => n.Label).ToArray());
        Assert.Equal(900_000, nights.Sum(n => n.Memo!.Value));
        // the GST snapshot says so too: bps 0, tax 0, the rule code
        Assert.Equal(3, await db.LongAsync("SELECT COUNT(*) FROM tax.charge_gst g JOIN bill.charge_memo m ON m.charge_id = g.charge_id JOIN bill.charge c ON c.charge_id = g.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r AND g.tax_bps = 0 AND g.tax_paise = 0 AND g.rule_text = 'COMPLIMENTARY_NIL';", ("@r", SqlDbType.BigInt, rid)));

        // the laundry (Rs 500.00 at 18 %) is charged normally: the stay total is Rs 590.00
        await db.Billing.PostChargeAsync(db.As(Who.Reception), BillingDb.Key(), new PostChargeRequest(fa, "Laundry", 50_000), Ct);
        var folio = await rig.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct);
        Assert.Equal((50_000L, 9_000L, 59_000L), (folio.Totals.NetPaise, folio.Totals.TaxPaise, folio.Totals.TotalPaise));
        // the read side: the memo of each complimentary line and the record (who asked, who approved, why)
        Assert.Equal(3, folio.Lines.Count(l => l.MemoPaise == 300_000 && l.AmountPaise == 0));
        Assert.Null(folio.Lines.Single(l => l.Label == "Laundry").MemoPaise);
        var log = Assert.Single(folio.Complimentary!);
        Assert.Equal(("set", BillingDb.Day, Why, Who.Manager, Who.Manager), (log.Kind, log.From, log.Reason, log.RequestedBy, log.ApprovedBy));

        // the control stay is untouched: one ordinary night at 5 %, no memo, not complimentary
        await PostNightAsync(rig, kid, 0);
        var k = Assert.Single(await LiveRoomAsync(kid));
        Assert.Equal((200_000L, 500, 10_000L, (long?)null), (k.Amount, k.Bps, k.Tax, k.Memo));
        Assert.Null((await rig.Queries.GetFolioAsync(db.As(Who.Owner), kf, Ct)).Complimentary); // the control has no record
        // charged nights (amount above zero, no memo): the control only, so the ADR of the night is Rs 2,000.00, not Rs 1,000.00
        var charged = (await LiveRoomAsync(rid)).Concat(await LiveRoomAsync(kid)).Where(r => r.Amount > 0 && r.Memo is null).ToArray();
        Assert.Equal(200_000, charged.Sum(r => r.Amount) / charged.Length);
    }

    // ── Authority and the approval flow ──

    [Fact]
    public async Task SF3_COMPSTAY_Reception_asks_nothing_changes_one_request_at_a_time_nobody_decides_their_own_and_the_Manager_approves()
    {
        var rig = NewRig();
        var (rid, fa) = await StayAsync();
        await PostNightAsync(rig, rid, 0); // tonight's night is posted at the normal rate: it must stay while the request waits

        var req = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Reception), Mark(rid), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        Assert.Equal(0, await RecordsAsync(rid));
        var nights = await LiveRoomAsync(rid);
        Assert.Equal((300_000L, 500), (nights.Single().Amount, nights.Single().Bps)); // still charged at the normal rate
        Assert.Equal("COMP_PENDING", await ReasonOf(() => rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Reception), Mark(rid), Ct)));
        var version = (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId).Version;
        var own = await Assert.ThrowsAsync<HccException>(() => rig.Billing.DecideApprovalAsync(db.As(Who.Reception), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct));
        Assert.Contains(own.Code, new[] { HccErrorCode.FORBIDDEN, HccErrorCode.INVALID_TRANSITION });
        Assert.Equal(0, await RecordsAsync(rid)); // positive control: the refused decision changed nothing

        var decided = (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)).Value;
        Assert.Equal(("stay-complimentary", "Executed"), (decided.Action, decided.Status));
        Assert.Equal(1, await RecordsAsync(rid));
        Assert.Equal((Who.Reception, Who.Manager, "set"), (
            (int)await db.LongAsync("SELECT requested_by FROM gst.stay_complimentary WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)),
            (int)await db.LongAsync("SELECT approved_by FROM gst.stay_complimentary WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)),
            (string)(await db.ScalarAsync("SELECT kind FROM gst.stay_complimentary WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)))!));
        // tonight's posted night was reversed and re-posted at Rs 0.00 with its memo (the value that was posted: Rs 3,000.00)
        var live = Assert.Single(await LiveRoomAsync(rid));
        Assert.Equal((0L, 0, 300_000L), (live.Amount, live.Bps, live.Memo!.Value));
        Assert.Equal("Executed", (string)(await db.ScalarAsync("SELECT status FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, req.ApprovalId)))!);
    }

    [Fact]
    public async Task SF3_COMPSTAY_a_role_narrowed_to_Request_for_PERM_APR_001_files_a_request_and_cannot_decide_one_but_the_Owner_can()
    {
        var rig = NewRig(new ManagerNarrowedPolicy(db.Policy));
        var (rid, fa) = await StayAsync();
        var req = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status); // the Manager's own grant is request-only: no same-step approval
        Assert.Equal(0, await RecordsAsync(rid));
        var version = (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId).Version;
        var refused = await Assert.ThrowsAsync<HccException>(() => rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct));
        Assert.Contains(refused.Code, new[] { HccErrorCode.FORBIDDEN, HccErrorCode.APPROVAL_REQUIRED }); // the shared decision step asks the same PERM-APR-001 cell first; the handler's own COMP_APPROVER check is the second lock
        Assert.Equal(0, await RecordsAsync(rid));
        Assert.Equal("Executed", (await rig.Billing.DecideApprovalAsync(db.As(Who.Owner), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)).Value.Status);
        Assert.Equal(1, await RecordsAsync(rid));
    }

    [Fact]
    public async Task SF3_COMPSTAY_fix_S4_a_Cashier_or_a_request_only_approver_who_did_not_file_the_request_cannot_decide_it_COMP_APPROVER_and_nothing_is_written()
    {
        // the audit's probe: the generic DecideApproval step has no permission of its own, so the handler's PERM-APR-001 check is the only lock between Reception's request and a Cashier
        var rig = NewRig();
        var (rid, fa) = await StayAsync();
        var req = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Reception), Mark(rid), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        var version = (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId).Version;
        foreach (var who in new[] { Who.Cashier, Who.RequestOnlyApprover })
        {
            Assert.Equal("COMP_APPROVER", await ReasonOf(() => rig.Billing.DecideApprovalAsync(db.As(who), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)));
            Assert.Equal("COMP_APPROVER", await ReasonOf(() => rig.Billing.DecideApprovalAsync(db.As(who), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, false, "no", version), Ct))); // nor reject
        }

        Assert.Equal(0, await RecordsAsync(rid));
        Assert.Equal("Pending", (string)(await db.ScalarAsync("SELECT status FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, req.ApprovalId)))!);
        // positive control: the Manager decides it
        Assert.Equal("Executed", (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)).Value.Status);
        Assert.Equal(1, await RecordsAsync(rid));
    }

    [Fact]
    public async Task SF3_COMPSTAY_the_Owner_who_asks_approves_in_the_same_step_decided_by_stays_empty_and_the_same_command_key_never_applies_twice()
    {
        var rig = NewRig();
        var (rid, _) = await StayAsync();
        var ctx = Ctx(StayComplimentaryService.OpMark, Who.Owner);
        var first = (await rig.Svc.MarkAsync(ctx, Mark(rid), Ct)).Value;
        Assert.Equal("Applied", first.Status);
        Assert.Equal((Who.Owner, Who.Owner), (
            (int)await db.LongAsync("SELECT requested_by FROM gst.stay_complimentary WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)),
            (int)await db.LongAsync("SELECT approved_by FROM gst.stay_complimentary WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid))));
        Assert.Equal(("Executed", true, Who.Owner), (
            (string)(await db.ScalarAsync("SELECT status FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, first.ApprovalId)))!,
            await db.ScalarAsync("SELECT decided_by FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, first.ApprovalId)) is DBNull,
            (int)await db.LongAsync("SELECT executed_by FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, first.ApprovalId))));
        var again = (await rig.Svc.MarkAsync(ctx, Mark(rid), Ct)).Value; // the same idempotency key: the stored result, nothing posted or recorded twice
        Assert.Equal((first.ApprovalId, first.RecordId), (again.ApprovalId, again.RecordId));
        Assert.Equal(1, await RecordsAsync(rid));
        Assert.Equal("COMP_ALREADY", await ReasonOf(() => rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid), Ct))); // a NEW request is refused
    }

    [Fact]
    public async Task SF3_COMPSTAY_a_rejected_request_and_an_expired_one_change_nothing()
    {
        var rig = NewRig();
        var (rid, fa) = await StayAsync();
        await PostNightAsync(rig, rid, 0);
        var before = await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct);

        var req = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Reception), Mark(rid), Ct)).Value;
        var v1 = (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId).Version;
        var rej = (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, false, "not this guest", v1), Ct)).Value;
        Assert.Equal("Rejected", rej.Status);
        Assert.Equal((0L, 1L), (await RecordsAsync(rid), await ChargeCountAsync(rid)));
        Assert.Equal(before.Totals, (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Totals);

        // a rejected request does not block a new one; this one lapses after 24 hours
        var req2 = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Reception), Mark(rid), Ct)).Value;
        var v2 = (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Approvals.Single(a => a.ApprovalId == req2.ApprovalId).Version;
        db.Clock.Now = db.Clock.Now.AddHours(25);
        try
        {
            var late = await Assert.ThrowsAsync<HccException>(() => rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req2.ApprovalId, true, null, v2), Ct));
            Assert.Equal(HccErrorCode.INVALID_TRANSITION, late.Code);
            Assert.Equal((0L, 1L), (await RecordsAsync(rid), await ChargeCountAsync(rid)));
            var gone = (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req2.ApprovalId, false, null, v2), Ct)).Value;
            Assert.Equal("Expired", gone.Status);
            Assert.Equal((0L, 1L), (await RecordsAsync(rid), await ChargeCountAsync(rid)));
        }
        finally { db.Clock.Now = db.Clock.Now.AddHours(-25); }
    }

    // ── The timing of a mark (design 3.5) and the refusals ──

    [Fact]
    public async Task SF3_COMPSTAY_marked_at_booking_before_arrival_covers_every_night_from_arrival_and_keeps_the_stay_id_empty()
    {
        var rig = NewRig();
        var arrival = BillingDb.Day.AddDays(2);
        var (rid, _) = await StayAsync(300_000, 2, "Confirmed", arrival);
        var res = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid, scope: "next"), Ct)).Value; // the scope is moot before arrival
        Assert.Equal((2, 600_000L), (res.Nights, res.MemoPaise));
        Assert.Equal(arrival, DateOnly.FromDateTime((DateTime)(await db.ScalarAsync("SELECT from_date FROM gst.stay_complimentary WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)))!));
        Assert.True(await db.ScalarAsync("SELECT stay_id FROM gst.stay_complimentary WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)) is DBNull); // a booking has no stay yet
        Assert.Null(await InForceAsync(rig, rid, arrival.AddDays(-1))); // positive control: the night before arrival is not covered
        Assert.NotNull(await InForceAsync(rig, rid, arrival));
        Assert.NotNull(await InForceAsync(rig, rid, arrival.AddDays(1)));
    }

    private sealed record Box(long? Id);

    private async Task<long?> InForceAsync(Rig rig, long rid, DateOnly night) =>
        (await db.Runner.RunAsync(Ctx("TestInForce"), new { rid, night }, async (tx, c) =>
        {
            await tx.AuditAsync("TEST_IN_FORCE", "reservation-" + rid, night.ToString("yyyy-MM-dd"), c); // every command audits
            return new Box(await rig.Comp.InForceRecordAsync(tx, rid, night, c));
        }, Ct)).Value.Id;

    [Fact]
    public async Task SF3_COMPSTAY_mid_stay_covers_tonight_and_later_and_never_a_night_on_a_closed_day()
    {
        var rig = NewRig();
        var (rid, _) = await StayAsync();
        await PostNightAsync(rig, rid, 0); // night 1 posted at Rs 3,000.00 + Rs 150.00 tax on the 24th
        await db.SetBusinessDateAsync(BillingDb.Day.AddDays(1)); // the 24th is now a closed night
        try
        {
            var res = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid), Ct)).Value;
            Assert.Equal((2, 600_000L), (res.Nights, res.MemoPaise)); // the 25th and 26th only
            var first = Assert.Single(await LiveRoomAsync(rid));
            Assert.Equal((BillingDb.Day, 300_000L, 500, 15_000L, (long?)null), (first.Date, first.Amount, first.Bps, first.Tax, first.Memo)); // the closed night keeps what was charged
            Assert.Equal(1, await ChargeCountAsync(rid));
            Assert.Null(await InForceAsync(rig, rid, BillingDb.Day));
            Assert.NotNull(await InForceAsync(rig, rid, BillingDb.Day.AddDays(1)));
        }
        finally { await db.SetBusinessDateAsync(BillingDb.Day); }
    }

    [Fact]
    public async Task SF3_COMPSTAY_no_open_night_left_is_refused_COMP_NO_NIGHTS()
    {
        var rig = NewRig();
        var (rid, _) = await StayAsync(300_000, 3);
        await db.SetBusinessDateAsync(BillingDb.Day.AddDays(2)); // the last night is tonight; "next night only" is the day after departure
        try
        {
            Assert.Equal("COMP_NO_NIGHTS", await ReasonOf(() => rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid, scope: "next"), Ct)));
            Assert.Equal(0, await RecordsAsync(rid));
            var ok = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid, scope: "today-next"), Ct)).Value; // positive control: tonight is open
            Assert.Equal((1, 300_000L), (ok.Nights, ok.MemoPaise));
        }
        finally { await db.SetBusinessDateAsync(BillingDb.Day); }
    }

    [Fact]
    public async Task SF3_COMPSTAY_the_refusals_carry_their_code_and_words_nothing_is_written()
    {
        var rig = NewRig();
        var (rid, _) = await StayAsync();
        var mark = (long id, string reason) => rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(id, reason), Ct);
        var reasonEx = await Assert.ThrowsAsync<HccException>(() => mark(rid, "too short"));
        Assert.Equal(("COMP_REASON", StayComplimentaryRules.ReasonText), (reasonEx.Details!["reason"].GetString()!, reasonEx.Message));
        Assert.Equal("COMP_REASON", await ReasonOf(() => mark(rid, new string('x', 201))));
        foreach (var status in new[] { "Departed", "Cancelled", "NoShow" })
        {
            var (other, _) = await StayAsync(300_000, 3, status);
            var e = await Assert.ThrowsAsync<HccException>(() => mark(other, Why));
            Assert.Equal((HccErrorCode.INVALID_TRANSITION, "COMP_STATUS", StayComplimentaryRules.StatusText), (e.Code, e.Details!["reason"].GetString()!, e.Message));
        }

        var notMarked = await Assert.ThrowsAsync<HccException>(() => rig.Svc.RevokeAsync(Ctx(StayComplimentaryService.OpRevoke, Who.Owner), new RevokeStayComplimentaryRequest(rid, Why), Ct));
        Assert.Equal(("COMP_NOT_MARKED", StayComplimentaryRules.NotMarkedText), (notMarked.Details!["reason"].GetString()!, notMarked.Message));
        Assert.Equal(0, await RecordsAsync(rid));
        await mark(rid, Why);
        var already = await Assert.ThrowsAsync<HccException>(() => mark(rid, Why));
        Assert.Equal(("COMP_ALREADY", StayComplimentaryRules.AlreadyText), (already.Details!["reason"].GetString()!, already.Message));
        Assert.Equal(1, await RecordsAsync(rid));
        var approver = await Assert.ThrowsAsync<HccException>(() => rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Housekeeper), Mark(rid), Ct));
        Assert.Equal(HccErrorCode.FORBIDDEN, approver.Code); // no billing permission: not even a request (DEC-061)
    }

    [Fact]
    public async Task SF3_COMPSTAY_a_stay_with_a_tax_invoice_is_refused_COMP_INVOICED_and_a_locked_business_day_COMP_LOCKED_PERIOD()
    {
        var rig = NewRig(hooks: new LockedDay(BillingDb.Day.AddDays(40)));
        var (rid, fa) = await StayAsync();
        // a tax invoice of the stay's folio (a Rs 0 folio still gets one: SFQ-8)
        await db.ScalarAsync("""
            IF NOT EXISTS (SELECT 1 FROM ivc.series WHERE property_id = @p AND fy_code = '2627' AND doc_type = 'INV') INSERT ivc.series(property_id, fy_code, doc_type, prefix, last_seq, created_utc) VALUES (@p, '2627', 'INV', 'CMP', 0, SYSUTCDATETIME());
            INSERT ivc.invoice(property_id, doc_type, invoice_no, fy_code, seq, invoice_date, source_kind, source_id, source_ref, supply_type, place_of_supply, supplier_name, supplier_gstin, supplier_state, inter_state,
                taxable_paise, cgst_paise, sgst_paise, igst_paise, total_paise, amount_words, issued_by, issued_utc)
            VALUES (@p, 'INV', 'CMP/' + CAST(@f AS VARCHAR(20)), '2627', @f, '2026-10-24', 'folio', @f, 'T', 'B2C', '27', N'Fictional Hotel', '27AAAAA0000A1Z5', '27', 0, 0, 0, 0, 0, 0, N'Zero', 1, SYSUTCDATETIME());
            """, ("@p", SqlDbType.Int, db.PropertyId), ("@f", SqlDbType.BigInt, fa));
        var e = await Assert.ThrowsAsync<HccException>(() => rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid), Ct));
        Assert.Equal((HccErrorCode.INVALID_TRANSITION, "COMP_INVOICED", StayComplimentaryRules.InvoicedText), (e.Code, e.Details!["reason"].GetString()!, e.Message));
        Assert.Equal(0, await RecordsAsync(rid));

        var lockedRig = NewRig(hooks: new LockedDay(BillingDb.Day));
        var (rid2, _) = await StayAsync();
        var locked = await Assert.ThrowsAsync<HccException>(() => lockedRig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid2), Ct));
        Assert.Equal((HccErrorCode.INVALID_TRANSITION, "COMP_LOCKED_PERIOD", StayComplimentaryRules.LockedPeriodText(BillingDb.Day, "accounting day or GST month")), (locked.Code, locked.Details!["reason"].GetString()!, locked.Message));
        Assert.Equal(0, await RecordsAsync(rid2));
        // positive control: the same stay passes when the locked day is another date
        Assert.Equal("Applied", (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid2), Ct)).Value.Status);
    }

    // ── Revoke, and a capped night ──

    [Fact]
    public async Task SF3_COMPSTAY_stopping_re_posts_the_open_free_nights_at_the_agreed_rate_with_the_dated_slab_and_the_earlier_free_nights_stay_free()
    {
        var rig = NewRig();
        var (rid, _) = await StayAsync();
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid), Ct);
        await CompNightAsync(rig, rid, 0);
        await CompNightAsync(rig, rid, 1);
        await db.SetBusinessDateAsync(BillingDb.Day.AddDays(1)); // the 24th is closed; the 25th is tonight
        try
        {
            var stop = (await rig.Svc.RevokeAsync(Ctx(StayComplimentaryService.OpRevoke, Who.Manager), new RevokeStayComplimentaryRequest(rid, "guest is paying after all"), Ct)).Value;
            Assert.Equal(("Applied", 1, 300_000L), (stop.Status, stop.Nights, stop.MemoPaise)); // tonight's free night only: the 26th is not posted yet
            var live = await LiveRoomAsync(rid);
            Assert.Equal(2, live.Length);
            Assert.Equal((BillingDb.Day, 0L, 300_000L), (live[0].Date, live[0].Amount, live[0].Memo!.Value)); // the closed free night stays free
            Assert.Equal((BillingDb.Day.AddDays(1), 300_000L, 500, 15_000L, (long?)null), (live[1].Date, live[1].Amount, live[1].Bps, live[1].Tax, live[1].Memo)); // tonight: Rs 3,000.00 + 5 %
            Assert.Contains(await RowsAsync(rid), r => r.Kind == "correction" && r.Amount == 0 && r.Reverses is not null && r.Date == BillingDb.Day.AddDays(1)); // the free line of tonight is reversed by a Rs 0 correction
            Assert.NotNull(await InForceAsync(rig, rid, BillingDb.Day)); // the first free night is still covered
            Assert.Null(await InForceAsync(rig, rid, BillingDb.Day.AddDays(1)));
            Assert.Null(await InForceAsync(rig, rid, BillingDb.Day.AddDays(2)));
            // the memo of a reversed free night is gone: only the closed night's memo is live
            Assert.Equal(300_000, await db.LongAsync("""
                SELECT ISNULL(SUM(m.memo_paise), 0) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id
                 WHERE f.reservation_id = @r AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL;
                """, ("@r", SqlDbType.BigInt, rid)));
        }
        finally { await db.SetBusinessDateAsync(BillingDb.Day); }
    }

    private async Task<long> CompanyAsync() => await db.LongAsync("""
        INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
        OUTPUT INSERTED.company_id VALUES (@p, @n, '27AAACD1111A1Z1', 900000000, 1, SYSUTCDATETIME());
        """, ("@p", SqlDbType.Int, db.PropertyId), ("@n", SqlDbType.NVarChar, "Comp Co " + Guid.NewGuid().ToString("N")[..6]));

    [Fact]
    public async Task SF3_COMPSTAY_a_capped_pair_is_reversed_as_a_pair_and_becomes_one_Rs_0_line_on_folio_A_stopping_cuts_the_cap_again()
    {
        var rig = NewRig();
        var (rid, fa) = await StayAsync(300_000);
        var co = await CompanyAsync();
        var b = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", co, null, null, null, ["room"], "Company pays the room", 200_000), Ct)).Value;
        await PostNightAsync(rig, rid, 0);
        var pair = await LiveRoomAsync(rid);
        Assert.Equal(2, pair.Length); // cap line Rs 2,000.00 on B + rest line Rs 1,000.00 on A
        Assert.Equal(new[] { (b.FolioId, 200_000L), (fa, 100_000L) }.OrderBy(x => x.Item1).ToArray(), pair.Select(r => (r.Folio, r.Amount)).OrderBy(x => x.Folio).ToArray());

        var res = (await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid), Ct)).Value;
        Assert.Equal((3, 900_000L), (res.Nights, res.MemoPaise)); // the posted night counts as the WHOLE night (the pair sum), the other two at the booked rate
        var live = await LiveRoomAsync(rid);
        var night = Assert.Single(live); // both halves of the pair are reversed; ONE free line is live
        Assert.Equal((fa, 0L, 0, 300_000L, null as long?), (night.Folio, night.Amount, night.Bps, night.Memo!.Value, night.RestOf));
        var all = await RowsAsync(rid);
        Assert.Equal(2, all.Count(r => r.Kind == "correction" && r.Reverses is not null)); // two reversals, one per half
        Assert.Equal((0L, 0L), (all.Where(r => r.Folio == b.FolioId).Sum(r => r.Amount), all.Where(r => r.Folio == fa).Sum(r => r.Amount))); // both folios net to Rs 0.00

        await rig.Svc.RevokeAsync(Ctx(StayComplimentaryService.OpRevoke, Who.Manager), new RevokeStayComplimentaryRequest(rid, "company pays after all"), Ct);
        var back = await LiveRoomAsync(rid);
        Assert.Equal(2, back.Length); // the pair again: cap line on the company folio, the rest on A, both at the slab of the FULL night (5 %)
        var cap = back.Single(r => r.RestOf is null && r.Amount > 0);
        var rest = back.Single(r => r.RestOf is not null);
        Assert.Equal((b.FolioId, 200_000L, 500, 10_000L), (cap.Folio, cap.Amount, cap.Bps, cap.Tax));
        Assert.Equal((fa, 100_000L, 500, 5_000L, cap.Id), (rest.Folio, rest.Amount, rest.Bps, rest.Tax, rest.RestOf!.Value));
    }

    // ── The records and the tables ──

    [Fact]
    public async Task SF3_COMPSTAY_the_record_tables_are_append_only_and_the_migrations_run_twice_without_harm()
    {
        var rig = NewRig();
        var (rid, _) = await StayAsync();
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid), Ct);
        await CompNightAsync(rig, rid, 0);
        var (rid2, _) = await StayAsync(); // a second stay marked free with NO night posted: its record has no memo row below it, so the append-only trigger (not a foreign key) answers
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Owner), Mark(rid2), Ct);
        foreach (var (sql, who) in new[]
        {
            ("UPDATE gst.stay_complimentary SET reason = N'edited in place, ten chars' WHERE reservation_id = @r;", rid),
            ("DELETE FROM gst.stay_complimentary WHERE reservation_id = @r;", rid2),
            ("UPDATE bill.charge_memo SET memo_paise = 1 WHERE charge_id IN (SELECT m.charge_id FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r);", rid),
            ("DELETE FROM bill.charge_memo WHERE charge_id IN (SELECT m.charge_id FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r);", rid),
        })
        {
            var ex = await Assert.ThrowsAsync<SqlException>(() => db.ScalarAsync(sql, ("@r", SqlDbType.BigInt, who)));
            Assert.Contains("append-only", ex.Message);
        }

        Assert.Equal((1L, 1L), (await RecordsAsync(rid), await db.LongAsync("SELECT COUNT(*) FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r;", ("@r", SqlDbType.BigInt, rid))));
        // the four scripts are idempotent (SF3-CONTRACT rule 4): running each again changes nothing and raises nothing
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "database", "migrations"))) dir = dir.Parent;
        Assert.NotNull(dir);
        foreach (var file in new[] { "4982_stay_complimentary_approval.sql", "4983_stay_complimentary.sql", "4984_charge_memo.sql", "4985_stay_complimentary_view.sql" })
        {
            var text = await File.ReadAllTextAsync(Path.Combine(dir!.FullName, "database", "migrations", file), Ct);
            foreach (var batch in System.Text.RegularExpressions.Regex.Split(text, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase).Where(x => x.Trim().Length > 0))
                await db.ScalarAsync(batch);
        }

        Assert.Equal(1, await RecordsAsync(rid));
        Assert.Equal("stay-complimentary".Length, (int)await db.LongAsync("SELECT LEN('stay-complimentary');")); // the widened column holds the 18-character action code
        Assert.True(await db.LongAsync("SELECT max_length FROM sys.columns WHERE object_id = OBJECT_ID('bill.approval') AND name = 'action';") >= 24);
    }

    // ── Part 2: the real night posting and the paid upsell on a free night ──

    [Fact]
    public async Task SF3_COMPSTAY_part2_PostRoomNightAsync_itself_posts_the_free_night_Rs_0_with_its_memo_once_and_an_ordinary_stay_is_untouched()
    {
        var rig = NewRig();
        var (rid, fa) = await StayAsync(300_000);
        var (kid, _) = await StayAsync(300_000);   // control: same rate, never marked
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid), Ct);

        await PostNightAsync(rig, rid, 0);
        await PostNightAsync(rig, rid, 0);          // the night run twice: still ONE line
        var n = Assert.Single(await LiveRoomAsync(rid));
        Assert.Equal((fa, 0L, 0, 0L, 300_000L, "Room night · 2026-10-24 · Complimentary"), (n.Folio, n.Amount, n.Bps, n.Tax, n.Memo!.Value, n.Label));

        await PostNightAsync(rig, kid, 0);
        var k = Assert.Single(await LiveRoomAsync(kid));
        Assert.Equal((300_000L, 500, 15_000L, (long?)null), (k.Amount, k.Bps, k.Tax, k.Memo)); // the same rate, charged, 5 %
    }

    private async Task<UpsellPosted> UpsellAsync(Rig rig, long rid, string item, long amount) =>
        (await db.Runner.RunAsync(Ctx("PostUpsell", Who.Reception), new { rid, item, amount }, (tx, ct) => rig.Billing.PostUpsellChargeAsync(tx, db.As(Who.Reception), rid, item, item + " · test", amount, ct), Ct)).Value;

    [Theory]
    [InlineData(800_000L, 1800, 18_000L)]   // agreed Rs 8,000.00 a night: above Rs 7,500.00, so 18 %
    [InlineData(300_000L, 500, 5_000L)]     // agreed Rs 3,000.00 a night: 5 %
    public async Task SF3_COMPSTAY_part2_a_paid_late_checkout_or_upgrade_on_a_free_night_is_charged_at_the_slab_of_the_agreed_rate_not_at_the_free_line_0_percent(long rate, int bps, long tax)
    {
        var rig = NewRig();
        var (rid, fa) = await StayAsync(rate, 1);
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(rid), Ct);
        await PostNightAsync(rig, rid, 0);
        Assert.Equal(0L, Assert.Single(await LiveRoomAsync(rid)).Amount); // the night is free

        var lco = await UpsellAsync(rig, rid, "LCO1", 100_000);
        Assert.Equal((bps, tax, rate, fa), (lco.TaxBps, lco.TaxPaise, lco.TariffPaise, lco.FolioId)); // the memo rate decides; the charge is real money
        var upg = await UpsellAsync(rig, rid, "UPG", 100_000);
        Assert.Equal(bps, upg.TaxBps);
        var service = (await RowsAsync(rid)).Where(r => r.Kind == "service").ToArray();
        Assert.Equal(2, service.Length);
        Assert.All(service, r => Assert.Equal((100_000L, bps, tax, (long?)null), (r.Amount, r.Bps, r.Tax, r.Memo))); // no memo on a paid service line
    }

    [Fact]
    public async Task SF3_COMPSTAY_part2_control_an_ordinary_night_keeps_its_own_posted_slab_for_the_upsell()
    {
        var rig = NewRig();
        var (rid, _) = await StayAsync(800_000, 1);
        await PostNightAsync(rig, rid, 0);
        var p = await UpsellAsync(rig, rid, "LCO1", 100_000);
        Assert.Equal((1800, 18_000L, 800_000L), (p.TaxBps, p.TaxPaise, p.TariffPaise));
    }

    [Fact]
    public async Task SF3_COMPSTAY_fix_S4_golden_a_room_shift_is_a_room_change_three_nights_charged_Rs_9000_00_plus_tax_Rs_450_00_never_a_free_night()
    {
        // contract section 7: a stay that changes room mid-stay keeps its rate and its three charged nights; the move is not a complimentary night and not a zero-rate event.
        // (MoveRoom itself is covered by Hcc.Stays.Tests StayChangeSqlTests; here its effect on the reservation, the new room, is applied between the nights.)
        var rig = NewRig();
        var type = await db.LongAsync("SELECT TOP (1) room_type_id FROM inv.room_type WHERE property_id = @p;", ("@p", SqlDbType.Int, db.PropertyId));
        var old = await db.LongAsync("INSERT inv.room(property_id, room_no, room_type_id) OUTPUT INSERTED.room_id VALUES (@p, '105', @t);", ("@p", SqlDbType.Int, db.PropertyId), ("@t", SqlDbType.BigInt, type));
        var neu = await db.LongAsync("INSERT inv.room(property_id, room_no, room_type_id) OUTPUT INSERTED.room_id VALUES (@p, '106', @t);", ("@p", SqlDbType.Int, db.PropertyId), ("@t", SqlDbType.BigInt, type));
        var (rid, fa) = await StayAsync(300_000);
        await db.ScalarAsync("UPDATE inv.reservation SET room_id = @r WHERE reservation_id = @x;", ("@r", SqlDbType.BigInt, old), ("@x", SqlDbType.BigInt, rid));
        await PostNightAsync(rig, rid, 0);
        await db.ScalarAsync("UPDATE inv.reservation SET room_id = @r WHERE reservation_id = @x;", ("@r", SqlDbType.BigInt, neu), ("@x", SqlDbType.BigInt, rid)); // the move
        await PostNightAsync(rig, rid, 1);
        await PostNightAsync(rig, rid, 2);

        var nights = await LiveRoomAsync(rid);
        Assert.Equal(3, nights.Length);
        Assert.All(nights, n => Assert.Equal((300_000L, 500, 15_000L, (long?)null), (n.Amount, n.Bps, n.Tax, n.Memo))); // charged, 5 %, no memo
        var folio = await rig.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct);
        Assert.Equal((900_000L, 45_000L, 945_000L), (folio.Totals.NetPaise, folio.Totals.TaxPaise, folio.Totals.TotalPaise)); // Rs 9,000.00 + Rs 450.00
        Assert.Null(folio.Complimentary);
        Assert.Equal(0, await RecordsAsync(rid));
        var no = (string)(await db.ScalarAsync("SELECT public_no FROM inv.reservation WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)))!;
        var input = await new Hcc.Reporting.Analytics.SqlAnalyticsInputSource(new Hcc.Infrastructure.SqlServer.SqlPlatform(db.Options)).LoadAsync(db.PropertyId, BillingDb.Day, Ct);
        Assert.False(input.Stays.Single(x => x.Id == no).Complimentary); // no zero-rate event for the room the guest left
    }

    private static RevokeStayComplimentaryRequest Revoke(long rid, string? scope = null) => new(rid, "guest will pay from tonight", scope);

    [Fact]
    public async Task SF3_COMPSTAY_fix_B1_the_LAST_APPROVED_record_decides_a_night_not_the_latest_from_date_both_sequences()
    {
        // twin of the prototype test '[B1] ...'. Sequence 1: free from tomorrow, then stopped from tonight: tomorrow must be CHARGED (the old rule ORDER BY from_date DESC kept it free).
        var rig = NewRig();
        var (r1, _) = await StayAsync(300_000);
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(r1, scope: "next"), Ct);
        await rig.Svc.RevokeAsync(Ctx(StayComplimentaryService.OpRevoke, Who.Manager), Revoke(r1), Ct);
        Assert.Equal(["set", "revoke"], await KindsAsync(r1));
        await PostNightAsync(rig, r1, 0);
        await PostNightAsync(rig, r1, 1);
        var n1 = await LiveRoomAsync(r1);
        Assert.Equal([(300_000L, 500), (300_000L, 500)], n1.Select(n => (n.Amount, n.Bps)).ToArray());
        Assert.All(n1, n => Assert.Null(n.Memo));

        // Sequence 2: free tonight, stopped from tomorrow, free again from tonight: the LAST record (set) frees tomorrow too.
        var (r2, _) = await StayAsync(300_000);
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(r2), Ct);
        await rig.Svc.RevokeAsync(Ctx(StayComplimentaryService.OpRevoke, Who.Manager), Revoke(r2, "next"), Ct);
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(r2), Ct);
        Assert.Equal(["set", "revoke", "set"], await KindsAsync(r2));
        await PostNightAsync(rig, r2, 0);
        await PostNightAsync(rig, r2, 1);
        var n2 = await LiveRoomAsync(r2);
        Assert.Equal([(0L, 0), (0L, 0)], n2.Select(n => (n.Amount, n.Bps)).ToArray());
        Assert.All(n2, n => Assert.Equal(300_000L, n.Memo));
        // the record the posting uses is the same one the pure rule picks
        Assert.True(StayComplimentaryRules.NightOn([("set", BillingDb.Day), ("revoke", BillingDb.Day.AddDays(1)), ("set", BillingDb.Day)], BillingDb.Day.AddDays(1)));
        Assert.False(StayComplimentaryRules.NightOn([("set", BillingDb.Day.AddDays(1)), ("revoke", BillingDb.Day)], BillingDb.Day.AddDays(1)));
    }

    private async Task<string[]> KindsAsync(long rid)
    {
        await using var conn = await new SqlConnectionFactory(db.Options).OpenAsync(Ct);
        await using var cmd = new SqlCommand("SELECT kind FROM gst.stay_complimentary WHERE reservation_id = @r ORDER BY record_id;", conn);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = rid;
        var list = new List<string>();
        await using var rd = await cmd.ExecuteReaderAsync(Ct);
        while (await rd.ReadAsync(Ct)) list.Add(rd.GetString(0));
        return [.. list];
    }

    [Fact]
    public async Task SF3_COMPSTAY_fix_R1_a_bundled_plan_does_not_raise_the_GST_slab_of_a_paid_late_checkout_on_a_free_night_not_yet_posted_the_ordinary_night_keeps_the_bundle()
    {
        // room Rs 7,450.00 alone is under Rs 7,500.00 (5 %); with the bundled plan add-on of Rs 300.00 it would be above (18 %). The night is not posted yet (the late check-out of the last night).
        var rig = NewRig(bundle: 30_000);
        var (free, _) = await StayAsync(745_000, 1);
        await rig.Svc.MarkAsync(Ctx(StayComplimentaryService.OpMark, Who.Manager), Mark(free), Ct);
        Assert.Empty(await LiveRoomAsync(free)); // nothing posted yet
        Assert.Equal((500, 745_000L), await SlabAsync(rig, free)); // a free night: the plan is a food line, the room alone decides

        var (paid, _) = await StayAsync(745_000, 1);
        Assert.Equal((1800, 745_000L), await SlabAsync(rig, paid)); // control: the slab is judged on room + bundled add-on (Rs 7,750.00), the tariff reported is the room rate
    }

    private async Task<(int Bps, long Tariff)> SlabAsync(Rig rig, long rid)
    {
        var p = await UpsellAsync(rig, rid, "LCO1", 100_000);
        return (p.TaxBps, p.TariffPaise);
    }
}

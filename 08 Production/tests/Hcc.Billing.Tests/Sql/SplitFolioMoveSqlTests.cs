using System.Data;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Accounting;
using Hcc.Contracts.Billing;
using Hcc.Domain.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Tax;
using static Hcc.Billing.Tests.Harness.Assertions;

namespace Hcc.Billing.Tests.Sql;

/// <summary>[SF2B-MOVE] SFQ-5 / SFQ-12 on SQL Server (migration 4953): a posted charge moves to another folio as a reversal + an identical line in one transaction, approved
/// by a Manager or the Owner, linked in bill.charge_move; totals, tax and ledger events do not change; a deposit sits on the folio of whoever paid it.</summary>
[Trait("Category", "Sql")]
public class SplitFolioMoveSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class StubGuard(long limit, long used) : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Deccan Agro Ltd", null, null, null, null, null, new Dictionary<string, long>(), limit, "v", true));

        public Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyExposure(new Paise(used), Paise.Zero, Paise.Zero, []));
    }

    /// <summary>A guard whose exposure is read live inside the command transaction: a stay's exposure = net + tax of the lines on its live company folio (no receipts yet in these tests).</summary>
    private sealed class LiveGuard(long limit) : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Deccan Agro Ltd", null, null, null, null, null, new Dictionary<string, long>(), limit, "v", true));

        public async Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default)
        {
            var items = new List<CompanyExposureItem>();
            await using var cmd = ((SqlCommandTransaction)tx!).Connection.CreateCommand();
            cmd.Transaction = ((SqlCommandTransaction)tx).Transaction;
            cmd.CommandText = "SELECT f.reservation_id, ISNULL(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.folio f LEFT JOIN bill.charge c ON c.folio_id = f.folio_id WHERE f.payer_company_id = @co AND f.removed_utc IS NULL GROUP BY f.reservation_id;";
            cmd.Parameters.Add("@co", SqlDbType.BigInt).Value = companyId;
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) items.Add(new CompanyExposureItem("stay", rd.GetInt64(0), "stay", new Paise(rd.GetInt64(1))));
            return new CompanyExposure(Paise.Zero, new Paise(items.Sum(i => i.Amount.Value)), Paise.Zero, items);
        }
    }

    private sealed record Rig(SqlSplitFolioStore Store, SqlBillingStore BillingStore, SplitFolioService Folios, FolioChargeMoveService Mover, BillingService Billing);

    private sealed class LockedDays(DateOnly locked) : Hcc.Application.Accounting.IAccountingDayHooks
    {
        public Task<bool> IsLockedAsync(ICommandTransaction tx, int propertyId, DateOnly date, CancellationToken ct) => Task.FromResult(date == locked);

        public Task<bool> WasExportedToTallyAsync(ICommandTransaction tx, int propertyId, DateOnly date, CancellationToken ct) => Task.FromResult(false);

        public Task MarkChangedForTallyAsync(ICommandTransaction tx, int propertyId, DateOnly date, long reopenId, string reason, DateTime nowUtc, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class LockedYear(DateOnly inYear) : Hcc.Application.Accounting.IYearLockGuard
    {
        public Task<string?> LockedFyAsync(ICommandTransaction tx, int propertyId, DateOnly? date, CancellationToken ct = default) => Task.FromResult<string?>(date == inYear ? "2026-27" : null);
    }

    private Rig NewRig(long limit = 50_000_000, bool live = false, DateOnly? lockedDay = null, DateOnly? lockedYearDay = null)
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var store = new SqlSplitFolioStore(cf, billingStore, live ? new LiveGuard(limit) : new StubGuard(limit, 0));
        var mover = new FolioChargeMoveService(db.Runner, db.Policy, store, billingStore, db.Clock, gst, null,
            lockedDay is { } ld ? new LockedDays(ld) : null, lockedYearDay is { } ly ? new LockedYear(ly) : null);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, lf: new LfApprovalDecisions([mover]), split: store);
        return new Rig(store, billingStore, new SplitFolioService(db.Runner, db.Policy, store, db.Clock), mover, billing);
    }

    private CommandContext Ctx(string op, int who = Who.Manager) => new(db.PropertyId, who, op, BillingDb.Key());

    private async Task<(long Rid, long FolioA, long FolioB)> StayWithGuestFolioAsync(Rig rig)
    {
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
        db.Stays[rid] = (fa, 300_000);
        var b = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "guest", null, null, "Brother (fictional)", null, [], "Brother pays what is moved"), Ct)).Value;
        return (rid, fa, b.FolioId);
    }

    private async Task<long> LaundryAsync(Rig rig, long folio, long amount = 50_000) =>
        (await rig.Billing.PostChargeAsync(db.As(Who.Reception), BillingDb.Key(), new PostChargeRequest(folio, "Laundry", amount, "laundry", null, ExplicitFolio: true), Ct)).Value.ChargeId;

    private async Task<FolioFigures> FiguresAsync(Rig rig, long folio)
    {
        var tx = await db.Queries.GetFolioAsync(db.As(Who.Owner), folio, Ct);
        return new FolioFigures(tx.Totals.NetPaise, tx.Totals.TaxPaise, tx.Totals.TotalPaise);
    }

    private sealed record FolioFigures(long Net, long Tax, long Total);

    private static MoveFolioChargeRequest Move(long rid, long charge, int toSeq, string why = "Brother pays his laundry", params long[] also) => new(rid, charge, toSeq, why, also);

    [Fact]
    public async Task SF2B_MOVE_a_laundry_charge_moves_A_to_B_and_back_totals_tax_and_ledger_events_unchanged()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        var laundry = await LaundryAsync(rig, fa);
        var a0 = await FiguresAsync(rig, fa);
        var r = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct)).Value;
        Assert.Equal("Moved", r.Status);
        var m = Assert.Single(r.Moves);
        Assert.Equal((laundry, 1, 2), (m.OriginalChargeId, m.FromSeq, m.ToSeq));
        var (a1, b1) = (await FiguresAsync(rig, fa), await FiguresAsync(rig, fb));
        Assert.Equal((0L, 0L, 0L), (a1.Net, a1.Tax, a1.Total)); // A holds the laundry and its reversal: nothing live
        Assert.Equal(a0.Net, b1.Net); // B holds the identical line, net and tax to the paisa
        Assert.Equal(a0.Tax, b1.Tax);
        Assert.Equal(a0.Total, a1.Total + b1.Total);
        // the rows: reversal on A with the original's kind and the exact negative, identical line on B, linked
        Assert.Equal(("service", -50_000L, 1800, fa), await RowAsync(m.ReversalChargeId));
        Assert.Equal(("service", 50_000L, 1800, fb), await RowAsync(m.NewChargeId));
        Assert.Equal(1L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge_move WHERE original_charge_id = @o AND reversal_charge_id = @r AND new_charge_id = @n AND from_folio_id = @f AND to_folio_id = @t",
            ("@o", SqlDbType.BigInt, laundry), ("@r", SqlDbType.BigInt, m.ReversalChargeId), ("@n", SqlDbType.BigInt, m.NewChargeId), ("@f", SqlDbType.BigInt, fa), ("@t", SqlDbType.BigInt, fb)));
        Assert.Equal(await db.LongAsync("SELECT tax_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, laundry)), await db.LongAsync("SELECT tax_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, m.NewChargeId)));
        Assert.Equal(-await db.LongAsync("SELECT tax_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, laundry)), await db.LongAsync("SELECT tax_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, m.ReversalChargeId)));
        // GST snapshot of the new line = the original's; the reversal's is its exact negative
        Assert.Equal(0L, await db.LongAsync("SELECT COUNT(*) FROM tax.charge_gst o JOIN tax.charge_gst n ON n.charge_id = @n WHERE o.charge_id = @o AND (o.cgst_paise <> n.cgst_paise OR o.sgst_paise <> n.sgst_paise OR o.category <> n.category)",
            ("@o", SqlDbType.BigInt, laundry), ("@n", SqlDbType.BigInt, m.NewChargeId)));
        // the accounting events carry the ORIGINAL's kind, so every ledger nets out: reversal -50000 'service', new line +50000 'service'
        Assert.Equal(1L, await db.LongAsync("SELECT COUNT(*) FROM plat.outbox WHERE event_type = 'ChargePosted' AND JSON_VALUE(payload, '$.chargeId') = CAST(@c AS NVARCHAR(30)) AND JSON_VALUE(payload, '$.kind') = 'service' AND JSON_VALUE(payload, '$.amountPaise') = '-50000'",
            ("@c", SqlDbType.BigInt, m.ReversalChargeId)));
        // the approval record: line-move, executed, by the Manager
        Assert.Equal(("line-move", "Executed"), await ApprovalAsync(r.ApprovalId));

        // and back (the moved line is a live line again)
        var back = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, m.NewChargeId, 1, "Moved back after a mistake"), Ct)).Value;
        Assert.Equal("Moved", back.Status);
        var (a2, b2) = (await FiguresAsync(rig, fa), await FiguresAsync(rig, fb));
        Assert.Equal((a0.Net, a0.Tax, a0.Total), (a2.Net, a2.Tax, a2.Total));
        Assert.Equal((0L, 0L, 0L), (b2.Net, b2.Tax, b2.Total));
        // B nets to nothing, so it may be removed (SFQ-17 with SFQ-5)
        await rig.Folios.RemoveAsync(Ctx(SplitFolioService.OpRemove), new RemoveFolioRequest(rid, 2), Ct);
    }

    private async Task<(string Kind, long Amount, int Bps, long Folio)> RowAsync(long charge)
    {
        var kind = (string)(await db.ScalarAsync("SELECT kind FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, charge)))!;
        var amount = await db.LongAsync("SELECT amount_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, charge));
        var bps = (int)await db.LongAsync("SELECT tax_bps FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, charge));
        var folio = await db.LongAsync("SELECT folio_id FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, charge));
        return (kind, amount, bps, folio);
    }

    private async Task<(string Action, string Status)> ApprovalAsync(long approval) =>
        ((string)(await db.ScalarAsync("SELECT action FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, approval)))!, (string)(await db.ScalarAsync("SELECT status FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, approval)))!);

    [Fact]
    public async Task SF2B_MOVE_a_night_moves_with_its_named_discount_and_the_night_is_counted_once()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        var night = (await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct)).Value;
        var disc = (await rig.Billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("discount", fa, null, 20_000, "Loyalty", await db.FolioVersionAsync(fa)), Ct)).Value;
        Assert.Equal("Posted", disc.Outcome);
        var discId = disc.ChargeId!.Value;
        var a0 = await FiguresAsync(rig, fa);
        await Fails(HccErrorCode.INVALID_TRANSITION, () => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, discId, 2), Ct)); // a discount alone
        var r = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, night.ChargeId, 2, "Brother pays tonight with discount", discId), Ct)).Value;
        Assert.Equal(2, r.Moves.Count);
        var (a1, b1) = (await FiguresAsync(rig, fa), await FiguresAsync(rig, fb));
        Assert.Equal((0L, 0L), (a1.Net, a1.Tax));
        Assert.Equal((a0.Net, a0.Tax, a0.Total), (b1.Net, b1.Tax, b1.Total));
        Assert.Equal(1L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r AND c.kind = 'room' AND c.service_date = @d AND c.amount_paise > 0 AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL",
            ("@r", SqlDbType.BigInt, rid), ("@d", SqlDbType.Date, BillingDb.Day))); // R5: the night counts once (a night run is idempotent across folios)
        var again = (await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct)).Value;
        Assert.False(again.Created);
    }

    [Fact]
    public async Task FIX10_a_move_with_a_discount_asks_for_the_NET_amount_and_the_folio_read_names_the_discount_line()
    {
        var rig = NewRig();
        var (rid, fa, _) = await StayWithGuestFolioAsync(rig);
        var night = (await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct)).Value;
        var disc = (await rig.Billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("discount", fa, null, 20_000, "Loyalty", await db.FolioVersionAsync(fa)), Ct)).Value;
        var req = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove, Who.Reception), Move(rid, night.ChargeId, 2, "Brother pays tonight with discount", disc.ChargeId!.Value), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        var charge = await db.LongAsync("SELECT amount_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, night.ChargeId));
        var view = (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId);
        Assert.Equal(charge - 20_000, view.AmountPaise);
        Assert.Equal([disc.ChargeId!.Value], view.AlsoChargeIds!);
        Assert.Equal("B", view.ToFolioLetter);
        Assert.Null(view.CompChoice);
    }

    [Fact]
    public async Task SF2B_MOVE_refusals_same_folio_reversed_short_reason_unknown_folio_departed_and_single_folio()
    {
        var rig = NewRig();
        var (rid, fa, _) = await StayWithGuestFolioAsync(rig);
        var laundry = await LaundryAsync(rig, fa);
        static async Task<string> Reason(Func<Task> f) { var e = await Assert.ThrowsAsync<HccException>(f); return e.Details!["reason"].GetString()!; }
        Assert.Equal("SF_MOVE_SAME_FOLIO", await Reason(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 1), Ct)));
        Assert.Equal("SF_MOVE_REASON", await Reason(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2, "too short"), Ct)));
        Assert.Equal("SF_FOLIO_UNKNOWN", await Reason(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 4), Ct)));
        var m = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct)).Value.Moves[0];
        Assert.Equal("SF_MOVE_LINE", await Reason(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct))); // reversed (moved) line
        Assert.Equal("SF_MOVE_LINE", await Reason(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, m.ReversalChargeId, 2), Ct))); // a reversal
        // a stay with one folio only
        var (rid2, fa2) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(2));
        var l2 = await LaundryAsync(rig, fa2);
        Assert.Equal("SF_FOLIO_UNKNOWN", await Reason(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid2, l2, 2), Ct)));
        // a departed stay
        var (rid3, fa3) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(2));
        db.Stays[rid3] = (fa3, 300_000);
        await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid3, "guest", null, null, "Brother (fictional)", null, [], null), Ct);
        var l3 = await LaundryAsync(rig, fa3);
        await db.ScalarAsync("UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid3));
        Assert.Equal("SF_MOVE_INVOICED", await Reason(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid3, l3, 2), Ct)));
    }

    [Fact]
    public async Task SF2B_MOVE_reception_alone_cannot_complete_it_a_manager_decides_and_nobody_decides_their_own_request()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        var laundry = await LaundryAsync(rig, fa);
        var before = await db.LongAsync("SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r", ("@r", SqlDbType.BigInt, rid));
        var req = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove, Who.Reception), Move(rid, laundry, 2), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        Assert.Empty(req.Moves);
        Assert.Equal(before, await db.LongAsync("SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r", ("@r", SqlDbType.BigInt, rid)));
        Assert.Equal(("line-move", "Pending"), await ApprovalAsync(req.ApprovalId));
        await Fails(HccErrorCode.INVALID_TRANSITION, () => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove, Who.Reception), Move(rid, laundry, 2), Ct)); // one pending request per charge
        var version = await ApprovalVersionAsync(req.ApprovalId);
        await Fails(HccErrorCode.FORBIDDEN, () => rig.Billing.DecideApprovalAsync(db.As(Who.Reception), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)); // the requester
        await Fails(HccErrorCode.FORBIDDEN, () => rig.Billing.DecideApprovalAsync(db.As(Who.Cashier), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)); // no PERM-APR-001
        var done = (await rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct)).Value;
        Assert.Equal("Executed", done.Status);
        var b = await FiguresAsync(rig, fb);
        Assert.Equal(50_000L, b.Net);
        Assert.Equal(before + 2, await db.LongAsync("SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r", ("@r", SqlDbType.BigInt, rid)));
        var link = await db.LongAsync("SELECT approved_by FROM bill.charge_move WHERE original_charge_id = @o", ("@o", SqlDbType.BigInt, laundry));
        Assert.Equal((long)Who.Manager, link);
        Assert.Equal((long)Who.Reception, await db.LongAsync("SELECT moved_by FROM bill.charge_move WHERE original_charge_id = @o", ("@o", SqlDbType.BigInt, laundry)));
    }

    private async Task<string> ApprovalVersionAsync(long approval) => (await db.Queries.GetFolioAsync(db.As(Who.Owner), (await db.LongAsync("SELECT folio_id FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, approval))))).Approvals.First(a => a.ApprovalId == approval).Version;

    [Fact]
    public async Task SF2B_MOVE_a_move_onto_a_company_folio_over_its_limit_is_refused_no_override()
    {
        var rig = NewRig(limit: 10_000, live: true); // Rs 100 limit, exposure read live in the command transaction
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
        db.Stays[rid] = (fa, 300_000);
        var co = await db.LongAsync("""
            INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
            OUTPUT INSERTED.company_id VALUES (@p, @n, '27AAACD1111A1Z1', 5000000, 1, SYSUTCDATETIME());
            """, ("@p", SqlDbType.Int, db.PropertyId), ("@n", SqlDbType.NVarChar, "Deccan Agro " + Guid.NewGuid().ToString("N")[..6]));
        await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", co, null, null, null, [], null), Ct);
        var laundry = await LaundryAsync(rig, fa);
        var e = await Fails(HccErrorCode.INVALID_TRANSITION, () => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2, "Company pays the laundry"), Ct));
        Assert.Equal("CREDIT_LIMIT", e.Details!["reason"].GetString());
        Assert.Equal(0L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge_move WHERE original_charge_id = @o", ("@o", SqlDbType.BigInt, laundry))); // atomic: nothing was posted
    }

    // ── SFQ-12 ──

    [Fact]
    public async Task SF2B_MOVE_a_deposit_sits_on_the_folio_that_paid_it_is_returned_from_it_and_never_applied_across_folios()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        await LaundryAsync(rig, fb, 40_000); // something to apply the deposit to on B
        await rig.Billing.RecordReceiptAsync(db.As(Who.Cashier), BillingDb.Key(), new RecordReceiptRequest(fb, "deposit", "UPI", 100_000, "UPI-DEP-B", null), Ct);
        Assert.Equal(100_000L, (await db.Queries.GetFolioAsync(db.As(Who.Owner), fb, Ct)).Totals.DepositPaise);
        Assert.Equal(0L, (await db.Queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Totals.DepositPaise);
        // the return is capped by that folio's own deposit; folio A holds none
        await Fails(HccErrorCode.VALIDATION, () => rig.Billing.RecordReceiptAsync(db.As(Who.Cashier), BillingDb.Key(), new RecordReceiptRequest(fb, "deposit-return", "UPI", 100_001, "R", null), Ct));
        await Fails(HccErrorCode.VALIDATION, () => rig.Billing.RecordReceiptAsync(db.As(Who.Cashier), BillingDb.Key(), new RecordReceiptRequest(fa, "deposit-return", "UPI", 1_000, "R", null), Ct));
        // applied only to B's own balance (never to A): A has nothing due and no deposit
        var (till, _) = await db.OpenTillAsync(100_000);
        var flows = new DepositFlowsService(db.Runner, rig.BillingStore, db.Policy, new NoChannel(), db.Clock);
        await Fails(HccErrorCode.INVALID_TRANSITION, () => flows.ApplyDepositAsync(db.As(Who.Cashier), BillingDb.Key(), new ApplyDepositRequest(fa, 1_000, till), Ct));
        var due = (await db.Queries.GetFolioAsync(db.As(Who.Owner), fb, Ct)).Totals.BalancePaise;
        var apply = Math.Min(due, 100_000);
        var res = (await flows.ApplyDepositAsync(db.As(Who.Cashier), BillingDb.Key(), new ApplyDepositRequest(fb, apply, till), Ct)).Value;
        Assert.Equal(fb, res.FolioId);
        Assert.Equal(100_000 - apply, res.DepositHeldPaise);
        // company folio: no cash deposit (DEC-076)
        var co = await db.LongAsync("""
            INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
            OUTPUT INSERTED.company_id VALUES (@p, @n, '27AAACD1111A1Z1', 5000000, 1, SYSUTCDATETIME());
            """, ("@p", SqlDbType.Int, db.PropertyId), ("@n", SqlDbType.NVarChar, "Deccan Agro " + Guid.NewGuid().ToString("N")[..6]));
        var c = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", co, null, null, null, [], null), Ct)).Value;
        var e = await Assert.ThrowsAsync<HccException>(() => rig.Billing.RecordReceiptAsync(db.As(Who.Cashier), BillingDb.Key(), new RecordReceiptRequest(c.FolioId, "deposit", "Cash", 10_000, null, till), Ct));
        Assert.Equal("SF_COMPANY_FOLIO", e.Details!["reason"].GetString());
        await rig.Billing.RecordReceiptAsync(db.As(Who.Cashier), BillingDb.Key(), new RecordReceiptRequest(c.FolioId, "deposit", "Bank transfer", 10_000, "NEFT-1", null), Ct); // a non-cash deposit by the company is allowed
        Assert.Equal(10_000L, (await db.Queries.GetFolioAsync(db.As(Who.Owner), c.FolioId, Ct)).Totals.DepositPaise);
    }

    private sealed class NoChannel : IFolioChannelSource
    {
        public Task<FolioChannel?> ChannelOfFolioAsync(ICommandTransaction tx, long folioId, CancellationToken ct = default) => Task.FromResult<FolioChannel?>(null);
    }

    // ── fix round 1 (audit findings) ──

    private async Task<string> EventSumsAsync(params long[] folios)
    {
        var ids = string.Join(",", folios);
        var rows = new List<string>();
        await using var conn = await new SqlConnectionFactory(db.Options).OpenAsync(Ct);
        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand($@"SELECT JSON_VALUE(payload, '$.kind'), SUM(CAST(JSON_VALUE(payload, '$.amountPaise') AS BIGINT)), SUM(CAST(JSON_VALUE(payload, '$.taxPaise') AS BIGINT))
            FROM plat.outbox WHERE event_type = 'ChargePosted' AND CAST(JSON_VALUE(payload, '$.folioId') AS BIGINT) IN ({ids}) GROUP BY JSON_VALUE(payload, '$.kind') ORDER BY 1", conn);
        await using var rd = await cmd.ExecuteReaderAsync(Ct);
        while (await rd.ReadAsync(Ct)) rows.Add($"{rd.GetString(0)}:{rd.GetInt64(1)}:{rd.GetInt64(2)}");
        return string.Join("|", rows);
    }

    [Fact]
    public async Task SF2B_MOVE_the_ledger_events_of_the_stay_by_kind_are_identical_before_and_after_a_move()
    {
        // The accounting projector books each ChargePosted by its kind (SourceRules.FolioLine: Dr guest ledger, Cr line:<kind>, Cr CGST / SGST), so equal sums of amount and
        // tax per kind over the stay's folios = equal ledger closing balances; charge vouchers carry no party, so the party split changes only at settlement.
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        var night = (await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct)).Value;
        var laundry = await LaundryAsync(rig, fa);
        var before = await EventSumsAsync(fa, fb);
        Assert.Contains("room:", before);
        await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct);
        await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, night.ChargeId, 2, "Brother pays tonight"), Ct);
        Assert.Equal(before, await EventSumsAsync(fa, fb));
    }

    [Fact]
    public async Task SF2B_MOVE_a_line_in_a_locked_accounting_day_or_year_is_refused_one_typed_reason()
    {
        var rigDay = NewRig(lockedDay: BillingDb.Day);
        var (rid, fa, _) = await StayWithGuestFolioAsync(rigDay);
        var laundry = await LaundryAsync(rigDay, fa); // dated the business date BillingDb.Day
        var e = await Assert.ThrowsAsync<HccException>(() => rigDay.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct));
        Assert.Equal("SF_MOVE_LOCKED_PERIOD", e.Details!["reason"].GetString());
        Assert.Equal(0L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge_move WHERE original_charge_id = @o", ("@o", SqlDbType.BigInt, laundry)));
        var rigYear = NewRig(lockedYearDay: BillingDb.Day);
        var (rid2, fa2, _) = await StayWithGuestFolioAsync(rigYear);
        var l2 = await LaundryAsync(rigYear, fa2);
        var e2 = await Assert.ThrowsAsync<HccException>(() => rigYear.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid2, l2, 2), Ct));
        Assert.Equal("SF_MOVE_LOCKED_PERIOD", e2.Details!["reason"].GetString());
        // a day that is not locked moves (a closed but unlocked business day nets to zero there)
        var rigOk = NewRig(lockedDay: BillingDb.Day.AddDays(-5));
        var (rid3, fa3, _) = await StayWithGuestFolioAsync(rigOk);
        var l3 = await LaundryAsync(rigOk, fa3);
        Assert.Equal("Moved", (await rigOk.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid3, l3, 2), Ct)).Value.Status);
    }

    [Fact]
    public async Task SF2B_MOVE_a_discount_rides_only_at_the_same_GST_rate_as_its_charge()
    {
        var rig = NewRig();
        var (rid, fa, _) = await StayWithGuestFolioAsync(rig);
        await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct);
        var laundry = await LaundryAsync(rig, fa); // 18 %
        var disc = (await rig.Billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("discount", fa, null, 20_000, "Loyalty", await db.FolioVersionAsync(fa)), Ct)).Value.ChargeId!.Value; // the room-night rate (5 %)
        var e = await Assert.ThrowsAsync<HccException>(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2, "Laundry with a discount of another rate", disc), Ct));
        Assert.Equal("SF_MOVE_DISCOUNT_RATE", e.Details!["reason"].GetString());
    }

    [Fact]
    public async Task SF2B_MOVE_the_catalogue_link_of_a_charge_goes_to_its_new_line()
    {
        var rig = NewRig();
        var (rid, fa, _) = await StayWithGuestFolioAsync(rig);
        var laundry = await LaundryAsync(rig, fa);
        var item = await db.LongAsync("INSERT bill.extra_item(property_id, code, name, category, gst_category, unit, sort_order, updated_by, updated_utc) OUTPUT INSERTED.extra_item_id VALUES (@p, @c, N'Laundry bag', 'laundry', 'laundry', 'bag', 1, 1, SYSUTCDATETIME());",
            ("@p", SqlDbType.Int, db.PropertyId), ("@c", SqlDbType.VarChar, "LB" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()));
        await db.ScalarAsync("INSERT bill.charge_catalogue(charge_id, extra_item_id, quantity) VALUES (@c, @i, 3);", ("@c", SqlDbType.BigInt, laundry), ("@i", SqlDbType.BigInt, item));
        var m = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct)).Value.Moves[0];
        Assert.Equal(1L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge_catalogue WHERE charge_id = @n AND extra_item_id = @i AND quantity = 3", ("@n", SqlDbType.BigInt, m.NewChargeId), ("@i", SqlDbType.BigInt, item)));
    }

    [Fact]
    public async Task SF2B_MOVE_an_opening_balance_advance_applies_to_folio_A_only()
    {
        var rig = NewRig();
        var (_, _, fb) = await StayWithGuestFolioAsync(rig);
        await LaundryAsync(rig, fb, 40_000);
        var (till, _) = await db.OpenTillAsync(100_000);
        var flows = new DepositFlowsService(db.Runner, rig.BillingStore, db.Policy, new NoChannel(), db.Clock, null, rig.Store);
        var e = await Assert.ThrowsAsync<HccException>(() => flows.ApplyDepositAsync(db.As(Who.Owner), BillingDb.Key(), new ApplyDepositRequest(fb, 1_000, till, null, "opening"), Ct));
        Assert.Equal(HccErrorCode.VALIDATION, e.Code);
        Assert.Equal("SF_FOLIO_UNKNOWN", e.Details!["reason"].GetString());
        Assert.Contains("folio A", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SF2B_MOVE_a_charge_cannot_leave_its_discount_behind_unless_another_charge_at_the_rate_stays()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        var night = (await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, BillingDb.Day), Ct)).Value;
        await LaundryAsync(rig, fa); // 18 %: does not cover a 5 % discount
        var disc = (await rig.Billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("discount", fa, null, 20_000, "Loyalty", await db.FolioVersionAsync(fa)), Ct)).Value.ChargeId!.Value;
        var e = await Assert.ThrowsAsync<HccException>(() => rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, night.ChargeId, 2, "Brother pays the night"), Ct));
        Assert.Equal("SF_MOVE_LEAVES_DISCOUNT", e.Details!["reason"].GetString());
        Assert.Equal(HccErrorCode.INVALID_TRANSITION, e.Code);
        Assert.StartsWith("This charge has a discount on the same folio. Move the discount with it (name it)", e.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge_move WHERE original_charge_id = @o", ("@o", SqlDbType.BigInt, night.ChargeId)));
        // another live charge at the discount's rate (food, 5 %) stays and the net stays above zero: the night moves alone
        await rig.Billing.PostChargeAsync(db.As(Who.Reception), BillingDb.Key(), new PostChargeRequest(fa, "Room service food", 120_000, "food", null, ExplicitFolio: true), Ct);
        Assert.Equal("Moved", (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, night.ChargeId, 2, "Brother pays the night"), Ct)).Value.Status);
        Assert.True((await FiguresAsync(rig, fa)).Net >= 0);
        // and with the discount named, the night moves with it (a fresh stay)
        var (rid2, fa2, fb2) = await StayWithGuestFolioAsync(rig);
        var n2 = (await rig.Billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid2, BillingDb.Day), Ct)).Value;
        var d2 = (await rig.Billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("discount", fa2, null, 20_000, "Loyalty", await db.FolioVersionAsync(fa2)), Ct)).Value.ChargeId!.Value;
        Assert.Equal(2, (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid2, n2.ChargeId, 2, "Brother pays the night with discount", d2), Ct)).Value.Moves.Count);
        Assert.True((await FiguresAsync(rig, fb2)).Net > 0 && (await FiguresAsync(rig, fa2)).Net == 0);
        _ = (fb, disc);
    }

    [Fact]
    public async Task SF2B_MOVE_a_charge_moved_and_moved_back_shows_the_right_note_by_role_and_a_pending_move_names_its_target_folio()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        var laundry = await LaundryAsync(rig, fa);
        var m1 = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct)).Value.Moves[0];
        var m2 = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, m1.NewChargeId, 1, "Moved back after a mistake"), Ct)).Value.Moves[0];
        var queries = new BillingQueries(rig.BillingStore, db.Policy, db.Clock);
        var b = await queries.GetFolioAsync(db.As(Who.Owner), fb, Ct);
        // the line on B is the NEW line of move 1 and the ORIGINAL of move 2: moved away, but it keeps its link back (movedFrom)
        var mid = b.Lines.Single(l => l.ChargeId == m1.NewChargeId);
        Assert.StartsWith("Moved to folio A", mid.MoveNote, StringComparison.Ordinal);
        Assert.Equal(laundry, mid.MovedFromChargeId);
        Assert.Null(mid.MovedToChargeId);
        var rev2 = b.Lines.Single(l => l.ChargeId == m2.ReversalChargeId);
        Assert.Equal(m2.NewChargeId, rev2.MovedToChargeId);
        Assert.StartsWith("Reversal of the move to folio A", rev2.MoveNote, StringComparison.Ordinal);
        var a = await queries.GetFolioAsync(db.As(Who.Owner), fa, Ct);
        var back = a.Lines.Single(l => l.ChargeId == m2.NewChargeId);
        Assert.Equal(m1.NewChargeId, back.MovedFromChargeId);
        Assert.StartsWith("Moved from folio B", back.MoveNote, StringComparison.Ordinal);
        Assert.StartsWith("Moved to folio B", a.Lines.Single(l => l.ChargeId == laundry).MoveNote, StringComparison.Ordinal);
        // a pending move names its target folio on the approval view (the sync carries it as meta.toFolio)
        var l2 = await LaundryAsync(rig, fa);
        var req = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove, Who.Reception), Move(rid, l2, 2), Ct)).Value;
        var pend = (await queries.GetFolioAsync(db.As(Who.Owner), fa, Ct)).Approvals.Single(x => x.ApprovalId == req.ApprovalId);
        Assert.Equal("line-move", pend.Action);
        Assert.Equal("B", pend.ToFolioLetter);
    }

    [Fact]
    public async Task SF2B_MOVE_the_folio_read_carries_the_move_links_and_the_approver_note()
    {
        var rig = NewRig();
        var (rid, fa, fb) = await StayWithGuestFolioAsync(rig);
        var laundry = await LaundryAsync(rig, fa);
        var m = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), Move(rid, laundry, 2), Ct)).Value.Moves[0];
        var queries = new BillingQueries(rig.BillingStore, db.Policy, db.Clock);
        var a = await queries.GetFolioAsync(db.As(Who.Owner), fa, Ct);
        var rev = a.Lines.Single(l => l.ChargeId == m.ReversalChargeId);
        Assert.Equal(m.NewChargeId, rev.MovedToChargeId);
        Assert.StartsWith("Reversal of the move to folio B", rev.MoveNote, StringComparison.Ordinal);
        Assert.Equal(Who.Manager, rev.MoveApprovedBy);
        Assert.StartsWith("Moved to folio B", a.Lines.Single(l => l.ChargeId == laundry).MoveNote, StringComparison.Ordinal);
        var b = await queries.GetFolioAsync(db.As(Who.Owner), fb, Ct);
        var nw = b.Lines.Single(l => l.ChargeId == m.NewChargeId);
        Assert.Equal(laundry, nw.MovedFromChargeId);
        Assert.StartsWith("Moved from folio A", nw.MoveNote, StringComparison.Ordinal);
    }
}

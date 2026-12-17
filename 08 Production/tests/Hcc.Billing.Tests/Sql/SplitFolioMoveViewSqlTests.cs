using System.Data;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Application.Invoices;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Tax;
using static Hcc.Billing.Tests.Harness.Assertions;

namespace Hcc.Billing.Tests.Sql;

/// <summary>
/// [SF3-A1] The tests the SF2B audits asked for (inventory section 3 note 2) and the words of a moved charge on a printed invoice.
/// (1) The invoice text: the original reads "Moved to folio B (approved by X)", the new line "Moved from folio A (...)", the move's reversal already says it in its own label.
/// (2) <c>DecideApproval</c> plans the move again at the approval: the stay departs, or the company limit is crossed, between the request and the approval; the approval is refused with the
/// rule's own reason, stays pending, and nothing is posted.
/// (3) Two companies on one stay, two moves in opposite directions at the same time (lock order stay, then folio, then approval): both finish, nobody is a deadlock victim, and the
/// totals of the stay do not change.
/// </summary>
[Trait("Category", "Sql")]
public class SplitFolioMoveViewSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Exposure of a company folio read live inside the command transaction (net + tax of its lines), as the move tests of SF2B do.</summary>
    private sealed class LiveGuard(long limit) : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Deccan Agro Ltd (fictional)", null, null, null, null, null, new Dictionary<string, long>(), limit, "v", true));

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

    private sealed record Rig(SqlSplitFolioStore Store, SplitFolioService Folios, FolioChargeMoveService Mover, BillingService Billing);

    private Rig NewRig(long limit = 900_000_000)
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var store = new SqlSplitFolioStore(cf, billingStore, new LiveGuard(limit));
        var mover = new FolioChargeMoveService(db.Runner, db.Policy, store, billingStore, db.Clock, gst);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, lf: new LfApprovalDecisions([mover]), split: store);
        return new Rig(store, new SplitFolioService(db.Runner, db.Policy, store, db.Clock), mover, billing);
    }

    private CommandContext Ctx(string op, int who = Who.Manager) => new(db.PropertyId, who, op, BillingDb.Key());

    private async Task<long> CompanyAsync(string name) => await db.LongAsync("""
        INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
        OUTPUT INSERTED.company_id VALUES (@p, @n, '27AAACD1111A1Z1', 900000000, 1, SYSUTCDATETIME());
        """, ("@p", SqlDbType.Int, db.PropertyId), ("@n", SqlDbType.NVarChar, name + " " + Guid.NewGuid().ToString("N")[..6]));

    private async Task<long> ChargeAsync(Rig rig, long folio, string label, long amount, string category) =>
        (await rig.Billing.PostChargeAsync(db.As(Who.Reception), BillingDb.Key(), new PostChargeRequest(folio, label, amount, category, null, ExplicitFolio: true), Ct)).Value.ChargeId;

    private async Task<string> ApprovalVersionAsync(long approval) =>
        (await db.Queries.GetFolioAsync(db.As(Who.Owner), await db.LongAsync("SELECT folio_id FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, approval)))).Approvals.First(a => a.ApprovalId == approval).Version;

    private Task<long> MovesAsync(long original) => db.LongAsync("SELECT COUNT(*) FROM bill.charge_move WHERE original_charge_id = @o", ("@o", SqlDbType.BigInt, original));

    // ── (1) the words on the invoice ──

    [Fact]
    public void SF3_MOVEVIEW_invoice_text_of_a_moved_pair_is_the_folio_print_format_on_all_three_lines()
    {
        // the same literal strings as DocumentBuilders.Folio (Label + " (" + MoveNote + ")") and the prototype's folio print (tests/stream-sf3-moveview.mjs)
        IReadOnlyList<ChargeMoveLink> moves = [new ChargeMoveLink(10, 11, 12, "A", "B", 2, "Sagar")];
        Assert.Equal(" (Moved to folio B · approved by Sagar)", FolioInvoiceSource.MoveText(moves, 10));                      // the original on A
        Assert.Equal(" (Reversal of the move to folio B · approved by Sagar)", FolioInvoiceSource.MoveText(moves, 11));      // its reversal (label "Moved to folio B · Laundry" + this)
        Assert.Equal(" (Moved from folio A · approved by Sagar)", FolioInvoiceSource.MoveText(moves, 12));                   // the new line on B
        Assert.Equal("", FolioInvoiceSource.MoveText(moves, 99));                                                             // a line that never moved
        IReadOnlyList<ChargeMoveLink> noName = [new ChargeMoveLink(10, 11, 12, "A", "B", 2, null)];
        Assert.Equal(" (Moved to folio B)", FolioInvoiceSource.MoveText(noName, 10)); // no approver name known: the words alone
        Assert.Equal(" (Reversal of the move to folio B)", FolioInvoiceSource.MoveText(noName, 11));
        Assert.Equal("", FolioInvoiceSource.MoveText([], 10));
    }

    // ── (2) the approval plans the move again ──

    [Fact]
    public async Task SF3_MOVEVIEW_a_move_requested_while_in_house_is_refused_at_the_approval_when_the_stay_has_departed_and_stays_pending()
    {
        var rig = NewRig();
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
        db.Stays[rid] = (fa, 300_000);
        await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "guest", null, null, "Brother (fictional)", null, [], "Brother pays what is moved"), Ct);
        var laundry = await ChargeAsync(rig, fa, "Laundry", 50_000, "laundry");
        var req = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove, Who.Reception), new MoveFolioChargeRequest(rid, laundry, 2, "Brother pays his laundry"), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        var version = await ApprovalVersionAsync(req.ApprovalId);

        await db.ScalarAsync("UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)); // between the request and the approval

        var e = await Fails(HccErrorCode.INVALID_TRANSITION, () => rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct));
        Assert.Equal("SF_MOVE_INVOICED", e.Details!["reason"].GetString());
        Assert.Equal(0L, await MovesAsync(laundry));                                                            // nothing was posted
        Assert.Equal("Pending", (string)(await db.ScalarAsync("SELECT status FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, req.ApprovalId)))!); // still pending
        Assert.Equal(0L, await db.LongAsync("SELECT COUNT(*) FROM bill.charge WHERE folio_id = @f AND reverses_charge_id IS NOT NULL", ("@f", SqlDbType.BigInt, fa))); // no reversal row
    }

    [Fact]
    public async Task SF3_MOVEVIEW_a_move_to_a_company_folio_is_refused_at_the_approval_when_the_limit_was_crossed_in_between_no_override()
    {
        var rig = NewRig(limit: 100_000); // Rs 1,000.00; one Rs 590.00 laundry fits, two do not
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
        db.Stays[rid] = (fa, 300_000);
        var fb = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", await CompanyAsync("Deccan Agro"), null, null, null, [], null), Ct)).Value.FolioId;
        var laundry = await ChargeAsync(rig, fa, "Laundry", 50_000, "laundry");
        var req = (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove, Who.Reception), new MoveFolioChargeRequest(rid, laundry, 2, "Company pays the laundry"), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status); // 59,000 <= 100,000: fits when asked
        var version = await ApprovalVersionAsync(req.ApprovalId);

        await ChargeAsync(rig, fb, "Laundry (company)", 50_000, "laundry"); // another Rs 590.00 lands on the company folio: 59,000 + 59,000 > 100,000

        var e = await Fails(HccErrorCode.INVALID_TRANSITION, () => rig.Billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct));
        Assert.Equal("CREDIT_LIMIT", e.Details!["reason"].GetString());
        Assert.Equal(0L, await MovesAsync(laundry));
        Assert.Equal("Pending", (string)(await db.ScalarAsync("SELECT status FROM bill.approval WHERE approval_id = @a", ("@a", SqlDbType.BigInt, req.ApprovalId)))!);
    }

    // ── (3) two companies, two moves in opposite directions ──

    private async Task<(Rig Rig, long Rid, long Fb, long Fc, long OnB, long OnC, int SeqB, int SeqC)> TwoCompaniesAsync()
    {
        var rig = NewRig();
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
        db.Stays[rid] = (fa, 300_000);
        var fb = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", await CompanyAsync("Deccan Agro"), null, null, null, [], null), Ct)).Value.FolioId;
        var fc = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", await CompanyAsync("Marathwada Steel"), null, null, null, [], null), Ct)).Value.FolioId;
        var onB = await ChargeAsync(rig, fb, "Laundry B", 50_000, "laundry");
        var onC = await ChargeAsync(rig, fc, "Laundry C", 70_000, "laundry");
        var seqB = (int)await db.LongAsync("SELECT folio_seq FROM bill.folio WHERE folio_id = @f", ("@f", SqlDbType.BigInt, fb));
        var seqC = (int)await db.LongAsync("SELECT folio_seq FROM bill.folio WHERE folio_id = @f", ("@f", SqlDbType.BigInt, fc));
        return (rig, rid, fb, fc, onB, onC, seqB, seqC);
    }

    private Task<long> StayTotalAsync(long rid) => db.LongAsync("SELECT COALESCE(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r", ("@r", SqlDbType.BigInt, rid));

    /// <summary>Every charge_move row of the stay joins all three charges (original, reversal, new line) and the new line sits on the move's target folio.</summary>
    private Task<long> WholeMovesAsync(long rid) => db.LongAsync("""
        SELECT COUNT(*) FROM bill.charge_move m
          JOIN bill.charge o ON o.charge_id = m.original_charge_id
          JOIN bill.charge r ON r.charge_id = m.reversal_charge_id AND r.reverses_charge_id = o.charge_id
          JOIN bill.charge n ON n.charge_id = m.new_charge_id AND n.folio_id = m.to_folio_id
         WHERE m.reservation_id = @r;
        """, ("@r", SqlDbType.BigInt, rid));

    [Fact]
    public async Task SF3_MOVEVIEW_two_company_moves_in_opposite_directions_at_once_are_serialised_by_the_stay_lock_both_finish_and_keep_the_totals()
    {
        // The stay lock (taken first by every move and approval: stay, then folio, then approval) is what serialises two moves of one stay; a folio-order deadlock cannot arise.
        for (var round = 0; round < 4; round++)
        {
            var (rig, rid, _, _, onB, onC, seqB, seqC) = await TwoCompaniesAsync();
            var total = await StayTotalAsync(rid);
            var gate = new TaskCompletionSource();
            async Task<string> MoveAsync(long charge, int toSeq)
            {
                await gate.Task;
                return (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), new MoveFolioChargeRequest(rid, charge, toSeq, "Companies swap their laundry"), Ct)).Value.Status; // a refusal or a deadlock victim throws and fails the test
            }

            var t1 = Task.Run(() => MoveAsync(onB, seqC), Ct);
            var t2 = Task.Run(() => MoveAsync(onC, seqB), Ct);
            gate.SetResult();
            var results = await Task.WhenAll(t1, t2);

            Assert.Equal(["Moved", "Moved"], results); // two independent, legal moves: after serialising, both complete
            Assert.Equal(total, await StayTotalAsync(rid));
            Assert.Equal(2L, await WholeMovesAsync(rid)); // both rows join original, reversal and new line, the new line on the target folio
        }
    }

    [Fact]
    public async Task SF3_MOVEVIEW_a_move_waits_while_another_transaction_holds_the_stay_lock_and_then_completes()
    {
        var (rig, rid, _, _, onB, _, _, seqC) = await TwoCompaniesAsync();
        await using var holder = new Microsoft.Data.SqlClient.SqlConnection(db.Options.ConnectionString);
        await holder.OpenAsync(Ct);
        await using var tx = (Microsoft.Data.SqlClient.SqlTransaction)await holder.BeginTransactionAsync(Ct);
        await using (var hold = holder.CreateCommand())
        {
            hold.Transaction = tx;
            hold.CommandText = "SELECT COUNT(*) FROM bill.folio WITH (UPDLOCK, HOLDLOCK) WHERE reservation_id = @r;"; // what LockStayAsync takes
            hold.Parameters.Add("@r", SqlDbType.BigInt).Value = rid;
            await hold.ExecuteScalarAsync(Ct);
        }

        var move = Task.Run(async () => (await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), new MoveFolioChargeRequest(rid, onB, seqC, "Waits for the stay lock"), Ct)).Value.Status, Ct);
        Assert.NotSame(move, await Task.WhenAny(move, Task.Delay(TimeSpan.FromSeconds(2), Ct))); // the move must wait while the stay lock is held elsewhere // 2 s of waiting: the command timeout is 30 s
        await tx.CommitAsync(Ct);
        Assert.Equal("Moved", await move.WaitAsync(TimeSpan.FromSeconds(25), Ct));
        Assert.Equal(1L, await WholeMovesAsync(rid));
    }
}

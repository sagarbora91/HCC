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
    public void SF3_MOVEVIEW_invoice_text_of_a_moved_pair_original_says_to_new_line_says_from_the_reversal_adds_nothing()
    {
        IReadOnlyList<ChargeMoveLink> moves = [new ChargeMoveLink(10, 11, 12, "A", "B", 2, "Manager (fictional)")];
        Assert.Equal(" · Moved to folio B (approved by Manager (fictional))", FolioInvoiceSource.MoveText(moves, 10)); // the original on A
        Assert.Equal("", FolioInvoiceSource.MoveText(moves, 11));                                                          // its reversal: the label "Moved to folio B · …" says it
        Assert.Equal(" · Moved from folio A (approved by Manager (fictional))", FolioInvoiceSource.MoveText(moves, 12)); // the new line on B
        Assert.Equal("", FolioInvoiceSource.MoveText(moves, 99));                                                          // a line that never moved
        IReadOnlyList<ChargeMoveLink> noName = [new ChargeMoveLink(10, 11, 12, "A", "B", 2, null)];
        Assert.Equal(" · Moved to folio B", FolioInvoiceSource.MoveText(noName, 10)); // no approver name known: the words alone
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

    [Fact]
    public async Task SF3_MOVEVIEW_two_company_folios_two_moves_in_opposite_directions_at_once_finish_without_a_deadlock_and_keep_the_totals()
    {
        for (var round = 0; round < 4; round++)
        {
            var rig = NewRig();
            var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
            db.Stays[rid] = (fa, 300_000);
            var fb = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", await CompanyAsync("Deccan Agro"), null, null, null, [], null), Ct)).Value.FolioId;
            var fc = (await rig.Folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", await CompanyAsync("Marathwada Steel"), null, null, null, [], null), Ct)).Value.FolioId;
            var onB = await ChargeAsync(rig, fb, "Laundry B", 50_000, "laundry");
            var onC = await ChargeAsync(rig, fc, "Laundry C", 70_000, "laundry");
            var total = await db.LongAsync("SELECT COALESCE(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r", ("@r", SqlDbType.BigInt, rid));
            var seqB = (int)await db.LongAsync("SELECT folio_seq FROM bill.folio WHERE folio_id = @f", ("@f", SqlDbType.BigInt, fb));
            var seqC = (int)await db.LongAsync("SELECT folio_seq FROM bill.folio WHERE folio_id = @f", ("@f", SqlDbType.BigInt, fc));

            var gate = new TaskCompletionSource();
            async Task<string> MoveAsync(long charge, int toSeq)
            {
                await gate.Task;
                try
                {
                    var r = await rig.Mover.MoveAsync(Ctx(FolioChargeMoveService.OpMove), new MoveFolioChargeRequest(rid, charge, toSeq, "Companies swap their laundry"), Ct);
                    return r.Value.Status;
                }
                catch (HccException) { return "Refused"; } // a typed refusal is allowed; a deadlock victim (SqlException 1205) is not and fails the test
            }

            var t1 = Task.Run(() => MoveAsync(onB, seqC), Ct);
            var t2 = Task.Run(() => MoveAsync(onC, seqB), Ct);
            gate.SetResult();
            var results = await Task.WhenAll(t1, t2);

            Assert.All(results, r => Assert.True(r is "Moved" or "Refused", r));
            Assert.Contains("Moved", results); // the stay lock serialises them: at least the first one completes
            Assert.Equal(total, await db.LongAsync("SELECT COALESCE(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = @r", ("@r", SqlDbType.BigInt, rid)) );
            // every charge_move row is whole: original, reversal and new line exist and the new line sits on the target folio
            Assert.Equal(0L, await db.LongAsync("""
                SELECT COUNT(*) FROM bill.charge_move m JOIN bill.charge n ON n.charge_id = m.new_charge_id
                 WHERE m.reservation_id = @r AND n.folio_id <> m.to_folio_id;
                """, ("@r", SqlDbType.BigInt, rid)));
        }
    }
}

using System.Data;
using Hcc.Accounting.Tests.Harness;
using Hcc.Application.Accounting;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Contracts.Billing;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Infrastructure.SqlServer.Access;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Tax;

namespace Hcc.Accounting.Tests.Sql;

/// <summary>
/// [SF3-A1] SFQ-5 ledger proof (earlier gap: SF2B proved a move at event level only). The golden stay (3 nights at Rs 3,000 on the company folio B, laundry Rs 500 at 18 % and
/// food Rs 1,200 at 5 % on the guest folio A; unsplit control Rs 11,300) is posted through the real services, projected to vouchers and read as the six-column trial balance; then the
/// laundry moves A to B (Manager) and the vouchers are projected again. A move changes only which folio holds the line: revenue, CGST, SGST and the receivable control are equal
/// before and after, every voucher balances, and the folio totals follow the golden (A 1,260.00, B 10,040.00, sum 11,300.00).
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3MoveTrialBalanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly First = AccountingDb.Day.AddDays(-1); // 23 Oct, three nights to 26 Oct

    private sealed class RoomyGuard : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Deccan Agro Ltd (fictional)", null, null, null, null, null, new Dictionary<string, long>(), 900_000_000, "v", true));

        public Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyExposure(Paise.Zero, Paise.Zero, Paise.Zero, []));
    }

    private sealed record Stay(long FolioA, long FolioB, long ReservationId, long Laundry, FolioChargeMoveService Mover, AccountingReportQueries Reports);

    private static async Task<Stay> GoldenStayAsync(AccountingDb db)
    {
        var fa = await db.NewFolioAsync(ratePaise: 300_000);
        var rid = await db.LongAsync("SELECT reservation_id FROM bill.folio WHERE folio_id = @f;", ("@f", SqlDbType.BigInt, fa));
        var cf = db.Platform.Connections;
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var policy = new SqlAccessPolicy(cf, db.Clock, [new SqlShiftScopeResolver(cf)]);
        var guard = new RoomyGuard();
        var split = new SqlSplitFolioStore(cf, billingStore, guard);
        var mover = new FolioChargeMoveService(db.Platform.Commands, policy, split, billingStore, db.Clock, gst);
        var billing = new BillingService(db.Platform.Commands, billingStore, policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, lf: new LfApprovalDecisions([mover]), split: split, credit: guard);
        var co = await db.LongAsync("""
            INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
            OUTPUT INSERTED.company_id VALUES (@p, N'Deccan Agro Ltd (fictional)', '27AAPFU0939F1ZV', 900000000, 1, SYSUTCDATETIME());
            """, ("@p", SqlDbType.Int, db.PropertyId));
        var folios = new SplitFolioService(db.Platform.Commands, policy, split, db.Clock);
        var fb = (await folios.OpenAsync(new CommandContext(db.PropertyId, db.Users["MGR"], SplitFolioService.OpOpen, AccountingDb.Key()),
            new OpenFolioRequest(rid, "company", co, null, null, null, ["room"], "Company pays the room"), Ct)).Value.FolioId;
        for (var i = 0; i < 3; i++)
        {
            await db.SetBusinessDateAsync(First.AddDays(i));
            await billing.PostRoomNightAsync(db.As("OWN"), AccountingDb.Key(), new PostRoomNightRequest(fa, First.AddDays(i)), Ct);
        }

        var laundry = (await billing.PostChargeAsync(db.As("OWN"), AccountingDb.Key(), new PostChargeRequest(fa, "Laundry", 50_000, "laundry", null, ExplicitFolio: true), Ct)).Value.ChargeId;
        await billing.PostChargeAsync(db.As("OWN"), AccountingDb.Key(), new PostChargeRequest(fa, "Room service food", 120_000, "food", null, ExplicitFolio: true), Ct);
        await db.ProjectAsync();
        return new Stay(fa, fb, rid, laundry, mover, new AccountingReportQueries(db.Store, policy));
    }

    private static async Task<(long Net, long Tax)> FolioAsync(AccountingDb db, long folio) =>
        (await db.LongAsync("SELECT COALESCE(SUM(amount_paise), 0) FROM bill.charge WHERE folio_id = @f;", ("@f", SqlDbType.BigInt, folio)),
         await db.LongAsync("SELECT COALESCE(SUM(tax_paise), 0) FROM bill.charge WHERE folio_id = @f;", ("@f", SqlDbType.BigInt, folio)));

    private static async Task<(List<(string Account, long Debit, long Credit)> Rows, bool Balanced, bool AllVouchersBalanced)> ReadAsync(AccountingDb db, Stay s, bool detail)
    {
        var tb = await s.Reports.TrialBalanceAsync(db.As("ACC"), First, First.AddDays(2), detail, Ct);
        var all = true;
        for (var i = 0; i < 3; i++)
        {
            var day = await db.Queries.DayAsync(db.As("ACC"), First.AddDays(i), Ct);
            all &= day.Balanced && day.Vouchers.All(v => v.Balanced);
        }

        return ([.. tb.Rows.Select(r => (r.Account, r.DebitPaise, r.CreditPaise))], tb.Balanced, all);
    }

    [Fact]
    public async Task SF3_MOVEVIEW_moving_the_laundry_A_to_B_leaves_revenue_CGST_SGST_and_the_receivable_control_equal_in_the_trial_balance()
    {
        await using var db = new AccountingDb();
        await db.InitializeAsync();
        var s = await GoldenStayAsync(db);

        // before the move: A net 1,700.00 + tax 150.00, B net 9,000.00 + tax 450.00, sum 11,300.00
        Assert.Equal((170_000L, 15_000L), await FolioAsync(db, s.FolioA));
        Assert.Equal((900_000L, 45_000L), await FolioAsync(db, s.FolioB));
        var before = await ReadAsync(db, s, detail: false);
        Assert.True(before.Balanced && before.AllVouchersBalanced);
        Assert.Contains(before.Rows, r => r.Account == "1100" && r.Debit == 1_130_000L); // the receivable control: the unsplit control, 11,300.00

        var moved = (await s.Mover.MoveAsync(new CommandContext(db.PropertyId, db.Users["MGR"], FolioChargeMoveService.OpMove, AccountingDb.Key()),
            new MoveFolioChargeRequest(s.ReservationId, s.Laundry, 2, "Company pays the laundry"), Ct)).Value;
        Assert.Equal("Moved", moved.Status);
        await db.ProjectAsync();

        // the golden after the move: A net 1,200.00 + tax 60.00 = 1,260.00; B net 9,500.00 + tax 540.00 = 10,040.00; sum 11,300.00 unchanged
        // (the original and its reversal stay on A and net to zero, so live figures are read from the lines that are not part of the moved pair)
        var live = async (long folio) => await db.LongAsync("""
            SELECT COALESCE(SUM(c.amount_paise + c.tax_paise), 0) FROM bill.charge c WHERE c.folio_id = @f;
            """, ("@f", SqlDbType.BigInt, folio));
        Assert.Equal(126_000L, await live(s.FolioA));
        Assert.Equal(1_004_000L, await live(s.FolioB));
        var newLine = moved.Moves.Single().NewChargeId;
        Assert.Equal((50_000L, 1800, 9_000L), (await db.LongAsync("SELECT amount_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, newLine)),
            (int)await db.LongAsync("SELECT tax_bps FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, newLine)),
            await db.LongAsync("SELECT tax_paise FROM bill.charge WHERE charge_id = @c", ("@c", SqlDbType.BigInt, newLine)))); // the laundry keeps 18 % on B

        var after = await ReadAsync(db, s, detail: false);
        Assert.True(after.Balanced && after.AllVouchersBalanced);
        // the move is a reversal (Dr) plus an identical line (Cr): the period movement of an account grows by the pair, its closing balance does not
        static List<(string Account, long Net)> Net(List<(string Account, long Debit, long Credit)> rows) => [.. rows.Select(r => (r.Account, r.Debit - r.Credit))];
        Assert.Equal(Net(before.Rows), Net(after.Rows)); // revenue, CGST, SGST and receivable control, to the paisa
        Assert.Contains(Net(after.Rows), r => r.Account == "1100" && r.Net == 1_130_000L);
        Assert.Contains(Net(after.Rows), r => r.Account == "4100" && r.Net == -170_000L ); // the laundry and the food stay in their revenue ledger, the nights in 4000
        Assert.Contains(Net(after.Rows), r => r.Account == "2110" && r.Net == -30_000L);
        Assert.Contains(Net(after.Rows), r => r.Account == "2120" && r.Net == -30_000L);
        // the move reached the books: the period movement of each account grew by exactly the pair (reversal one side, identical line the other), so net-equal + gross-grew = "posted, and nets to nil"
        // (a charge voucher carries no party, so the receivable's party split is not visible here: see the DONE file, DEC-306 note)
        long Gross(List<(string Account, long Debit, long Credit)> rows, string account, bool debit) => rows.Where(r => r.Account == account).Sum(r => debit ? r.Debit : r.Credit);
        foreach (var (account, pair) in new[] { ("1100", 59_000L), ("4100", 50_000L), ("2110", 4_500L), ("2120", 4_500L) })
        {
            Assert.Equal(pair, Gross(after.Rows, account, debit: true) - Gross(before.Rows, account, debit: true));
            Assert.Equal(pair, Gross(after.Rows, account, debit: false) - Gross(before.Rows, account, debit: false));
        }
    }
}

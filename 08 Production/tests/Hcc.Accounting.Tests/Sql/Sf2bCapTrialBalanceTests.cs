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
/// [SF2B-FU] cap audit finding 3 (earlier gap: asserted at event level only): a 3-night stay at Rs 3,000 whose company folio B pays up to Rs 2,000 a night is posted through the real
/// services (OpenFolio with the cap, PostRoomNight), projected to vouchers and read back as the six-column trial balance, next to the same 3 nights uncapped on its own database.
/// A capped night is TWO vouchers (one per line, each balanced); revenue, CGST, SGST and the receivable control equal the control to the paisa. A charge voucher posts to the guest ledger
/// 1100 whatever the folio's payer (the payer party appears on the settlement voucher), so the split is asserted on bill.charge per folio: B = 3 x (2,000 + 5 %), A = 3 x (1,000 + 5 %).
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf2bCapTrialBalanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly First = AccountingDb.Day.AddDays(-1); // arrival of AccountingDb.NewFolioAsync: 23 Oct, three nights to 26 Oct

    private sealed class RoomyGuard : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, "Cap Co", null, null, null, null, null, new Dictionary<string, long>(), 900_000_000, "v", true));

        public Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyExposure(Paise.Zero, Paise.Zero, Paise.Zero, []));
    }

    private sealed record Built(long FolioA, long? FolioB, long ReservationId, BillingService Billing);

    /// <summary>Opens (when `cap` is given) the company folio through SplitFolioService, posts the three nights through BillingService (split-aware), projects every event.</summary>
    private static async Task<Built> StayAsync(AccountingDb db, long? cap)
    {
        var fa = await db.NewFolioAsync(ratePaise: 300_000);
        var rid = await db.LongAsync("SELECT reservation_id FROM bill.folio WHERE folio_id = @f;", ("@f", SqlDbType.BigInt, fa));
        var cf = db.Platform.Connections;
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var policy = new SqlAccessPolicy(cf, db.Clock, [new SqlShiftScopeResolver(cf)]);
        var guard = new RoomyGuard();
        var split = new SqlSplitFolioStore(cf, billingStore, guard);
        var billing = new BillingService(db.Platform.Commands, billingStore, policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, split: split, credit: guard);
        long? fb = null;
        if (cap is not null)
        {
            var co = await db.LongAsync("""
                INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
                OUTPUT INSERTED.company_id VALUES (@p, N'Deccan Agro Ltd (fictional)', '27AAPFU0939F1ZV', 900000000, 1, SYSUTCDATETIME());
                """, ("@p", SqlDbType.Int, db.PropertyId));
            var folios = new SplitFolioService(db.Platform.Commands, policy, split, db.Clock);
            fb = (await folios.OpenAsync(new CommandContext(db.PropertyId, db.Users["MGR"], SplitFolioService.OpOpen, AccountingDb.Key()),
                new OpenFolioRequest(rid, "company", co, null, null, null, ["room"], "Company pays the room", cap), Ct)).Value.FolioId;
        }

        for (var i = 0; i < 3; i++)
        {
            await db.SetBusinessDateAsync(First.AddDays(i)); // a night posts on its own business date only
            await billing.PostRoomNightAsync(db.As("OWN"), AccountingDb.Key(), new PostRoomNightRequest(fa, First.AddDays(i)), Ct);
        }

        await db.ProjectAsync();
        return new Built(fa, fb, rid, billing);
    }

    private static async Task<(List<(string, long, long)> Rows, bool Balanced, int[] VouchersPerDay, bool AllBalanced)> ReadAsync(AccountingDb db)
    {
        var policy = new SqlAccessPolicy(db.Platform.Connections, db.Clock, [new SqlShiftScopeResolver(db.Platform.Connections)]);
        var reports = new AccountingReportQueries(db.Store, policy);
        var tb = await reports.TrialBalanceAsync(db.As("ACC"), First, First.AddDays(2), detail: false, Ct);
        var perDay = new List<int>();
        var all = true;
        for (var i = 0; i < 3; i++)
        {
            var day = await db.Queries.DayAsync(db.As("ACC"), First.AddDays(i), Ct);
            perDay.Add(day.VoucherCount);
            all &= day.Balanced && day.Vouchers.All(v => v.Balanced);
        }

        return ([.. tb.Rows.Select(r => (r.Account, r.DebitPaise, r.CreditPaise))], tb.Balanced, [.. perDay], all);
    }

    [Fact]
    public async Task SF2B_CAP_three_night_capped_stay_trial_balance_equals_the_uncapped_control()
    {
        var capped = new AccountingDb();
        var control = new AccountingDb();
        await capped.InitializeAsync();
        try
        {
            await control.InitializeAsync();
            try
            {
                var c = await StayAsync(capped, 200_000);
                var u = await StayAsync(control, null);
                var cap = await ReadAsync(capped);
                var ctl = await ReadAsync(control);

                // every voucher balances; a capped night is two vouchers (the cap line and the rest line), an uncapped night one
                Assert.True(cap.AllBalanced && ctl.AllBalanced);
                Assert.True(cap.Balanced && ctl.Balanced);
                Assert.Equal([2, 2, 2], cap.VouchersPerDay);
                Assert.Equal([1, 1, 1], ctl.VouchersPerDay);

                // the six-column trial balance (period 23-25 Oct): revenue, CGST, SGST, receivable control: equal to the control to the paisa
                Assert.NotEmpty(ctl.Rows);
                Assert.Equal(ctl.Rows, cap.Rows);
                Assert.Contains(cap.Rows, r => r.Item1 == "1100" && r.Item2 == 3 * 315_000L); // the receivable control: 3 nights x (3,000 + 5 %)
                Assert.Contains(cap.Rows, r => r.Item1 == "2110" && r.Item3 == 22_500L);       // CGST: half of the Rs 450 tax of the three nights
                Assert.Contains(cap.Rows, r => r.Item1 == "2120" && r.Item3 == 22_500L);       // SGST

                // the split between the payers: B holds 3 x (2,000 + 5 %), A holds 3 x (1,000 + 5 %); the stay total is the control's
                async Task<long> Gross(AccountingDb d, long folio) => await d.LongAsync("SELECT COALESCE(SUM(amount_paise + tax_paise), 0) FROM bill.charge WHERE folio_id = @f AND kind = 'room';", ("@f", SqlDbType.BigInt, folio));
                Assert.Equal(3 * 210_000L, await Gross(capped, c.FolioB!.Value));
                Assert.Equal(3 * 105_000L, await Gross(capped, c.FolioA));
                Assert.Equal(await Gross(control, u.FolioA), await Gross(capped, c.FolioB!.Value) + await Gross(capped, c.FolioA));
            }
            finally { await control.DisposeAsync(); }
        }
        finally { await capped.DisposeAsync(); }
    }

    /// <summary>
    /// [TN1] note 13: the cap split is visible in the books at settlement. Folio B (the company, 3 x Rs 2,100 gross = Rs 6,300) is settled on company credit (request, Owner approval, execute):
    /// the receivable control 1100 is cleared by exactly that amount and the company's receivable 1110 (party 1110/CMP-n) is debited with it; folio A (3 x Rs 1,050) stays on 1100.
    /// The totals of 1100 + 1110 are still the uncapped control's Rs 9,450.
    /// </summary>
    [Fact]
    public async Task TN1_CAP_company_credit_settlement_of_folio_B_moves_the_company_share_from_1100_to_1110()
    {
        var db = new AccountingDb();
        await db.InitializeAsync();
        try
        {
            var c = await StayAsync(db, 200_000);
            var b = c.FolioB!.Value;
            var share = 3 * 210_000L;
            var req = (await c.Billing.RequestAdjustmentAsync(db.As("MGR"), AccountingDb.Key(),
                new RequestAdjustmentRequest("credit", b, null, share, "Company account", await db.FolioVersionAsync(b)), Ct)).Value;
            Assert.Equal("PendingApproval", req.Outcome);
            var dec = (await c.Billing.DecideApprovalAsync(db.As("OWN"), AccountingDb.Key(), new DecideApprovalRequest(req.ApprovalId!.Value, true, null, req.ApprovalVersion!), Ct)).Value;
            await c.Billing.ExecuteAdjustmentAsync(db.As("MGR"), AccountingDb.Key(), new ExecuteAdjustmentRequest(req.ApprovalId.Value, dec.Version, null, null, null), Ct);
            await db.ProjectAsync();

            var policy = new SqlAccessPolicy(db.Platform.Connections, db.Clock, [new SqlShiftScopeResolver(db.Platform.Connections)]);
            var reports = new AccountingReportQueries(db.Store, policy);
            var tb = await reports.TrialBalanceAsync(db.As("ACC"), First, First.AddDays(2), detail: false, Ct);
            Assert.True(tb.Balanced);
            long Net(string code) => tb.Rows.Where(r => r.Account == code).Sum(r => r.DebitPaise - r.CreditPaise);
            Assert.Equal(share, Net("1110"));                    // the company's share sits on the company receivable
            Assert.Equal(3 * 105_000L, Net("1100"));              // folio A's share is all that is left on the guest ledger
            Assert.Equal(3 * 315_000L, Net("1100") + Net("1110")); // together the uncapped control's total
        }
        finally { await db.DisposeAsync(); }
    }
}

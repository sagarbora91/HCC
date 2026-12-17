using System.Data;
using Hcc.Accounting.Tests.Harness;
using Hcc.Application.Accounting;
using Hcc.Application.Billing;
using Hcc.Contracts.Billing;
using Hcc.Infrastructure.SqlServer.Access;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Tax;

namespace Hcc.Accounting.Tests.Sql;

/// <summary>
/// [SF3-B1] RPQ-3 ledger proof. Day D: Rs 5,000.00 Cash and Rs 2,000.00 Card on one stay. The Cash receipt is corrected to UPI (Reception asks, the Manager approves); the accounting event is
/// projected to ONE Journal on the approval day: Dr the UPI ledger 5,000.00 · Cr the Cash ledger 5,000.00. The guest ledger 1100 and the closing totals of the trial balance are unchanged; the period
/// movements of the two method ledgers grew by exactly 5,000.00 each (and the total debits and credits by 5,000.00), so the correction is in the books and nets to nil. A zero-grew
/// assertion would pass with the event missing: the movement growth is the proof it was posted.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3PaymentCorrectionTrialBalanceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static long Gross(IEnumerable<(string Account, long Debit, long Credit)> rows, string account, bool debit) => rows.Where(r => r.Account == account).Sum(r => debit ? r.Debit : r.Credit);

    [Fact]
    public async Task SF3_PAYCORRECT_Cash_to_UPI_posts_one_Journal_and_the_period_movements_grow_by_the_amount_while_1100_and_the_closing_totals_stay()
    {
        await using var db = new AccountingDb();
        await db.InitializeAsync();
        var d = AccountingDb.Day;
        var f = await db.NewFolioAsync(ratePaise: 300_000);
        var cf = db.Platform.Connections;
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var policy = new SqlAccessPolicy(cf, db.Clock, [new SqlShiftScopeResolver(cf)]);
        var svc = new PaymentTypeCorrectionService(db.Platform.Commands, policy, billingStore, new SqlReceiptMethodChangeStore(), db.Clock);
        var billing = new BillingService(db.Platform.Commands, billingStore, policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, lf: new LfApprovalDecisions([svc]));
        var reports = new AccountingReportQueries(db.Store, policy);

        await db.SetBusinessDateAsync(d);
        await billing.PostRoomNightAsync(db.As("OWN"), AccountingDb.Key(), new PostRoomNightRequest(f, d), Ct);
        var till = (await db.Cashier.CreateTillAsync(db.As("OWN"), AccountingDb.Key(), new CreateTillRequest("FD1", "Front desk"), Ct)).Value;
        await db.Cashier.OpenShiftAsync(db.As("CSH"), AccountingDb.Key(), new OpenShiftRequest(till.TillId, 0), Ct);
        var cash = (await billing.RecordReceiptAsync(db.As("CSH"), AccountingDb.Key(), new RecordReceiptRequest(f, "payment", "Cash", 500_000, null, till.TillId), Ct)).Value.ReceiptId;
        await billing.RecordReceiptAsync(db.As("CSH"), AccountingDb.Key(), new RecordReceiptRequest(f, "payment", "Card", 200_000, "CARD-0001", null), Ct);
        await db.ProjectAsync();

        var tbBefore = await reports.TrialBalanceAsync(db.As("ACC"), d, d, false, Ct);
        var before = tbBefore.Rows.Select(r => (r.Account, r.DebitPaise, r.CreditPaise)).ToList();
        Assert.True(tbBefore.Balanced);
        var vouchersBefore = (await db.Queries.DayAsync(db.As("ACC"), d, Ct)).Vouchers.Count;
        Assert.DoesNotContain((await db.Queries.DayAsync(db.As("ACC"), d, Ct)).Vouchers, v => v.Sub == "method-change"); // positive control: no correction journal yet

        var req = (await svc.CorrectAsync(new Hcc.Application.Commands.CommandContext(db.PropertyId, db.Users["REC"], PaymentTypeCorrectionService.Op, AccountingDb.Key()),
            new CorrectPaymentTypeRequest(cash, "UPI", "paid by UPI, entered as cash", "UPI-REF-77"), Ct)).Value;
        Assert.Equal("PendingApproval", req.Status);
        await db.ProjectAsync();
        Assert.Equal(vouchersBefore, (await db.Queries.DayAsync(db.As("ACC"), d, Ct)).Vouchers.Count); // a pending request books nothing
        var version = (await db.BillingQueries.GetFolioAsync(db.As("OWN"), f, Ct)).Approvals.Single(a => a.ApprovalId == req.ApprovalId).Version;
        await billing.DecideApprovalAsync(db.As("MGR"), AccountingDb.Key(), new DecideApprovalRequest(req.ApprovalId, true, null, version), Ct);
        await db.ProjectAsync();

        var tbAfter = await reports.TrialBalanceAsync(db.As("ACC"), d, d, false, Ct);
        var after = tbAfter.Rows.Select(r => (r.Account, r.DebitPaise, r.CreditPaise)).ToList();
        Assert.True(tbAfter.Balanced);
        var day = await db.Queries.DayAsync(db.As("ACC"), d, Ct);
        Assert.Equal(vouchersBefore + 1, day.Vouchers.Count);
        Assert.True(day.Balanced && day.Vouchers.All(v => v.Balanced));
        var journal = Assert.Single(day.Vouchers, v => v.Sub == "method-change");
        Assert.Equal(("Journal", "receipt"), (journal.Type, journal.SourceKind));
        Assert.Equal(2, journal.Entries.Count);
        Assert.Equal([500_000L], journal.Entries.Where(e => e.DebitPaise > 0).Select(e => e.DebitPaise));
        Assert.Equal([500_000L], journal.Entries.Where(e => e.CreditPaise > 0).Select(e => e.CreditPaise));
        var drAccount = journal.Entries.Single(e => e.DebitPaise > 0).Account.Split('/')[0];
        var crAccount = journal.Entries.Single(e => e.CreditPaise > 0).Account.Split('/')[0];
        Assert.Equal(("1010", "1000"), (drAccount, crAccount)); // UPI ledger debited, Cash ledger credited

        // the period movement of exactly those two ledgers grew by 5,000.00; every other account is equal; the totals grew by 5,000.00 on each side
        Assert.Equal(500_000, Gross(after, "1010", debit: true) - Gross(before, "1010", debit: true));
        Assert.Equal(500_000, Gross(after, "1000", debit: false) - Gross(before, "1000", debit: false));
        foreach (var acct in before.Select(r => r.Account).Union(after.Select(r => r.Account)).Where(a => a is not "1010" and not "1000"))
        {
            Assert.Equal(Gross(before, acct, true), Gross(after, acct, true));
            Assert.Equal(Gross(before, acct, false), Gross(after, acct, false));
        }

        Assert.Equal(500_000, tbAfter.Totals.DebitPaise - tbBefore.Totals.DebitPaise);
        Assert.Equal(500_000, tbAfter.Totals.CreditPaise - tbBefore.Totals.CreditPaise);
        // the guest ledger (1100) is unchanged, to the paisa
        Assert.Equal(Gross(before, "1100", true) - Gross(before, "1100", false), Gross(after, "1100", true) - Gross(after, "1100", false));
        Assert.Equal(tbBefore.Totals.ClosingDebitPaise - tbBefore.Totals.ClosingCreditPaise, tbAfter.Totals.ClosingDebitPaise - tbAfter.Totals.ClosingCreditPaise); // closing totals unchanged
    }
}

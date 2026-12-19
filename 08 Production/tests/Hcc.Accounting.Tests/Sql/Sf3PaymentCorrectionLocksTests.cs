using System.Data;
using Hcc.Accounting.Tests.Harness;
using Hcc.Application.Accounting;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Contracts.Billing;
using Hcc.Domain.Errors;
using Hcc.Infrastructure.SqlServer.Access;
using Hcc.Infrastructure.SqlServer.Accounting;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Tax;

namespace Hcc.Accounting.Tests.Sql;

/// <summary>
/// [SF3-B1 fix round 1, audit finding 5] The period locks of a payment-type correction against the REAL lock hooks: a GST month (every day of the month holds an acc.period_lock row) and a financial year
/// (acc.fiscal_year 'locked'). Each test has an OPEN receipt day and a LOCKED other day, so it can tell the two dates apart: the approval day (the books date) must be open as well as the receipt day.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3PaymentCorrectionLocksTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Rig(PaymentTypeCorrectionService Svc, BillingService Billing);

    private static Rig NewRig(AccountingDb db)
    {
        var cf = db.Platform.Connections;
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var policy = new SqlAccessPolicy(cf, db.Clock, [new SqlShiftScopeResolver(cf)]);
        var svc = new PaymentTypeCorrectionService(db.Platform.Commands, policy, billingStore, new SqlReceiptMethodChangeStore(), db.Clock, dayHooks: new AccountingDayHooks(db.Store), years: new SqlYearLockGuard());
        var billing = new BillingService(db.Platform.Commands, billingStore, policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, lf: new LfApprovalDecisions([svc]));
        return new Rig(svc, billing);
    }

    private static async Task<long> CardReceiptAsync(AccountingDb db, Rig rig, long folio, long amount)
        => (await rig.Billing.RecordReceiptAsync(db.As("CSH"), AccountingDb.Key(), new RecordReceiptRequest(folio, "payment", "Card", amount, "CARD-" + amount, null), Ct)).Value.ReceiptId;

    private static CorrectPaymentTypeRequest Req(long receipt) => new(receipt, "UPI", "paid by UPI, entered as card", "UPI-REF-9");

    private static CommandContext Manager(AccountingDb db) => new(db.PropertyId, db.Users["MGR"], PaymentTypeCorrectionService.Op, AccountingDb.Key());

    private static Task<long> ChangesAsync(AccountingDb db, long receipt) => db.LongAsync("SELECT COUNT(*) FROM bill.receipt_method_change WHERE receipt_id = @r;", ("@r", SqlDbType.BigInt, receipt));

    [Fact]
    public async Task SF3_PAYCORRECT_a_locked_GST_month_day_on_the_approval_day_refuses_it_while_the_receipt_day_is_open()
    {
        await using var db = new AccountingDb();
        await db.InitializeAsync();
        var rig = NewRig(db);
        var d = AccountingDb.Day;
        await db.SetBusinessDateAsync(d);
        var folio = await db.NewFolioAsync();
        var receipt = await CardReceiptAsync(db, rig, folio, 200_000);
        // the property moves to the next day; the Owner locked that day (what a GST month lock writes for every day of the month): the receipt day d stays open
        var approvalDay = d.AddDays(1);
        await db.SetBusinessDateAsync(approvalDay);
        await db.ScalarAsync("""
            INSERT acc.period_lock(property_id, business_date, voucher_count, debit_paise, credit_paise, locked_by, locked_utc) VALUES (@p, @d, 0, 0, 0, @u, '2026-10-26');
            SELECT 1;
            """, ("@p", SqlDbType.Int, db.PropertyId), ("@d", SqlDbType.Date, approvalDay.ToDateTime(TimeOnly.MinValue)), ("@u", SqlDbType.Int, db.Users["OWN"]));
        var refused = await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Manager(db), Req(receipt), Ct));
        Assert.Equal("PC_LOCKED_PERIOD", refused.Details!["reason"].GetString());
        Assert.Equal("The correction would be booked on 2026-10-25, which is in a locked accounting day or GST month. Unlock it first (Owner), then correct the payment type.", refused.Message);
        Assert.Equal(0, await ChangesAsync(db, receipt));
        // control: back on the unlocked receipt day the same request passes (so the refusal above was the approval-day lock)
        await db.SetBusinessDateAsync(d);
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Manager(db), Req(receipt), Ct)).Value.Status);
        Assert.Equal(1, await ChangesAsync(db, receipt));
    }

    [Fact]
    public async Task SF3_PAYCORRECT_a_locked_financial_year_refuses_a_receipt_of_that_year_and_a_receipt_of_the_open_year_passes()
    {
        await using var db = new AccountingDb();
        await db.InitializeAsync();
        var rig = NewRig(db);
        var d = AccountingDb.Day; // 2026-10-24, financial year 2026-27
        await db.SetBusinessDateAsync(d);
        var folio = await db.NewFolioAsync();
        var old = await CardReceiptAsync(db, rig, folio, 200_000);
        // the year 2026-27 is locked; the business date has moved into the open year 2027-28 where a second receipt is taken
        await db.ScalarAsync("""
            INSERT acc.fiscal_year(property_id, fy, status, locked_by, locked_utc, carry_forward_id) VALUES (@p, '2026-27', 'locked', @u, '2027-04-10', 'CF-TEST');
            SELECT 1;
            """, ("@p", SqlDbType.Int, db.PropertyId), ("@u", SqlDbType.Int, db.Users["OWN"]));
        await db.SetBusinessDateAsync(new DateOnly(2027, 4, 11));
        var fresh = await CardReceiptAsync(db, rig, folio, 300_000);
        var refused = await Assert.ThrowsAsync<HccException>(() => rig.Svc.CorrectAsync(Manager(db), Req(old), Ct));
        Assert.Equal("PC_LOCKED_PERIOD", refused.Details!["reason"].GetString());
        Assert.Equal("The receipt dated 2026-10-24 is in a locked financial year 2026-27. Unlock it first (Owner), then correct the payment type.", refused.Message);
        Assert.Equal(0, await ChangesAsync(db, old));
        // control: the receipt of the open year is corrected
        Assert.Equal("Corrected", (await rig.Svc.CorrectAsync(Manager(db), Req(fresh), Ct)).Value.Status);
        Assert.Equal(1, await ChangesAsync(db, fresh));
    }
}

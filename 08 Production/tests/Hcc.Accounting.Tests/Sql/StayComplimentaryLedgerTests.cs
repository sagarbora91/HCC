using System.Data;
using Hcc.Accounting.Tests.Harness;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Stays;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Stays;
using Hcc.Domain.Money;
using Hcc.Infrastructure.SqlServer.Access;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Stays;

namespace Hcc.Accounting.Tests.Sql;

/// <summary>
/// [SF3-C1] No voucher for a complimentary night, and the books move by exactly the reversal (DEC-266; design note 7, I5 "no new ledger"): a Rs 3,000.00 night posted at 5 % books Dr 1100 3,150.00, Cr 4000 3,000.00,
/// Cr 2110 / 2120 75.00 each; marking the stay complimentary reverses it (the day's period movement, ledger by ledger, nets the room revenue and both taxes to zero) and the Rs 0.00 night that replaces it books NOTHING:
/// the day book gains the reversal voucher and no second one, the next day's free night has no voucher at all, the memo value is in no ledger. The real access policy is used (MGR asks and approves in the same step).
/// </summary>
[Trait("Category", "Sql")]
public sealed class StayComplimentaryLedgerTests(AccountingDb db) : IClassFixture<AccountingDb>
{
    private static readonly DateOnly D = AccountingDb.Day;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Key() => AccountingDb.Key();

    private sealed record Rig(StayComplimentaryService Svc, ComplimentaryNightPosting Posting, SqlBillingStore Store);

    private Rig NewRig()
    {
        var cf = db.Platform.Connections;
        var policy = new SqlAccessPolicy(cf, db.Clock, [new SqlShiftScopeResolver(cf)]);
        var billingStore = new SqlBillingStore(cf);
        var gst = new Hcc.Infrastructure.SqlServer.Tax.SqlGstMasterStore(cf);
        var comp = new SqlStayComplimentaryStore(cf);
        var posting = new ComplimentaryNightPosting(comp, billingStore, gst);
        return new Rig(new StayComplimentaryService(db.Platform.Commands, policy, billingStore, comp, posting, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst), posting, billingStore);
    }

    [Fact]
    public async Task SF3_COMPSTAY_the_free_night_books_nothing_and_the_reversal_of_the_charged_night_moves_the_ledgers_by_exactly_its_own_amounts()
    {
        var rig = NewRig();
        var f = await db.NewFolioAsync(ratePaise: 300_000);
        var rid = await db.LongAsync("SELECT reservation_id FROM bill.folio WHERE folio_id = @f;", ("@f", SqlDbType.BigInt, f));
        await db.ScalarAsync("UPDATE inv.reservation SET nightly_rate_paise = 300000 WHERE reservation_id = @r;", ("@r", SqlDbType.BigInt, rid));
        await db.SetBusinessDateAsync(D);
        await db.Billing.PostRoomNightAsync(db.As("OWN"), Key(), new PostRoomNightRequest(f, D), Ct);
        await db.ProjectAsync();
        var tb0 = (await db.Queries.TrialBalanceAsync(db.As("MGR"), D, cumulative: false, Ct)).Rows.ToDictionary(r => r.Account, r => (r.DebitPaise, r.CreditPaise));
        var day0 = await db.Queries.DayAsync(db.As("ACC"), D, Ct);
        Assert.Equal(4, day0.Vouchers.Single(v => v.Entries.Any(e => e.Account == "4000")).Entries.Count); // positive control: the charged night IS booked (Dr 1100, Cr 4000, 2110, 2120)

        // the Manager asks and approves in the same step (the real RBAC cell of PERM-APR-001)
        var res = (await rig.Svc.MarkAsync(new CommandContext(db.PropertyId, db.Users["MGR"], StayComplimentaryService.OpMark, Key()), new MarkStayComplimentaryRequest(rid, "owner's guest"), Ct)).Value;
        Assert.Equal("Applied", res.Status);
        await db.ProjectAsync();

        // the day's period movement, ledger by ledger: the reversal debits what the night credited and credits what it debited; the Rs 0 line adds no entry at all
        var tb = await db.Queries.TrialBalanceAsync(db.As("MGR"), D, cumulative: false, Ct);
        Assert.True(tb.Balanced);
        var now = tb.Rows.ToDictionary(r => r.Account, r => (r.DebitPaise, r.CreditPaise));
        (long Dr, long Cr) Move(string a) => (now.GetValueOrDefault(a).Item1 - tb0.GetValueOrDefault(a).Item1, now.GetValueOrDefault(a).Item2 - tb0.GetValueOrDefault(a).Item2);
        Assert.Equal((0L, 315_000L), Move("1100"));   // the guest ledger gives back the whole night
        var others = now.Keys.Union(tb0.Keys).Where(a => a != "1100").Select(Move).ToArray(); // however the reversal is classed, every other ledger moves by exactly the night's own 3,000.00 + 75.00 + 75.00 (debits) and nothing is credited
        Assert.Equal((315_000L, 0L), (others.Sum(m => m.Dr), others.Sum(m => m.Cr)));
        Assert.Equal((7_500L, 0L), Move("2110"));
        Assert.Equal((7_500L, 0L), Move("2120"));
        Assert.Equal(day0.Vouchers.Count + 1, (await db.Queries.DayAsync(db.As("ACC"), D, Ct)).Vouchers.Count); // exactly one new voucher: the reversal (no nil voucher for the Rs 0 night)
        Assert.All((await db.Queries.DayAsync(db.As("ACC"), D, Ct)).Vouchers, v => { Assert.True(v.Balanced, v.Number); Assert.NotEmpty(v.Entries); });

        // the next night is free and posts as the closing run will (through the posting helper): no voucher on that day, no memo in any ledger
        var next = D.AddDays(1);
        var r = await db.Platform.Commands.RunAsync(new CommandContext(db.PropertyId, db.Users["MGR"], "TestPostCompNight", Key()), new { rid, next }, async (tx, c) =>
        {
            var header = (await rig.Store.LockFolioAsync(tx, f, c))!;
            return await rig.Posting.TryPostNightAsync(tx, db.As("MGR"), header, next, new Paise(300_000), db.Clock.GetUtcNow().UtcDateTime, c);
        }, Ct);
        Assert.NotNull(r.Value);
        Assert.Equal(0, await db.LongAsync("SELECT COUNT(*) FROM bill.charge c WHERE c.folio_id = @f AND c.service_date = @d AND c.amount_paise <> 0;", ("@f", SqlDbType.BigInt, f), ("@d", SqlDbType.Date, next.ToDateTime(TimeOnly.MinValue))));
        await db.ProjectAsync();
        var nextDay = await db.Queries.DayAsync(db.As("ACC"), next, Ct);
        Assert.Empty(nextDay.Vouchers);
        var tbNext = await db.Queries.TrialBalanceAsync(db.As("MGR"), next, cumulative: false, Ct);
        Assert.All(tbNext.Rows, row => Assert.Equal((0L, 0L), (row.DebitPaise, row.CreditPaise)));
    }
}

using System.Data;
using Hcc.Accounting.Tests.Harness;
using Hcc.Application.Commands;
using Hcc.Contracts.Billing;

namespace Hcc.Accounting.Tests.Sql;

/// <summary>
/// [SF3-LCOUPG] period movements BY LEDGER (not only "it balances"): a paid upgrade of Rs 1,904.76 on a Rs 1,904.76 night (5 %) books Dr 1100 guest 200,000, Cr 4100 service revenue 190,476, Cr 2110 CGST 4,762,
/// Cr 2120 SGST 4,762 (the old 18 % would have been 34,286 tax); the room night's own movements are untouched; the trial balance for the day moves by exactly the night + the upgrade, ledger by ledger. Twin of the
/// prototype's 'ledger movements on the check-out day' test (the prototype books at the invoice, the server at the charge event).
/// </summary>
[Trait("Category", "Sql")]
public sealed class LcoUpgLedgerTests(AccountingDb db) : IClassFixture<AccountingDb>
{
    private static readonly DateOnly D = AccountingDb.Day;
    private static readonly DateOnly Y = AccountingDb.Day.AddDays(-1);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Key() => AccountingDb.Key();

    private async Task PostUpsellAsync(long folio, string item, long amount)
    {
        var rid = await db.LongAsync("SELECT reservation_id FROM bill.folio WHERE folio_id = @f;", ("@f", SqlDbType.BigInt, folio));
        await db.Platform.Commands.RunAsync(new CommandContext(db.PropertyId, db.Users["REC"], "PostUpsell", Key()), new { rid, item, amount },
            async (tx, ct) => { var r = await db.Billing.PostUpsellChargeAsync(tx, db.As("REC"), rid, item, item + " · ledger test", amount, ct); return new { r.ChargeId, r.TaxBps }; }, Ct);
    }

    [Fact]
    public async Task SF3_LCOUPG_the_upgrade_at_5_percent_moves_exactly_service_revenue_CGST_SGST_and_the_guest_ledger_the_room_night_is_untouched()
    {
        var f = await db.NewFolioAsync(ratePaise: 190_476);
        await db.SetBusinessDateAsync(Y);
        await db.Billing.PostRoomNightAsync(db.As("OWN"), Key(), new PostRoomNightRequest(f, Y), Ct);
        await db.SetBusinessDateAsync(D);
        await db.Billing.PostRoomNightAsync(db.As("OWN"), Key(), new PostRoomNightRequest(f, D), Ct);
        await db.ProjectAsync();
        var tb0 = (await db.Queries.TrialBalanceAsync(db.As("MGR"), D, cumulative: false, Ct)).Rows.ToDictionary(r => r.Account, r => (r.DebitPaise, r.CreditPaise));
        await PostUpsellAsync(f, "UPG", 190_476);
        Assert.True(await db.ProjectAsync() >= 1);
        var day = await db.Queries.DayAsync(db.As("ACC"), D, Ct);
        Assert.Equal([("1100", 200_000L, 0L), ("4100", 0L, 190_476L), ("2110", 0L, 4_762L), ("2120", 0L, 4_762L)],
            day.Vouchers.Single(v => v.Sub == "service" && v.Entries.Any(e => e.Account == "4100" && e.CreditPaise == 190_476)).Entries.Select(e => (e.Account, e.DebitPaise, e.CreditPaise)));
        var tb = await db.Queries.TrialBalanceAsync(db.As("MGR"), D, cumulative: false, Ct);
        Assert.True(tb.Balanced);
        var now = tb.Rows.ToDictionary(r => r.Account, r => (r.DebitPaise, r.CreditPaise));
        (long Dr, long Cr) Move(string a) => (now.GetValueOrDefault(a).Item1 - tb0.GetValueOrDefault(a).Item1, now.GetValueOrDefault(a).Item2 - tb0.GetValueOrDefault(a).Item2);
        Assert.Equal((200_000L, 0L), Move("1100"));
        Assert.Equal((0L, 190_476L), Move("4100"));
        Assert.Equal((0L, 4_762L), Move("2110"));
        Assert.Equal((0L, 4_762L), Move("2120"));
        Assert.Equal((0L, 0L), Move("4000")); // the room revenue ledger did not move
        Assert.Equal(1, day.Vouchers.Count(v => v.Sub == "service" && v.Entries.Any(e => e.Account == "4100" && e.CreditPaise == 190_476)));
        Assert.All(day.Vouchers, v => Assert.True(v.Balanced, v.Number));
    }

    [Fact]
    public async Task SF3_LCOUPG_the_upgrade_on_an_18_percent_night_books_CGST_SGST_of_9000_each_and_so_does_the_late_checkout_on_the_night_departed()
    {
        var f = await db.NewFolioAsync(ratePaise: 800_000);
        await db.SetBusinessDateAsync(Y);
        await db.Billing.PostRoomNightAsync(db.As("OWN"), Key(), new PostRoomNightRequest(f, Y), Ct);
        await db.SetBusinessDateAsync(D);
        await db.Billing.PostRoomNightAsync(db.As("OWN"), Key(), new PostRoomNightRequest(f, D), Ct);
        await PostUpsellAsync(f, "UPG", 100_000);
        await db.ProjectAsync();
        var service = (await db.Queries.DayAsync(db.As("ACC"), D, Ct)).Vouchers.Where(v => v.Sub == "service").Single(v => v.Entries.Any(e => e.Account == "4100" && e.CreditPaise == 100_000));
        Assert.Equal([("1100", 118_000L, 0L), ("4100", 0L, 100_000L), ("2110", 0L, 9_000L), ("2120", 0L, 9_000L)], service.Entries.Select(e => (e.Account, e.DebitPaise, e.CreditPaise)));
        // the stay runs 23-26 Oct, so the late check-out belongs to its LAST night, 25 Oct (departure - 1); that night is posted first (an unposted night with no agreed rate is refused),
        // at the same Rs 8,000 = 18 %, so the late check-out books the same way on the 25th
        var next = D.AddDays(1);
        await db.SetBusinessDateAsync(next);
        await db.Billing.PostRoomNightAsync(db.As("OWN"), Key(), new PostRoomNightRequest(f, next), Ct);
        await PostUpsellAsync(f, "LCO2", 100_000);
        await db.ProjectAsync();
        var vouchers = (await db.Queries.DayAsync(db.As("ACC"), D, Ct)).Vouchers.Where(v => v.Sub == "service" && v.Entries.Any(e => e.Account == "4100" && e.CreditPaise == 100_000)).ToList();
        vouchers.AddRange((await db.Queries.DayAsync(db.As("ACC"), next, Ct)).Vouchers.Where(v => v.Sub == "service" && v.Entries.Any(e => e.Account == "4100" && e.CreditPaise == 100_000)));
        Assert.Equal(2, vouchers.Count);
        Assert.All(vouchers, v => Assert.Equal([("1100", 118_000L, 0L), ("4100", 0L, 100_000L), ("2110", 0L, 9_000L), ("2120", 0L, 9_000L)], v.Entries.Select(e => (e.Account, e.DebitPaise, e.CreditPaise))));
    }
}

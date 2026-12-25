using Hcc.Application.Billing;
using Hcc.Application.Groups;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Groups.Tests.Harness;
using Xunit;

namespace Hcc.Groups.Tests.Sql;

/// <summary>
/// DEC-336: app/server parity of what one member of a bill-to-company block adds to each company. Only HCC-1044 is live (3 nights of Rs 2,100, the first posted); laundry Rs 1,000 + 18 % =
/// Rs 1,180; the guest's payment below (Rs 500) and above (Rs 2,000) the extras. Prototype twin, the same cases and the same paise: 03 Prototype/tests/stream-dec336.mjs "parity table".
/// </summary>
[Trait("Category", "Sql")]
public sealed class GroupExposureParitySqlTests : IAsyncLifetime
{
    private const string Deccan = "Deccan Pharma Distributors (fictional)", Member = "HCC-1044";
    private GroupWorld _w = null!;

    public async ValueTask InitializeAsync() => _w = await GroupWorld.CreateAsync();

    public async ValueTask DisposeAsync() => await _w.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<long> CompanyAsync(string name) => (await _w.Companies.SaveAsync(_w.Ctx("owner"), new SaveCompanyRequest(null, null, name, CreditLimitPaise: 50_000_000), Ct)).Value.CompanyId;

    private async Task<long> TotalAsync(long company) => (await _w.Credit.ExposureAsync(null, _w.PropertyId, company, Ct)).Total.Value;

    /// <summary><paramref name="block"/> = the block's company, <paramref name="own"/> = the member's own, <paramref name="third"/> = the payer of the company folio.</summary>
    [Theory]
    [InlineData("none", "unsplit", 630_000, 0, 0, 630_000, 0, 0)]
    [InlineData("none", "guest", 630_000, 0, 0, 630_000, 0, 0)]
    [InlineData("none", "company", 630_000, 0, 118_000, 630_000, 0, 118_000)]
    [InlineData("own", "unsplit", 630_000, 68_000, 0, 630_000, 0, 0)]
    [InlineData("own", "guest", 630_000, 68_000, 0, 630_000, 0, 0)]
    [InlineData("own", "company", 630_000, 0, 118_000, 630_000, 0, 118_000)]
    [InlineData("block", "unsplit", 698_000, 0, 0, 630_000, 0, 0)]
    [InlineData("block", "guest", 698_000, 0, 0, 630_000, 0, 0)]
    [InlineData("block", "company", 630_000, 0, 118_000, 630_000, 0, 118_000)]
    [InlineData("none", "discount", 0, 0, 0, 0, 0, 0)]   // room routed to guest folio B; a Rs 3,000 discount on folio A outweighs the Rs 2,100 night there
    [InlineData("own", "discount", 0, 488_000, 0, 0, 338_000, 0)]
    [InlineData("block", "discount", 488_000, 0, 0, 338_000, 0, 0)]
    public async Task A_member_adds_the_same_paise_to_each_company_as_in_the_app(string billedTo, string split,
        long blockLow, long ownLow, long thirdLow, long blockHigh, long ownHigh, long thirdHigh)
    {
        var block = await CompanyAsync(Deccan);
        var own = await CompanyAsync("Godavari Agro Inputs (fictional)");
        var third = await CompanyAsync("Marathwada Steels Ltd (fictional)");
        await _w.CreditGroups.CreateAsync(_w.Ctx("reception"), new CreateGroupRequest("Deccan Pharma regional review", _w.Gb1, "Rahul Joshi", Deccan, "Rahul Joshi", CompanyId: block), Ct);
        if (billedTo != "none")
            await _w.ExecAsync($"UPDATE inv.reservation SET company_id = {(billedTo == "own" ? own : block)} WHERE reservation_id = {_w.Res[Member]};");
        if (split == "guest")
            await _w.Split.OpenAsync(_w.Ctx("reception"), new OpenFolioRequest(_w.Res[Member], "guest", null, null, "Brother (fictional)", null, [], "Brother pays"), Ct);
        if (split == "company")
            await _w.Split.OpenAsync(_w.Ctx("reception"), new OpenFolioRequest(_w.Res[Member], "company", third, null, null, null, ["extras"], "Company pays the extras"), Ct);
        if (split == "discount")
            await _w.Split.OpenAsync(_w.Ctx("reception"), new OpenFolioRequest(_w.Res[Member], "guest", null, null, "Brother (fictional)", null, ["room"], "Brother pays the room"), Ct);
        await _w.SplitBilling.PostChargeAsync(_w.Caller("reception"), Guid.NewGuid().ToString("N"), new PostChargeRequest(_w.Folio[Member], "Laundry · shirts", 100_000, "laundry"), Ct);
        if (split == "discount")
            await _w.ExecAsync($"INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, principal_id, posted_utc) VALUES ({_w.Folio[Member]}, 'discount', '2026-10-24', N'Discount', -300000, 500, -15000, {_w.Users["owner"]}, '2026-10-24T09:00:00');");
        await _w.ExecAsync($"UPDATE inv.reservation SET status = 'Cancelled' WHERE reservation_id = {_w.Res["HCC-1048"]};");

        Assert.Equal((blockHigh, ownHigh, thirdHigh), (await TotalAsync(block), await TotalAsync(own), await TotalAsync(third)));   // Rs 2,000 paid
        // receipts are append-only: a linked refund of Rs 1,500 leaves Rs 500 paid
        await _w.ExecAsync($"""
            INSERT pay.receipt(folio_id, kind, method, amount_paise, refund_of, business_date, reference, principal_id, recorded_utc)
              SELECT folio_id, 'refund', method, 150000, receipt_id, business_date, N'DEMO-REF', principal_id, recorded_utc FROM pay.receipt
               WHERE folio_id = {_w.Folio[Member]} AND kind = 'payment';
            """);
        Assert.Equal((blockLow, ownLow, thirdLow), (await TotalAsync(block), await TotalAsync(own), await TotalAsync(third)));
    }
}

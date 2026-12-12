using Hcc.Application.Stays;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts.Billing;

namespace Hcc.Counter.Tests.Sql;

/// <summary>[SF2B-CAP] SFQ-2 on SQL: a rate change re-posts a capped night as a pair: both lines reversed on their own folios, the night re-posted at the new rate cut by the cap now in force
/// (rate above the cap: cap line on the company folio + rest line on folio A; rate at or under it: one line on the company folio).</summary>
public sealed class StayRateCapTests
{
    [Fact]
    public async Task SF2B_CAP_rate_change_reposts_the_pair_up_and_down_to_below_the_cap()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var h = await Hotel.CreateAsync(ct);
        var (res, stay, fa) = await h.SeedInHouseAsync("103", "2026-10-24", "2026-10-27", 300000, ct);
        var co = await h.LongAsync("INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc) OUTPUT INSERTED.company_id VALUES ((SELECT property_id FROM inv.reservation WHERE reservation_id = " + res + "), N'Cap Co', '27AAACD1111A1Z1', 900000000, 1, SYSUTCDATETIME())", ct);
        var fb = await h.LongAsync($"INSERT bill.folio(reservation_id, folio_seq, payer_kind, payer_company_id, payer_name, night_cap_paise, opened_by, opened_utc) OUTPUT INSERTED.folio_id VALUES ({res}, 2, 'company', {co}, N'Cap Co', 200000, 1, SYSUTCDATETIME())", ct);
        await h.ScalarAsync($"INSERT bill.folio_route(reservation_id, category, folio_id, seq, reason, changed_by, changed_utc) VALUES ({res}, 'room', {fb}, 1, N'Company pays the room', 1, SYSUTCDATETIME())", ct);
        await h.Billing.PostRoomNightAsync(h.As(h.Owner), Hotel.Key(), new PostRoomNightRequest(stay, Hotel.Day1), ct);
        Assert.Equal(2, await h.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id IN ({fa}, {fb}) AND kind = 'room'", ct));
        var c = h.Get<StayRateCommands>();

        string Live() => $"folio_id IN ({fa}, {fb}) AND kind = 'room' AND reverses_charge_id IS NULL AND reversed_by_charge_id IS NULL";
        await c.ChangeAsync(h.Ctx(h.Owner, StayRateCommands.OpChangeStayRate), new(stay, 500000, null, null, "today-next", "Upgrade to suite"), ct);
        Assert.Equal(200000, await h.LongAsync($"SELECT amount_paise FROM bill.charge WHERE {Live()} AND folio_id = {fb}", ct));
        Assert.Equal(300000, await h.LongAsync($"SELECT amount_paise FROM bill.charge WHERE {Live()} AND folio_id = {fa}", ct));
        Assert.Equal(2, await h.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE {Live()} AND service_date = '2026-10-24'", ct));
        Assert.Equal(1, await h.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE {Live()} AND night_rest_of_charge_id IS NOT NULL", ct));

        await c.ChangeAsync(h.Ctx(h.Owner, StayRateCommands.OpChangeStayRate), new(stay, 150000, null, null, "today-next", "Rate fixed lower"), ct);
        Assert.Equal(1, await h.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE {Live()}", ct));
        Assert.Equal(150000, await h.LongAsync($"SELECT amount_paise FROM bill.charge WHERE {Live()} AND folio_id = {fb}", ct));
        // every posted line is reversed exactly once: the net of all room and correction rows on the stay is the one live line
        Assert.Equal(150000, await h.LongAsync($"SELECT SUM(amount_paise) FROM bill.charge WHERE folio_id IN ({fa}, {fb})", ct));
    }
}

using Hcc.Application.Stays;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Stays;
using Hcc.Domain.Errors;

namespace Hcc.Counter.Tests.Sql;

/// <summary>[SF2B-CAP] audit 3 on SQL: room move, extend and shorten treat a capped pair as ONE posted date (PostedNightsAsync is a set of dates): a shorten that would cut a posted
/// night is refused whether the night is one line or a pair; a shorten after it, and an extend, leave the posted pairs alone and post nothing twice.</summary>
public sealed class StayChangeCapTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SF2B_CAP_shorten_and_extend_count_a_pair_as_one_posted_night_and_repost_nothing()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        var (res, stay, fa) = await h.SeedInHouseAsync("106", "2026-10-24", "2026-10-27", 300000, Ct);
        var co = await h.LongAsync("INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc) OUTPUT INSERTED.company_id VALUES ((SELECT property_id FROM inv.reservation WHERE reservation_id = " + res + "), N'Cap Co', '27AAACD1111A1Z1', 900000000, 1, SYSUTCDATETIME())", Ct);
        var fb = await h.LongAsync($"INSERT bill.folio(reservation_id, folio_seq, payer_kind, payer_company_id, payer_name, night_cap_paise, opened_by, opened_utc) OUTPUT INSERTED.folio_id VALUES ({res}, 2, 'company', {co}, N'Cap Co', 200000, 1, SYSUTCDATETIME())", Ct);
        await h.ScalarAsync($"INSERT bill.folio_route(reservation_id, category, folio_id, seq, reason, changed_by, changed_utc) VALUES ({res}, 'room', {fb}, 1, N'Company pays the room', 1, SYSUTCDATETIME())", Ct);
        foreach (var d in new[] { "2026-10-24", "2026-10-25" })
        {
            await h.ScalarAsync($"UPDATE inv.property SET business_date = '{d}' WHERE property_id = {h.PropertyId};", Ct);
            await h.Billing.PostRoomNightAsync(h.As(h.Owner), Hotel.Key(), new PostRoomNightRequest(stay, DateOnly.Parse(d, System.Globalization.CultureInfo.InvariantCulture)), Ct);
        }

        await h.ScalarAsync($"UPDATE inv.property SET business_date = '2026-10-24' WHERE property_id = {h.PropertyId};", Ct); // back on the 24th so the posted-night rule (not the business-date rule) decides
        var rows = $"SELECT COUNT(*) FROM bill.charge WHERE folio_id IN ({fa}, {fb}) AND kind = 'room'";
        Assert.Equal(4, await h.LongAsync(rows, Ct)); // two nights, two lines each
        async Task<string> Ver() => await h.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {stay}", Ct);
        // a shorten to the 25th would cut the posted night of the 25th (one date, two lines): refused
        await Assert.ThrowsAsync<HccException>(async () => await h.Get<StayChangeCommands>().ShortenStayAsync(h.Ctx(h.Reception, StayChangeCommands.OpShortenStay),
            new ShortenStayRequest(stay, await Ver(), "2026-10-25", "Leaves a day early"), Ct));
        Assert.Equal(4, await h.LongAsync(rows, Ct));
        // a shorten to the 26th keeps both posted nights; an extend to the 28th adds dates, not lines
        await h.Get<StayChangeCommands>().ShortenStayAsync(h.Ctx(h.Reception, StayChangeCommands.OpShortenStay), new ShortenStayRequest(stay, await Ver(), "2026-10-26", "One night less"), Ct);
        await h.Get<StayChangeCommands>().ExtendStayAsync(h.Ctx(h.Reception, StayChangeCommands.OpExtendStay), new ExtendStayRequest(stay, await Ver(), "2026-10-28", "Stays longer"), Ct);
        Assert.Equal(4, await h.LongAsync(rows, Ct));
        Assert.Equal(2, await h.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id IN ({fa}, {fb}) AND kind = 'room' AND night_rest_of_charge_id IS NOT NULL", Ct));
        await h.ScalarAsync($"UPDATE inv.property SET business_date = '2026-10-26' WHERE property_id = {h.PropertyId};", Ct);
        // the posted nights are still two pairs; the next night posts as a pair too, once
        await h.Billing.PostRoomNightAsync(h.As(h.Owner), Hotel.Key(), new PostRoomNightRequest(stay, new DateOnly(2026, 10, 26)), Ct);
        await h.Billing.PostRoomNightAsync(h.As(h.Owner), Hotel.Key(), new PostRoomNightRequest(stay, new DateOnly(2026, 10, 26)), Ct);
        Assert.Equal(6, await h.LongAsync(rows, Ct));
    }
}

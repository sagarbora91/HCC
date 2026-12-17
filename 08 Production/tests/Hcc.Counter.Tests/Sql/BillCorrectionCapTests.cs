using Hcc.Contracts;
using Hcc.Application.Invoices;
using Hcc.Application.Stays;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Invoices;
using Hcc.Domain.Errors;

namespace Hcc.Counter.Tests.Sql;

/// <summary>[SF2B-CAP] audit 3 on SQL: a room-rate bill correction on a night that is half of a LIVE capped pair is refused (SF_CAP_BILL_CORRECTION, use a credit note);
/// when the pair was re-posted below the cap (reversed pair, one plain line) the same correction is allowed again (the server reads live lines and the live partner).</summary>
public sealed class BillCorrectionCapTests
{
    private const string HotelGstin = "27AAAAA0000A1Z2"; // fictional, valid checksum
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>One in-house night at 3,000; company folio B (cap 2,000) holds room; the night is posted (a pair). Returns the folios.</summary>
    private static async Task<(long Res, long Stay, long Fa, long Fb)> CappedStayAsync(Hotel h, string room)
    {
        await h.ScalarAsync($"UPDATE inv.property SET gstin = '{HotelGstin}', address = N'12 Station Road, Latur (fictional)' WHERE property_id = {h.PropertyId};", Ct);
        var (res, stay, fa) = await h.SeedInHouseAsync(room, "2026-10-24", "2026-10-25", 300000, Ct);
        var co = await h.LongAsync("INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc) OUTPUT INSERTED.company_id VALUES ((SELECT property_id FROM inv.reservation WHERE reservation_id = " + res + "), N'Cap Co', '27AAACD1111A1Z1', 900000000, 1, SYSUTCDATETIME())", Ct);
        var fb = await h.LongAsync($"INSERT bill.folio(reservation_id, folio_seq, payer_kind, payer_company_id, payer_name, night_cap_paise, opened_by, opened_utc) OUTPUT INSERTED.folio_id VALUES ({res}, 2, 'company', {co}, N'Cap Co', 200000, 1, SYSUTCDATETIME())", Ct);
        await h.ScalarAsync($"INSERT bill.folio_route(reservation_id, category, folio_id, seq, reason, changed_by, changed_utc) VALUES ({res}, 'room', {fb}, 1, N'Company pays the room', 1, SYSUTCDATETIME())", Ct);
        await h.Billing.PostRoomNightAsync(h.As(h.Owner), Hotel.Key(), new PostRoomNightRequest(stay, Hotel.Day1), Ct);
        return (res, stay, fa, fb);
    }

    private static async Task<string> DepartedInvoiceAsync(Hotel h, long res, long folio, long paid)
    {
        await h.ScalarAsync($"UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id = {res};", Ct); // the invoice is issued for a settled, checked-out folio
        await h.PayAsync(folio, paid, "UPI", ct: Ct);
        var r = await h.Get<InvoiceService>().IssueInvoiceAsync(h.Ctx(h.Owner, InvoiceService.OpIssue), new IssueInvoiceRequest("folio", folio), Ct);
        return r.Value.InvoiceNo;
    }

    [Fact]
    public async Task SF2B_CAP_room_rate_correction_on_a_live_pair_is_refused_use_a_credit_note()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        var (res, _, _, fb) = await CappedStayAsync(h, "104");
        var no = await DepartedInvoiceAsync(h, res, fb, 210000);
        var ex = await Assert.ThrowsAsync<HccException>(() => h.Get<BillCorrectionService>().RequestAsync(h.Ctx(h.Reception, BillCorrectionService.OpRequest),
            new(no, [new BillChangeIn("room-rate", Night: Hotel.Day1, NewRatePaise: 100000)], "Wrong rate"), Ct));
        Assert.Equal("SF_CAP_BILL_CORRECTION", ex.Details!["reason"].GetString());
        Assert.Equal(0, await h.LongAsync($"SELECT COUNT(*) FROM ivc.bill_correction WHERE folio_id = {fb}", Ct)); // nothing was requested
    }

    [Fact]
    public async Task SF2B_CAP_after_a_re_post_below_the_cap_the_night_is_plain_and_the_same_correction_is_allowed()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        var (res, stay, _, fb) = await CappedStayAsync(h, "105");
        await h.Get<StayRateCommands>().ChangeAsync(h.Ctx(h.Owner, StayRateCommands.OpChangeStayRate), new(stay, 150000, null, null, "today-next", "Rate fixed lower"), Ct);
        Assert.Equal(1, await h.LongAsync($"SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {res} AND c.kind = 'room' AND c.reverses_charge_id IS NULL AND c.reversed_by_charge_id IS NULL", Ct));
        var no = await DepartedInvoiceAsync(h, res, fb, 157500);
        var ok = await h.Get<BillCorrectionService>().RequestAsync(h.Ctx(h.Reception, BillCorrectionService.OpRequest),
            new(no, [new BillChangeIn("room-rate", Night: Hotel.Day1, NewRatePaise: 100000)], "Agreed rate"), Ct);
        Assert.True(ok.Value.ApprovalId > 0);
    }

    /// <summary>SF2B-FU (cap audit finding 7 note): voiding one half of a capped night is refused with the reason code SF_FOLIO_INVOICED when the OTHER half's folio is already invoiced,
    /// and nothing is posted. Reached through the services: the request is raised in house, the company folio is then invoiced (departed, paid, issued) and the stay set back in house.</summary>
    [Fact]
    public async Task SF2B_FU_voiding_one_half_of_a_pair_whose_other_folio_is_invoiced_is_refused_with_SF_FOLIO_INVOICED()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        var (res, _, fa, fb) = await CappedStayAsync(h, "104");
        var rest = await h.LongAsync($"SELECT charge_id FROM bill.charge WHERE folio_id = {fa} AND kind = 'room' AND night_rest_of_charge_id IS NOT NULL", Ct);
        var v = (await h.BillingQueries.GetFolioAsync(h.As(h.Owner), fa, Ct)).Version;
        var req = (await h.Billing.RequestAdjustmentAsync(h.As(h.Manager), Hotel.Key(), new RequestAdjustmentRequest("correction", fa, rest, 100000, "Night posted by mistake", v), Ct)).Value;
        await DepartedInvoiceAsync(h, res, fb, 210000);                                      // folio B (the cap line) is invoiced
        await h.ScalarAsync($"UPDATE inv.reservation SET status = 'InHouse' WHERE reservation_id = {res};", Ct);
        var before = await h.LongAsync($"SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {res}", Ct);
        var ex = await Assert.ThrowsAsync<HccException>(() => h.Billing.DecideApprovalAsync(h.As(h.Owner), Hotel.Key(), new DecideApprovalRequest(req.ApprovalId!.Value, true, null, req.ApprovalVersion!), Ct));
        Assert.Equal(HccErrorCode.INVALID_TRANSITION, ex.Code);
        Assert.Equal("SF_FOLIO_INVOICED", ex.Details!["reason"].GetString());
        Assert.Equal(before, await h.LongAsync($"SELECT COUNT(*) FROM bill.charge c JOIN bill.folio f ON f.folio_id = c.folio_id WHERE f.reservation_id = {res}", Ct)); // nothing posted
    }
}

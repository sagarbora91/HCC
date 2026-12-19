using Hcc.Application.Billing;
using Hcc.Application.Invoices;
using Hcc.Application.Stays;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Invoices;
using Hcc.Contracts.Stays;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Domain.Stays;

namespace Hcc.Invoices.Tests.Sql;

/// <summary>
/// [SF3-C1] A complimentary stay and its tax invoice (DEC-266; SF2B rule SFQ-8 kept, not special-cased): a folio with a posted line gets a tax invoice even at Rs 0, here the guest folio of a stay whose only room night is
/// free; the invoice shows taxable 0.00, tax 0.00. The Owner's room-rate bill correction of that night is refused COMP_BILL_CORRECTION (its approval is the record), and the same correction on an ordinary stay still
/// goes through (positive control: the existing register test).
/// </summary>
[Trait("Category", "Sql")]
public class StayComplimentaryInvoiceTests
{
    private const string HotelGstin = "27AAAAA0000A1Z2"; // fictional, valid checksum
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(long Rid, long Stay, long Folio)> FreeStayAsync(Hotel h, string room, bool laundry)
    {
        var (rid, stay, folio) = await h.SeedInHouseAsync(room, "2026-10-23", "2026-10-24", ct: Ct);
        var mark = (await h.Get<StayComplimentaryService>().MarkAsync(h.Ctx(h.Owner, StayComplimentaryService.OpMark), new MarkStayComplimentaryRequest(rid, "owner's guest"), Ct)).Value;
        Assert.Equal(("Applied", 1, 200_000L), (mark.Status, mark.Nights, mark.MemoPaise));
        // the night posts as the closing run will once part 2 hooks PostRoomNightAsync: through the posting helper
        var night = (await h.Platform.Commands.RunAsync(h.Ctx(h.Manager, "TestPostCompNight"), new { rid }, async (tx, c) =>
        {
            var header = (await h.Get<IBillingStore>().LockFolioAsync(tx, folio, c))!;
            return await h.Get<ComplimentaryNightPosting>().TryPostNightAsync(tx, h.As(h.Manager), header, new DateOnly(2026, 10, 23), new Paise(200_000), DateTime.UtcNow, c);
        }, Ct)).Value;
        Assert.Equal((0L, 0, 0L), (night!.AmountPaise, night.TaxBps, night.TaxPaise));
        if (laundry) await h.Billing.PostChargeAsync(h.As(h.Reception), Hotel.Key(), new PostChargeRequest(folio, "Laundry", 50_000), Ct); // Rs 500.00 at 18 % = Rs 590.00
        return (rid, stay, folio);
    }

    private static async Task<string> CheckoutAndInvoiceAsync(Hotel h, long stay, long folio, long pay)
    {
        await h.ScalarAsync("UPDATE inv.property SET business_date = '2026-10-24' WHERE property_id = " + h.PropertyId + ";", Ct);
        if (pay > 0) await h.PayAsync(folio, pay, "UPI", ct: Ct);
        var version = await h.VersionAsync($"SELECT row_ver FROM gst.stay WHERE stay_id = {stay}", Ct);
        await h.Stays.CheckoutStayAsync(h.Ctx(h.Reception, "CheckoutStay"), new CheckoutStayRequest(stay, version), Ct);
        var issued = await h.Get<InvoiceService>().IssueInvoiceAsync(h.Ctx(h.Owner, InvoiceService.OpIssue), new IssueInvoiceRequest("folio", folio), Ct);
        return issued.Value.InvoiceNo;
    }

    [Fact]
    public async Task SF3_COMPSTAY_a_Rs_0_folio_still_gets_its_tax_invoice_and_the_room_rate_of_a_free_night_cannot_be_corrected()
    {
        var h = await Hotel.CreateAsync(Ct);
        await using var _h = h;
        await h.ScalarAsync($"UPDATE inv.property SET gstin = '{HotelGstin}', address = N'12 Station Road, Latur (fictional)', business_date = '2026-10-23' WHERE property_id = {h.PropertyId};", Ct);
        var (_, nilStay, nilFolio) = await FreeStayAsync(h, "103", laundry: false);
        var (_, paidStay, paidFolio) = await FreeStayAsync(h, "104", laundry: true);
        var nil = await CheckoutAndInvoiceAsync(h, nilStay, nilFolio, 0);
        var mixed = await CheckoutAndInvoiceAsync(h, paidStay, paidFolio, 59_000);

        // SFQ-8 kept, not special-cased: the folio with only a free night is invoiced at Rs 0.00; the stay with a laundry charge is invoiced at Rs 500.00 + Rs 90.00 tax
        Assert.False(string.IsNullOrEmpty(nil));
        Assert.Equal((0L, 0L), (Convert.ToInt64(await h.ScalarAsync($"SELECT taxable_paise FROM ivc.invoice WHERE invoice_no = '{nil}';", Ct)), Convert.ToInt64(await h.ScalarAsync($"SELECT total_paise FROM ivc.invoice WHERE invoice_no = '{nil}';", Ct))));
        Assert.Equal((50_000L, 59_000L), (Convert.ToInt64(await h.ScalarAsync($"SELECT taxable_paise FROM ivc.invoice WHERE invoice_no = '{mixed}';", Ct)), Convert.ToInt64(await h.ScalarAsync($"SELECT total_paise FROM ivc.invoice WHERE invoice_no = '{mixed}';", Ct))));

        var svc = h.Get<BillCorrectionService>();
        // the stay with a charged extra: a room-rate correction of its free night is refused with the complimentary reason
        var refused = await Assert.ThrowsAsync<HccException>(() => svc.RequestAsync(h.Ctx(h.Reception, BillCorrectionService.OpRequest),
            new(mixed, [new BillChangeIn("room-rate", Night: new DateOnly(2026, 10, 23), NewRatePaise: 150000)], "Agreed corporate rate"), Ct));
        Assert.Equal((HccErrorCode.INVALID_TRANSITION, "COMP_BILL_CORRECTION", StayComplimentaryRules.BillCorrectionText), (refused.Code, refused.Details!["reason"].GetString()!, refused.Message));
        // positive control: another change on the same invoice (a missed laundry line) is not this refusal
        var ok = await svc.RequestAsync(h.Ctx(h.Reception, BillCorrectionService.OpRequest),
            new(mixed, [new BillChangeIn("add-line", Label: "Laundry missed at check-out", AmountPaise: 30000, GstCategory: "laundry", ServiceDate: new DateOnly(2026, 10, 23))], "Laundry slip"), Ct);
        Assert.True(ok.Value.CorrectionId > 0);
        // the nil invoice has nothing to correct at all (the existing SF_NIL_INVOICE_CORRECTION rule answers first)
        var nilRefused = await Assert.ThrowsAsync<HccException>(() => svc.RequestAsync(h.Ctx(h.Reception, BillCorrectionService.OpRequest),
            new(nil, [new BillChangeIn("room-rate", Night: new DateOnly(2026, 10, 23), NewRatePaise: 150000)], "Agreed corporate rate"), Ct));
        Assert.Equal(HccErrorCode.INVALID_TRANSITION, nilRefused.Code);
    }
}

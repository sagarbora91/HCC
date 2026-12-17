using System.Net;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF3-B1] RPQ-3 over HTTP with the real composition (real access policy, real accounting projection). The golden stay of SF-GOLDEN gets a Rs 1,000.00 Card receipt on folio A. Housekeeping is refused;
/// Reception asks to correct it to UPI (a pending approval, nothing changes); a same-method request is refused with the prototype's reason and words; the Owner approves through DecideApproval.
/// The folio read then shows the CURRENT method (UPI) with the entered-as marker (Card), and the folio figures, receipt count and amount are unchanged.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3PayCorrectTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string? ReasonOf(ErrorResponse e) => e.Details is not null && e.Details.TryGetValue("reason", out var v) ? v.GetString() : null;

    [Fact]
    public async Task SF3_PAYCORRECT_over_HTTP_Reception_asks_the_Owner_approves_and_the_folio_read_shows_the_current_method()
    {
        var fx = SfGoldenTests.Fixture();
        await using var s = await HccServer.StartAsync(SfGoldenTests.Seed, Ct);
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        var r = await SfGoldenTests.RunAsync(s, staff, fx, checkout: false);
        var paid = await Wire.CommandAsync<ReceiptResult>(staff.Owner, "RecordReceipt", new RecordReceiptRequest(r.FolioA, "payment", "Card", 100_000, "CARD-9", null), Ct);
        var before = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        var shown = before.Receipts.Single(x => x.ReceiptId == paid.ReceiptId);
        Assert.Equal(("Card", null), (shown.Tender, shown.CorrectedFrom));

        const string why = "paid by UPI, entered as card";
        await Wire.CommandFailsAsync(staff.Housekeeper, "CorrectPaymentType", new CorrectPaymentTypeRequest(paid.ReceiptId, "UPI", why, "UPI-1"), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
        var same = await Wire.CommandFailsAsync(staff.Reception, "CorrectPaymentType", new CorrectPaymentTypeRequest(paid.ReceiptId, "Card", why, "CARD-9"), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("PC_SAME_METHOD", ReasonOf(same));
        Assert.Equal("The receipt is already recorded as Card. Choose a different payment type.", same.Message);

        var req = await Wire.CommandAsync<CorrectPaymentTypeResult>(staff.Reception, "CorrectPaymentType", new CorrectPaymentTypeRequest(paid.ReceiptId, "UPI", why, "UPI-1"), Ct);
        Assert.Equal("PendingApproval", req.Status);
        var mid = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        Assert.Equal("Card", mid.Receipts.Single(x => x.ReceiptId == paid.ReceiptId).Tender); // positive control: a pending request changes nothing
        var apr = mid.Approvals.Single(a => a.ApprovalId == req.ApprovalId);
        Assert.Equal("payment-type", apr.Action);
        await Wire.CommandFailsAsync(staff.Reception, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "self", apr.Version), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);

        var decided = await Wire.CommandAsync<ApprovalResult>(staff.Owner, "DecideApproval", new DecideApprovalRequest(apr.ApprovalId, true, "UPI slip seen", apr.Version), Ct);
        Assert.Equal(("payment-type", "Executed"), (decided.Action, decided.Status));
        var after = await Wire.GetAsync<FolioView>(staff.Owner, $"/folios/{r.FolioA}", Ct);
        var now = after.Receipts.Single(x => x.ReceiptId == paid.ReceiptId);
        Assert.Equal(("UPI", "Card", 100_000L), (now.Tender, now.CorrectedFrom, now.AmountPaise));
        Assert.Equal(before.Receipts.Count, after.Receipts.Count);
        Assert.Equal(before.Totals, after.Totals);
    }
}

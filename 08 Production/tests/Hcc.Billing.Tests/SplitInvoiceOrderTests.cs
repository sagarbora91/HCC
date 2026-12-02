using Hcc.Domain.Billing;

namespace Hcc.Billing.Tests;

/// <summary>[SF2A-INVORDER] Invoice order of a split stay (owner 2 Dec 2026, SFQ-15; SF-CONTRACT §5.2): company, then Udhaar, then guest-payer folios,
/// letter (seq) order within each. Twin of the prototype's <c>sfInvoiceOrder</c> (tests/stream-sf2a-invorder.mjs).</summary>
public class SplitInvoiceOrderTests
{
    private static FolioRef F(int seq, string kind) => new(100 + seq, seq, kind, kind == "company" ? 7 : null, kind == "udhaar" ? "9800000000" : null, "Payer", null, false);

    private static int[] Order(params FolioRef[] folios) => SplitFolioRules.InInvoiceOrder(folios, f => f.PayerKind, f => f.Seq).Select(f => f.Seq).ToArray();

    [Fact]
    public void Rank_company_then_udhaar_then_group_then_guest_unknown_is_guest()
    {
        Assert.Equal(new[] { 0, 1, 2, 3, 3, 3 }, new[] { "company", "udhaar", "group", "guest", null, "other" }.Select(SplitFolioRules.InvoiceRank).ToArray());
    }

    [Fact]
    public void Two_folios_company_B_before_guest_A() => Assert.Equal(new[] { 2, 1 }, Order(F(1, "guest"), F(2, "company")));

    [Fact]
    public void Three_folios_company_C_then_udhaar_B_then_guest_A() =>
        Assert.Equal(new[] { 3, 2, 1 }, Order(F(1, "guest"), F(2, "udhaar"), F(3, "company")));

    [Fact]
    public void Four_folios_guest_payers_and_udhaar_payers_keep_letter_order_within_their_rank()
    {
        Assert.Equal(new[] { 3, 4, 1, 2 }, Order(F(1, "guest"), F(2, "guest"), F(3, "company"), F(4, "udhaar")));
        Assert.Equal(new[] { 2, 4, 1, 3 }, Order(F(3, "guest"), F(4, "udhaar"), F(1, "guest"), F(2, "udhaar")));
    }

    [Fact]
    public void Single_folio_is_unchanged() => Assert.Equal(new[] { 1 }, Order(F(1, "guest")));
}

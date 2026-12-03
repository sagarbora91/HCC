using Hcc.Contracts.Billing;
using Hcc.Reporting.Documents;

namespace Hcc.Reporting.Tests.Documents;

/// <summary>[SF2B-MEALS20] SFQ-20: the printed folio statement shows which charge a line-by-line discount or credit line reduced, each at its own rate.</summary>
public sealed class Sf2bMeals20StatementTests
{
    [Fact]
    public void A_discount_that_names_its_charge_prints_which_charge_it_reduces_and_the_rows_still_add_up_to_the_total()
    {
        var day = new DateOnly(2026, 10, 24);
        var f = new FolioView(7, 70, "In house", day, "v1",
            [new(1, "service", day, "Laundry", 50000, 1800, 9000, null, false), new(2, "service", day, "Room service food", 120000, 500, 6000, null, false),
             new(3, "discount", day, "Discount · Goodwill", -10000, 1800, -1800, null, false, AdjustsChargeId: 1),
             new(4, "discount", day, "Discount · Folio level", -5000, 500, -250, null, false)],
            [], [], new FolioTotalsView(155000, 12950, 167950, 0, 0, 0, 167950));
        var h = new FolioHeader("Asha Rao", "101", "HCC-1041", day, day.AddDays(1));
        var m = DocumentBuilders.Folio(f, h, "Hotel Parth Executive");
        var rows = m.Tables[0].Rows.Where(r => r.Cells.ContainsKey("desc")).Select(r => (string)r.Cells["desc"]!).ToList();
        Assert.Contains("Discount · Goodwill (reduces Laundry)", rows);
        Assert.Contains("Discount · Folio level", rows); // a discount of the folio as a whole prints as before
        Assert.DoesNotContain(rows, r => r.StartsWith("Discount · Folio level (", StringComparison.Ordinal));
        var goodwill = m.Tables[0].Rows.Single(r => (string?)r.Cells["desc"] == "Discount · Goodwill (reduces Laundry)");
        Assert.Equal((-10000L, 18.0), ((long)goodwill.Cells["net"]!, (double)goodwill.Cells["rate"]!)); // at the laundry line's own rate
        Assert.Equal(f.Totals.TotalPaise, m.Tables[0].Rows[^1].Cells["total"]);
    }
}

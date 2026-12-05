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

    [Fact]
    public void A_moved_in_line_reversed_by_a_plain_correction_prints_with_its_reversal_and_the_rows_add_up_to_the_total()
    {
        // stage-2 audit finding 8b: laundry moved A -> B (original 1 + move reversal 2 on A, new line 3 on B), then the moved-in line 3 reversed by a plain correction (4)
        var day = new DateOnly(2026, 10, 24);
        var f = new FolioView(8, 80, "In house", day, "v1",
            [new(3, "service", day, "Laundry", 30000, 1800, 5400, null, true, null, 1, "Moved from folio A"),
             new(4, "service", day, "Reversal of Laundry", -30000, 1800, -5400, 3, false),
             new(5, "service", day, "Room service food", 10000, 500, 500, null, false)],
            [], [], new FolioTotalsView(10000, 500, 10500, 0, 0, 0, 10500));
        var m = DocumentBuilders.Folio(f, new FolioHeader("Asha Rao", "101", "HCC-1042", day, day.AddDays(1)), "Hotel Parth Executive");
        var rows = m.Tables[0].Rows.Where(r => r.Cells.ContainsKey("desc") && !Equals(r.Cells["desc"], "Total")).ToList();
        Assert.Equal(3, rows.Count);
        Assert.Contains(rows, r => (string?)r.Cells["desc"] == "Laundry (Moved from folio A)");
        Assert.Contains(rows, r => (string?)r.Cells["desc"] == "Reversal of Laundry");
        Assert.Equal(f.Totals.TotalPaise, rows.Sum(r => (long)r.Cells["total"]!)); // the printed rows add up to the Total row
    }
}

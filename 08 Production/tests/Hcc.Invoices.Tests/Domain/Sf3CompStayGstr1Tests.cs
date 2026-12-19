using Hcc.Domain.Invoices;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;

namespace Hcc.Invoices.Tests.Domain;

/// <summary>
/// [SF3-C1] GSTR-1 and the free night (twin of the prototype's tests/stream-sf3-compstay.mjs 'check-out and the books'): a Rs 0.00 room line at 0 % is no supply value, so the invoice that carries it
/// stays in the INV series but makes no 0 % rate row and no SAC row; a mixed invoice keeps its charged lines and nothing else; control: the same Rs 0 line at 5 % would still make its own row.
/// </summary>
public class Sf3CompStayGstr1Tests
{
    private static InvoiceLine Line(int no, string sac, long taxable, int bps, long tax, GstCategory cat = GstCategory.Room)
        => new(no, no, "room", new DateOnly(2026, 10, 24), "line", cat, sac, new Paise(taxable), bps, new Paise(tax), new Paise(tax / 2), new Paise(tax - tax / 2), Paise.Zero);

    private static Gstr1Invoice Inv(string no, params InvoiceLine[] lines)
        => new(no, InvoiceDocType.TaxInvoice, SupplyType.B2C, false, new Paise(lines.Sum(l => l.Taxable.Value + l.Tax.Value)), lines);

    [Fact]
    public void A_nil_invoice_stays_in_the_INV_series_with_no_0_percent_rate_row_and_no_SAC_row()
    {
        var free = Inv("HPE/2627/0001", Line(1, "996311", 0, 0, 0), Line(2, "996311", 0, 0, 0), Line(3, "996311", 0, 0, 0));
        var r = Gstr1Summary.Build([free], []);
        Assert.Empty(r.Rates);
        Assert.Empty(r.Sac);
        var doc = Assert.Single(r.Documents);
        Assert.Equal(("INV", 1), (doc.DocType, doc.Count)); // the document is still issued and counted
        Assert.Empty(Gstr1Summary.Table12(r, [free]));
    }

    [Fact]
    public void A_mixed_invoice_reports_only_its_charged_lines_and_the_control_charged_stay_is_unchanged()
    {
        var mixed = Inv("HPE/2627/0002", Line(1, "996311", 0, 0, 0), Line(2, "999712", 50_000, 1800, 9_000, GstCategory.Other));
        var r = Gstr1Summary.Build([mixed], []);
        var rate = Assert.Single(r.Rates);
        Assert.Equal(("B2CS", 1800, 50_000L, 1), (rate.Section, rate.Bps, rate.Taxable.Value, rate.Documents));
        var sac = Assert.Single(r.Sac);
        Assert.Equal(("999712", 1800, 50_000L), (sac.Sac, sac.Bps, sac.Taxable.Value));
        Assert.Equal([("999712", 1)], Gstr1Summary.Table12(r, [mixed]).Select(x => (x.Sac, x.Quantity)).ToArray());
        // control: an ordinary night at 5 % keeps its rate row and SAC row; a Rs 0 line that carries tax is NOT nil
        var ordinary = Inv("HPE/2627/0003", Line(1, "996311", 300_000, 500, 15_000));
        var rc = Gstr1Summary.Build([ordinary], []);
        Assert.Equal([("B2CS", 500)], rc.Rates.Select(x => (x.Section, x.Bps)).ToArray());
        Assert.Equal([("996311", 500)], rc.Sac.Select(x => (x.Sac, x.Bps)).ToArray());
    }
}

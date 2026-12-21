using Hcc.Domain.Money;

namespace Hcc.Domain.Invoices;

/// <summary>An issued invoice as the GSTR-1 summary needs it. <paramref name="Cancelled"/>: a restaurant (RST) invoice whose POS bill was voided
/// (DEC-072; reversed in full by its credit note), counted as cancelled in the documents-issued table.</summary>
public sealed record Gstr1Invoice(string Number, InvoiceDocType DocType, SupplyType Supply, bool InterState, Paise Total, IReadOnlyList<InvoiceLine> Lines,
    bool Cancelled = false);

/// <summary>An issued credit note with the supply facts of its invoice.</summary>
public sealed record Gstr1CreditNote(string Number, SupplyType Supply, bool InterState, Paise InvoiceTotal, IReadOnlyList<CreditLine> Lines);

public sealed record Gstr1Row(string Section, int Bps, Paise Taxable, Paise Cgst, Paise Sgst, Paise Igst, int Documents);

public sealed record Gstr1SacRow(string Sac, int Bps, Paise Taxable, Paise Cgst, Paise Sgst, Paise Igst);

/// <summary>Table 13 row: the series' first and last number in the period, how many were issued and how many of those were cancelled
/// (net issued = Count − Cancelled).</summary>
public sealed record Gstr1DocRow(string DocType, string First, string Last, int Count, int Cancelled = 0);

public sealed record Gstr1Result(IReadOnlyList<Gstr1Row> Rates, IReadOnlyList<Gstr1SacRow> Sac, IReadOnlyList<Gstr1DocRow> Documents);

/// <summary>LF B7 (LF-CONTRACT §5, DEC-197): a bill of the legacy Lodge series (lgc.bill: plain number, before cut-over). Table 13 only.</summary>
public sealed record Gstr1LegacyBill(long Number, DateOnly Date, bool Cancelled);

/// <summary>LF B7: a Table 12 (HSN / SAC summary) row — UQC OTH, quantity = documents carrying the SAC.</summary>
public sealed record Gstr1Table12Row(string Sac, string Description, string Uqc, int Quantity, int Bps, Paise Taxable, Paise Cgst, Paise Sgst, Paise Igst);

/// <summary>
/// GSTR-1 style summary for a period (a working aid for the CA, not a return file): outward supplies by section and rate — B2B,
/// B2CL (unregistered, inter-state, invoice above <see cref="B2clThreshold"/>), B2CS (other unregistered, net of their credit notes),
/// CDNR / CDNUR (credit notes on B2B / B2CL invoices) — the SAC summary (table 12, net of credit notes) and documents issued (table 13:
/// one row per series — INV room / stay invoices, RST restaurant invoices (DEC-072), BOS, CRN — with the cancelled count).
/// Bill-of-supply lines (0 %) are reported as nil-rated under the same sections at rate 0. Thresholds: CA TO CONFIRM.
/// </summary>
public static class Gstr1Summary
{
    /// <summary>B2CL invoice-value threshold (₹1,00,000 from 1 Aug 2024, as read — CA TO CONFIRM).</summary>
    public static readonly Paise B2clThreshold = Paise.FromRupees(100_000);

    public static string SectionOf(SupplyType supply, bool interState, Paise invoiceTotal) =>
        supply == SupplyType.B2B ? "B2B" : interState && invoiceTotal > B2clThreshold ? "B2CL" : "B2CS";

    /// <summary>Label of the legacy series row in Table 13.</summary>
    public const string LegacyLabel = "Legacy Lodge bills (plain numbers, before cut-over)";

    /// <summary>LF B7: the summary with the legacy Lodge series as an 'LGC' row first in Table 13 (only when the period holds legacy bills;
    /// they never enter the rate tables or Table 12 — their GST was reported by the CA from the old software).</summary>
    /// <summary>
    /// PAP lane 5: the summary with the manual bill book row of Table 13 (MAN): total numbers = entered paper invoices + paper numbers marked cancelled in the period, cancelled = those marked numbers, net issued = entered.
    /// The row also appears when the period holds only cancelled paper numbers. Twin of the prototype's gstr1Build.
    /// </summary>
    public static Gstr1Result Build(IReadOnlyList<Gstr1Invoice> invoices, IReadOnlyList<Gstr1CreditNote> notes, IReadOnlyList<Gstr1LegacyBill> legacy, IReadOnlyList<string> manualCancelled)
    {
        ArgumentNullException.ThrowIfNull(manualCancelled);
        var r = Build(invoices, notes, legacy);
        if (manualCancelled.Count <= 0) return r;
        var docs = r.Documents.ToList();
        var at = docs.FindIndex(d => d.DocType == "MAN");
        // fix round 3 S2: first and last cover the entered AND the cancelled numbers, to match the count (total = entered + cancelled)
        var entered = invoices.Where(i => InvoiceNumbering.Code(i.DocType) == "MAN").Select(i => i.Number);
        var all = entered.Concat(manualCancelled).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var row = new Gstr1DocRow("MAN", all[0], all[^1], (at >= 0 ? docs[at].Count : 0) + manualCancelled.Count, manualCancelled.Count);
        if (at >= 0) docs[at] = row;
        else
        {
            var pos = docs.FindIndex(d => d.DocType == "CRN");
            docs.Insert(pos < 0 ? docs.Count : pos, row);
        }

        return r with { Documents = docs };
    }

    public static Gstr1Result Build(IReadOnlyList<Gstr1Invoice> invoices, IReadOnlyList<Gstr1CreditNote> notes, IReadOnlyList<Gstr1LegacyBill> legacy)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        var r = Build(invoices, notes);
        if (legacy.Count == 0) return r;
        var nos = legacy.Select(b => b.Number).Order().ToList();
        var row = new Gstr1DocRow("LGC", nos[0].ToString(System.Globalization.CultureInfo.InvariantCulture), nos[^1].ToString(System.Globalization.CultureInfo.InvariantCulture),
            nos.Count, legacy.Count(b => b.Cancelled));
        return r with { Documents = [row, .. r.Documents] };
    }

    /// <summary>LF B7: Table 12 rows (SAC description, UQC OTH, quantity = documents carrying that SAC, net of credit notes as the SAC rows).</summary>
    public static IReadOnlyList<Gstr1Table12Row> Table12(Gstr1Result result, IReadOnlyList<Gstr1Invoice> invoices)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(invoices);
        var docs = invoices.SelectMany(i => i.Lines.Where(l => !IsNil(l)).Select(l => (l.Sac, i.Number))).Distinct().GroupBy(x => x.Sac).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        return result.Sac.Select(s => new Gstr1Table12Row(s.Sac, SacDescription(s.Sac), "OTH", docs.GetValueOrDefault(s.Sac), s.Bps, s.Taxable, s.Cgst, s.Sgst, s.Igst)).ToList();
    }

    public static string SacDescription(string sac) => sac switch
    {
        "996311" => "Room or unit accommodation",
        "996331" => "Restaurant / food services",
        "999712" => "Laundry services",
        "996334" => "Banquet / event services",
        _ => "Other services",
    };

    /// <summary>SF3-C1 (twin of the prototype's gstr1.ts nil()): a Rs 0 line at 0 % with no tax.</summary>
    private static bool IsNil(InvoiceLine l) => l.Bps == 0 && l.Taxable.Value == 0 && l.Cgst.Value == 0 && l.Sgst.Value == 0 && l.Igst.Value == 0;

    public static Gstr1Result Build(IReadOnlyList<Gstr1Invoice> invoices, IReadOnlyList<Gstr1CreditNote> notes)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        ArgumentNullException.ThrowIfNull(notes);
        var rates = new Dictionary<(string, int), Acc>();
        void Add(string section, int bps, Paise t, Paise c, Paise s, Paise i, string doc)
        {
            if (!rates.TryGetValue((section, bps), out var a)) rates[(section, bps)] = a = new Acc();
            a.Add(t, c, s, i);
            a.Docs.Add(doc);
        }

        var sac = new Dictionary<(string, int), Acc>();
        void Sac(string code, int bps, Paise t, Paise c, Paise s, Paise i, int sign)
        {
            if (!sac.TryGetValue((code, bps), out var a)) sac[(code, bps)] = a = new Acc();
            a.Add(Mul(t, sign), Mul(c, sign), Mul(s, sign), Mul(i, sign));
        }

        foreach (var inv in invoices)
        {
            var section = SectionOf(inv.Supply, inv.InterState, inv.Total);
            foreach (var l in inv.Lines)
            {
                if (IsNil(l)) continue; // SF3-C1: a complimentary night (Rs 0, 0 %) is no supply value: the invoice stays in its series, but it makes no rate row and no SAC row
                Add(section, l.Bps, l.Taxable, l.Cgst, l.Sgst, l.Igst, inv.Number);
                Sac(l.Sac, l.Bps, l.Taxable, l.Cgst, l.Sgst, l.Igst, 1);
            }
        }

        foreach (var cn in notes)
        {
            var original = SectionOf(cn.Supply, cn.InterState, cn.InvoiceTotal);
            foreach (var l in cn.Lines)
            {
                // B2CS is reported net of its credit notes; B2B / B2CL credit notes go to CDNR / CDNUR.
                if (original == "B2CS") Add("B2CS", l.Bps, -l.Taxable, -l.Cgst, -l.Sgst, -l.Igst, cn.Number);
                else Add(original == "B2B" ? "CDNR" : "CDNUR", l.Bps, l.Taxable, l.Cgst, l.Sgst, l.Igst, cn.Number);
                Sac(l.Sac, l.Bps, l.Taxable, l.Cgst, l.Sgst, l.Igst, -1);
            }
        }

        string[] order = ["B2B", "B2CL", "B2CS", "CDNR", "CDNUR"];
        var rateRows = rates.OrderBy(kv => Array.IndexOf(order, kv.Key.Item1)).ThenBy(kv => kv.Key.Item2)
            .Select(kv => new Gstr1Row(kv.Key.Item1, kv.Key.Item2, kv.Value.T, kv.Value.C, kv.Value.S, kv.Value.I, kv.Value.Docs.Count)).ToList();
        var sacRows = sac.OrderBy(kv => kv.Key.Item1, StringComparer.Ordinal).ThenBy(kv => kv.Key.Item2)
            .Select(kv => new Gstr1SacRow(kv.Key.Item1, kv.Key.Item2, kv.Value.T, kv.Value.C, kv.Value.S, kv.Value.I)).ToList();
        string[] series = ["INV", "RST", "BOS", "MAN"];
        var docs = invoices.GroupBy(i => InvoiceNumbering.Code(i.DocType)).OrderBy(g => Array.IndexOf(series, g.Key))
            .Select(g => Docs(g.Key, g.Select(x => x.Number), g.Count(x => x.Cancelled)))
            .Concat(notes.Count > 0 ? [Docs("CRN", notes.Select(n => n.Number), 0)] : []).ToList();
        return new Gstr1Result(rateRows, sacRows, docs);
    }

    private sealed class Acc
    {
        public Paise T { get; private set; }

        public Paise C { get; private set; }

        public Paise S { get; private set; }

        public Paise I { get; private set; }

        public HashSet<string> Docs { get; } = new(StringComparer.Ordinal);

        public void Add(Paise t, Paise c, Paise s, Paise i)
        {
            T += t;
            C += c;
            S += s;
            I += i;
        }
    }

    private static Paise Mul(Paise p, int sign) => sign >= 0 ? p : -p;

    private static Gstr1DocRow Docs(string type, IEnumerable<string> numbers, int cancelled)
    {
        var list = numbers.OrderBy(n => n, StringComparer.Ordinal).ToList();
        return new Gstr1DocRow(type, list[0], list[^1], list.Count, cancelled);
    }
}

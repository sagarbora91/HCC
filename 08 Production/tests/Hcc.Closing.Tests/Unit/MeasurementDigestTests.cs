using Hcc.Domain.Reporting;

namespace Hcc.Closing.Tests.Unit;

/// <summary>F12 meas-digest: the Owner digest block "Measurement" (on/off, subscription, empty case, own-switch rule). Fictional data.</summary>
public sealed class MeasurementDigestTests
{
    private static readonly DateOnly D = new(2026, 10, 24);
    private static IReadOnlyDictionary<string, IReadOnlyList<MeasRedRow>> Rows() => new Dictionary<string, IReadOnlyList<MeasRedRow>>
    {
        ["meas.daily.high-balance"] = [new("meas.daily.high-balance", "rpt.money.high-balance", "Room 105 owes Rs 7,000")],
        ["meas.daily.regrets"] = [new("meas.daily.regrets", "rpt.guests.regrets-denials", "4 price regrets", "amber"), new("meas.daily.flash", "x", "foreign")],
        ["meas.daily.cashier"] = [],
    };

    [Fact]
    public void Lists_rows_red_first_and_ignores_foreign_keys()
    {
        var b = MeasurementDigest.Compose(D, Rows(), _ => true)!;
        Assert.Equal(3, b.Checked);
        Assert.Equal(["rpt.money.high-balance", "rpt.guests.regrets-denials"], b.Rows.Select(r => r.ReportId));
        Assert.Equal("Measurement exceptions: 2", MeasurementDigest.EmailLines(b)[0]);
        Assert.Equal(["Measurement exceptions 2"], MeasurementDigest.WhatsAppLines(b));
    }

    [Fact]
    public void Off_and_unsubscribed_items_are_absent()
    {
        var b = MeasurementDigest.Compose(D, Rows(), k => k != "meas.daily.high-balance", k => k != "meas.daily.regrets")!;
        Assert.Empty(b.Rows);
        Assert.Equal("  none today", MeasurementDigest.EmailLines(b)[1]);
    }

    [Fact]
    public void Everything_off_gives_no_block()
    {
        Assert.Null(MeasurementDigest.Compose(D, Rows(), _ => false));
        Assert.Empty(MeasurementDigest.EmailLines(null));
        Assert.Empty(MeasurementDigest.WhatsAppLines(null));
    }

    [Fact]
    public void SF3_COMPSTAY_S6_the_complimentary_memo_line_is_information_not_an_exception_literal_words_e_mail_only()
    {
        // twin of the prototype test '[S6] ...' (03 Prototype/tests/stream-sf3-compstay.mjs): the same literal line
        Assert.Equal("Complimentary nights posted: 1 · memo value ₹3,000", MeasurementDigest.CompMemoText(1, 300_000));
        Assert.Equal("Complimentary nights posted: 2 · memo value ₹6,500", MeasurementDigest.CompMemoText(2, 650_000));
        var rows = new Dictionary<string, IReadOnlyList<MeasRedRow>>
        {
            ["meas.daily.inventory"] = [new("meas.daily.inventory", "rpt.rooms.inventory-exceptions", "Room 104 · Complimentary without an approver"),
                new("meas.daily.inventory", "rpt.rooms.inventory-exceptions", MeasurementDigest.CompMemoText(1, 300_000), MeasurementDigest.Info)],
        };
        var b = MeasurementDigest.Compose(D, rows, _ => true)!;
        Assert.Equal(["red", "info"], b.Rows.Select(r => r.Severity));                 // the exception first, the information after
        Assert.Equal("Measurement exceptions: 1", MeasurementDigest.EmailLines(b)[0]);   // the information line is not an exception
        Assert.Contains("  [rpt.rooms.inventory-exceptions] Complimentary nights posted: 1 · memo value ₹3,000", MeasurementDigest.EmailLines(b));
        Assert.Equal(["Measurement exceptions 1"], MeasurementDigest.WhatsAppLines(b));  // a count only, no money
        // only the information line: no exception, nothing says "none today" over it
        var only = MeasurementDigest.Compose(D, new Dictionary<string, IReadOnlyList<MeasRedRow>> { ["meas.daily.inventory"] = [rows["meas.daily.inventory"][1]] }, _ => true)!;
        Assert.Equal("Measurement exceptions: 0", MeasurementDigest.EmailLines(only)[0]);
        Assert.Equal(["Measurement exceptions 0"], MeasurementDigest.WhatsAppLines(only));
    }
}

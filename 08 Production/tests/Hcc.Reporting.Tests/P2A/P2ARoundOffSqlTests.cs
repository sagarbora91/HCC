// LEFTOVERS2 audit note 1 (DEC-332): the marked paper round-off line is in no column of the room-wise report. Its own disposable database, so no other report's figures move.
// Prototype twin: 03 Prototype/tests/stream-leftovers2-roundoff.mjs.
using Hcc.Application.Reporting.Rpt;
using Hcc.Reporting.Reports.P2A;
using Hcc.Reporting.Tests.Sql;

namespace Hcc.Reporting.Tests.P2A;

[Trait("Category", "Sql")]
public sealed class P2ARoundOffSqlTests(ReportDatabase db) : IClassFixture<ReportDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Room_wise_revenue_leaves_the_marked_round_off_line_out_and_keeps_an_unmarked_correction()
    {
        await db.ScalarAsync($"""
            DECLARE @p INT = {db.PropertyId};
            INSERT inv.room_type(property_id, code, max_occupancy, name) VALUES (@p, 'CLS', 3, N'Classic');
            INSERT inv.room(property_id, room_no, room_type_id, hk_status) VALUES (@p, '101', SCOPE_IDENTITY(), 'Ready');
            INSERT inv.reservation(property_id, public_no, guest_name, arrival, departure, status, room_id, room_type_id, adults, children, source)
              SELECT @p, 'HCC-2001', N'Fictional Guest', '2026-10-23', '2026-10-24', 'InHouse', room_id, room_type_id, 1, 0, 'Direct' FROM inv.room WHERE room_no = '101';
            INSERT bill.folio(reservation_id) SELECT reservation_id FROM inv.reservation WHERE public_no = 'HCC-2001';
            DECLARE @f BIGINT = SCOPE_IDENTITY();
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise) VALUES
              (@f, 'room', '2026-10-23', N'Room night · 2026-10-23', 100000, 500, 5000), (@f, 'correction', '2026-10-23', N'Rate correction', -1000, 0, 0);
            INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise) VALUES (@f, 'correction', '2026-10-23', N'Round-off · paper invoice INV/2627/M0012', -40, 0, 0);
            INSERT bill.charge_round_off(charge_id) VALUES (SCOPE_IDENTITY());
            SELECT 1;
            """);
        var policy = new FakePolicy();
        var runner = Rig.Runner(policy, new RoomWiseRevenueReport(db.Platform));
        var raw = new Dictionary<string, string?> { ["from"] = "2026-10-23", ["to"] = "2026-10-23" };
        var r = await runner.RunAsync(new Hcc.Application.Billing.Caller(db.PropertyId, 1), RoomWiseRevenueReport.Id, raw, new RunOptions(All: true), Ct);
        var row = r.Rows.Single(x => x.Kind == ReportRowKind.Row);
        Assert.Equal(-1000L, Convert.ToInt64(row.Cells["other"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(99000L, Convert.ToInt64(row.Cells["total"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(99000L, Convert.ToInt64(r.Rows[^1].Cells["total"], System.Globalization.CultureInfo.InvariantCulture));
    }
}

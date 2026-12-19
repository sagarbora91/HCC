using System.Data;
using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Reporting.Rpt;
using Hcc.Application.Stays;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Stays;
using Hcc.Domain.Money;
using Hcc.Infrastructure.SqlServer;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Customers;
using Hcc.Infrastructure.SqlServer.Stays;
using Hcc.Infrastructure.SqlServer.Tax;
using Hcc.Reporting.Analytics;
using Hcc.Reporting.Reports.MeasDaily;
using Hcc.Reporting.Reports.P2A;

namespace Hcc.Billing.Tests.Sql;

/// <summary>[SF3-C1 fix S5] The arrival-day case in its own database (the readers class counts every stay of its database, so this stay must not share one with it).</summary>
[Trait("Category", "Sql")]
public class StayComplimentaryArrivalDayReadersSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly D24 = BillingDb.Day;

    private Caller Owner => new(db.PropertyId, Who.Owner);

    [Fact]
    public async Task SF3_COMPSTAY_fix_S5_marked_on_the_arrival_day_before_the_night_posts_nothing_is_free_yet_in_any_reader_and_after_the_night_posts_they_all_agree()
    {
        // ONE definition on both twins: a stay is complimentary in the readers when it has a POSTED free night (a live Rs 0 room line with a memo row); the record gives the approver and the reason.
        // Twin of the prototype test 'readers: ...' (marked, not yet posted: Comps 0, no exceptions row, no study row; then posted: all three).
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var comp = new SqlStayComplimentaryStore(cf);
        var posting = new ComplimentaryNightPosting(comp, billingStore, gst);
        var resolver = new Hcc.Application.Tax.GstRateResolver(gst);
        var svc = new StayComplimentaryService(db.Runner, db.Policy, billingStore, comp, posting, resolver, db.Clock, gst);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, resolver, db.Clock, gst, lf: new LfApprovalDecisions([svc]), complimentary: posting);
        var type = await db.LongAsync("SELECT TOP (1) room_type_id FROM inv.room_type WHERE property_id = @p;", ("@p", SqlDbType.Int, db.PropertyId));
        var roomId = await db.LongAsync("INSERT inv.room(property_id, room_no, room_type_id) OUTPUT INSERTED.room_id VALUES (@p, '104', @t);", ("@p", SqlDbType.Int, db.PropertyId), ("@t", SqlDbType.BigInt, type));
        var (rid, folio) = await db.NewFolioAsync("InHouse", D24, D24.AddDays(2));
        await db.ScalarAsync("UPDATE inv.reservation SET nightly_rate_paise = 300000, room_id = @room WHERE reservation_id = @x;", ("@room", SqlDbType.BigInt, roomId), ("@x", SqlDbType.BigInt, rid));
        db.Stays[rid] = (folio, 300_000);
        var no = (string)(await db.ScalarAsync("SELECT public_no FROM inv.reservation WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)))!;
        var platform = new SqlPlatform(db.Options);
        await svc.MarkAsync(new CommandContext(db.PropertyId, Who.Manager, StayComplimentaryService.OpMark, BillingDb.Key()), new MarkStayComplimentaryRequest(rid, "owner's guest"), Ct);

        async Task<(long Comps, string[] Rooms, bool InStudy)> ReadAsync()
        {
            var flash = await new ManagerFlashReport(platform).SelectAsync(Owner, new BoundParams(new Dictionary<string, string>(), D24, D24), Ct);
            var inv = await new InventoryExceptionsReport(platform).SelectAsync(Owner, new BoundParams(new Dictionary<string, string>(), D24, D24), Ct);
            var input = await new SqlAnalyticsInputSource(platform).LoadAsync(db.PropertyId, D24, Ct);
            return (Convert.ToInt64(flash.Rows.Single(x => (string?)x.Cells["kpi"] == "Comps").Cells["cntActual"]),
                [.. inv.Rows.Where(r => (string?)r.Cells["kind"] == "complimentary").Select(r => (string)r.Cells["room"]!)], input.Stays.Single(x => x.Id == no).Complimentary);
        }

        var before = await ReadAsync();
        Assert.Null(await Hcc.Reporting.Reports.MeasDigest.MeasReportDigestSource.CompMemoRowAsync(platform, db.PropertyId, D24, Ct)); // marked, not posted: no line
        Assert.DoesNotContain("104", before.Rooms);   // marked, nothing posted yet: not in the exceptions report
        Assert.False(before.InStudy);                  // and not in the study
        await billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(rid, D24), Ct);   // the night run posts the free night through the real service
        var after = await ReadAsync();
        Assert.Equal(before.Comps + 1, after.Comps);   // Comps +1 the moment the night posts
        Assert.Contains("104", after.Rooms);
        Assert.True(after.InStudy);
        // S6 (D-3): the Owner digest's one memo line for the business day = the free nights POSTED that day and their memo value (nothing before the night posts)
        Assert.Null(await Hcc.Reporting.Reports.MeasDigest.MeasReportDigestSource.CompMemoRowAsync(platform, db.PropertyId, D24.AddDays(-1), Ct));
        var line = await Hcc.Reporting.Reports.MeasDigest.MeasReportDigestSource.CompMemoRowAsync(platform, db.PropertyId, D24, Ct);
        Assert.NotNull(line);
        Assert.Equal(("meas.daily.inventory", "rpt.rooms.inventory-exceptions", "info", "Complimentary nights posted: 1 · memo value ₹3,000"), (line!.Key, line.ReportId, line.Severity, line.Text));
    }
}

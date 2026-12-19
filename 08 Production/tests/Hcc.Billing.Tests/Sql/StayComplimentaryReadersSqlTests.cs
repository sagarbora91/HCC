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

/// <summary>
/// [SF3-C1] How the readers count a complimentary night (DEC-266; design note section 7), on real SQL rows written by the real service. Three stays on the 24th-26th of the fixture month, all in house:
/// S (room 101, Rs 3,000.00) marked free for all three nights; K (room 102, Rs 2,000.00) never marked; M (room 103, Rs 3,000.00) charged on the 24th, free from the 25th. A complimentary night counts as OCCUPANCY
/// and as a complimentary night (once), never as a night sold or a charged night, never in ADR or revenue; the memo value is shown beside, never added.
/// </summary>
[Trait("Category", "Sql")]
public class StayComplimentaryReadersSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly D24 = BillingDb.Day;

    private Caller Owner => new(db.PropertyId, Who.Owner);

    private async Task<(long S, long K, long M)> WorldAsync()
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var comp = new SqlStayComplimentaryStore(cf);
        var posting = new ComplimentaryNightPosting(comp, billingStore, gst);
        var resolver = new Hcc.Application.Tax.GstRateResolver(gst);
        var svc = new StayComplimentaryService(db.Runner, db.Policy, billingStore, comp, posting, resolver, db.Clock, gst);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, resolver, db.Clock, gst, lf: new LfApprovalDecisions([svc]));

        await db.ScalarAsync("""
            IF NOT EXISTS (SELECT 1 FROM plat.app_user WHERE user_id = 2)
            BEGIN
              SET IDENTITY_INSERT plat.app_user ON;
              INSERT plat.app_user(user_id, property_id, login_name, display_name, created_utc) VALUES (2, @p, 'cmp.manager', N'Manager Comp (fictional)', SYSUTCDATETIME());
              SET IDENTITY_INSERT plat.app_user OFF;
            END
            """, ("@p", SqlDbType.Int, db.PropertyId));
        var type = await db.LongAsync("SELECT TOP (1) room_type_id FROM inv.room_type WHERE property_id = @p;", ("@p", SqlDbType.Int, db.PropertyId));
        async Task<(long Rid, long Folio)> Stay(string room, long rate)
        {
            var roomId = await db.LongAsync("INSERT inv.room(property_id, room_no, room_type_id) OUTPUT INSERTED.room_id VALUES (@p, @n, @t);", ("@p", SqlDbType.Int, db.PropertyId), ("@n", SqlDbType.VarChar, room), ("@t", SqlDbType.BigInt, type));
            var (rid, folio) = await db.NewFolioAsync("InHouse", D24, D24.AddDays(3));
            await db.ScalarAsync("UPDATE inv.reservation SET nightly_rate_paise = @r, room_id = @room WHERE reservation_id = @x;", ("@r", SqlDbType.BigInt, rate), ("@room", SqlDbType.BigInt, roomId), ("@x", SqlDbType.BigInt, rid));
            db.Stays[rid] = (folio, rate);
            return (rid, folio);
        }

        var s = await Stay("101", 300_000);
        var k = await Stay("102", 200_000);
        var m = await Stay("103", 300_000);
        var mgr = new CommandContext(db.PropertyId, Who.Manager, StayComplimentaryService.OpMark, BillingDb.Key());
        await svc.MarkAsync(mgr, new MarkStayComplimentaryRequest(s.Rid, "owner's guest"), Ct);
        await billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(k.Rid, D24), Ct);
        await billing.PostRoomNightAsync(db.As(Who.Manager), BillingDb.Key(), new PostRoomNightRequest(m.Rid, D24), Ct);
        await PostCompAsync(posting, billingStore, s.Rid, 0, 300_000);
        // M: night 1 charged (above), then stopped being charged from the 25th: the business day moves, the Manager marks, the free nights post
        await db.SetBusinessDateAsync(D24.AddDays(1));
        try
        {
            await svc.MarkAsync(new CommandContext(db.PropertyId, Who.Manager, StayComplimentaryService.OpMark, BillingDb.Key()), new MarkStayComplimentaryRequest(m.Rid, "guest of the house"), Ct);
        }
        finally { await db.SetBusinessDateAsync(D24); }
        await PostCompAsync(posting, billingStore, s.Rid, 1, 300_000);
        await PostCompAsync(posting, billingStore, s.Rid, 2, 300_000);
        await PostCompAsync(posting, billingStore, m.Rid, 1, 300_000);
        await PostCompAsync(posting, billingStore, m.Rid, 2, 300_000);
        return (s.Rid, k.Rid, m.Rid);
    }

    private async Task PostCompAsync(ComplimentaryNightPosting posting, SqlBillingStore store, long rid, int dayOffset, long rate)
    {
        var date = D24.AddDays(dayOffset);
        var r = (await db.Runner.RunAsync(new CommandContext(db.PropertyId, Who.Manager, "TestPostCompNight", BillingDb.Key()), new { rid, date }, async (tx, c) =>
        {
            var folio = await store.FolioIdForReservationAsync(tx, rid, c) ?? throw new InvalidOperationException("no folio");
            var header = (await store.LockFolioAsync(tx, folio, c))!;
            return await posting.TryPostNightAsync(tx, db.As(Who.Manager), header, date, new Paise(rate), db.Clock.GetUtcNow().UtcDateTime, c);
        }, Ct)).Value;
        Assert.NotNull(r);
    }

    [Fact]
    public async Task SF3_COMPSTAY_readers_count_a_free_night_as_occupancy_and_a_complimentary_night_once_never_as_a_charged_night_or_revenue()
    {
        var (s, k, m) = await WorldAsync();
        var platform = new SqlPlatform(db.Options);
        string No(long rid) => (string)(db.ScalarAsync("SELECT public_no FROM inv.reservation WHERE reservation_id = @r", ("@r", SqlDbType.BigInt, rid)).GetAwaiter().GetResult())!;

        // Flash of the 24th: 3 rooms slept of 3 in service; ADR = room revenue / CHARGED nights = (0 + 2,000.00 + 3,000.00) / 2 = Rs 2,500.00 (S is not a charged night); RevPAR over the 3 rooms; one complimentary room
        var flash = await new ManagerFlashReport(platform).SelectAsync(Owner, new BoundParams(new Dictionary<string, string>(), D24, D24), Ct);
        object? Kpi(string kpi, string col) => flash.Rows.Single(x => (string?)x.Cells["kpi"] == kpi).Cells[col];
        Assert.Equal((100.0, 250_000L, 166_667L, 1L), (Convert.ToDouble(Kpi("Occupancy %", "pctActual")), Convert.ToInt64(Kpi("ADR", "amtActual")), Convert.ToInt64(Kpi("RevPAR", "amtActual")), Convert.ToInt64(Kpi("Comps", "cntActual"))));
        Assert.Equal(3L, Convert.ToInt64(Kpi("In-house", "cntActual")));
        Assert.DoesNotContain(flash.Rows, r => (string?)r.Cells["kpi"] == "Comps (pending DEC-266)");

        // Inventory exceptions (the 24th: the stays that touch it, with ALL their live free nights): a row per complimentary stay with the approver, the reason, the nights and the memo value; the control stay K has none
        var inv = await new InventoryExceptionsReport(platform).SelectAsync(Owner, new BoundParams(new Dictionary<string, string>(), D24, D24), Ct); // a report cannot run past the business date
        var comps = inv.Rows.Where(r => (string?)r.Cells["kind"] == "complimentary").OrderBy(r => (string)r.Cells["room"]!, StringComparer.Ordinal).ToArray();
        Assert.Equal(["101", "103"], comps.Select(r => (string)r.Cells["room"]!).ToArray());
        Assert.Equal(("Manager Comp (fictional)", "owner's guest", 3L, 900_000L, ""), ((string)comps[0].Cells["approver"]!, (string)comps[0].Cells["reason"]!, Convert.ToInt64(comps[0].Cells["nights"]), Convert.ToInt64(comps[0].Cells["memo"]), (string)comps[0].Cells["exception"]!));
        Assert.Equal((2L, 600_000L), (Convert.ToInt64(comps[1].Cells["nights"]), Convert.ToInt64(comps[1].Cells["memo"]))); // M: only its two free nights; the charged first night is not memo
        Assert.DoesNotContain(inv.Rows, r => (string?)r.Cells["room"] == "102");

        // Room-wise revenue: the free nights are a column of their own, never "nights sold"; revenue is 0 for S and the memo is nowhere in it
        var rw = await new RoomWiseRevenueReport(platform).SelectAsync(Owner, new BoundParams(new Dictionary<string, string> { ["groupBy"] = "room" }, D24, D24.AddDays(2)), Ct);
        object? Cell(string room, string col) => rw.Rows.Single(r => (string?)r.Cells["name"] == room).Cells[col];
        Assert.Equal((0L, 3L, 0L), (Convert.ToInt64(Cell("101", "nights")), Convert.ToInt64(Cell("101", "compNights")), Convert.ToInt64(Cell("101", "total"))));
        Assert.Equal((1L, 0L, 200_000L), (Convert.ToInt64(Cell("102", "nights")), Convert.ToInt64(Cell("102", "compNights")), Convert.ToInt64(Cell("102", "total"))));
        Assert.Equal((1L, 2L, 300_000L), (Convert.ToInt64(Cell("103", "nights")), Convert.ToInt64(Cell("103", "compNights")), Convert.ToInt64(Cell("103", "total"))));

        // The study input: S and M are complimentary with their approver, reason and memo; K is not; the zero-rate study lists ONE event per stay under "Complimentary", with the memo as the expected charge
        var input = await new SqlAnalyticsInputSource(platform).LoadAsync(db.PropertyId, D24, Ct);
        var sIn = input.Stays.Single(x => x.Id == No(s));
        Assert.Equal((true, 3, 900_000L, "Manager Comp (fictional)", "owner's guest"), (sIn.Complimentary, sIn.CompNights, sIn.CompMemoPaise, sIn.CompApprover, sIn.CompReason));
        Assert.False(input.Stays.Single(x => x.Id == No(k)).Complimentary);
        Assert.True(input.Stays.Single(x => x.Id == No(m)).Complimentary);
        var study = LegacyZero.ZeroRateComplimentary(input, new AnParams(Fy: "2026-27"));
        var events = study.Sections!.Single(t => t.Key == "zero-events").Rows;
        Assert.Equal([No(s), No(m)], events.Where(e => (string?)e.Cells["category"] == "Complimentary").Select(e => (string)e.Cells["stay"]!).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Equal(900_000L, Convert.ToInt64(events.Single(e => (string)e.Cells["stay"]! == No(s)).Cells["expected"]));
        Assert.DoesNotContain(events, e => (string)e.Cells["stay"]! == No(k));
        Assert.Equal(events.Count, events.Select(e => (string)e.Cells["stay"]!).Distinct().Count()); // one event per stay

        // The customer's average rate counts charged nights only: M = Rs 3,000.00 (not Rs 1,000.00 over its three nights), S has none, K = Rs 2,000.00
        var crm = await new SqlCustomerReadStore(new SqlConnectionFactory(db.Options)).LoadAsync(db.PropertyId, Ct);
        long Avg(long rid) => crm.Stays.Single(x => x.ReservationId == rid).RatePaise;
        Assert.Equal((0L, 200_000L, 300_000L), (Avg(s), Avg(k), Avg(m)));
    }
}

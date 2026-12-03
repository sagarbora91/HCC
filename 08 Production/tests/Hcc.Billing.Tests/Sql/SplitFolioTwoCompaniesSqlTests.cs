using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Billing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Errors;
using Hcc.Domain.Groups;
using Hcc.Domain.Money;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Tax;
using static Hcc.Billing.Tests.Harness.Assertions;

namespace Hcc.Billing.Tests.Sql;

/// <summary>[SF2B-TWOCO] SFQ-13 / SFQ-14 on SQL Server (migration 4957): a stay holds one live folio per company; the Manager's Rs 10,000 approval limit of company credit counts per
/// company folio (two folios of Rs 6,825 pass, one of Rs 12,600 needs the Owner); the posting guard watches every company folio; the same company twice is refused by the service and the index.</summary>
[Trait("Category", "Sql")]
public class SplitFolioTwoCompaniesSqlTests(BillingDb db) : IClassFixture<BillingDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class RoomyGuard(string name) : ICompanyCreditGuard
    {
        public Task<CompanyRow> LockAsync(ICommandTransaction tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyRow(companyId, propertyId, name, null, null, null, null, null, new Dictionary<string, long>(), 500_000_000, "v", true));

        public Task<CompanyExposure> ExposureAsync(ICommandTransaction? tx, int propertyId, long companyId, CancellationToken ct = default) =>
            Task.FromResult(new CompanyExposure(Paise.Zero, Paise.Zero, Paise.Zero, []));
    }

    private (SqlSplitFolioStore Store, SplitFolioService Folios, BillingService Billing) Rig()
    {
        var cf = new SqlConnectionFactory(db.Options);
        var billingStore = new SqlBillingStore(cf);
        var gst = new SqlGstMasterStore(cf);
        var guard = new RoomyGuard("Company");
        var store = new SqlSplitFolioStore(cf, billingStore, guard);
        var billing = new BillingService(db.Runner, billingStore, db.Policy, db.Stays, new Hcc.Application.Tax.GstRateResolver(gst), db.Clock, gst, split: store, credit: guard);
        return (store, new SplitFolioService(db.Runner, db.Policy, store, db.Clock), billing);
    }

    private CommandContext Ctx(string op) => new(db.PropertyId, Who.Manager, op, BillingDb.Key());

    private async Task<long> CompanyAsync() => await db.LongAsync("""
        INSERT grp.company_account(property_id, name, gstin, credit_limit_paise, created_by, created_utc)
        OUTPUT INSERTED.company_id VALUES (@p, @n, '27AAACD1111A1Z1', 500000000, 1, SYSUTCDATETIME());
        """, ("@p", System.Data.SqlDbType.Int, db.PropertyId), ("@n", System.Data.SqlDbType.NVarChar, "Two Co " + Guid.NewGuid().ToString("N")[..6]));

    [Fact]
    public async Task SF2B_TWOCO_Manager_approval_limit_counts_per_company_folio_two_folios_of_6825_pass_one_of_12600_needs_the_Owner()
    {
        var (_, folios, billing) = Rig();
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
        db.Stays[rid] = (fa, 300_000);
        var (x, y, z) = (await CompanyAsync(), await CompanyAsync(), await CompanyAsync());
        var b = (await folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", x, null, null, null, [], "X"), Ct)).Value;
        var c = (await folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", y, null, null, null, [], "Y"), Ct)).Value;
        var d = (await folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", z, null, null, null, [], "Z"), Ct)).Value;
        Assert.Equal(["B", "C", "D"], new[] { b.Letter, c.Letter, d.Letter });

        // B and C: 6,500 + 5 % = 6,825 each (together 13,650: over the Manager's 10,000, but the limit counts per company folio)
        var lb = (await billing.PostChargeAsync(db.As(Who.Reception), BillingDb.Key(), new PostChargeRequest(b.FolioId, "Banquet extra", 650_000, "food", ExplicitFolio: true), Ct)).Value;
        var lc = (await billing.PostChargeAsync(db.As(Who.Reception), BillingDb.Key(), new PostChargeRequest(c.FolioId, "Banquet extra", 650_000, "food", ExplicitFolio: true), Ct)).Value;
        var ld = (await billing.PostChargeAsync(db.As(Who.Reception), BillingDb.Key(), new PostChargeRequest(d.FolioId, "Banquet big", 1_200_000, "food", ExplicitFolio: true), Ct)).Value;
        Assert.Equal((682_500L, 682_500L, 1_260_000L), (lb.AmountPaise + lb.TaxPaise, lc.AmountPaise + lc.TaxPaise, ld.AmountPaise + ld.TaxPaise));

        foreach (var (folio, version, amount) in new[] { (b.FolioId, lb.FolioVersion, 682_500L), (c.FolioId, lc.FolioVersion, 682_500L) })
        {
            var req = await billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("credit", folio, null, amount, "Company credit", version), Ct);
            var ok = await billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(req.Value.ApprovalId!.Value, true, null, req.Value.ApprovalVersion!), Ct);
            Assert.Equal("Approved", ok.Value.Status); // each company folio is within the Manager's limit on its own
        }

        var big = await billing.RequestAdjustmentAsync(db.As(Who.Reception), BillingDb.Key(), new RequestAdjustmentRequest("credit", d.FolioId, null, 1_260_000, "Company credit", ld.FolioVersion), Ct);
        await Fails(HccErrorCode.APPROVAL_REQUIRED, () => billing.DecideApprovalAsync(db.As(Who.Manager), BillingDb.Key(), new DecideApprovalRequest(big.Value.ApprovalId!.Value, true, null, big.Value.ApprovalVersion!), Ct));
        var owner = await billing.DecideApprovalAsync(db.As(Who.Owner), BillingDb.Key(), new DecideApprovalRequest(big.Value.ApprovalId!.Value, true, null, big.Value.ApprovalVersion!), Ct);
        Assert.Equal("Approved", owner.Value.Status);
    }

    [Fact]
    public async Task SF2B_TWOCO_the_same_company_twice_is_refused_by_the_service_and_the_index_two_different_companies_are_allowed()
    {
        var (store, folios, _) = Rig();
        var (rid, fa) = await db.NewFolioAsync("InHouse", BillingDb.Day, BillingDb.Day.AddDays(3));
        db.Stays[rid] = (fa, 300_000);
        var (x, y) = (await CompanyAsync(), await CompanyAsync());
        await folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", x, null, null, null, ["room"], "X"), Ct);
        await folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", y, null, null, null, ["extras"], "Y"), Ct);
        var twice = await Assert.ThrowsAsync<HccException>(() => folios.OpenAsync(Ctx(SplitFolioService.OpOpen), new OpenFolioRequest(rid, "company", x, null, null, null, [], "X again"), Ct));
        Assert.Equal("SF_COMPANY_TWICE", twice.Details!["reason"].GetString());
        Assert.Equal(2, await db.LongAsync("SELECT COUNT(*) FROM bill.folio WHERE reservation_id = @r AND payer_kind = 'company' AND removed_utc IS NULL", ("@r", System.Data.SqlDbType.BigInt, rid)));
        // the database says the same, around the application
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.LongAsync(
            "INSERT bill.folio(reservation_id, folio_seq, payer_kind, payer_company_id, payer_name) OUTPUT INSERTED.folio_id VALUES (@r, 4, 'company', @c, N'dup')",
            ("@r", System.Data.SqlDbType.BigInt, rid), ("@c", System.Data.SqlDbType.BigInt, x)));
        Assert.Contains("UX_folio_one_per_company", ex.ToString(), StringComparison.Ordinal);
        // the watch of the posting guard names one folio per company, in company-id order
        var watches = await new DbTx(db).WatchesAsync(store, rid);
        Assert.Equal(new[] { x, y }.Order().ToArray(), watches.Select(w => w.CompanyId).ToArray());
    }

    /// <summary>Runs the posting guard's Before step inside a real command transaction (it locks the stay first).</summary>
    private sealed class DbTx(BillingDb db)
    {
        public async Task<IReadOnlyList<CompanyFolioPostingGuard.Watch>> WatchesAsync(SqlSplitFolioStore store, long reservationId)
        {
            IReadOnlyList<CompanyFolioPostingGuard.Watch>? got = null;
            await db.Runner.RunAsync(new CommandContext(db.PropertyId, Who.Manager, "TestWatch", BillingDb.Key()), new { reservationId }, async (tx, c) =>
            {
                got = await CompanyFolioPostingGuard.BeforeAsync(store, tx, db.PropertyId, reservationId, c);
                await tx.AuditAsync("TEST_WATCH", "reservation-" + reservationId, "posting guard watches", c);
                return new { ok = true };
            }, Ct);
            return got ?? [];
        }
    }
}

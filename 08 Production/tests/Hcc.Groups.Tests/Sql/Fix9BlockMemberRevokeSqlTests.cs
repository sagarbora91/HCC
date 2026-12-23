using Hcc.Application.Billing;
using Hcc.Application.Stays;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Stays;
using Hcc.Domain.Errors;
using Hcc.Groups.Tests.Harness;
using Hcc.Infrastructure.SqlServer.Billing;
using Hcc.Infrastructure.SqlServer.Closing;
using Hcc.Infrastructure.SqlServer.Stays;
using Hcc.Infrastructure.SqlServer.Tax;

namespace Hcc.Groups.Tests.Sql;

/// <summary>
/// FIX9 D32-10 (v32 test): stopping a free stay of a member of a bill-to-company group block was not checked against the company limit: the member is counted under the group master, not under "stay", and the
/// reservation has no company of its own. World of <see cref="CompanyCreditSqlTests"/>: HCC-1044 / HCC-1048 in house 23-26 Oct at Rs 2,000 a night, business date 24 Oct, group GB-1 billed to a company account.
/// Rule as everywhere: refused only when the revoke raises the company's exposure beyond its limit; no override; nothing saved. Prototype twin: 03 Prototype/tests/sync-zz-fix9.mjs (D32-10).
/// </summary>
[Trait("Category", "Sql")]
public sealed class Fix9BlockMemberRevokeSqlTests
{
    private const string Co = "Deccan Pharma Distributors (fictional)";

    private static StayComplimentaryService Svc(GroupWorld w)
    {
        var cf = w.Platform.Connections;
        var gst = new SqlGstMasterStore(cf);
        var comp = new SqlStayComplimentaryStore(cf);
        return new StayComplimentaryService(w.Platform.Commands, w.Policy, w.BillingStore, comp, new ComplimentaryNightPosting(comp, w.BillingStore, gst), new GstRateResolver(gst), w.Clock, gst,
            split: w.SplitStore, credit: w.Credit);
    }

    /// <summary>The group billed to a company account (limit <paramref name="limit"/>), HCC-1044 made complimentary from tonight. Returns the company id and the service.</summary>
    private static async Task<(long CompanyId, StayComplimentaryService Svc)> FreeMemberAsync(GroupWorld w, long limit) => (await FreeMemberWithGroupAsync(w, limit)) is var r ? (r.CompanyId, r.Svc) : default;

    private static async Task<(long CompanyId, StayComplimentaryService Svc, long GroupId)> FreeMemberWithGroupAsync(GroupWorld w, long limit)
    {
        var id = (await w.Companies.SaveAsync(w.Ctx("owner"), new SaveCompanyRequest(null, null, Co, CreditLimitPaise: 50_000_000))).Value.CompanyId;
        var group = (await w.CreditGroups.CreateAsync(w.Ctx("reception"), new CreateGroupRequest("Deccan Pharma regional review", w.Gb1, "Rahul Joshi", Co, "Rahul Joshi", CompanyId: id))).Value;
        var svc = Svc(w);
        await svc.MarkAsync(w.Ctx("owner"), new MarkStayComplimentaryRequest(w.Res["HCC-1044"], "owner's guest"), TestContext.Current.CancellationToken);
        if (limit != 50_000_000) await w.Companies.SetLimitAsync(w.Ctx("owner"), new SetCompanyLimitRequest(id, limit));
        return (id, svc, group.GroupId);
    }

    private static async Task<long> TotalAsync(GroupWorld w, long companyId) => (await w.Credit.ExposureAsync(null, w.PropertyId, companyId, TestContext.Current.CancellationToken)).Total.Value;

    private static Task<StayComplimentaryResult> RevokeAsync(GroupWorld w, StayComplimentaryService svc, string who = "owner") =>
        svc.RevokeAsync(w.Ctx(who), new RevokeStayComplimentaryRequest(w.Res["HCC-1044"], "guest will pay from tonight"), TestContext.Current.CancellationToken).ContinueWith(t => t.Result.Value, TestContext.Current.CancellationToken);

    private static async Task<long> RecordsAsync(GroupWorld w) => await w.LongAsync($"SELECT COUNT(*) FROM gst.stay_complimentary WHERE reservation_id = {w.Res["HCC-1044"]};");

    [Fact]
    public async Task Server_a_block_member_is_counted_under_the_group_master_only_once_its_lines_are_routed_so_stopping_the_free_stay_does_not_move_the_company_exposure_and_needs_no_check_here()
    {
        // DEC-076 (CompanyCredit estimate): a member of an open group master is left out of the company's OpenStays and counted through the MASTER (routed lines only). Stopping the free stay re-posts its
        // nights on the member's own folio; the company exposure moves when those lines are routed to the master (ApplyGroupRouting, which the credit guard already refuses beyond the limit, see
        // CompanyCreditSqlTests). So at the revoke the figure is the same before and after, whatever the limit, and nothing may be refused (the prototype, which counts the unrouted member, checks at the revoke).
        await using var w = await GroupWorld.CreateAsync();
        var (company, svc) = await FreeMemberAsync(w, 1_000);                                                 // limit Rs 10
        var before = await TotalAsync(w, company);
        var records = await RecordsAsync(w);
        await RevokeAsync(w, svc);
        Assert.Equal(before, await TotalAsync(w, company));                                                   // unchanged: nothing routed
        Assert.Equal(records + 1, await RecordsAsync(w));
    }

    [Fact]
    public async Task Server_through_an_approval_the_stop_of_a_block_member_passes_for_the_same_reason_and_a_group_not_billed_to_a_company_is_untouched()
    {
        await using var w = await GroupWorld.CreateAsync();
        var (company, svc) = await FreeMemberAsync(w, 1_000);
        var req = await RevokeAsync(w, svc, "reception");                                                     // Reception only asks
        Assert.True(req.ApprovalId > 0);
        var before = await TotalAsync(w, company);
        await Decide(w, svc, req.ApprovalId);
        Assert.Equal(before, await TotalAsync(w, company));
        Assert.Equal(2L, await RecordsAsync(w));

        await using var g = await GroupWorld.CreateAsync();
        await g.CreateGb1Async();                                                                              // free-text company, no account
        var svc2 = Svc(g);
        await svc2.MarkAsync(g.Ctx("owner"), new MarkStayComplimentaryRequest(g.Res["HCC-1044"], "owner's guest"), TestContext.Current.CancellationToken);
        await RevokeAsync(g, svc2);
        Assert.Equal(2L, await RecordsAsync(g));
    }

    [Fact]
    public async Task Server_with_routed_charges_the_baseline_is_above_zero_a_revoke_leaves_it_unchanged_and_routing_new_lines_beyond_the_limit_after_the_revoke_is_refused()
    {
        await using var w = await GroupWorld.CreateAsync();
        var (company, svc, group) = await FreeMemberWithGroupAsync(w, 50_000_000);
        Assert.Equal(2, (await w.CreditGroups.ApplyRoutingAsync(w.Ctx("reception"), new ApplyGroupRoutingRequest(group))).Value.Routed);   // the posted 23 Oct night (room + its tax) → master
        var baseline = await TotalAsync(w, company);
        Assert.True(baseline > 0, $"routed charges count under the master ({baseline})");

        await RevokeAsync(w, svc);                                                                              // the stop moves nothing: its nights are not posted and not routed
        Assert.Equal(baseline, await TotalAsync(w, company));

        // a laundry line after the revoke, then a limit at exactly the current figure: re-routing it to the master would go beyond it → refused, nothing routed
        var laundry = (await w.CreditBilling.PostChargeAsync(w.Caller("reception"), Guid.NewGuid().ToString("N"), new PostChargeRequest(w.Folio["HCC-1044"], "Laundry · shirts", 50_000, "laundry"))).Value.ChargeId;
        await w.Companies.SetLimitAsync(w.Ctx("owner"), new SetCompanyLimitRequest(company, baseline));
        var routes = await w.LongAsync($"SELECT COUNT(*) FROM grp.line_route WHERE group_id = {group};");
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, async () => await w.CreditGroups.RerouteAsync(w.Ctx("reception"), new RerouteGroupChargeRequest(group, await w.VersionAsync(group), laundry, "master", "master", "Company pays laundry")));
        Assert.Contains("Credit limit exceeded for " + Co, ex.Message, StringComparison.Ordinal);
        Assert.Equal(routes, await w.LongAsync($"SELECT COUNT(*) FROM grp.line_route WHERE group_id = {group};"));
        Assert.Equal(baseline, await TotalAsync(w, company));
    }

    private static async Task Decide(GroupWorld w, StayComplimentaryService svc, long approvalId)
    {
        var gst = new SqlGstMasterStore(w.Platform.Connections);
        var billing = new BillingService(w.Platform.Commands, w.BillingStore, w.Policy, new NoStayNights(), new GstRateResolver(gst), w.Clock, gst, new SqlBusinessDayGuard(), credit: w.Credit, split: w.SplitStore,
            lf: new LfApprovalDecisions([svc]));
        var version = (await w.Folios.GetFolioAsync(w.Caller("owner"), w.Folio["HCC-1044"])).Approvals.Single(a => a.ApprovalId == approvalId).Version;
        await billing.DecideApprovalAsync(w.Caller("owner"), Guid.NewGuid().ToString("N"), new DecideApprovalRequest(approvalId, true, null, version), TestContext.Current.CancellationToken);
    }
}

using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Domain.Errors;
using Hcc.Groups.Tests.Harness;

namespace Hcc.Groups.Tests.Sql;

/// <summary>
/// SF2B-GRPSPLIT (owner 2 Dec 2026, SFQ-10; DEC-303 / DEC-304): a group member may be split. Only folio A talks to the group; a line on folio B–D is paid by its
/// own payer and never takes a master share; the group's own company may not also pay a folio of a member; a master-routed line is re-routed before it moves.
/// World = the GB-1 golden (two members HCC-1044 / HCC-1048, room night 23 Oct Rs 2,000 + 5 % GST, Rs 2,000 paid each, business date 24 Oct) with the group
/// billed to Deccan (X); the second member's extras are paid by Marathwada (Y) on folio B. Figures worked by hand in the comments.
/// </summary>
[Trait("Category", "Sql")]
public sealed class GroupSplitFolioSqlTests : IAsyncLifetime
{
    private GroupWorld _w = null!;

    public async ValueTask InitializeAsync() => _w = await GroupWorld.CreateAsync();

    public async ValueTask DisposeAsync() => await _w.DisposeAsync();

    private const string Deccan = "Deccan Pharma Distributors (fictional)", Marathwada = "Marathwada Steels Ltd (fictional)";
    private const string Dev = "HCC-1048", Arjun = "HCC-1044";

    private static string Key() => Guid.NewGuid().ToString("N");

    private async Task<long> CompanyAsync(string name, long limit = 50_000_000) => (await _w.Companies.SaveAsync(_w.Ctx("owner"), new SaveCompanyRequest(null, null, name, CreditLimitPaise: limit))).Value.CompanyId;

    private async Task<GroupResult> GroupFor(long companyId) => (await _w.CreditGroups.CreateAsync(_w.Ctx("reception"),
        new CreateGroupRequest("Deccan Pharma regional review", _w.Gb1, "Rahul Joshi", Deccan, "Rahul Joshi", CompanyId: companyId))).Value;

    private async Task<FolioCommandResult> OpenCompanyFolioAsync(string code, long companyId, params string[] routes)
        => (await _w.Split.OpenAsync(_w.Ctx("reception"), new OpenFolioRequest(_w.Res[code], "company", companyId, null, null, null, routes, "Company pays part of the stay"))).Value;

    private async Task<long> LaundryAsync(string code, long paise = 50_000)
        => (await _w.SplitBilling.PostChargeAsync(_w.Caller("reception"), Key(), new PostChargeRequest(_w.Folio[code], "Laundry · shirts", paise, "laundry"))).Value.ChargeId;

    private static string Reason(HccException ex) => ex.Details!["reason"].GetString()!;

    private async Task<CompanyCreditView> CreditAsync(long companyId)
        => (await _w.CreditBook.BookAsync(_w.PropertyId, _w.Users["owner"])).Companies.Single(c => c.CompanyId == companyId).Credit!;

    // ── 1. the golden: master share unchanged, the company folio holds the laundry, stay total equals the unsplit member ──

    [Fact]
    public async Task Golden_member_split_keeps_the_master_share_and_the_company_folio_holds_the_laundry()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        var g = await GroupFor(x);
        var b = await OpenCompanyFolioAsync(Dev, y, "extras");
        Assert.Equal((2, "B"), (b.Seq, b.Letter));
        var unsplit = await LaundryAsync(Arjun);   // Arjun: not split, laundry on his only folio
        var split = await LaundryAsync(Dev);       // Dev: the laundry follows the extras route to folio B
        Assert.Equal(b.FolioId, await _w.LongAsync($"SELECT folio_id FROM bill.charge WHERE charge_id = {split};"));
        Assert.Equal(_w.Folio[Arjun], await _w.LongAsync($"SELECT folio_id FROM bill.charge WHERE charge_id = {unsplit};"));

        // Route the posted lines: the two 23 Oct nights go to the master by the rule; the laundry of Arjun (folio A) stays with the guest; Dev's laundry (folio B) is NOT routed at all.
        var routed = (await _w.CreditGroups.ApplyRoutingAsync(_w.Ctx("reception"), new ApplyGroupRoutingRequest(g.GroupId))).Value;
        Assert.Equal((3, 0), (routed.Routed, routed.AlreadyRouted));   // Arjun night + Arjun laundry + Dev night; Dev laundry is not the group's
        Assert.Equal(0, await _w.LongAsync($"SELECT COUNT(*) FROM grp.line_route WHERE charge_id = {split};"));
        Assert.Equal(1, await _w.LongAsync($"SELECT COUNT(*) FROM grp.line_route WHERE charge_id = {unsplit};"));

        var s = await _w.StatementAsync(g.GroupId);
        var arjun = s.Members.Single(m => m.PublicNo == Arjun);
        var dev = s.Members.Single(m => m.PublicNo == Dev);
        // master share unchanged (night Rs 2,000 + GST Rs 100 = 2,10,000); the guest of folio A pays nothing more on Dev's side (his laundry is on B)
        Assert.Equal((210000L, 59000L), (arjun.MasterSharePaise, arjun.GuestSharePaise));       // Arjun: laundry Rs 500 + 18 % = 59,000 stays with the guest
        Assert.Equal((210000L, 0L), (dev.MasterSharePaise, dev.GuestSharePaise));                // Dev: folio A holds the night only
        Assert.Equal(210000L, dev.TotalPaise);                                                   // the group sees folio A: Rs 2,100
        Assert.Single(dev.Nights.SelectMany(n => n.Lines));
        Assert.Equal(0, s.Totals.UnroutedLines);

        // stay total and tax of the split member equal the unsplit member: A + B = 2,10,000 + 59,000
        var fa = await _w.Folios.GetFolioAsync(_w.Caller("owner"), _w.Folio[Dev]);
        var fb = await _w.Folios.GetFolioAsync(_w.Caller("owner"), b.FolioId);
        var fu = await _w.Folios.GetFolioAsync(_w.Caller("owner"), _w.Folio[Arjun]);
        Assert.Equal((210000L, 59000L), (fa.Totals.TotalPaise, fb.Totals.TotalPaise));
        Assert.Equal(fu.Totals.TotalPaise, fa.Totals.TotalPaise + fb.Totals.TotalPaise);
        Assert.Equal(fu.Totals.TaxPaise, fa.Totals.TaxPaise + fb.Totals.TaxPaise);
        Assert.Equal(fu.Totals.NetPaise, fa.Totals.NetPaise + fb.Totals.NetPaise);

        // transfer still 2,10,000 and on folio A (a company-credit receipt there); the member's folio B takes no group receipt
        var t = (await _w.CreditGroups.TransferAsync(_w.Ctx("reception"), new TransferGroupMemberRequest(g.GroupId, _w.Res[Dev]))).Value;
        Assert.Equal(210000L, t.AmountPaise);
        Assert.Equal(_w.Folio[Dev], await _w.LongAsync($"SELECT folio_id FROM pay.receipt WHERE receipt_id = {t.FolioReceiptId};"));
        Assert.Equal(0, await _w.LongAsync($"SELECT COUNT(*) FROM pay.receipt WHERE folio_id = {b.FolioId};"));
        Assert.Equal(0L, (await _w.StatementAsync(g.GroupId)).Members.Single(m => m.PublicNo == Dev).PendingTransferPaise);
    }

    // ── 2. settle the group with a split member ──

    [Fact]
    public async Task Settle_group_works_with_a_split_member_and_ignores_the_company_folio()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        var g = await GroupFor(x);
        var b = await OpenCompanyFolioAsync(Dev, y, "extras");
        await LaundryAsync(Dev);
        await _w.CreditGroups.TransferAsync(_w.Ctx("reception"), new TransferGroupMemberRequest(g.GroupId, _w.Res[Arjun]));
        await _w.CreditGroups.TransferAsync(_w.Ctx("reception"), new TransferGroupMemberRequest(g.GroupId, _w.Res[Dev]));
        await _w.ExecAsync($"UPDATE inv.reservation SET status = 'Departed' WHERE property_id = {_w.PropertyId} AND group_block_id = {_w.Gb1};");
        // master charges = both nights 2 × 2,10,000 = 4,20,000; the Rs 590 laundry on folio B is not the master's
        await _w.CreditGroups.RecordReceiptAsync(_w.Ctx("cashier"), new RecordGroupReceiptRequest(g.GroupId, "payment", "Bank transfer", 420000, "NEFT-SPLIT-1"));
        var settled = (await _w.CreditGroups.SettleAsync(_w.Ctx("reception"), new SettleGroupRequest(g.GroupId, await _w.VersionAsync(g.GroupId)))).Value;
        Assert.Equal("Settled", settled.Status);
        Assert.Equal(59000L, (await _w.Folios.GetFolioAsync(_w.Caller("owner"), b.FolioId)).Totals.TotalPaise);   // still the company's, untouched
    }

    // ── 3. same-company refusal on open and on attach ──

    [Fact]
    public async Task The_groups_own_company_may_not_also_pay_a_folio_of_a_member_but_another_company_may()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        await GroupFor(x);
        foreach (var code in new[] { Dev, Arjun })
        {
            var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => OpenCompanyFolioAsync(code, x, "extras"));
            Assert.Equal("SF_GROUP_SAME_COMPANY", Reason(ex));
            Assert.Contains("already billed for this stay through the group master", ex.Message, StringComparison.Ordinal);
        }

        Assert.Equal(0, await _w.LongAsync($"SELECT COUNT(*) FROM bill.folio WHERE reservation_id IN ({_w.Res[Dev]}, {_w.Res[Arjun]}) AND folio_seq > 1;"));
        Assert.Equal(2, (await OpenCompanyFolioAsync(Dev, y, "extras")).Seq);   // a different company is allowed
        var guest = (await _w.Split.OpenAsync(_w.Ctx("reception"), new OpenFolioRequest(_w.Res[Arjun], "guest", null, null, "Brother (fictional)", null, [], "Brother pays"))).Value;
        Assert.Equal(2, guest.Seq);   // and so is a guest folio: a member is no longer refused (SF_GROUP_MEMBER is gone)
        // the organiser is never a folio payer (DEC-303): payer kind 'group' stays refused
        var kind = await Expect.Fails(HccErrorCode.VALIDATION, async () => await _w.Split.OpenAsync(_w.Ctx("reception"), new OpenFolioRequest(_w.Res[Arjun], "group", null, null, "x", null, [], "no")));
        Assert.Equal("SF_PAYER_KIND", Reason(kind));
    }

    [Fact]
    public async Task Creating_the_group_for_a_block_whose_pickup_already_has_a_folio_for_the_groups_company_is_refused()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        await OpenCompanyFolioAsync(Dev, x, "extras");   // no group master yet: the pickup is split for X first
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => GroupFor(x));
        Assert.Equal("SF_GROUP_SAME_COMPANY", Reason(ex));
        Assert.Equal(0, await _w.LongAsync($"SELECT COUNT(*) FROM grp.group_account WHERE group_block_id = {_w.Gb1};"));
        var g = await GroupFor(y);   // another company may be billed
        Assert.True(g.GroupId > 0);
    }

    [Fact]
    public async Task Attaching_a_split_stay_whose_company_folio_names_the_groups_company_is_refused()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        var g = await GroupFor(x);
        // a stand-alone reservation (HCC-2001) with a folio for X is not a member, so the folio opens
        var folioX = await OpenCompanyFolioAsync("HCC-2001", x, "room");
        Assert.Equal(2, folioX.Seq);
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, async () => await _w.CreditGroups.AttachMemberAsync(_w.Ctx("reception"),
            new GroupMemberRequest(g.GroupId, await _w.VersionAsync(g.GroupId), _w.Res["HCC-2001"])));
        Assert.Equal("SF_GROUP_SAME_COMPANY", Reason(ex));
        Assert.Equal(0, await _w.LongAsync($"SELECT COUNT(*) FROM grp.member WHERE reservation_id = {_w.Res["HCC-2001"]};"));
        // the folio for X removed (empty), a folio for Y instead: the stay may join
        await _w.Split.RemoveAsync(_w.Ctx("reception"), new RemoveFolioRequest(_w.Res["HCC-2001"], 2));
        await OpenCompanyFolioAsync("HCC-2001", y, "room");
        var joined = await _w.CreditGroups.AttachMemberAsync(_w.Ctx("reception"), new GroupMemberRequest(g.GroupId, await _w.VersionAsync(g.GroupId), _w.Res["HCC-2001"]));
        Assert.Equal(1, await _w.LongAsync($"SELECT COUNT(*) FROM grp.member WHERE reservation_id = {_w.Res["HCC-2001"]};"));
        Assert.NotNull(joined);
    }

    // ── 4. reroute of a line on folio B is refused ──

    [Fact]
    public async Task Rerouting_a_line_of_a_split_folio_is_refused_GRP_LINE_NOT_ON_PRIMARY()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        var g = await GroupFor(x);
        await OpenCompanyFolioAsync(Dev, y, "extras");
        var laundry = await LaundryAsync(Dev);
        await _w.CreditGroups.ApplyRoutingAsync(_w.Ctx("reception"), new ApplyGroupRoutingRequest(g.GroupId));
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, async () => await _w.CreditGroups.RerouteAsync(_w.Ctx("reception"),
            new RerouteGroupChargeRequest(g.GroupId, await _w.VersionAsync(g.GroupId), laundry, "master", "master", "Company would pay the laundry")));
        Assert.Equal("GRP_LINE_NOT_ON_PRIMARY", Reason(ex));
        Assert.Equal(0, await _w.LongAsync($"SELECT COUNT(*) FROM grp.line_route WHERE charge_id = {laundry};"));
        // a line of folio A still re-routes as before
        var night = _w.Night23[Dev];
        var ok = (await _w.CreditGroups.RerouteAsync(_w.Ctx("reception"), new RerouteGroupChargeRequest(g.GroupId, await _w.VersionAsync(g.GroupId), night, "guest", "guest", "Guest pays his night"))).Value;
        Assert.Equal(2, ok.Seq);
    }

    // ── 5. move of a master-routed line ──

    [Fact]
    public async Task A_master_routed_line_cannot_move_until_it_is_re_routed_to_the_guest_and_a_line_moved_to_A_follows_the_group_rules()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        var g = await GroupFor(x);
        var b = await OpenCompanyFolioAsync(Dev, y, "extras");
        await _w.CreditGroups.ApplyRoutingAsync(_w.Ctx("reception"), new ApplyGroupRoutingRequest(g.GroupId));
        var night = _w.Night23[Dev];
        var move = new MoveFolioChargeRequest(_w.Res[Dev], night, 2, "Company Y pays this night instead");
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => _w.Mover.MoveAsync(_w.Ctx("owner"), move));
        Assert.Equal("SF_MOVE_GROUP_ROUTED", Reason(ex));
        Assert.Equal(1, await _w.LongAsync($"SELECT COUNT(*) FROM bill.charge WHERE folio_id = {_w.Folio[Dev]};"));   // nothing moved

        await _w.CreditGroups.RerouteAsync(_w.Ctx("reception"), new RerouteGroupChargeRequest(g.GroupId, await _w.VersionAsync(g.GroupId), night, "guest", "guest", "Guest side, before the move"));
        var moved = (await _w.Mover.MoveAsync(_w.Ctx("owner"), move)).Value;
        Assert.Equal("Moved", moved.Status);
        Assert.Equal(210000L, (await _w.Folios.GetFolioAsync(_w.Caller("owner"), b.FolioId)).Totals.TotalPaise);   // the night is now the company folio's
        // the group no longer owes anything for Dev: the reversal on A follows its original (guest), the new line on B is not the group's
        var dev = (await _w.StatementAsync(g.GroupId)).Members.Single(m => m.PublicNo == Dev);
        Assert.Equal((0L, 0L), (dev.MasterSharePaise, dev.GuestSharePaise));

        // a line moved TO folio A is a new line with no route; the group rule decides (extras → guest) and the next routing pass snapshots it
        var laundry = await LaundryAsync(Dev);   // extras → folio B
        await _w.Mover.MoveAsync(_w.Ctx("owner"), new MoveFolioChargeRequest(_w.Res[Dev], laundry, 1, "Guest keeps the laundry after all"));
        var line = (await _w.StatementAsync(g.GroupId)).Members.Single(m => m.PublicNo == Dev).Nights.SelectMany(n => n.Lines)
            .Single(l => l.Label.StartsWith("Laundry", StringComparison.Ordinal) && l.NetPaise > 0);
        Assert.Equal(("guest", "guest", false), (line.NetTarget, line.TaxTarget, line.Routed));
    }

    // ── 6. exposure counted once, worked by hand ──

    [Fact]
    public async Task Company_exposure_counts_the_master_share_for_the_groups_company_and_the_folio_for_the_other_company_once()
    {
        var x = await CompanyAsync(Deccan);
        var y = await CompanyAsync(Marathwada);
        var g = await GroupFor(x);
        await _w.ExecAsync($"UPDATE inv.reservation SET company_id = {x}, company_name = N'{Deccan}' WHERE reservation_id = {_w.Res[Dev]};");   // the booking names X as well
        await OpenCompanyFolioAsync(Dev, y, "extras");
        await LaundryAsync(Dev);                                   // folio B: Rs 500 + 18 % = 59,000
        await _w.CreditGroups.ApplyRoutingAsync(_w.Ctx("reception"), new ApplyGroupRoutingRequest(g.GroupId));   // two nights to the master: 2 × 2,10,000
        var cx = await CreditAsync(x);
        var cy = await CreditAsync(y);
        // X = the master share only: both members' three nights (DEC-335: posted 2,10,000 + the two agreed nights each) = 12,60,000; the member (booking company X, a company folio for Y, a member of X's open master) adds nothing to X as a stay
        Assert.Equal((1_260_000L, 0L, 1_260_000L), (cx.ExposurePaise, cx.OpenStaysPaise, cx.GroupMastersPaise));
        // Y = its own folio only: the laundry 59,000 (room is not routed to B, so no unposted night; no receipts on B)
        Assert.Equal((59_000L, 59_000L, 0L), (cy.ExposurePaise, cy.OpenStaysPaise, cy.GroupMastersPaise));
        // a master payment frees X's credit by that amount; Y is unaffected
        await _w.CreditGroups.RecordReceiptAsync(_w.Ctx("reception"), new RecordGroupReceiptRequest(g.GroupId, "payment", "Bank transfer", 100_000, "NEFT-X-1"));
        Assert.Equal((1_160_000L, 59_000L), ((await CreditAsync(x)).ExposurePaise, (await CreditAsync(y)).ExposurePaise));
        // without the split the same member would add its whole stay to nobody twice: X still counts the master only (the existing rule), so splitting never adds to X
        Assert.Equal(0L, (await CreditAsync(x)).OpenStaysPaise);
    }
}

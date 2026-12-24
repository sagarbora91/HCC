using Hcc.Application.Billing;
using Hcc.Application.Commands;
using Hcc.Application.Groups;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Contracts.Groups;
using Hcc.Contracts.Stays;
using Hcc.Domain.Errors;
using Hcc.Groups.Tests.Harness;
using Hcc.Infrastructure.SqlServer.Groups;
using Hcc.Infrastructure.SqlServer.Stays;
using Hcc.Infrastructure.SqlServer.Tax;
using Hcc.Infrastructure.SqlServer.Closing;
using Hcc.Application.Stays;

namespace Hcc.Groups.Tests.Sql;

/// <summary>
/// DEC-335: a company's exposure counts the agreed, not yet posted nights of the members of its group masters, as the routing sends them to the master. World of
/// <see cref="CompanyCreditSqlTests"/>: HCC-1044 / HCC-1048 in block GB-1, 23-26 Oct at Rs 2,000, 23 Oct posted (Rs 2,100), 24 and 25 agreed; Rs 2,000 paid each.
/// Default rules (room → master, tax follows, extras → guest): one member's master share = 3 × 2,100 = Rs 6,300; both = Rs 12,600. Prototype twin (same Rs 12,600
/// with nothing paid): 03 Prototype/tests/stream-company-credit.mjs "DEC-335".
/// </summary>
[Trait("Category", "Sql")]
public sealed class GroupNightExposureSqlTests : IAsyncLifetime
{
    private const string Co = "Deccan Pharma Distributors (fictional)";
    private const long Two = 1_260_000, One = 630_000;
    private GroupWorld _w = null!;

    public async ValueTask InitializeAsync() => _w = await GroupWorld.CreateAsync();

    public async ValueTask DisposeAsync() => await _w.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key() => Guid.NewGuid().ToString("N");

    private async Task<long> CompanyAsync(long limit, string name = Co) => (await _w.Companies.SaveAsync(_w.Ctx("owner"), new SaveCompanyRequest(null, null, name, CreditLimitPaise: limit), Ct)).Value.CompanyId;

    private Task<CommandResult<GroupResult>> CreateGroupAsync(long company)
        => _w.CreditGroups.CreateAsync(_w.Ctx("reception"), new CreateGroupRequest("Deccan Pharma regional review", _w.Gb1, "Rahul Joshi", Co, "Rahul Joshi", CompanyId: company), Ct);

    private async Task<long> GroupAsync(long company) => (await CreateGroupAsync(company)).Value.GroupId;

    private async Task<long> TotalAsync(long company) => (await _w.Credit.ExposureAsync(null, _w.PropertyId, company, Ct)).Total.Value;

    /// <summary>The credit guard as production wires it: with the GST resolver, so meal-plan lines of unposted nights are priced.</summary>
    private CompanyCredit Priced() => new(_w.Platform.Commands, _w.CompanyStore, new SqlCompanyCreditStore(_w.Platform.Connections), _w.Store, _w.Policy, _w.Clock,
        gst: new GstRateResolver(new SqlGstMasterStore(_w.Platform.Connections)));

    private async Task<long> PricedTotalAsync(long company) => (await Priced().ExposureAsync(null, _w.PropertyId, company, Ct)).Total.Value;

    private async Task SetRuleAsync(long group, string? member, string category, string? target)
        => await _w.CreditGroups.SetRoutingAsync(_w.Ctx("reception"), new SetGroupRoutingRequest(group, await _w.VersionAsync(group), member is null ? null : _w.Res[member], category, target), Ct);

    private Task LinkAsync(string code, long company) => _w.ExecAsync($"UPDATE inv.reservation SET company_id = {company}, company_name = N'{Co}' WHERE reservation_id = {_w.Res[code]};");

    private Task PlanAsync(string code, long addOnPaise, string treatment = "separate")
    {
        var plan = (treatment == "bundled" ? "TPB" : "TPS") + addOnPaise.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return _w.ExecAsync($"""
        IF NOT EXISTS (SELECT 1 FROM bill.meal_plan WHERE code = '{plan}')
        BEGIN
          INSERT bill.meal_plan(property_id, code, name, meals, gst_treatment, sort_order, updated_by, updated_utc)
            VALUES ({_w.PropertyId}, '{plan}', N'Test plan {treatment} {addOnPaise}', 'B', '{treatment}', 1, {_w.Users["owner"]}, '2026-10-01');
          INSERT bill.meal_plan_price(meal_plan_id, effective_from, amount_paise) VALUES (SCOPE_IDENTITY(), '2026-10-01', {addOnPaise});
        END
        INSERT bill.reservation_meal_plan(reservation_id, meal_plan_id, updated_by, updated_utc)
          SELECT {_w.Res[code]}, meal_plan_id, {_w.Users["owner"]}, '2026-10-23' FROM bill.meal_plan WHERE code = '{plan}';
        """);
    }

    /// <summary>A company-billed stay of its own (no group): 2 nights of <paramref name="rate"/> agreed, nothing posted, folio open.</summary>
    private async Task<long> OwnStayAsync(long company, long rate, long postedPaise = 0)
    {
        var rid = await _w.LongAsync($"""
            INSERT inv.reservation(property_id, public_no, guest_name, arrival, departure, status, room_id, room_type_id, adults, nightly_rate_paise, company_id, company_name, source)
            OUTPUT INSERTED.reservation_id
            SELECT {_w.PropertyId}, 'HCC-3001', N'Company Guest (fictional)', '2026-10-24', '2026-10-26', 'InHouse', room_id, room_type_id, 1, {rate}, {company}, N'{Co}', 'Corporate'
              FROM inv.room WHERE property_id = {_w.PropertyId} AND room_no = '101';
            """);
        _w.Res["HCC-3001"] = rid;
        for (var d = 24; d < 26; d++)
            await _w.ExecAsync($"INSERT inv.reservation_night(reservation_id, night, rate_paise, tax_bps, tax_paise) VALUES ({rid}, '2026-10-{d}', {rate}, 500, {rate / 20});");
        var folio = await _w.LongAsync($"INSERT bill.folio(reservation_id) OUTPUT INSERTED.folio_id VALUES ({rid});");
        _w.Folio["HCC-3001"] = folio;
        if (postedPaise > 0)
            await _w.ExecAsync($"INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, principal_id, posted_utc) VALUES ({folio}, 'service', '2026-10-24', N'Hall tea', {postedPaise}, 0, 0, {_w.Users["owner"]}, '2026-10-24T10:00:00');");
        return rid;
    }

    private async Task<AdjustmentResult> CompanyCreditAsync(string code, long amount)
        => (await _w.CreditBilling.RequestAdjustmentAsync(_w.Caller("reception"), Key(), new RequestAdjustmentRequest("credit", _w.Folio[code], null, amount, "Bill to company (fictional)",
            (await _w.Folios.GetFolioAsync(_w.Caller("owner"), _w.Folio[code])).Version), Ct)).Value;

    // ── refused early ──

    [Fact]
    public async Task Billing_a_group_to_the_company_is_refused_at_once_when_its_agreed_nights_do_not_fit_and_passes_exactly_at_the_limit()
    {
        var id = await CompanyAsync(Two - 1);
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CreateGroupAsync(id));
        Assert.Contains("limit ₹12,599.99, already used by other business ₹0", ex.Message, StringComparison.Ordinal);
        Assert.Contains("needs ₹12,600", ex.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await _w.LongAsync("SELECT COUNT(*) FROM grp.group_account;"));

        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(id, Two), Ct);
        var group = await GroupAsync(id);
        var e = await _w.Credit.ExposureAsync(null, _w.PropertyId, id, Ct);
        Assert.Equal((Two, 0L, Two), (e.GroupMasters.Value, e.OpenStays.Value, e.Total.Value));
        Assert.Equal(Two, (await _w.CreditBook.BookAsync(_w.PropertyId, _w.Users["owner"])).Companies.Single(c => c.CompanyId == id).Credit!.ExposurePaise); // the screen reads the same figure

        // posted + agreed mix: routing the posted lines, and posting one more night, move no paisa and nothing is refused
        await _w.CreditGroups.ApplyRoutingAsync(_w.Ctx("reception"), new ApplyGroupRoutingRequest(group), Ct);
        Assert.Equal(Two, await TotalAsync(id));
        await _w.ExecAsync($"INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, principal_id, posted_utc) VALUES ({_w.Folio["HCC-1044"]}, 'room', '2026-10-24', N'Room night · 2026-10-24', 200000, 500, 10000, {_w.Users["owner"]}, '2026-10-24T18:00:00');");
        Assert.Equal(Two, await TotalAsync(id));
        await _w.CreditGroups.ApplyRoutingAsync(_w.Ctx("reception"), new ApplyGroupRoutingRequest(group), Ct);
        Assert.Equal(Two, await TotalAsync(id));
    }

    [Fact]
    public async Task Other_business_of_the_company_is_refused_before_the_groups_nights_post()
    {
        var id = await CompanyAsync(1_300_000);
        await GroupAsync(id);
        await OwnStayAsync(id, 0, 59_000);                                                  // a stay of its own with a Rs 590 balance
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CompanyCreditAsync("HCC-3001", 59_000));
        Assert.Contains("already used by other business ₹12,600, headroom ₹400; this stay on company credit needs ₹590", ex.Message, StringComparison.Ordinal);
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(id, 1_319_000), Ct);
        Assert.Equal("PendingApproval", (await CompanyCreditAsync("HCC-3001", 59_000)).Outcome);
    }

    // ── what the master carries ──

    [Fact]
    public async Task Partial_routing_counts_only_the_share_sent_to_the_master_and_a_rule_that_sends_more_is_refused_beyond_the_limit()
    {
        var id = await CompanyAsync(50_000_000);
        var group = await GroupAsync(id);
        await SetRuleAsync(group, "HCC-1048", "room", "guest");
        Assert.Equal(One, await TotalAsync(id));
        await SetRuleAsync(group, null, "tax", "guest");                                     // 1044 only: the room amounts without their GST
        Assert.Equal(600_000L, await TotalAsync(id));
        await SetRuleAsync(group, null, "tax", "follow");
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(id, Two - 1), Ct);
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => SetRuleAsync(group, "HCC-1048", "room", null));
        Assert.Contains($"routing to group master", ex.Message, StringComparison.Ordinal);
        Assert.Equal(One, await TotalAsync(id));
    }

    [Fact]
    public async Task Complimentary_nights_cancelled_and_checked_out_members_add_nothing_unposted()
    {
        var id = await CompanyAsync(50_000_000);
        await GroupAsync(id);
        var svc = Comp();
        await svc.MarkAsync(_w.Ctx("owner"), new MarkStayComplimentaryRequest(_w.Res["HCC-1044"], "owner's guest"), Ct); // free from tonight: 24 and 25 add no room money
        Assert.Equal(One + 210_000, await TotalAsync(id));
        await _w.ExecAsync($"UPDATE inv.reservation SET status = 'Cancelled' WHERE reservation_id = {_w.Res["HCC-1048"]};");
        Assert.Equal(210_000L, await TotalAsync(id));
        await _w.ExecAsync($"UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id = {_w.Res["HCC-1044"]};");
        Assert.Equal(0L, await TotalAsync(id));
    }

    [Fact]
    public async Task A_member_billed_to_the_groups_company_counts_the_master_share_once_and_adds_only_what_the_master_does_not_carry()
    {
        var id = await CompanyAsync(Two);
        await GroupAsync(id);
        await LinkAsync("HCC-1044", id);
        Assert.Equal(Two, await TotalAsync(id));
        // company credit of its own Rs 100 balance: the master share of this stay is not "other business"
        Assert.Equal("PendingApproval", (await CompanyCreditAsync("HCC-1044", 10_000)).Outcome);
        await _w.CreditBilling.PostChargeAsync(_w.Caller("reception"), Key(), new PostChargeRequest(_w.Folio["HCC-1044"], "Laundry · shirts", 500_000, "laundry"), Ct);
        var e = await _w.Credit.ExposureAsync(null, _w.PropertyId, id, Ct);                   // extras → guest: Rs 5,900 less the Rs 2,000 paid
        Assert.Equal((Two, 390_000L), (e.GroupMasters.Value, e.OpenStays.Value));
    }

    [Fact]
    public async Task A_member_billed_to_another_company_leaves_that_company_only_the_guest_share()
    {
        var id = await CompanyAsync(50_000_000);
        var other = await CompanyAsync(50_000_000, "Godavari Agro Inputs (fictional)");
        await GroupAsync(id);
        await LinkAsync("HCC-1044", other);
        Assert.Equal((Two, 0L), (await TotalAsync(id), await TotalAsync(other)));
        await _w.CreditBilling.PostChargeAsync(_w.Caller("reception"), Key(), new PostChargeRequest(_w.Folio["HCC-1044"], "Laundry · shirts", 500_000, "laundry"), Ct);
        Assert.Equal((Two, 390_000L), (await TotalAsync(id), await TotalAsync(other)));
    }

    [Fact]
    public async Task A_split_members_room_on_another_companys_folio_is_that_companys_not_the_masters()
    {
        var id = await CompanyAsync(50_000_000);
        var other = await CompanyAsync(50_000_000, "Marathwada Steels Ltd (fictional)");
        await GroupAsync(id);
        await _w.Split.OpenAsync(_w.Ctx("reception"), new OpenFolioRequest(_w.Res["HCC-1048"], "company", other, null, null, null, ["room"], "Company pays the rest of the nights"), Ct);
        // 1048: only its posted 23 Oct night (folio A) stays with the master; 24 and 25 go to the other company
        Assert.Equal((One + 210_000, 420_000L), (await TotalAsync(id), await TotalAsync(other)));
    }

    // ── meal plan, reversed night, slab ──

    [Fact]
    public async Task A_separate_meal_plan_counts_only_when_extras_are_routed_to_the_master()
    {
        var id = await CompanyAsync(50_000_000);
        var group = await GroupAsync(id);
        await PlanAsync("HCC-1044", 20_000);
        Assert.Equal(Two, await PricedTotalAsync(id));
        await SetRuleAsync(group, null, "extras", "master");
        Assert.Equal(Two + 2 * 21_000, await PricedTotalAsync(id));                           // 24 and 25; the 23 Oct night is posted
    }

    [Fact]
    public async Task A_night_reversed_and_not_posted_again_brings_neither_room_nor_plan_as_in_the_app()
    {
        var id = await CompanyAsync(50_000_000);
        var group = await GroupAsync(id);
        await SetRuleAsync(group, null, "extras", "master");
        await PlanAsync("HCC-1044", 20_000);
        await _w.ExecAsync($"INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, principal_id, posted_utc, reverses_charge_id) VALUES ({_w.Folio["HCC-1044"]}, 'room', '2026-10-23', N'Reversal', -200000, 500, -10000, {_w.Users["owner"]}, '2026-10-24T07:00:00', {_w.Night23["HCC-1044"]});");
        Assert.Equal(Two - 210_000 + 2 * 21_000, await PricedTotalAsync(id));                // no plan for 23 Oct
    }

    /// <summary>Across the 7,500 slab (tn2 finding 6), add-on Rs 300 a night. Prototype twin: stream-company-credit.mjs "DEC-335 slab".</summary>
    [Theory]
    [InlineData(730_000, 1_793_600)]   // 7,300 + 300 = 7,600 > 7,500: night and plan at 18 % -> 2 x 8,968
    [InlineData(720_000, 1_575_000)]   // 7,200 + 300 = 7,500: the limit is inclusive, 5 % -> 2 x 7,875
    public async Task A_bundled_plan_takes_the_slab_of_rate_plus_add_on_for_a_company_stay_and_for_a_group_member(long rate, long twoNights)
    {
        var id = await CompanyAsync(100_000_000);
        await OwnStayAsync(id, rate);
        await PlanAsync("HCC-3001", 30_000, "bundled");
        Assert.Equal(twoNights, await PricedTotalAsync(id));

        var group = await GroupAsync(id);
        await SetRuleAsync(group, null, "extras", "master");
        await _w.ExecAsync($"UPDATE inv.reservation_night SET rate_paise = {rate}, tax_bps = 500 WHERE reservation_id = {_w.Res["HCC-1048"]} AND night > '2026-10-23';");
        await _w.ExecAsync($"UPDATE inv.reservation SET status = 'Cancelled' WHERE reservation_id = {_w.Res["HCC-1044"]};");
        await PlanAsync("HCC-1048", 30_000, "bundled");
        Assert.Equal(twoNights + 210_000 + twoNights, await PricedTotalAsync(id));           // own stay + the member's posted 23 Oct night + its two nights
    }

    private StayComplimentaryService Comp()
    {
        var cf = _w.Platform.Connections;
        var gst = new SqlGstMasterStore(cf);
        var comp = new SqlStayComplimentaryStore(cf);
        return new StayComplimentaryService(_w.Platform.Commands, _w.Policy, _w.BillingStore, comp, new ComplimentaryNightPosting(comp, _w.BillingStore, gst), new GstRateResolver(gst), _w.Clock, gst,
            split: _w.SplitStore, credit: _w.Credit);
    }

    // ── audit of DEC-335 ──

    /// <summary>F6: a company that pays in advance (limit 0) with rooms already picked up cannot get a group master; the refusal says what to do.</summary>
    [Fact]
    public async Task F6_a_company_without_credit_is_told_to_create_the_group_master_before_the_rooms_and_take_the_deposit()
    {
        var id = await CompanyAsync(0);
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CreateGroupAsync(id));
        Assert.Contains("create the group master before the rooms are picked up, take the deposit, then pick up the rooms", ex.Message, StringComparison.Ordinal);
        Assert.Equal("CREDIT_LIMIT", ex.Details!["reason"].GetString());

        var limited = await CompanyAsync(1_000, "Godavari Agro Inputs (fictional)");
        var other = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CreateGroupAsync(limited));
        Assert.DoesNotContain("deposit", other.Message, StringComparison.Ordinal);
    }

    /// <summary>F1: a master share already moved off the guest folio (TransferGroupMember) is not in the folio balance, so a company credit of that folio may not take it out of "used".</summary>
    [Fact]
    public async Task F1_a_company_credit_after_a_transfer_takes_only_the_untransferred_master_share_out_of_used()
    {
        var id = await CompanyAsync(50_000_000);
        var group = await GroupAsync(id);
        await LinkAsync("HCC-1044", id);
        await _w.CreditGroups.TransferAsync(_w.Ctx("reception"), new TransferGroupMemberRequest(group, _w.Res["HCC-1044"]), Ct); // 23 Oct: Rs 2,100 moved to the master
        await _w.CreditBilling.PostChargeAsync(_w.Caller("reception"), Key(), new PostChargeRequest(_w.Folio["HCC-1044"], "Laundry · shirts", 500_000, "laundry"), Ct);
        var total = await TotalAsync(id);
        var balance = (await _w.Folios.GetFolioAsync(_w.Caller("owner"), _w.Folio["HCC-1044"])).Totals.BalancePaise;
        Assert.Equal(390_000L, balance);                                                     // 2,100 + 5,900 - 2,000 paid - 2,100 transferred
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(id, total - 1), Ct);
        await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CompanyCreditAsync("HCC-1044", balance));
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(id, total), Ct);
        Assert.Equal("PendingApproval", (await CompanyCreditAsync("HCC-1044", balance)).Outcome);
    }

    /// <summary>F2: nights that come back from the master to a member's own company are held to that company's limit.</summary>
    [Theory]
    [InlineData("HCC-1044")]
    [InlineData(null)]
    public async Task F2_a_rule_that_sends_the_room_back_to_the_guest_is_refused_beyond_the_members_own_company_limit(string? member)
    {
        var master = await CompanyAsync(50_000_000);
        var own = await CompanyAsync(100_000, "Godavari Agro Inputs (fictional)");
        var group = await GroupAsync(master);
        await LinkAsync("HCC-1044", own);
        Assert.Equal(0L, await TotalAsync(own));
        var ex = await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => SetRuleAsync(group, member, "room", "guest"));
        Assert.Contains("Credit limit exceeded for Godavari Agro Inputs (fictional)", ex.Message, StringComparison.Ordinal);
        Assert.Equal(0L, await TotalAsync(own));
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(own, 430_000), Ct); // 3 x 2,100 - 2,000 paid
        await SetRuleAsync(group, member, "room", "guest");
        Assert.Equal(430_000L, await TotalAsync(own));
    }

    [Fact]
    public async Task F2_a_detach_that_gives_the_nights_back_to_the_members_own_company_is_refused_beyond_its_limit()
    {
        var master = await CompanyAsync(50_000_000);
        var own = await CompanyAsync(50_000_000, "Godavari Agro Inputs (fictional)");
        var group = await GroupAsync(master);
        var stay = await OwnStayAsync(own, 200_000);
        await _w.CreditGroups.AttachMemberAsync(_w.Ctx("reception"), new GroupMemberRequest(group, await _w.VersionAsync(group), stay), Ct);
        Assert.Equal(0L, await TotalAsync(own));
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(own, 419_999), Ct);
        await Expect.Fails(HccErrorCode.INVALID_TRANSITION, async () => await _w.CreditGroups.DetachMemberAsync(_w.Ctx("reception"), new GroupMemberRequest(group, await _w.VersionAsync(group), stay), Ct));
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(own, 420_000), Ct);
        await _w.CreditGroups.DetachMemberAsync(_w.Ctx("reception"), new GroupMemberRequest(group, await _w.VersionAsync(group), stay), Ct);
        Assert.Equal(420_000L, await TotalAsync(own));
    }

    [Fact]
    public async Task F2_a_line_rerouted_to_the_guest_is_held_to_the_members_own_company_limit()
    {
        var master = await CompanyAsync(50_000_000);
        var own = await CompanyAsync(50_000_000, "Godavari Agro Inputs (fictional)");
        var group = await GroupAsync(master);
        await LinkAsync("HCC-1044", own);
        await _w.CreditGroups.ApplyRoutingAsync(_w.Ctx("reception"), new ApplyGroupRoutingRequest(group), Ct);
        var night = await _w.LongAsync($"SELECT charge_id FROM bill.charge WHERE folio_id = {_w.Folio["HCC-1044"]} AND kind = 'room';");
        await _w.CreditBilling.PostChargeAsync(_w.Caller("reception"), Key(), new PostChargeRequest(_w.Folio["HCC-1044"], "Laundry · shirts", 50_000, "laundry"), Ct);
        await _w.Companies.SetLimitAsync(_w.Ctx("owner"), new SetCompanyLimitRequest(own, 60_000), Ct); // 2,100 + 590 - 2,000 = 690 after the night comes back
        await Expect.Fails(HccErrorCode.INVALID_TRANSITION, async () => await _w.CreditGroups.RerouteAsync(_w.Ctx("reception"),
            new RerouteGroupChargeRequest(group, await _w.VersionAsync(group), night, "guest", "guest", "Guest pays this night"), Ct));
    }

    /// <summary>F4: a credit note, bill correction or paper round-off line has no reversed line: it must not break the company's figure.</summary>
    [Theory]
    [InlineData("InHouse")]
    [InlineData("Departed")]
    public async Task F4_a_correction_line_without_a_reversed_line_does_not_break_the_exposure(string status)
    {
        var id = await CompanyAsync(50_000_000);
        await GroupAsync(id);
        await _w.ExecAsync($"INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, principal_id, posted_utc) VALUES ({_w.Folio["HCC-1044"]}, 'correction', '2026-10-23', N'Credit note CN-1', -10000, 500, -500, {_w.Users["owner"]}, '2026-10-23T20:00:00');");
        await _w.ExecAsync($"UPDATE inv.reservation SET status = '{status}' WHERE reservation_id = {_w.Res["HCC-1044"]};");
        Assert.Equal(status == "Departed" ? One : Two, await TotalAsync(id)); // the credit is the guest's; a departed member keeps only routed lines
    }

    /// <summary>
    /// N3 (pins the rule): a credit note goes to the guest side even when it names a line routed to the master. The master share must not drop below what was
    /// transferred; how such a credit reaches the company is an owner question.
    /// </summary>
    [Fact]
    public async Task N3_a_credit_note_naming_a_routed_night_leaves_the_master_share_as_it_is()
    {
        var id = await CompanyAsync(50_000_000);
        await GroupAsync(id);
        var folio = _w.Folio["HCC-1044"];
        var night = await _w.LongAsync($"SELECT TOP (1) charge_id FROM bill.charge WHERE folio_id = {folio} AND kind = 'room' ORDER BY charge_id;");
        var before = await TotalAsync(id);
        await _w.ExecAsync($"INSERT bill.charge(folio_id, kind, service_date, label, amount_paise, tax_bps, tax_paise, adjusts_charge_id, principal_id, posted_utc) VALUES ({folio}, 'correction', '2026-10-23', N'Credit note CN-2', -50000, 500, -2500, {night}, {_w.Users["owner"]}, '2026-10-23T20:00:00');");
        Assert.Equal(before, await TotalAsync(id));
    }
}

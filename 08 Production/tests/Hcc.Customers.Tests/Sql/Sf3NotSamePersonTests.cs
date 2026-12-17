using Hcc.Contracts;
using Hcc.Contracts.Customers;
using Hcc.Customers.Tests.Harness;
using Hcc.Domain.Errors;

namespace Hcc.Customers.Tests.Sql;

/// <summary>
/// SF3 lane A3 (smallfix, D-6): "Not the same person" on the server. A dismissed pair is stored (migration 4970), is never proposed as a duplicate again, dismissing
/// again changes nothing, Owner / Manager only (PERM-CRM-003, as the merge), written to the audit log, and the Owner can reverse it. Fixture: Vikram Shah as a
/// name-only customer and as a customer with a mobile (the one duplicate pair of the CRM world).
/// </summary>
[Trait("Category", "Sql")]
public class Sf3NotSamePersonTests : IAsyncLifetime
{
    private CrmWorld _w = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _w = await CrmWorld.CreateAsync(Ct);

    public async ValueTask DisposeAsync() => await _w.DisposeAsync();

    private static string Key() => Guid.NewGuid().ToString("N");

    private int U(string user) => _w.Users[user];

    private static async Task Fails(HccErrorCode code, Func<Task> action)
    {
        var e = await Assert.ThrowsAsync<HccException>(action);
        Assert.Equal(code, e.Code);
    }

    private Task<DuplicateList> Dups(string user) => _w.Queries.DuplicatesAsync(_w.PropertyId, U(user), Ct);

    private async Task<bool> ProposedAsync(string user)
    {
        var token = await _w.Queries.TokenAsync(_w.PropertyId, CrmWorld.VikramName, Ct);
        return (await Dups(user)).Groups.Any(g => g.Customers.Any(c => c.Key == token));
    }

    private async Task<MergeDismissalView> Dismiss(string user, string a, string b) =>
        (await _w.Commands.DismissPairAsync(_w.Ctx(user, Key()), new DismissCustomerMergePairRequest(a, b), Ct)).Value;

    [Fact]
    public async Task A_dismissed_pair_is_stored_and_never_proposed_again()
    {
        Assert.True(await ProposedAsync("manager"), "proposed before");
        var d = await Dismiss("manager", CrmWorld.VikramName, CrmWorld.VikramPhone);
        Assert.Null(d.ReversedUtc);
        Assert.Equal(1, await _w.CountAsync("SELECT COUNT(*) FROM crm.merge_dismissal WHERE reversed_utc IS NULL", Ct));
        Assert.False(await ProposedAsync("manager"), "not proposed again");
        Assert.False(await ProposedAsync("owner"), "not proposed again for anyone");
        var list = await Dups("owner");
        Assert.Single(list.Dismissed!);
        Assert.Equal(d.DismissalId, list.Dismissed![0].DismissalId);
        // a merge request of the same two people is still possible (dismissal hides the suggestion; it is not a ban on a deliberate merge)
        var m = await _w.Commands.ProposeMergeAsync(_w.Ctx("manager", Key()), new ProposeCustomerMergeRequest(CrmWorld.VikramName, CrmWorld.VikramPhone, "Same person after all, checked at desk"), Ct);
        Assert.Equal("Pending", m.Value.Status);
    }

    [Fact]
    public async Task Dismissing_again_is_idempotent_in_either_order_and_audited_as_no_change()
    {
        var first = await Dismiss("manager", CrmWorld.VikramName, CrmWorld.VikramPhone);
        var again = await Dismiss("owner", CrmWorld.VikramPhone, CrmWorld.VikramName);
        Assert.Equal(first.DismissalId, again.DismissalId);
        Assert.Equal(1, await _w.CountAsync("SELECT COUNT(*) FROM crm.merge_dismissal", Ct));
        Assert.Equal(2, await _w.CountAsync("SELECT COUNT(*) FROM plat.audit_event WHERE action = 'CRM_MERGE_DISMISS'", Ct)); // every command audits; the repeat says "no change"
        Assert.Equal(1, await _w.CountAsync("SELECT COUNT(*) FROM plat.audit_event WHERE action = 'CRM_MERGE_DISMISS' AND detail LIKE '%already dismissed, no change%'", Ct));
        // the same idempotency key replays too
        var key = Key();
        await _w.Commands.DismissPairAsync(_w.Ctx("manager", key), new DismissCustomerMergePairRequest(CrmWorld.VikramName, CrmWorld.VikramPhone), Ct);
        await _w.Commands.DismissPairAsync(_w.Ctx("manager", key), new DismissCustomerMergePairRequest(CrmWorld.VikramName, CrmWorld.VikramPhone), Ct);
        Assert.Equal(1, await _w.CountAsync("SELECT COUNT(*) FROM crm.merge_dismissal", Ct));
    }

    [Fact]
    public async Task Only_Owner_and_Manager_dismiss_and_the_audit_log_names_the_pair_without_a_number()
    {
        await Fails(HccErrorCode.FORBIDDEN, () => Dismiss("reception", CrmWorld.VikramName, CrmWorld.VikramPhone));
        await Fails(HccErrorCode.VALIDATION, () => Dismiss("manager", CrmWorld.VikramName, CrmWorld.VikramName));
        await Fails(HccErrorCode.NOT_FOUND, () => Dismiss("manager", "n:nobody", CrmWorld.VikramPhone));
        Assert.Equal(0, await _w.CountAsync("SELECT COUNT(*) FROM crm.merge_dismissal", Ct));
        await Dismiss("manager", CrmWorld.VikramName, CrmWorld.VikramPhone);
        var detail = (string)(await _w.ScalarAsync("SELECT TOP (1) detail FROM plat.audit_event WHERE action = 'CRM_MERGE_DISMISS' ORDER BY 1 DESC", Ct))!;
        Assert.Contains("not the same person", detail, StringComparison.Ordinal);
        Assert.DoesNotContain(CrmWorld.VikramPhone, detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_Owner_reverses_a_dismissal_and_the_pair_is_proposed_again()
    {
        var d = await Dismiss("manager", CrmWorld.VikramName, CrmWorld.VikramPhone);
        await Fails(HccErrorCode.FORBIDDEN, async () => await _w.Commands.ReverseDismissalAsync(_w.Ctx("manager", Key()), new ReverseCustomerMergeDismissalRequest(d.DismissalId), Ct));
        Assert.False(await ProposedAsync("owner"));
        var r = (await _w.Commands.ReverseDismissalAsync(_w.Ctx("owner", Key()), new ReverseCustomerMergeDismissalRequest(d.DismissalId), Ct)).Value;
        Assert.NotNull(r.ReversedUtc);
        Assert.True(await ProposedAsync("manager"), "proposed again");
        Assert.Null((await Dups("owner")).Dismissed);
        // reversing twice changes nothing; an unknown id is NOT_FOUND
        await _w.Commands.ReverseDismissalAsync(_w.Ctx("owner", Key()), new ReverseCustomerMergeDismissalRequest(d.DismissalId), Ct);
        Assert.Equal(1, await _w.CountAsync("SELECT COUNT(*) FROM plat.audit_event WHERE action = 'CRM_MERGE_DISMISS_REVERSE' AND detail LIKE '%reversed · may be proposed again%'", Ct));
        Assert.Equal(1, await _w.CountAsync("SELECT COUNT(*) FROM plat.audit_event WHERE action = 'CRM_MERGE_DISMISS_REVERSE' AND detail LIKE '%was reversed already, no change%'", Ct));
        await Fails(HccErrorCode.NOT_FOUND, async () => await _w.Commands.ReverseDismissalAsync(_w.Ctx("owner", Key()), new ReverseCustomerMergeDismissalRequest(999_999), Ct));
        // the pair can be dismissed again after a reversal (a new live row; the old one stays as history)
        var second = await Dismiss("manager", CrmWorld.VikramName, CrmWorld.VikramPhone);
        Assert.NotEqual(d.DismissalId, second.DismissalId);
        Assert.Equal(2, await _w.CountAsync("SELECT COUNT(*) FROM crm.merge_dismissal", Ct));
        Assert.False(await ProposedAsync("manager"));
    }
}

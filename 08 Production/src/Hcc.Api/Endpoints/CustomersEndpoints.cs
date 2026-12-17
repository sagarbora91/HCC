using Hcc.Application.Customers;
using Hcc.Contracts.Customers;
using Hcc.Infrastructure.SqlServer;
using Hcc.Infrastructure.SqlServer.Customers;

using Hcc.Domain.Configuration;

namespace Hcc.Api.Endpoints;

/// <summary>
/// Customers / CRM endpoints: <c>POST /api/v1/commands/{ProposeCustomerMerge|DecideCustomerMerge|AddCustomerTag|RemoveCustomerTag|AddCustomerNote|SetCustomerPreferences|SetCustomerConsent}</c>
/// and <c>GET /api/v1/customers[?q=&amp;tag=&amp;page=&amp;pageSize=]</c>, <c>/customers/profile?key=</c>, <c>/customers/duplicates</c>, <c>/customers/merges[?status=]</c>.
/// </summary>
public static class CustomersEndpoints
{
    public static IServiceCollection AddCustomersModule(this IServiceCollection services)
    {
        services.AddSingleton<ICustomerStore, SqlCustomerStore>();
        services.AddSingleton<ICustomerReadStore>(sp => new SqlCustomerReadStore(sp.GetRequiredService<SqlPlatform>().Connections));
        services.AddSingleton<CustomerCommands>();
        services.AddSingleton<CustomerQueries>();
        return services;
    }

    public static RouteGroupBuilder MapCustomersEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapHccSecured();
        var cmd = g.MapGroup(string.Empty).RequireHccFeature(FeatureIds.Crm); // ADM-1 (DEC-214): refused while the sub-function is off; reads stay on g
        cmd.MapPost("/commands/" + CustomerCommands.OpPropose, async (HttpContext http, ProposeCustomerMergeRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.ProposeMergeAsync(http.HccCommand(CustomerCommands.OpPropose), body, ct)));
        cmd.MapPost("/commands/" + CustomerCommands.OpDecide, async (HttpContext http, DecideCustomerMergeRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.DecideMergeAsync(http.HccCommand(CustomerCommands.OpDecide), body, ct)));
        // SF3-SMALLFIX (D-6): "Not the same person" and its reversal (Owner)
        cmd.MapPost("/commands/" + CustomerCommands.OpDismiss, async (HttpContext http, DismissCustomerMergePairRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.DismissPairAsync(http.HccCommand(CustomerCommands.OpDismiss), body, ct)));
        cmd.MapPost("/commands/" + CustomerCommands.OpReverseDismissal, async (HttpContext http, ReverseCustomerMergeDismissalRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.ReverseDismissalAsync(http.HccCommand(CustomerCommands.OpReverseDismissal), body, ct)));
        // /SF3-SMALLFIX
        cmd.MapPost("/commands/" + CustomerCommands.OpAddTag, async (HttpContext http, AddCustomerTagRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.AddTagAsync(http.HccCommand(CustomerCommands.OpAddTag), body, ct)));
        cmd.MapPost("/commands/" + CustomerCommands.OpRemoveTag, async (HttpContext http, RemoveCustomerTagRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.RemoveTagAsync(http.HccCommand(CustomerCommands.OpRemoveTag), body, ct)));
        cmd.MapPost("/commands/" + CustomerCommands.OpAddNote, async (HttpContext http, AddCustomerNoteRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.AddNoteAsync(http.HccCommand(CustomerCommands.OpAddNote), body, ct)));
        cmd.MapPost("/commands/" + CustomerCommands.OpPreferences, async (HttpContext http, SetCustomerPreferencesRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.SetPreferencesAsync(http.HccCommand(CustomerCommands.OpPreferences), body, ct)));
        cmd.MapPost("/commands/" + CustomerCommands.OpConsent, async (HttpContext http, SetCustomerConsentRequest body, CustomerCommands c, CancellationToken ct) =>
            http.HccReply(await c.SetConsentAsync(http.HccCommand(CustomerCommands.OpConsent), body, ct)));

        g.MapGet("/customers", async (HttpContext http, CustomerQueries cq, CancellationToken ct, string? q = null, string? tag = null, int page = 1, int pageSize = 50) =>
        {
            var (property, principal) = http.HccActor();
            return Results.Ok(await cq.ListAsync(property, principal, q, tag, page, pageSize, ct));
        });
        g.MapGet("/customers/profile", async (HttpContext http, CustomerQueries q, CancellationToken ct, string key) =>
        {
            var (property, principal) = http.HccActor();
            return Results.Ok(await q.ProfileAsync(property, principal, key, ct));
        });
        g.MapGet("/customers/duplicates", async (HttpContext http, CustomerQueries q, CancellationToken ct) =>
        {
            var (property, principal) = http.HccActor();
            return Results.Ok(await q.DuplicatesAsync(property, principal, ct));
        });
        g.MapGet("/customers/merge-dismissals", async (HttpContext http, CustomerQueries q, CancellationToken ct) => // SF3-SMALLFIX
        {
            var (property, principal) = http.HccActor();
            return Results.Ok(await q.DismissalsAsync(property, principal, ct));
        });
        g.MapGet("/customers/merges", async (HttpContext http, CustomerQueries q, CancellationToken ct, string? status = null) =>
        {
            var (property, principal) = http.HccActor();
            return Results.Ok(await q.MergesAsync(property, principal, status, ct));
        });
        return api;
    }
}

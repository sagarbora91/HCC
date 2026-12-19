using Hcc.Application.Access;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Hcc.Application.Billing;
using Hcc.Contracts;
using Hcc.Contracts.Billing;
using Hcc.Domain.Errors;
using Hcc.Infrastructure.SqlServer;
using Hcc.Infrastructure.SqlServer.Billing;

namespace Hcc.Api.Endpoints;

/// <summary>
/// F8 split folio endpoints (DEC-152): POST /api/v1/commands/{OpenFolio|SetFolioRouting|RemoveFolio} (billing, PERM-FOL-002) over
/// <see cref="SplitFolioService"/>; GET /api/v1/folios/by-reservation/{reservationId}/summary (PERM-FOL-001) = one <see cref="FolioSummaryDto"/> per folio.
/// (The contract's GET /folios/{reservationId} collides with the existing GET /folios/{folioId}, hence the longer path.)
/// </summary>
public static class SplitFolioEndpoints
{
    public static IServiceCollection AddSplitFolioModule(this IServiceCollection services)
    {
        services.AddSingleton(sp => new SqlSplitFolioStore(sp.GetRequiredService<SqlPlatform>().Connections, sp.GetRequiredService<IBillingStore>(),
            sp.GetRequiredService<Application.Groups.ICompanyCreditGuard>()));
        services.AddSingleton<ISplitFolioStore>(sp => sp.GetRequiredService<SqlSplitFolioStore>());
        services.AddSingleton<ISplitFolioReader>(sp => sp.GetRequiredService<SqlSplitFolioStore>());
        services.AddSingleton<SplitFolioService>();
        services.TryAddSingleton<Hcc.Application.Accounting.IYearLockGuard>(_ => new Hcc.Infrastructure.SqlServer.Accounting.SqlYearLockGuard()); // SF2B-MOVE: the moved line's date must not be in a locked year
        services.AddSingleton<FolioChargeMoveService>(); // SF2B-MOVE (SFQ-5): MoveFolioCharge; also decides its 'line-move' approvals through DecideApproval
        services.AddSingleton<ILfApprovalHandler>(sp => sp.GetRequiredService<FolioChargeMoveService>()); // SF2B-MOVE
        // SF3-PAYCORRECT (RPQ-3): CorrectPaymentType; also decides its 'payment-type' approvals through DecideApproval
        services.AddSingleton<IReceiptMethodChangeStore, Hcc.Infrastructure.SqlServer.Billing.SqlReceiptMethodChangeStore>();
        services.AddSingleton<PaymentTypeCorrectionService>();
        services.AddSingleton<ILfApprovalHandler>(sp => sp.GetRequiredService<PaymentTypeCorrectionService>());
        // /SF3-PAYCORRECT
        // SF3-C1 (DEC-266, owner 19 Dec 2026): the complimentary stay. the routes MarkStayComplimentary / RevokeStayComplimentary are mapped below; BillingService.PostRoomNightAsync calls ComplimentaryNightPosting (PART 2, built).
        services.AddSingleton<Hcc.Application.Stays.IStayComplimentaryStore>(sp => new Hcc.Infrastructure.SqlServer.Stays.SqlStayComplimentaryStore(sp.GetRequiredService<SqlPlatform>().Connections));
        services.AddSingleton<Hcc.Application.Stays.ComplimentaryNightPosting>();
        services.AddSingleton<Hcc.Application.Stays.StayComplimentaryService>();
        services.AddSingleton<ILfApprovalHandler>(sp => sp.GetRequiredService<Hcc.Application.Stays.StayComplimentaryService>());
        // /SF3-C1
        return services;
    }

    public static RouteGroupBuilder MapSplitFolioEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapHccSecured();
        g.MapPost("/commands/" + SplitFolioService.OpOpen, async (HttpContext http, OpenFolioRequest body, SplitFolioService s, CancellationToken ct)
            => http.HccReply(await s.OpenAsync(http.HccCommand(SplitFolioService.OpOpen), body, ct).ConfigureAwait(false)));
        g.MapPost("/commands/" + SplitFolioService.OpRoute, async (HttpContext http, SetFolioRoutingRequest body, SplitFolioService s, CancellationToken ct)
            => http.HccReply(await s.SetRoutingAsync(http.HccCommand(SplitFolioService.OpRoute), body, ct).ConfigureAwait(false)));
        g.MapPost("/commands/" + SplitFolioService.OpRemove, async (HttpContext http, RemoveFolioRequest body, SplitFolioService s, CancellationToken ct)
            => http.HccReply(await s.RemoveAsync(http.HccCommand(SplitFolioService.OpRemove), body, ct).ConfigureAwait(false)));
        g.MapPost("/commands/" + FolioChargeMoveService.OpMove, async (HttpContext http, MoveFolioChargeRequest body, FolioChargeMoveService s, CancellationToken ct) // SF2B-MOVE
            => http.HccReply(await s.MoveAsync(http.HccCommand(FolioChargeMoveService.OpMove), body, ct).ConfigureAwait(false)));
        g.MapPost("/commands/" + PaymentTypeCorrectionService.Op, async (HttpContext http, CorrectPaymentTypeRequest body, PaymentTypeCorrectionService s, CancellationToken ct) // SF3-PAYCORRECT
            => http.HccReply(await s.CorrectAsync(http.HccCommand(PaymentTypeCorrectionService.Op), body, ct).ConfigureAwait(false)));
        g.MapPost("/commands/" + Hcc.Application.Stays.StayComplimentaryService.OpMark, async (HttpContext http, Hcc.Contracts.Stays.MarkStayComplimentaryRequest body, Hcc.Application.Stays.StayComplimentaryService s, CancellationToken ct) // SF3-C1
            => http.HccReply(await s.MarkAsync(http.HccCommand(Hcc.Application.Stays.StayComplimentaryService.OpMark), body, ct).ConfigureAwait(false)));
        g.MapPost("/commands/" + Hcc.Application.Stays.StayComplimentaryService.OpRevoke, async (HttpContext http, Hcc.Contracts.Stays.RevokeStayComplimentaryRequest body, Hcc.Application.Stays.StayComplimentaryService s, CancellationToken ct) // SF3-C1
            => http.HccReply(await s.RevokeAsync(http.HccCommand(Hcc.Application.Stays.StayComplimentaryService.OpRevoke), body, ct).ConfigureAwait(false)));
        g.MapGet("/folios/by-reservation/{reservationId:long}/summary", async (long reservationId, HttpContext http, IAccessPolicy policy, ISplitFolioReader reader, CancellationToken ct) =>
        {
            var c = http.HccCaller();
            await policy.RequireAsync(c.PropertyId, c.PrincipalId, BillingPermissions.FolioView, ct: ct).ConfigureAwait(false);
            var rows = await reader.SummaryAsync(c.PropertyId, reservationId, ct).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.NOT_FOUND, "Reservation not found.");
            return Results.Ok(rows);
        });
        return api;
    }
}

// SF3 lane C2 qrsurvey (owner decision D-4, 19 Dec 2026): HTTP surface of the guest QR survey (rules and security notes: Hcc.Operations/Meas/QrSurveyService.cs).
//   PUBLIC  GET  /api/v1/public/survey/status    { open }                    (no token, no hotel data)
//   PUBLIC  POST /api/v1/public/survey           { ok, message }             (200 for a valid AND an unknown token; 404 "The survey is closed." while the switch is off; 429 over the limit)
//   STAFF   POST /api/v1/commands/MeasSurveyCardsIssue                       (Owner / Manager; gated by meas.guest.survey)
// Only the booking-site listener's allow-list (HccListeners: /public/booking) keeps the internet-facing port away from this route: it is reachable on the hotel network only.
using Hcc.Application.Commands;
using Hcc.Application.Meas;
using Hcc.Application.WebBooking;
using Hcc.Contracts;
using Hcc.Contracts.Meas;
using Hcc.Domain.Errors;
using Hcc.Infrastructure.SqlServer;
using Hcc.Infrastructure.SqlServer.Meas;
using Hcc.Operations.Meas;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hcc.Api.Endpoints;

public static class QrSurveyEndpoints
{
    public static IServiceCollection AddQrSurveyModule(this IServiceCollection services)
    {
        services.AddSingleton(sp => new SqlSurveyTokenStore(sp.GetRequiredService<SqlPlatform>().Connections));
        services.AddSingleton<IMeasSurveyTokenStore>(sp => sp.GetRequiredService<SqlSurveyTokenStore>());
        services.TryAddSingleton<PublicRateLimiter>();
        services.AddSingleton<QrSurveyService>();
        return services;
    }

    /// <summary>The most a public survey body may hold (bytes). Kestrel's default is about 30 MB.</summary>
    public const int MaxBodyBytes = 4096;

    private static async Task<PublicSurveyRequest> ReadBodyAsync(HttpContext http, CancellationToken ct)
    {
        var limit = http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = MaxBodyBytes;
        if (http.Request.ContentLength > MaxBodyBytes) throw HccException.Validation("The request could not be read.");
        try { return await http.Request.ReadFromJsonAsync<PublicSurveyRequest>(ct).ConfigureAwait(false) ?? throw HccException.Validation("The answers could not be read."); }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or NotSupportedException) { throw HccException.Validation("The answers could not be read."); }
    }

    private static IResult Refuse(HttpContext http, QrOutcome o) => o.Kind switch
    {
        QrOutcomeKind.Limited => LimitedReply(http, o),
        _ => Results.NotFound(new ErrorResponse(nameof(HccErrorCode.NOT_FOUND), GuestRules.PublicClosedMessage)),
    };

    private static IResult LimitedReply(HttpContext http, QrOutcome o)
    {
        http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(o.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Results.Json(new ErrorResponse(nameof(HccErrorCode.UNAVAILABLE), "Too many answers just now. Please wait a few minutes and try again."), statusCode: StatusCodes.Status429TooManyRequests);
    }

    public static RouteGroupBuilder MapQrSurveyEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var pub = api.MapGroup("/public/survey");
        pub.MapGet("/status", async (HttpContext http, QrSurveyService svc, IWebBookingStore property, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var (gate, open) = await svc.StatusAsync(property.PublicPropertyAsync, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
            return gate.Kind == QrOutcomeKind.Limited ? Refuse(http, gate) : Results.Ok(new PublicSurveyStatus(open));
        });
        // The body is NOT a bound parameter: the address limit and the open check run first, then the body is read with a hard cap of MaxBodyBytes (a survey is well under 2 KB).
        pub.MapPost(string.Empty, async (HttpContext http, QrSurveyService svc, IWebBookingStore property, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var key = http.Request.Headers[ApiConventions.IdempotencyKeyHeader].ToString();
            var o = await svc.SubmitAsync(property.PublicPropertyAsync, http.Connection.RemoteIpAddress, key, c => ReadBodyAsync(http, c), ct).ConfigureAwait(false);
            return o.Kind == QrOutcomeKind.Thanks ? Results.Ok(new PublicSurveyReceipt(true, GuestRules.PublicThanks)) : Refuse(http, o);
        });

        var s = api.MapHccSecured();
        s.MapPost("/commands/" + QrSurveyService.OpIssue, async (HttpContext http, MeasSurveyCardsIssueRequest body, QrSurveyService svc, CancellationToken ct) =>
            http.HccReply(await svc.IssueCardsAsync(http.HccCommand(QrSurveyService.OpIssue), body, ct).ConfigureAwait(false)));
        return api;
    }
}

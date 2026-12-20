using Hcc.Application.Invoices;
using Hcc.Contracts.Invoices;
using Hcc.Infrastructure.SqlServer;
using Hcc.Infrastructure.SqlServer.Invoices;

namespace Hcc.Api.Endpoints;

/// <summary>
/// Tax invoices and credit notes (W3-6): <c>POST /api/v1/commands/{IssueInvoice|RequestCreditNote|DecideCreditNote}</c> (Idempotency-Key) and
/// <c>GET /api/v1/invoices?from=&amp;to=</c> (register), <c>/invoices/gstr1?from=&amp;to=</c>, <c>/invoices/{id}</c>, <c>/invoices/by-source/{kind}/{id}</c>, <c>/invoices/{id}/document?format=html|text</c>,
/// <c>/credit-notes/{id}</c>, <c>/credit-notes/{id}/document</c>, <c>/credit-note-requests[?status=]</c>. Every route requires a session.
/// </summary>
public static class InvoicesEndpoints
{
    public static IServiceCollection AddInvoicesModule(this IServiceCollection services)
    {
        services.AddSingleton<IInvoiceStore>(sp => new SqlInvoiceStore(sp.GetRequiredService<SqlPlatform>().Connections));
        services.AddSingleton<IInvoiceSource, FolioInvoiceSource>();   // W3-4 adds its group master-folio source as another IInvoiceSource
        services.AddSingleton<IInvoiceSource, PosInvoiceSource>();     // DEC-072: settled outlet POS bills, RST series
        services.AddSingleton<Hcc.Application.Pos.IPosInvoicePort, PosInvoicePort>(); // the POS settle / void issue their documents through it
        services.AddSingleton<IInvoiceDocumentRenderer, SimpleInvoiceRenderer>(); // ETP-REUSE: ETP PDF exporter behind the same port
        services.AddSingleton<InvoiceService>();
        services.AddSingleton<IPaperInvoiceStore>(sp => new SqlPaperInvoiceStore()); // PAP lanes 1-2: paper bills re-entry (the manual bill-book series typed from paper)
        services.AddSingleton<IPaperReentryStore>(sp => new SqlPaperReentryStore(sp.GetRequiredService<SqlPlatform>().Connections)); // PAP lanes 3-4
        services.AddSingleton<PaperReentryService>();
        services.AddSingleton<PaperInvoiceService>();
        services.AddSingleton<Hcc.Application.Stays.IPaperCheckoutPort, Hcc.Application.Stays.PaperCheckoutPort>(); // PAP FIX1 2: CheckoutStay {PaperBill} marks the stay in its own transaction
        services.AddSingleton<InvoiceQueries>();
        return services;
    }

    public static RouteGroupBuilder MapInvoicesEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapHccSecured();
        g.MapPost("/commands/" + InvoiceService.OpIssue, async (HttpContext http, IssueInvoiceRequest body, InvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.IssueInvoiceAsync(http.HccCommand(InvoiceService.OpIssue), body, ct)));
        g.MapPost("/commands/" + InvoiceService.OpRequestCreditNote, async (HttpContext http, RequestCreditNoteRequest body, InvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.RequestCreditNoteAsync(http.HccCommand(InvoiceService.OpRequestCreditNote), body, ct)));
        g.MapPost("/commands/" + InvoiceService.OpDecideCreditNote, async (HttpContext http, DecideCreditNoteRequest body, InvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.DecideCreditNoteAsync(http.HccCommand(InvoiceService.OpDecideCreditNote), body, ct)));

        // PAP lanes 1-2 (DEC-326 / 327): the manual bill-book series is typed in from the paper copy; HCC never generates a number of it.
        g.MapPost("/commands/" + PaperInvoiceService.OpEnter, async (HttpContext http, EnterPaperInvoiceRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.EnterAsync(http.HccCommand(PaperInvoiceService.OpEnter), body, ct)));
        g.MapPost("/commands/" + PaperInvoiceService.OpConfirm, async (HttpContext http, FolioPaperRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.ConfirmAsync(http.HccCommand(PaperInvoiceService.OpConfirm), body, ct)));
        g.MapPost("/commands/" + PaperInvoiceService.OpReject, async (HttpContext http, RejectPaperInvoiceRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.RejectAsync(http.HccCommand(PaperInvoiceService.OpReject), body, ct)));
        g.MapPost("/commands/" + PaperInvoiceService.OpNeeded, async (HttpContext http, FolioPaperRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.MarkNeededAsync(http.HccCommand(PaperInvoiceService.OpNeeded), body, ct)));
        g.MapPost("/commands/" + PaperInvoiceService.OpBook, async (HttpContext http, RecordPaperBookRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.RecordBookAsync(http.HccCommand(PaperInvoiceService.OpBook), body, ct)));
        g.MapPost("/commands/" + PaperInvoiceService.OpCancel, async (HttpContext http, CancelPaperNumberRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.CancelNumberAsync(http.HccCommand(PaperInvoiceService.OpCancel), body, ct)));

        g.MapPost("/commands/" + PaperInvoiceService.OpUncancel, async (HttpContext http, UncancelPaperNumberRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.UncancelNumberAsync(http.HccCommand(PaperInvoiceService.OpUncancel), body, ct)));
        g.MapPost("/commands/" + PaperInvoiceService.OpRelease, async (HttpContext http, ReleasePaperStayRequest body, PaperInvoiceService s, CancellationToken ct) =>
            http.HccReply(await s.ReleaseStayAsync(http.HccCommand(PaperInvoiceService.OpRelease), body, ct)));

        g.MapPost("/commands/" + PaperReentryService.OpOpen, async (HttpContext http, OpenPaperOutageRequest body, PaperReentryService s, CancellationToken ct) => http.HccReply(await s.OpenAsync(http.HccCommand(PaperReentryService.OpOpen), body, ct)));
        g.MapPost("/commands/" + PaperReentryService.OpRestore, async (HttpContext http, RestorePaperOutageRequest body, PaperReentryService s, CancellationToken ct) => http.HccReply(await s.RestoreAsync(http.HccCommand(PaperReentryService.OpRestore), body, ct)));
        g.MapPost("/commands/" + PaperReentryService.OpDay, async (HttpContext http, RecordPaperOutageDayRequest body, PaperReentryService s, CancellationToken ct) => http.HccReply(await s.RecordDayAsync(http.HccCommand(PaperReentryService.OpDay), body, ct)));
        g.MapPost("/commands/" + PaperReentryService.OpClose, async (HttpContext http, ClosePaperOutageRequest body, PaperReentryService s, CancellationToken ct) => http.HccReply(await s.CloseAsync(http.HccCommand(PaperReentryService.OpClose), body, ct)));
        g.MapPost("/commands/" + PaperReentryService.OpCountersign, async (HttpContext http, CountersignPaperOutageRequest body, PaperReentryService s, CancellationToken ct) => http.HccReply(await s.CountersignAsync(http.HccCommand(PaperReentryService.OpCountersign), body, ct)));
        g.MapPost("/commands/" + PaperReentryService.OpReceipt, async (HttpContext http, RecordPaperReceiptRequest body, PaperReentryService s, CancellationToken ct) => http.HccReply(await s.RecordReceiptAsync(http.HccCommand(PaperReentryService.OpReceipt), body, ct)));
        g.MapPost("/commands/" + PaperReentryService.OpShift, async (HttpContext http, EnterPaperShiftRequest body, PaperReentryService s, CancellationToken ct) => http.HccReply(await s.EnterShiftAsync(http.HccCommand(PaperReentryService.OpShift), body, ct)));
        g.MapGet("/invoices/paper", async (HttpContext http, PaperReentryService s, CancellationToken ct) => { var (p, u) = http.HccActor(); return Results.Ok(await s.StaysAsync(p, u, ct)); });
        g.MapGet("/invoices/paper/outages", async (HttpContext http, PaperReentryService s, CancellationToken ct) => { var (p, u) = http.HccActor(); return Results.Ok(await s.OutagesAsync(p, u, ct)); });

        g.MapGet("/invoices", async (HttpContext http, InvoiceQueries q, DateOnly from, DateOnly to, CancellationToken ct) =>
        {
            var (p, u) = http.HccActor();
            return Results.Ok(await q.RegisterAsync(p, u, from, to, ct));
        });
        g.MapGet("/invoices/gstr1", async (HttpContext http, InvoiceQueries q, DateOnly from, DateOnly to, CancellationToken ct) =>
        {
            var (p, u) = http.HccActor();
            return Results.Ok(await q.Gstr1Async(p, u, from, to, ct));
        });
        g.MapGet("/invoices/by-source/{sourceKind}/{sourceId:long}", async (string sourceKind, long sourceId, HttpContext http, InvoiceQueries q, CancellationToken ct) =>
        {
            var (p, u) = http.HccActor();
            return Results.Ok(await q.GetInvoiceForSourceAsync(p, u, sourceKind, sourceId, ct)); // W4-3 sync layer
        });
        g.MapGet("/invoices/{invoiceId:long}", async (long invoiceId, HttpContext http, InvoiceQueries q, CancellationToken ct) =>
        {
            var (p, u) = http.HccActor();
            return Results.Ok(await q.GetInvoiceAsync(p, u, invoiceId, ct));
        });
        g.MapGet("/invoices/{invoiceId:long}/document", async (long invoiceId, HttpContext http, InvoiceQueries q, CancellationToken ct, string? format = null) =>
        {
            var (p, u) = http.HccActor();
            var d = await q.RenderInvoiceAsync(p, u, invoiceId, format, ct);
            return Results.Content(d.Content, d.ContentType);
        });
        g.MapGet("/credit-notes/{creditNoteId:long}", async (long creditNoteId, HttpContext http, InvoiceQueries q, CancellationToken ct) =>
        {
            var (p, u) = http.HccActor();
            return Results.Ok(await q.GetCreditNoteAsync(p, u, creditNoteId, ct));
        });
        g.MapGet("/credit-notes/{creditNoteId:long}/document", async (long creditNoteId, HttpContext http, InvoiceQueries q, CancellationToken ct, string? format = null) =>
        {
            var (p, u) = http.HccActor();
            var d = await q.RenderCreditNoteAsync(p, u, creditNoteId, format, ct);
            return Results.Content(d.Content, d.ContentType);
        });
        g.MapGet("/credit-note-requests", async (HttpContext http, InvoiceQueries q, CancellationToken ct, string? status = null) =>
        {
            var (p, u) = http.HccActor();
            return Results.Ok(await q.RequestsAsync(p, u, status, ct));
        });
        return api;
    }
}

// SF3 lane C2 qrsurvey (owner decision D-4, 19 Dec 2026): the guest QR survey.
//
// PUBLIC route (no staff session; one of two login-free write routes, the other is the booking-site request POST /public/booking/requests): POST /api/v1/public/survey and GET /api/v1/public/survey/status.
//   * OFF until the Owner switches Master configuration > Measurement reports > "meas.survey.qrPublic" on (default OFF). While it is off, or while the
//     survey item meas.guest.survey / the measurement module is off, the route answers "closed" and stores nothing.
//   * Rate limited with the web-booking limiter (PublicRateLimiter): per client address (QrIpMax a window) and per presented token (QrTokenMax a window), plus a DAILY cap per room card
//     counted from stored data (meas.survey_token_day, setting meas.survey.qrDailyCap): over it the guest still sees the thanks, nothing is stored, the dropped answer is counted for staff,
//     the token bucket keyed on a hash of whatever was presented, so an unknown token is limited exactly like a valid one.
//   * The token names a ROOM and nothing else. The route reads meas.survey_token + inv.room + inv.room_type only: never a reservation, a stay or a guest; the
//     answer stores the room TYPE (the same column the desk form fills), never the room number. It cannot say whether the room is occupied.
//   * An unknown / rotated token gets the SAME answer as a valid one (200, the thanks text) and nothing is stored: a caller cannot probe for tokens.
//   * No personal data: the body has no member for a name, phone, e-mail, ID, room or stay; any other member is refused (MEAS_ID_DATA); the comment is at most
//     PublicCommentMax (300) characters and an ID-number-looking comment is refused (GuestIdRules, as for the desk form).
//   * The answer lands in meas.survey through IMeasGuestStore.InsertSurveyAsync with via 'qr': the existing capture, no second store.
// STAFF: MeasSurveyCardsIssue (Owner / Manager) creates a token for every room that has none and rotates the rooms named; CardsForAsync feeds the card sheet.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hcc.Application.Commands;
using Hcc.Application.Configuration;
using Hcc.Application.Meas;
using Hcc.Application.WebBooking;
using Hcc.Contracts;
using Hcc.Contracts.Meas;
using Hcc.Domain.Configuration;
using Hcc.Domain.Errors;
using Hcc.Domain.GuestIds;

namespace Hcc.Operations.Meas;

public enum QrOutcomeKind { Thanks, Closed, Limited }

/// <summary>What the HTTP layer needs: the kind, the retry-after of a limit.</summary>
public sealed record QrOutcome(QrOutcomeKind Kind, TimeSpan RetryAfter = default);

/// <summary>The property resolver of the web-booking site (<c>IWebBookingStore.PublicPropertyAsync</c>): the one property the public routes serve; null when none exists.</summary>
public delegate Task<(int PropertyId, string Name)?> PublicProperty(CancellationToken ct);

public sealed class QrSurveyService(IMeasSurveyTokenStore tokens, IMeasGuestStore guest, IMeasCaptureCommon common, ICommandRunner runner, IMeasurementGate gate,
    ISettingsReader settings, PublicRateLimiter limiter, TimeProvider clock)
{
    public const string OpIssue = "MeasSurveyCardsIssue";
    public const string PublicOperation = "MeasPublicSurvey";
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(GuestRules.QrWindowMinutes);
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Open = the Owner's switch is ON and the survey item (module, pack, item) is on. A switch that cannot be read counts as off.</summary>
    public async Task<bool> IsOpenAsync(int propertyId, CancellationToken ct = default)
    {
        try
        {
            var v = await settings.GetAsync(propertyId, GuestRules.QrPublicSwitch, null, ct).ConfigureAwait(false);
            if (v.Kind != ConfigValueKind.Boolean || !v.Flag) return false;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
        return await gate.IsOnAsync(propertyId, GuestRules.ItemSurvey, ct).ConfigureAwait(false);
    }

    private static string Hex(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    /// <summary>A fresh 128-bit token, 22 characters of base64url.</summary>
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The shape of a token: only letters, digits, '-' and '_', 16 to 32 characters. Anything else is looked up as "unknown" without touching SQL.</summary>
    public static bool TokenShapeOk(string? t) => t is { Length: >= 16 and <= 32 } && t.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_');

    // ═════ public ═════

    /// <summary>GET status: the page asks whether it may show the form. Rate limited per address; no token, no hotel data.</summary>
    public async Task<(QrOutcome Gate, bool Open)> StatusAsync(PublicProperty property, System.Net.IPAddress? client, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (!limiter.TryAcquire("qrsurvey-ip", client, GuestRules.QrIpMax, Window, out var retry)) return (new QrOutcome(QrOutcomeKind.Limited, retry), false);
        var site = await property(ct).ConfigureAwait(false);
        var open = site is { } s && await IsOpenAsync(s.PropertyId, ct).ConfigureAwait(false);
        return (new QrOutcome(open ? QrOutcomeKind.Thanks : QrOutcomeKind.Closed), open);
    }

    /// <summary>
    /// The order is the rule: client address limit, then "open?", then the body is READ (so a closed or limited route never parses it; the endpoint caps it at a few KB), then the token limit,
    /// then EVERY check that can refuse (key length, extra members, scores, comment), and only then the token lookup. After the lookup nothing can differ between a valid and an unknown token:
    /// a reused key, a card over its daily cap and a retired card all end in the same "thanks".
    /// </summary>
    public async Task<QrOutcome> SubmitAsync(PublicProperty property, System.Net.IPAddress? client, string? idempotencyKey, Func<CancellationToken, Task<PublicSurveyRequest>> readBody, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(readBody);
        if (!limiter.TryAcquire("qrsurvey-ip", client, GuestRules.QrIpMax, Window, out var retry)) return new QrOutcome(QrOutcomeKind.Limited, retry);
        var site = await property(ct).ConfigureAwait(false);
        if (site is not { } s || !await IsOpenAsync(s.PropertyId, ct).ConfigureAwait(false)) return new QrOutcome(QrOutcomeKind.Closed);
        var body = await readBody(ct).ConfigureAwait(false);
        ArgumentNullException.ThrowIfNull(body);

        // The token bucket counts every presented value (valid or not) under a hash of it: same limit, same refusal, no hint whether the token exists.
        var presented = body.Token ?? string.Empty;
        if (!limiter.TryAcquire("qrsurvey-token", Hex(presented)[..24], GuestRules.QrTokenMax, Window, out var retryToken)) return new QrOutcome(QrOutcomeKind.Limited, retryToken);

        // Every refusal comes BEFORE the lookup and never depends on the token (an unknown token and a valid one are refused for the same bad key or body).
        var key = string.IsNullOrWhiteSpace(idempotencyKey) ? Guid.NewGuid().ToString("N") : idempotencyKey.Trim();
        if (key.Length > ApiConventions.IdempotencyKeyMaxLength) throw HccException.Validation($"{ApiConventions.IdempotencyKeyHeader} must be 1–{ApiConventions.IdempotencyKeyMaxLength} characters.");
        if (body.Extra is { Count: > 0 } extra)
            throw Reasoned(HccErrorCode.VALIDATION, "MEAS_ID_DATA", $"A survey never stores personal data or guest identity ({extra.Keys.First()}). Leave it out.");
        var comment = string.IsNullOrWhiteSpace(body.Comment) ? null : body.Comment.Trim();
        var input = new GuestRules.SurveyInput("qr", body.Overall ?? 0, body.Cleanliness ?? 0, body.Staff ?? 0, body.Value ?? 0, body.Breakfast, body.Recommend ?? -1, comment, body.Consent);
        if (GuestRules.PublicSurveyProblem(input) is { } p) throw Reasoned(HccErrorCode.VALIDATION, p.Reason, p.Message);

        var hit = TokenShapeOk(body.Token) ? await tokens.FindAsync(s.PropertyId, body.Token!, ct).ConfigureAwait(false) : null;
        if (hit is null)
        {
            if (TokenShapeOk(body.Token)) await tokens.NoteRetiredAttemptAsync(s.PropertyId, body.Token!, ct).ConfigureAwait(false);   // an old printed card: counted for staff, same thanks
            return new QrOutcome(QrOutcomeKind.Thanks);
        }

        var cap = await DailyCapAsync(s.PropertyId, ct).ConfigureAwait(false);
        var cid = MeasCaptureService.ClientId("qr-" + key, 60);
        // The runner key is fresh per call: the client's key only names the answer (cid). A reused key can therefore never fail with IDEMPOTENCY_MISMATCH (that would tell a valid token from an unknown one):
        // the second call finds the answer already saved and ends in the same thanks.
        var ctx = new CommandContext(s.PropertyId, WebBookingActors.PublicWeb, PublicOperation, Guid.NewGuid().ToString("N"));
        await runner.RunAsync(ctx, new { cid }, async (tx, c) =>
        {
            if (await guest.SurveyExistsAsync(tx, cid, c).ConfigureAwait(false))
            {
                await tx.AuditAsync("MEAS_SURVEY_DUPLICATE", Tgt(cid), $"{cid} · survey already saved", c).ConfigureAwait(false);   // every command audits (SqlCommandRunner)
                return new MeasCaptureResult(cid, $"{cid} · survey already saved");
            }

            var now = clock.GetUtcNow().UtcDateTime;
            if (!await tokens.TakeDaySlotAsync(tx, hit.RoomId, HotelDay(now), cap, now, c).ConfigureAwait(false))
            {
                // the guest still gets the thanks (no oracle); staff see the dropped count next to the card; every command audits (SqlCommandRunner), the line has no room and no token
                await tx.AuditAsync("MEAS_SURVEY_CAP", Tgt(cid), $"{cid} · over the daily cap of a card: not stored", c).ConfigureAwait(false);
                return new MeasCaptureResult(cid, "over the daily cap of the card: not stored");
            }

            await guest.InsertSurveyAsync(tx, new MeasSurveyRow(cid, now, "qr", null, hit.RoomType, null, input.Overall, input.Cleanliness, input.Staff, input.Value, input.Breakfast, input.Recommend,
                input.Comment, null), c).ConfigureAwait(false);
            var line = $"{cid} · survey via qr · overall {input.Overall}/5 · recommend {input.Recommend}/10";
            await tx.AuditAsync("MEAS_SURVEY_ADD", Tgt(cid), line, c).ConfigureAwait(false);
            return new MeasCaptureResult(cid, line);
        }, ct).ConfigureAwait(false);
        return new QrOutcome(QrOutcomeKind.Thanks);
    }

    /// <summary>The Owner's daily cap per room card (Master configuration, default 20, 1 to 500); an unreadable value counts as the default.</summary>
    public async Task<int> DailyCapAsync(int propertyId, CancellationToken ct = default)
    {
        try
        {
            var v = await settings.GetAsync(propertyId, GuestRules.QrDailyCapKey, null, ct).ConfigureAwait(false);
            if (v.Kind == ConfigValueKind.Number) return (int)Math.Clamp(v.Number, 1, 500);
        }
        catch (Exception e) when (e is not OperationCanceledException) { /* default */ }
        return GuestRules.QrDailyCapDefault;
    }

    /// <summary>The Owner's guest-facing address (null when unreadable or empty).</summary>
    public async Task<string?> GuestAddressAsync(int propertyId, CancellationToken ct = default)
    {
        try
        {
            var v = await settings.GetAsync(propertyId, GuestRules.GuestAddressKey, null, ct).ConfigureAwait(false);
            return v.Kind == ConfigValueKind.Text ? v.Text : null;
        }
        catch (Exception e) when (e is not OperationCanceledException) { return null; }
    }

    /// <summary>The day a card's cap counts and shows: the hotel's calendar day (IST, fixed +05:30), so it changes at midnight in the hotel, not at 05:30.</summary>
    private static DateOnly HotelDay(DateTime utc) => DateOnly.FromDateTime(utc.AddMinutes(330));

    private static string Tgt(string cid) => ("survey:" + cid)[..Math.Min(60, 7 + cid.Length)];

    private static HccException Reasoned(HccErrorCode code, string reason, string message) =>
        new(code, message, new Dictionary<string, System.Text.Json.JsonElement> { ["reason"] = System.Text.Json.JsonSerializer.SerializeToElement(reason) });

    // ═════ staff ═════

    private static bool CardRole(IReadOnlyList<string> roles) => roles.Any(r => r is "OWN" or "MGR");

    /// <summary>The cards of every room for the Owner / Manager; null for anyone else (the survey tokens are not shown to the other roles).</summary>
    public async Task<IReadOnlyList<MeasSurveyCardView>?> CardsForAsync(int propertyId, int principalId, CancellationToken ct = default)
    {
        var roles = await common.RoleCodesAsync(propertyId, principalId, clock.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
        return CardRole(roles) ? await tokens.CardsAsync(propertyId, HotelDay(clock.GetUtcNow().UtcDateTime), ct).ConfigureAwait(false) : null;
    }

    public async Task<CommandResult<MeasCaptureResult>> IssueCardsAsync(CommandContext ctx, MeasSurveyCardsIssueRequest r, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(r);
        await gate.EnsureOnAsync(ctx.PropertyId, GuestRules.ItemSurvey, ct).ConfigureAwait(false);
        var roles = await common.RoleCodesAsync(ctx.PropertyId, ctx.PrincipalId, clock.GetUtcNow().UtcDateTime, ct).ConfigureAwait(false);
        if (!CardRole(roles)) throw new HccException(HccErrorCode.FORBIDDEN, "Access denied: the survey cards are made by the Owner or a Manager.");
        if (GuestRules.GuestAddressProblem(await GuestAddressAsync(ctx.PropertyId, ct).ConfigureAwait(false)) is { } addr) throw Reasoned(HccErrorCode.VALIDATION, "MEAS_ADDRESS", addr);
        var rotate = (r.RotateRooms ?? []).Select(x => (x ?? string.Empty).Trim()).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (rotate.Count > 500) throw HccException.Validation("Too many rooms to renew at once.");
        return await runner.RunAsync(ctx with { Operation = OpIssue }, r, async (tx, c) =>
        {
            var (created, rotated, unknown) = await tokens.IssueAsync(tx, rotate, NewToken, ctx.PrincipalId, c).ConfigureAwait(false);
            if (unknown.Count > 0) throw HccException.Validation($"Room {string.Join(", ", unknown)} was not found.");
            var line = string.Create(Inv, $"Survey cards · {created} made · {rotated} renewed");
            await tx.AuditAsync("MEAS_SURVEY_CARDS_ISSUE", "survey-cards", line, c).ConfigureAwait(false);
            return new MeasCaptureResult("cards", line);
        }, ct).ConfigureAwait(false);
    }
}

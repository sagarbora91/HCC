using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Text.Json;
using Hcc.Contracts;
using Hcc.Contracts.Configuration;
using Hcc.Contracts.Meas;
using Hcc.Integration.Tests.Harness;

namespace Hcc.Integration.Tests;

/// <summary>
/// [SF3-QRSURVEY] the guest QR survey over HTTP with the real composition on SQL (owner decision D-4, 19 Dec 2026). The anonymous client has no cookie, no token, no device header.
/// OFF (the default): the route says "The survey is closed." and stores nothing. ON: a valid room token stores ONE row in meas.survey (via qr, the room type, no stay / booking / person);
/// an unknown token gets the same 200 and stores nothing; the 6th answer of one token is 429; a 301-character comment, a personal-data member and an ID number are 422; the staff cards are
/// Owner / Manager only; nothing else under /public/survey exists; a public caller can read nothing of the hotel. Twin of Hcc.Meas.Tests Sf3QrSurveyServiceTests and the prototype's stream-sf3-qrsurvey.mjs.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3QrSurveyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Seed = """
        INSERT inv.property(code, name, time_zone, business_date) VALUES ('DEMO', N'HCC Demo Residency (fictional)', 'Asia/Kolkata', '2026-10-24');
        DECLARE @p INT = SCOPE_IDENTITY();
        INSERT inv.room_type(property_id, code, max_occupancy, name, rack_rate_paise, sort_order) VALUES (@p, 'Deluxe', 3, N'Deluxe', 200000, 1);
        DECLARE @t INT = SCOPE_IDENTITY();
        INSERT inv.room_type(property_id, code, max_occupancy, name, rack_rate_paise, sort_order) VALUES (@p, 'Suite', 4, N'Suite', 350000, 2);
        DECLARE @s INT = SCOPE_IDENTITY();
        INSERT inv.room(property_id, room_no, room_type_id) VALUES (@p, '105', @t), (@p, '106', @s), (@p, '107', @t), (@p, '108', @t), (@p, '109', @t), (@p, '110', @t), (@p, '111', @t), (@p, '112', @t);
        EXEC inv.usp_rebuild_type_night_count @p, '2026-10-01', '2027-01-01';
        SELECT @p;
        """;

    private const string ClientHeader = "X-Test-Client";

    /// <summary>A request carrying <see cref="ClientHeader"/> arrives from that address (the rate limiter keys on it).</summary>
    private static Task<HccServer> ServerAsync() => HccServer.StartAsync(Seed, Ct, app => app.Use(async (http, next) =>
    {
        if (http.Request.Headers.TryGetValue(ClientHeader, out var ip)) http.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
        await next(http);
    }));

    private static HttpClient Phone(HccServer s, string ip)
    {
        var c = new HttpClient { BaseAddress = s.BaseAddress };   // no cookie, no bearer, no device header: a guest's phone
        c.DefaultRequestHeaders.Add(ClientHeader, ip);
        return c;
    }

    private const string Closed = "The survey is closed.", Thanks = "Thank you. Your answers were received.";

    private static object Answers(string token, string? comment = null, params (string Key, object Value)[] extra)
    {
        var d = new Dictionary<string, object?> { ["token"] = token, ["overall"] = 5, ["cleanliness"] = 4, ["staff"] = 5, ["value"] = 4, ["breakfast"] = 4, ["recommend"] = 9, ["consent"] = true };
        if (comment is not null) d["comment"] = comment;
        foreach (var (k, v) in extra) d[k] = v;
        return d;
    }

    private static async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Raw)> PostAsync(HttpClient anon, object body, string? key = null)
    {
        var r = await Wire.PostAsync(anon, "/public/survey", body, key ?? Wire.NewKey("qr"), Ct);
        return (r.StatusCode, await r.Content.ReadAsStringAsync(Ct), r);
    }

    private static string? ReasonOf(string json) => JsonSerializer.Deserialize<ErrorResponse>(json, HccServer.Json)!.Details is { } d && d.TryGetValue("reason", out var v) ? v.GetString() : null;

    private static void From(HttpClient phone, string ip)
    {
        phone.DefaultRequestHeaders.Remove(ClientHeader);
        phone.DefaultRequestHeaders.Add(ClientHeader, ip);
    }

    private static async Task<bool> OpenAsync(HttpClient phone, CancellationToken ct) =>
        JsonSerializer.Deserialize<PublicSurveyStatus>(await phone.GetStringAsync(ApiConventions.BasePath + "/public/survey/status", ct), HccServer.Json)!.Open;

    /// <summary>The Owner changes a Master configuration value; returns the setting's new version (the next change on the same key must send it).</summary>
    private static async Task<string?> SetAsync(HttpClient owner, string key, bool value, string? version = null)
    {
        using var r = await Wire.PostAsync(owner, "/commands/SetSetting", new SetSettingRequest(key, JsonSerializer.SerializeToElement(value), ExpectedVersion: version), Wire.NewKey("set"), Ct);
        var text = await r.Content.ReadAsStringAsync(Ct);
        Assert.True(r.IsSuccessStatusCode, key + ": " + text);
        var res = JsonSerializer.Deserialize<SetSettingResult>(text, HccServer.Json)!;
        Assert.Equal("applied", res.Status);
        return res.Version;
    }

    private const string GoodAddress = "https://hcc-hotel.test:5443";

    private static async Task<string?> SetTextAsync(HttpClient owner, string key, string value, string? version = null)
    {
        using var r = await Wire.PostAsync(owner, "/commands/SetSetting", new SetSettingRequest(key, JsonSerializer.SerializeToElement(value), ExpectedVersion: version), Wire.NewKey("set"), Ct);
        var text = await r.Content.ReadAsStringAsync(Ct);
        Assert.True(r.IsSuccessStatusCode, key + ": " + text);
        return JsonSerializer.Deserialize<SetSettingResult>(text, HccServer.Json)!.Version;
    }

    private static async Task<string?> SetNumberAsync(HttpClient owner, string key, long value, string? version = null)
    {
        using var r = await Wire.PostAsync(owner, "/commands/SetSetting", new SetSettingRequest(key, JsonSerializer.SerializeToElement(value), ExpectedVersion: version), Wire.NewKey("set"), Ct);
        var text = await r.Content.ReadAsStringAsync(Ct);
        Assert.True(r.IsSuccessStatusCode, key + ": " + text);
        return JsonSerializer.Deserialize<SetSettingResult>(text, HccServer.Json)!.Version;
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostKeyAsync(HttpClient anon, object body, string key)
    {
        var r = await PostAsync(anon, body, key);
        return (r.Status, r.Body);
    }

    [Fact]
    public async Task SF3_QRSURVEY_off_by_default_then_on_the_full_public_path_the_limits_and_the_cards()
    {
        await using var s = await ServerAsync();
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        using var anon = Phone(s, "192.168.7.10");

        // ── the cards: refused until the guest-facing address is a reachable one (fix 3), Owner / Manager only; tokens read through GET /meas/captures by the same two roles only ──
        await SetTextAsync(staff.Owner, "meas.survey.guestAddress", GoodAddress);
        await Wire.CommandFailsAsync(staff.Reception, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
        await Wire.CommandFailsAsync(staff.Housekeeper, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), HttpStatusCode.Forbidden, "FORBIDDEN", Ct);
        var made = await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), Ct);
        Assert.Equal("Survey cards · 8 made · 0 renewed", made.Message);
        var again = await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), Ct);
        Assert.Equal("Survey cards · 0 made · 0 renewed", again.Message);
        var cards = (await Wire.GetAsync<MeasCapturesView>(staff.Owner, "/meas/captures", Ct)).SurveyCards!;
        Assert.Equal(["105", "106", "107", "108", "109", "110", "111", "112"], cards.Select(c => c.Room));
        Assert.Equal("Suite", cards[1].RoomType);
        Assert.All(cards, c => Assert.Matches("^[A-Za-z0-9_-]{22}$", c.Token));
        Assert.Equal(cards.Count, cards.Select(c => c.Token).Distinct().Count());
        Assert.Null((await Wire.GetAsync<MeasCapturesView>(staff.Reception, "/meas/captures", Ct)).SurveyCards);
        Assert.Null((await Wire.GetAsync<MeasCapturesView>(staff.Housekeeper, "/meas/captures", Ct)).SurveyCards);
        var t = cards.Select(c => c.Token).ToArray();   // one token per scenario: the limit counts every attempt of a token

        // ── OFF (the default): closed, nothing stored, and the status says closed ──
        Assert.False(await OpenAsync(anon, Ct));
        var off = await PostAsync(anon, Answers(t[0]));
        Assert.Equal(HttpStatusCode.NotFound, off.Status);
        Assert.Equal(Closed, JsonSerializer.Deserialize<ErrorResponse>(off.Body, HccServer.Json)!.Message);
        Assert.Equal("no-store", off.Raw.Headers.CacheControl?.ToString());
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));
        // the staff paths work with the switch OFF (desk entry and the signed-in qr path)
        await Wire.CommandAsync<MeasCaptureResult>(staff.Reception, "MeasSurveyAdd", new MeasSurveyAddRequest("desk-1", "desk", null, 5, 4, 5, 4, null, 9, null, true), Ct);
        await Wire.CommandAsync<MeasCaptureResult>(staff.Housekeeper, "MeasSurveyAdd", new MeasSurveyAddRequest("staff-qr-1", "qr", null, 5, 4, 5, 4, null, 9, null, true), Ct);
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));

        // ── only the Owner can switch it on (Master configuration, Owner-only) ──
        using (var refused = await Wire.PostAsync(staff.Reception, "/commands/SetSetting", new SetSettingRequest("meas.survey.qrPublic", JsonSerializer.SerializeToElement(true)), Wire.NewKey("set"), Ct))
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(await OpenAsync(anon, Ct));
        var switchVersion = await SetAsync(staff.Owner, "meas.survey.qrPublic", true);
        Assert.True(await OpenAsync(anon, Ct));

        // ── ON, valid token: one row, via qr, the room TYPE, nothing about a stay or a person; the same Idempotency-Key is the same answer ──
        var ok = await PostAsync(anon, Answers(t[0], "Quiet room, friendly staff"), "page-1");
        Assert.Equal(HttpStatusCode.OK, ok.Status);
        var receipt = JsonSerializer.Deserialize<PublicSurveyReceipt>(ok.Body, HccServer.Json)!;
        Assert.Equal((true, Thanks), (receipt.Ok, receipt.Message));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(anon, Answers(t[0], "Quiet room, friendly staff"), "page-1")).Status);
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM meas.survey WHERE via = 'qr' AND client_id = 'qr-page-1'", Ct));
        Assert.Equal("qr", (string)(await s.ScalarAsync("SELECT via FROM meas.survey WHERE client_id = 'qr-page-1'", Ct))!);
        Assert.Equal("Deluxe", ((string)(await s.ScalarAsync("SELECT room_type FROM meas.survey WHERE client_id = 'qr-page-1'", Ct))!).Trim());
        Assert.Equal("Quiet room, friendly staff", (string)(await s.ScalarAsync("SELECT comment FROM meas.survey WHERE client_id = 'qr-page-1'", Ct))!);
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM meas.survey WHERE client_id = 'qr-page-1' AND (reservation_id IS NOT NULL OR entered_by IS NOT NULL OR channel IS NOT NULL)", Ct));
        Assert.Equal(0, await s.CountAsync($"SELECT COUNT(*) FROM plat.audit_event WHERE detail LIKE '%{t[0]}%' OR target LIKE '%{t[0]}%'", Ct));
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('meas.survey') AND name IN ('room_id','room_no','guest_name','phone','email','stay_id','token')", Ct));

        // ── an unknown / malformed token gets the SAME 200 and the same body, and nothing is stored ──
        var rows = await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct);
        foreach (var bad in new[] { "Zz9_-aaaaaaaaaaaaaaaaaa", "short", "../../etc/passwd", t[0] + "x", "" })
        {
            var u = await PostAsync(anon, Answers(bad));
            Assert.Equal((HttpStatusCode.OK, ok.Body), (u.Status, u.Body));
        }

        Assert.Equal(rows, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));

        // ── comment 300 / 301, personal data, ID number, consent (other address, one token per scenario) ──
        From(anon, "192.168.7.11");
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(anon, Answers(t[1], new string('a', 300)))).Status);
        Assert.Equal("Suite", ((string)(await s.ScalarAsync("SELECT room_type FROM meas.survey WHERE LEN(comment) = 300", Ct))!).Trim());
        var longComment = await PostAsync(anon, Answers(t[2], new string('a', 301)));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "MEAS_VALIDATION"), (longComment.Status, ReasonOf(longComment.Body)));
        Assert.Contains("at most 300 characters", longComment.Body, StringComparison.Ordinal);
        foreach (var field in new[] { "name", "phone", "email", "room", "stay" })
        {
            var p = await PostAsync(anon, Answers(t[3], null, (field, "x")));
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "MEAS_ID_DATA"), (p.Status, ReasonOf(p.Body)));
        }

        Assert.Equal("MEAS_ID_DATA", ReasonOf((await PostAsync(anon, Answers(t[4], null, ("booking", "HCC-1041")))).Body));
        Assert.Equal("MEAS_ID_DATA", ReasonOf((await PostAsync(anon, Answers(t[4], "My Aadhaar is 2345 6789 0124"))).Body));
        Assert.Equal("MEAS_NO_CONSENT", ReasonOf((await PostAsync(anon, Answers(t[4], null, ("consent", false)))).Body));
        Assert.Equal(rows + 1, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));

        // ── the token limit: one token takes 5 answers in the window, the 6th is 429 with Retry-After; an unknown token runs out at the same attempt ──
        From(anon, "192.168.7.12");
        var sent = 0;
        HttpStatusCode last;
        do { last = (await PostAsync(anon, Answers(t[5]))).Status; sent++; } while (last == HttpStatusCode.OK && sent < 10);
        Assert.Equal((HttpStatusCode.TooManyRequests, GuestRules5 + 1), (last, sent));
        var limited = await PostAsync(anon, Answers(t[5]));
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.Status);
        Assert.NotNull(limited.Raw.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(anon, Answers(t[6]))).Status);   // another room's card is not limited
        var u2 = 0;
        HttpStatusCode lastU;
        do { lastU = (await PostAsync(anon, Answers("Zz9_-bbbbbbbbbbbbbbbbbb"))).Status; u2++; } while (lastU == HttpStatusCode.OK && u2 < 10);
        Assert.Equal((HttpStatusCode.TooManyRequests, sent), (lastU, u2));

        // ── nothing else under /public/survey; a public caller reads nothing of the hotel and cannot run a staff command ──
        foreach (var path in new[] { "/public/survey/rooms", "/public/survey/cards", "/public/survey/" + t[0], "/meas/captures", "/meas/survey-cards" })
        {
            using var r = await anon.GetAsync(ApiConventions.BasePath + path, Ct);
            Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.MethodNotAllowed, path + " " + r.StatusCode);
        }

        using (var noAuth = await Wire.PostAsync(anon, "/commands/MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), Wire.NewKey("x"), Ct)) Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
        using (var noAuth2 = await Wire.PostAsync(anon, "/commands/MeasSurveyAdd", new MeasSurveyAddRequest("x", "qr", null, 5, 4, 5, 4, null, 9, null, true), Wire.NewKey("x"), Ct)) Assert.Equal(HttpStatusCode.Unauthorized, noAuth2.StatusCode);

        // ── renewing a card: the old token stops (same answer, nothing stored), the new one works; an unknown room is refused ──
        From(anon, "192.168.7.13");
        await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(["112"]), Ct);
        var fresh = (await Wire.GetAsync<MeasCapturesView>(staff.Owner, "/meas/captures", Ct)).SurveyCards!.Single(c => c.Room == "112").Token;
        Assert.NotEqual(t[7], fresh);
        var before = await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(anon, Answers(t[7]))).Status);   // the renewed-out card: the same answer, nothing stored
        Assert.Equal(before, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(anon, Answers(fresh))).Status);
        Assert.Equal(before + 1, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));
        await Wire.CommandFailsAsync(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(["999"]), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);

        // ── the Owner switches it off again: closed at once; the qr rows are in the table the satisfaction report reads ──
        await SetAsync(staff.Owner, "meas.survey.qrPublic", false, switchVersion);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(anon, Answers(fresh))).Status);
        Assert.False(await OpenAsync(anon, Ct));
        Assert.True(await s.CountAsync("SELECT COUNT(*) FROM meas.survey WHERE via = 'qr' AND reservation_id IS NULL AND entered_by IS NULL", Ct) >= 5);
    }

    private const int GuestRules5 = 5;   // Hcc.Operations GuestRules.QrTokenMax (pinned by Hcc.Meas.Tests SF3_QRSURVEY_literals_match_the_prototype)

    [Fact]
    public async Task SF3_QRSURVEY_the_address_limit_stops_a_token_guesser_and_the_measurement_item_off_closes_the_route()
    {
        await using var s = await ServerAsync();
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        await SetTextAsync(staff.Owner, "meas.survey.guestAddress", GoodAddress);
        using var guesser = Phone(s, "192.168.9.20");
        using var other = Phone(s, "192.168.9.21");
        await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), Ct);
        var token = (await Wire.GetAsync<MeasCapturesView>(staff.Owner, "/meas/captures", Ct)).SurveyCards![0].Token;
        await SetAsync(staff.Owner, "meas.survey.qrPublic", true);

        for (var i = 0; i < 30; i++) Assert.Equal(HttpStatusCode.OK, (await PostAsync(guesser, Answers("Guess-" + i.ToString("D16", System.Globalization.CultureInfo.InvariantCulture)))).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(guesser, Answers(token))).Status);   // even the right token: this address is out of attempts
        using (var st = await guesser.GetAsync(ApiConventions.BasePath + "/public/survey/status", Ct)) Assert.Equal(HttpStatusCode.TooManyRequests, st.StatusCode);
        Assert.Equal(0, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(other, Answers(token))).Status);   // another phone is not blocked
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));

        await SetAsync(staff.Owner, "meas.guest.survey", false);   // the measurement item off: closed even with the switch on
        var r = await PostAsync(other, Answers(token));
        Assert.Equal(HttpStatusCode.NotFound, r.Status);
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));
        Assert.False(await OpenAsync(other, Ct));
    }

    [Fact]
    public async Task SF3_QRSURVEY_FIX1_valid_and_unknown_tokens_get_the_same_status_and_body_for_every_check_that_can_refuse()
    {
        await using var s = await ServerAsync();
        using var staff = await EndToEndTests.SignInStaffAsync(s);
        await SetTextAsync(staff.Owner, "meas.survey.guestAddress", GoodAddress);
        await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), Ct);
        var t = (await Wire.GetAsync<MeasCapturesView>(staff.Owner, "/meas/captures", Ct)).SurveyCards!.Select(c => c.Token).ToArray();
        await SetAsync(staff.Owner, "meas.survey.qrPublic", true);
        using var phone = Phone(s, "192.168.20.1");
        string U(int i) => "Nobody-" + i.ToString("D15", System.Globalization.CultureInfo.InvariantCulture);
        var rows = await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct);

        // 1 normal
        var v1 = await PostKeyAsync(phone, Answers(t[0]), "k-normal-v");
        var u1 = await PostKeyAsync(phone, Answers(U(1)), "k-normal-u");
        Assert.Equal(v1, u1);
        Assert.Equal(HttpStatusCode.OK, v1.Status);
        // 2 an Idempotency-Key over 80 characters
        var longKey = new string('k', 81);
        var v2 = await PostKeyAsync(phone, Answers(t[1]), longKey);
        var u2 = await PostKeyAsync(phone, Answers(U(2)), longKey);
        Assert.Equal(v2, u2);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, v2.Status);
        // 3 the same key reused with DIFFERENT answers (a valid token used to get 409 IDEMPOTENCY_MISMATCH here)
        var v3a = await PostKeyAsync(phone, Answers(t[2]), "reused");
        var v3b = await PostKeyAsync(phone, Answers(t[2], null, ("overall", 1)), "reused");
        var u3a = await PostKeyAsync(phone, Answers(U(3)), "reused");
        var u3b = await PostKeyAsync(phone, Answers(U(3), null, ("overall", 1)), "reused");
        Assert.Equal((v3a, v3b), (u3a, u3b));
        Assert.Equal(HttpStatusCode.OK, v3b.Status);
        Assert.Equal(1, await s.CountAsync("SELECT COUNT(*) FROM meas.survey WHERE client_id = 'qr-reused'", Ct));   // the second answer of the reused key was not stored
        // 4 over-long comment, 5 an extra member, 6 a phone number in the comment
        foreach (var (name, make) in new (string, Func<string, object>)[]
        {
            ("long comment", tok => Answers(tok, new string('a', 301))),
            ("extra member", tok => Answers(tok, null, ("name", "x"))),
            ("phone in comment", tok => Answers(tok, "call me on 98765 43210")),
        })
        {
            var i = name.Length;
            var v = await PostKeyAsync(phone, make(t[3 + (name == "long comment" ? 0 : name == "extra member" ? 1 : 2)]), "k-" + name);
            var u = await PostKeyAsync(phone, make(U(10 + i)), "k-" + name);
            Assert.Equal(v, u);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, v.Status);
        }

        Assert.Equal(rows + 2, await s.CountAsync("SELECT COUNT(*) FROM meas.survey", Ct));   // normal + the first of the reused key
    }

    [Fact]
    public async Task SF3_QRSURVEY_FIX2_3_4_5_address_cards_counters_daily_cap_and_the_body_limit()
    {
        await using var s = await ServerAsync();
        using var staff = await EndToEndTests.SignInStaffAsync(s);

        // 3: no cards while the guest-facing address is empty or only a local one
        var empty = await Wire.CommandFailsAsync(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Equal("MEAS_ADDRESS", ReasonOfError(empty));
        var v = await SetTextAsync(staff.Owner, "meas.survey.guestAddress", "http://localhost:4173/");
        var local = await Wire.CommandFailsAsync(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), HttpStatusCode.UnprocessableEntity, "VALIDATION", Ct);
        Assert.Contains("localhost", local.Message, StringComparison.Ordinal);
        await SetTextAsync(staff.Owner, "meas.survey.guestAddress", GoodAddress, v);
        await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest(null), Ct);
        async Task<List<MeasSurveyCardView>> Cards() => [.. (await Wire.GetAsync<MeasCapturesView>(staff.Owner, "/meas/captures", Ct)).SurveyCards!];
        var cards = await Cards();
        Assert.All(cards, c => { Assert.NotNull(c.MadeUtc); Assert.Null(c.RenewedUtc); Assert.Null(c.LastUsedUtc); Assert.Equal((0, 0, 0), (c.AcceptedToday, c.RefusedToday, c.RetiredAttempts)); });
        await SetAsync(staff.Owner, "meas.survey.qrPublic", true);

        // 4: the daily cap (Master configuration) is counted from stored data; over it the guest still sees the same thanks
        await SetNumberAsync(staff.Owner, "meas.survey.qrDailyCap", 2);
        using var phone = Phone(s, "192.168.21.1");
        var first = await PostAsync(phone, Answers(cards[0].Token));
        var bodies = new List<string> { first.Body };
        for (var i = 0; i < 2; i++) bodies.Add((await PostAsync(phone, Answers(cards[0].Token))).Body);
        Assert.All(bodies, b => Assert.Equal(first.Body, b));
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM meas.survey WHERE via = 'qr'", Ct));
        var c0 = (await Cards())[0];
        Assert.Equal((2, 1), (c0.AcceptedToday, c0.RefusedToday));
        Assert.NotNull(c0.LastUsedUtc);
        Assert.Equal(2, await s.CountAsync("SELECT accepted FROM meas.survey_token_day", Ct));   // stored, not in memory

        // 2: renewing retires the printed card: the old one still gets the thanks, is counted, and staff see made / renewed / last used / attempts
        await Wire.CommandAsync<MeasCaptureResult>(staff.Owner, "MeasSurveyCardsIssue", new MeasSurveyCardsIssueRequest([cards[0].Room]), Ct);
        var renewed = (await Cards())[0];
        Assert.NotEqual(cards[0].Token, renewed.Token);
        Assert.NotNull(renewed.RenewedUtc);
        Assert.Equal(0, renewed.RetiredAttempts);
        var old = await PostAsync(phone, Answers(cards[0].Token));
        Assert.Equal((HttpStatusCode.OK, first.Body), (old.Status, old.Body));
        await PostAsync(phone, Answers("Nobody-000000000000001"));   // an unknown value is not counted
        Assert.Equal(1, (await Cards())[0].RetiredAttempts);
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM meas.survey WHERE via = 'qr'", Ct));
        Assert.Null((await Wire.GetAsync<MeasCapturesView>(staff.Reception, "/meas/captures", Ct)).SurveyCards);   // the counters are Owner / Manager only

        // 5: the address limit runs before the body is read, and the body is capped
        using var big = Phone(s, "192.168.21.2");
        var huge = new string('x', 5_000);   // TN1 note 6: just over the 4 KB cap (QrSurveyEndpoints.MaxBodyBytes). A 200,000-character body made the server drop the connection while the client was still sending: a socket error under load, not a 422
        var one = await PostAsync(big, Answers(cards[1].Token, huge));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, one.Status);
        Assert.Contains("could not be read", one.Body, StringComparison.Ordinal);   // refused as too big, NOT parsed and judged as a 5,000-character comment
        for (var i = 1; i < GuestRulesIpMax; i++) await PostAsync(big, Answers(cards[1].Token, huge));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await PostAsync(big, Answers(cards[1].Token, huge))).Status);
        Assert.Equal(2, await s.CountAsync("SELECT COUNT(*) FROM meas.survey WHERE via = 'qr'", Ct));
    }

    private const int GuestRulesIpMax = 30;   // GuestRules.QrIpMax (pinned by the unit test literals)

    private static string? ReasonOfError(ErrorResponse e) => e.Details is { } d && d.TryGetValue("reason", out var v) ? v.GetString() : null;
}

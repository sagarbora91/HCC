// SF3 lane C2 qrsurvey (owner decision D-4, 19 Dec 2026) · QrSurveyService rules with in-memory fakes. Twin of the prototype's tests/stream-sf3-qrsurvey.mjs ([SF3-QRSURVEY]).
// OFF refuses and stores nothing; token / address rate limits; unknown token = same answer as a valid one; comment 300; no personal data; existing capture only; cards Owner / Manager.
using System.Text.Json;
using Hcc.Application.Commands;
using Hcc.Application.Configuration;
using Hcc.Application.Meas;
using Hcc.Application.WebBooking;
using Hcc.Contracts;
using Hcc.Contracts.Meas;
using Hcc.Domain.Configuration;
using Hcc.Domain.Errors;
using Hcc.Operations.Meas;

namespace Hcc.Meas.Tests.Capture;

public sealed class Sf3QrSurveyServiceTests
{
    private const int Owner = 1, Reception = 2, Manager = 3;
    private const string Good = "AbC-_9xyzAbC-_9xyz1234", Good2 = "ZyX-_9abcZyX-_9abc5678", Unknown = "Zz9_-aaaaaaaaaaaaaaaaaa";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Switch default OFF (like Master configuration); every other flag default ON (measurement items).</summary>
    private sealed class Settings : ISettingsReader
    {
        public Dictionary<string, bool> Values { get; } = new(StringComparer.Ordinal);

        private ConfigValue Get(string key) => ConfigValue.Of(Values.TryGetValue(key, out var v) ? v : key != GuestRules.QrPublicSwitch);

        public Task<ConfigValue> GetAsync(int propertyId, string key, DateOnly? on = null, CancellationToken ct = default) => Task.FromResult(Get(key));

        public Task<ConfigValue> GetAsync(ICommandTransaction tx, int propertyId, string key, DateOnly? on = null, CancellationToken ct = default) => Task.FromResult(Get(key));
    }

    private sealed class Tokens : IMeasSurveyTokenStore
    {
        public Dictionary<string, string> RoomTypeByToken { get; } = new(StringComparer.Ordinal) { [Good] = "Deluxe", [Good2] = "Suite" };
        public int Lookups { get; private set; }

        public Task<string?> RoomTypeOfTokenAsync(int propertyId, string token, CancellationToken ct = default)
        {
            Lookups++;
            return Task.FromResult(RoomTypeByToken.TryGetValue(token, out var t) ? t : null);
        }

        public Task<IReadOnlyList<MeasSurveyCardView>> CardsAsync(int propertyId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<MeasSurveyCardView>>([.. RoomTypeByToken.Select((kv, i) => new MeasSurveyCardView("10" + (5 + i), kv.Value, kv.Key))]);

        public Task<(int Created, int Rotated, IReadOnlyList<string> Unknown)> IssueAsync(ICommandTransaction tx, IReadOnlyList<string> rotate, Func<string> newToken, int by, CancellationToken ct = default) =>
            Task.FromResult<(int, int, IReadOnlyList<string>)>((1, rotate.Count(r => r is "105"), [.. rotate.Where(r => r is not ("105" or "106"))]));
    }

    private sealed class Guest : IMeasGuestStore
    {
        public List<MeasSurveyRow> Rows { get; } = [];

        public Task<bool> SurveyExistsAsync(ICommandTransaction tx, string clientId, CancellationToken ct = default) => Task.FromResult(Rows.Any(r => r.ClientId == clientId));

        public Task InsertSurveyAsync(ICommandTransaction tx, MeasSurveyRow row, CancellationToken ct = default) { Rows.Add(row); return Task.CompletedTask; }

        private static T No<T>() => throw new NotSupportedException("A public survey never touches this.");

        public Task<IReadOnlyList<DateTime>> QrSurveyTimesAsync(ICommandTransaction tx, DateTime sinceUtc, CancellationToken ct = default) => No<Task<IReadOnlyList<DateTime>>>();
        public Task<(bool Found, string? RoomType, string? Channel)> SurveyBookingAsync(ICommandTransaction tx, long reservationId, CancellationToken ct = default) => No<Task<(bool, string?, string?)>>();
        public Task<bool> UpsertReviewAsync(ICommandTransaction tx, MeasReviewView row, int by, CancellationToken ct = default) => No<Task<bool>>();
        public Task<IReadOnlyList<MeasRootCauseView>> RootCausesAsync(ICommandTransaction tx, CancellationToken ct = default) => No<Task<IReadOnlyList<MeasRootCauseView>>>();
        public Task<IReadOnlyList<string>> UsedRootCausesAsync(ICommandTransaction tx, CancellationToken ct = default) => No<Task<IReadOnlyList<string>>>();
        public Task ReplaceRootCausesAsync(ICommandTransaction tx, IReadOnlyList<MeasRootCauseView> rows, CancellationToken ct = default) => No<Task>();
        public Task<bool> ComplaintExistsAsync(ICommandTransaction tx, long complaintId, CancellationToken ct = default) => No<Task<bool>>();
        public Task<string?> RootCauseOfAsync(ICommandTransaction tx, string complaintId, CancellationToken ct = default) => No<Task<string?>>();
        public Task SetRootCauseAsync(ICommandTransaction tx, string complaintId, string? code, int by, CancellationToken ct = default) => No<Task>();
        public Task SetLoyaltyTagAsync(ICommandTransaction tx, string customerKey, string? tag, CancellationToken ct = default) => No<Task>();
    }

    private readonly Clock _clock = new();
    private readonly Settings _settings = new();
    private readonly FakeModules _modules = new();
    private readonly Tokens _tokens = new();
    private readonly Guest _guest = new();
    private readonly FakeStore _roles = new();
    private readonly FakeRunner _runner = new();
    private readonly QrSurveyService _svc;
    private static readonly PublicProperty Property = _ => Task.FromResult<(int, string)?>((1, "Demo"));
    private static readonly System.Net.IPAddress Ip1 = System.Net.IPAddress.Parse("10.0.0.21"), Ip2 = System.Net.IPAddress.Parse("10.0.0.22");

    public Sf3QrSurveyServiceTests()
    {
        _roles.Roles[Owner] = ["OWN"]; _roles.Roles[Reception] = ["REC"]; _roles.Roles[Manager] = ["MGR"];
        _svc = new QrSurveyService(_tokens, _guest, _roles, _runner, new MeasurementGate(_settings, _modules), _settings, new PublicRateLimiter(_clock), _clock);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void SwitchOn() => _settings.Values[GuestRules.QrPublicSwitch] = true;

    private static PublicSurveyRequest Body(string? token = Good, string? comment = null, bool consent = true) => new(token, 5, 4, 5, 4, 4, 9, comment, consent);

    private Task<QrOutcome> Send(PublicSurveyRequest b, System.Net.IPAddress? ip = null, string? key = null) => _svc.SubmitAsync(Property, ip ?? Ip1, key ?? Guid.NewGuid().ToString("N"), b, Ct);

    private static async Task<HccException> Refused(Task<QrOutcome> t) => await Assert.ThrowsAsync<HccException>(() => t);

    private static string? Reason(HccException e) => e.Details is { } d && d.TryGetValue("reason", out var v) ? v.GetString() : null;

    [Fact]
    public async Task SF3_QRSURVEY_switch_off_by_default_refuses_stores_nothing_and_does_not_even_look_the_token_up()
    {
        Assert.Equal(QrOutcomeKind.Closed, (await Send(Body())).Kind);
        Assert.Empty(_guest.Rows);
        Assert.Equal(0, _tokens.Lookups);
        Assert.Equal(0, _runner.Runs);
        var (gate, open) = await _svc.StatusAsync(Property, Ip1, Ct);
        Assert.False(open);
        Assert.Equal(QrOutcomeKind.Closed, gate.Kind);
    }

    [Fact]
    public async Task SF3_QRSURVEY_the_survey_item_or_pack_or_module_switched_off_also_answers_closed()
    {
        SwitchOn();
        foreach (var key in new[] { "meas.guest.survey", "meas.pack.guest" })
        {
            _settings.Values[key] = false;
            Assert.Equal(QrOutcomeKind.Closed, (await Send(Body())).Kind);
            _settings.Values.Remove(key);
        }

        Assert.Empty(_guest.Rows);
        Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body())).Kind);
        Assert.Single(_guest.Rows);
        Assert.Equal(QrOutcomeKind.Closed, (await _svc.SubmitAsync(_ => Task.FromResult<(int, string)?>(null), Ip1, "k", Body(), Ct)).Kind);   // no property: closed
    }

    [Fact]
    public async Task SF3_QRSURVEY_switch_on_valid_token_stores_one_qr_survey_with_the_room_type_only()
    {
        SwitchOn();
        Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body(comment: "  Quiet room, friendly staff "), key: "page-1")).Kind);
        var r = Assert.Single(_guest.Rows);
        Assert.Equal(("qr", "Deluxe", null, null, null, "Quiet room, friendly staff", 5, 9), (r.Via, r.RoomType, r.ReservationId, r.Channel, r.EnteredBy, r.Comment, r.Overall, r.Recommend));
        Assert.StartsWith("qr-page-1", r.ClientId, StringComparison.Ordinal);
        var a = Assert.Single(_runner.Audits);
        Assert.Equal((WebBookingActors.PublicWeb, "MEAS_SURVEY_ADD"), (a.Principal, a.Action));
        Assert.DoesNotContain(Good, a.Detail + a.Target, StringComparison.Ordinal);
        Assert.DoesNotContain("Deluxe", a.Detail + a.Target, StringComparison.Ordinal);   // not even the room type in the audit line
        // the same Idempotency-Key = the same answer, once
        await Send(Body(comment: "  Quiet room, friendly staff "), key: "page-1");
        Assert.Single(_guest.Rows);
        var (_, open) = await _svc.StatusAsync(Property, Ip1, Ct);
        Assert.True(open);
    }

    [Fact]
    public async Task SF3_QRSURVEY_unknown_malformed_and_missing_tokens_get_the_same_answer_as_a_valid_one_and_store_nothing()
    {
        SwitchOn();
        var valid = await Send(Body());
        var answers = new List<QrOutcome>();
        foreach (var t in new string?[] { Unknown, null, "", "short", "../../etc/passwd", new string('x', 40), Good + "x", "105" }) answers.Add(await Send(Body(t), Ip2));
        Assert.All(answers, a => Assert.Equal(valid, a));
        Assert.Single(_guest.Rows);
        Assert.Equal(1, _runner.Runs);   // only the valid token reached the command runner
    }

    [Fact]
    public async Task SF3_QRSURVEY_token_rate_limit_5_accepted_6th_limited_other_token_free_later_window_free_unknown_token_limited_alike()
    {
        SwitchOn();
        for (var i = 0; i < GuestRules.QrTokenMax; i++) Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body())).Kind);
        var sixth = await Send(Body());
        Assert.Equal(QrOutcomeKind.Limited, sixth.Kind);
        Assert.True(sixth.RetryAfter > TimeSpan.Zero);
        Assert.Equal(5, _guest.Rows.Count);
        Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body(Good2))).Kind);
        Assert.Equal(6, _guest.Rows.Count);
        // an unknown token is limited exactly like a valid one (same outcome), so the limit reveals nothing
        for (var i = 0; i < GuestRules.QrTokenMax; i++) Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body(Unknown), Ip2)).Kind);
        Assert.Equal(QrOutcomeKind.Limited, (await Send(Body(Unknown), Ip2)).Kind);
        _clock.Now = _clock.Now.AddMinutes(GuestRules.QrWindowMinutes + 1);
        Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body())).Kind);
        Assert.Equal(7, _guest.Rows.Count);
    }

    [Fact]
    public async Task SF3_QRSURVEY_address_rate_limit_stops_a_token_guesser_whatever_the_tokens()
    {
        SwitchOn();
        for (var i = 0; i < GuestRules.QrIpMax; i++) Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body("Guess-" + i.ToString("D16", System.Globalization.CultureInfo.InvariantCulture)))).Kind);
        Assert.Equal(QrOutcomeKind.Limited, (await Send(Body(Good))).Kind);
        Assert.Equal(QrOutcomeKind.Limited, (await _svc.StatusAsync(Property, Ip1, Ct)).Gate.Kind);
        Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body(Good), Ip2)).Kind);   // another phone is not blocked
        Assert.DoesNotContain(_guest.Rows, r => r.RoomType != "Deluxe");
    }

    [Fact]
    public async Task SF3_QRSURVEY_comment_300_is_kept_301_is_refused_and_the_refusal_does_not_depend_on_the_token()
    {
        SwitchOn();
        await Send(Body(comment: new string('a', 300)));
        Assert.Equal(300, Assert.Single(_guest.Rows).Comment!.Length);
        foreach (var t in new[] { Good2, Unknown })
        {
            var e = await Refused(Send(Body(t, new string('a', 301)), Ip2));
            Assert.Equal((HccErrorCode.VALIDATION, "MEAS_VALIDATION", "The comment is at most 300 characters."), (e.Code, Reason(e), e.Message));
        }

        Assert.Single(_guest.Rows);
        Assert.Equal(300, GuestRules.PublicCommentMax);
    }

    [Fact]
    public async Task SF3_QRSURVEY_no_personal_data_extra_members_ID_numbers_and_missing_consent_are_refused()
    {
        SwitchOn();
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var n = 0;
        string Fresh() => "Probe-" + (++n).ToString("D16", System.Globalization.CultureInfo.InvariantCulture);   // the token limit counts every attempt: one token per probe
        foreach (var field in new[] { "name", "guest", "phone", "mobile", "email", "room", "roomNo", "stay", "booking", "reservationId", "idNumber", "aadhaar", "address" })
        {
            var json = $$"""{"token":"{{Fresh()}}","overall":5,"cleanliness":4,"staff":5,"value":4,"recommend":9,"consent":true,"{{field}}":"x"}""";
            var body = JsonSerializer.Deserialize<PublicSurveyRequest>(json, web)!;
            Assert.NotNull(body.Extra);
            var e = await Refused(Send(body, Ip2));
            Assert.Equal((HccErrorCode.VALIDATION, "MEAS_ID_DATA"), (e.Code, Reason(e)));
        }

        Assert.Equal("MEAS_ID_DATA", Reason(await Refused(Send(Body(Fresh(), "My Aadhaar is 2345 6789 0124"), Ip2))));
        Assert.Equal("MEAS_NO_CONSENT", Reason(await Refused(Send(Body(Fresh(), consent: false), Ip2))));
        Assert.Equal("MEAS_VALIDATION", Reason(await Refused(Send(Body(Fresh()) with { Overall = 6 }, Ip2))));
        Assert.Equal("MEAS_VALIDATION", Reason(await Refused(Send(Body(Fresh()) with { Recommend = 11 }, Ip2))));
        Assert.Empty(_guest.Rows);
        // the record has no member that could carry personal data, a room or a stay
        var names = typeof(PublicSurveyRequest).GetProperties().Select(p => p.Name).Where(n => n != "EqualityContract").Order().ToArray();
        Assert.Equal(["Breakfast", "Cleanliness", "Comment", "Consent", "Extra", "Overall", "Recommend", "Staff", "Token", "Value"], names);
    }

    [Fact]
    public async Task SF3_QRSURVEY_the_public_path_reads_no_stay_guest_or_booking_data()
    {
        // The only reads of a public answer: meas.survey_token + inv.room + inv.room_type (the store), IMeasGuestStore.SurveyExists / InsertSurvey (the capture). The Guest fake throws on every other member.
        SwitchOn();
        await Send(Body());
        var sql = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "src", "Hcc.Infrastructure.SqlServer", "Meas", "SqlSurveyTokenStore.cs"), Ct);
        var lookup = sql[sql.IndexOf("RoomTypeOfTokenAsync", StringComparison.Ordinal)..sql.IndexOf("CardsAsync", StringComparison.Ordinal)];
        Assert.DoesNotMatch("(?i)reservation|stay|guest|folio|bill\\.|charge|customer|booking", lookup);
        Assert.Contains("meas.survey_token", lookup, StringComparison.Ordinal);
        var svc = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "src", "Hcc.Operations", "Meas", "QrSurveyService.cs"), Ct);
        var pub = svc[svc.IndexOf("// ═════ public", StringComparison.Ordinal)..svc.IndexOf("// ═════ staff", StringComparison.Ordinal)];
        Assert.DoesNotContain("SurveyBookingAsync", pub, StringComparison.Ordinal);
        Assert.DoesNotContain("QrSurveyTimesAsync", pub, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "src", "Hcc.Operations", "Meas", "QrSurveyService.cs"))) return d.FullName;
        throw new DirectoryNotFoundException("08 Production not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public async Task SF3_QRSURVEY_cards_are_made_and_read_by_the_Owner_and_Manager_only()
    {
        var req = new MeasSurveyCardsIssueRequest(["105"]);
        var e = await Assert.ThrowsAsync<HccException>(() => _svc.IssueCardsAsync(new CommandContext(1, Reception, "x", "k1"), req, Ct));
        Assert.Equal(HccErrorCode.FORBIDDEN, e.Code);
        var ok = await _svc.IssueCardsAsync(new CommandContext(1, Manager, "x", "k2"), req, Ct);
        Assert.Equal("Survey cards · 1 made · 1 renewed", ok.Value.Message);
        var bad = await Assert.ThrowsAsync<HccException>(() => _svc.IssueCardsAsync(new CommandContext(1, Owner, "x", "k3"), new MeasSurveyCardsIssueRequest(["999"]), Ct));
        Assert.Equal("Room 999 was not found.", bad.Message);
        Assert.NotNull(await _svc.CardsForAsync(1, Owner, Ct));
        Assert.NotNull(await _svc.CardsForAsync(1, Manager, Ct));
        Assert.Null(await _svc.CardsForAsync(1, Reception, Ct));
        Assert.Null(await _svc.CardsForAsync(1, 99, Ct));
        _settings.Values["meas.guest.survey"] = false;   // the measurement item off: MEAS_OFF before anything else
        var off = await Assert.ThrowsAsync<HccException>(() => _svc.IssueCardsAsync(new CommandContext(1, Owner, "x", "k4"), req, Ct));
        Assert.Equal("MEAS_OFF", Reason(off));
    }

    [Fact]
    public void SF3_QRSURVEY_tokens_are_128_bit_url_safe_and_the_shape_check_matches()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 200; i++)
        {
            var t = QrSurveyService.NewToken();
            Assert.Equal(22, t.Length);
            Assert.Matches("^[A-Za-z0-9_-]{22}$", t);
            Assert.True(QrSurveyService.TokenShapeOk(t));
            Assert.True(seen.Add(t));
        }

        foreach (var bad in new string?[] { null, "", "short", new string('a', 33), "has space aaaaaaaaaaaaaaaa", "../../aaaaaaaaaaaaaaaa", "ünicodeünicodeünicode" }) Assert.False(QrSurveyService.TokenShapeOk(bad), bad);
    }

    [Fact]
    public void SF3_QRSURVEY_literals_match_the_prototype()
    {
        Assert.Equal(("meas.survey.qrPublic", 300, 5, 10), (GuestRules.QrPublicSwitch, GuestRules.PublicCommentMax, GuestRules.QrTokenMax, GuestRules.QrWindowMinutes));
        Assert.Equal("The survey is closed.", GuestRules.PublicClosedMessage);
        Assert.Equal("Thank you. Your answers were received.", GuestRules.PublicThanks);
        var def = MeasurementCatalogue.Definitions().Single(d => d.Key == GuestRules.QrPublicSwitch);
        Assert.Equal((SettingApprover.Owner, false), (def.Approver, def.Default.Flag));
    }
}

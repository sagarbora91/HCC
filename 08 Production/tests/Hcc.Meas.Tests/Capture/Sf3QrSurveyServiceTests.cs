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
    private const string Good = "AbC-_9xyzAbC-_9xyz1234", Good2 = "ZyX-_9abcZyX-_9abc5678", Old = "OldCard-_9OldCard-_9ab", Unknown = "Zz9_-aaaaaaaaaaaaaaaaaa";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Switch default OFF (like Master configuration); every other flag default ON (measurement items); daily cap 20; guest address a good one unless a test sets it.</summary>
    private sealed class Settings : ISettingsReader
    {
        public Dictionary<string, bool> Values { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, long> Numbers { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Texts { get; } = new(StringComparer.Ordinal) { [GuestRules.GuestAddressKey] = "https://hcc-hotel:5443" };

        private ConfigValue Get(string key) =>
            Numbers.TryGetValue(key, out var n) ? ConfigValue.Of(n)
            : Texts.TryGetValue(key, out var t) ? ConfigValue.Of(t)
            : key == GuestRules.QrDailyCapKey ? ConfigValue.Of(20L)
            : ConfigValue.Of(Values.TryGetValue(key, out var v) ? v : key != GuestRules.QrPublicSwitch);

        public Task<ConfigValue> GetAsync(int propertyId, string key, DateOnly? on = null, CancellationToken ct = default) => Task.FromResult(Get(key));

        public Task<ConfigValue> GetAsync(ICommandTransaction tx, int propertyId, string key, DateOnly? on = null, CancellationToken ct = default) => Task.FromResult(Get(key));
    }

    private sealed class Tokens : IMeasSurveyTokenStore
    {
        public Dictionary<string, (int RoomId, string Type)> Current { get; } = new(StringComparer.Ordinal) { [Good] = (105, "Deluxe"), [Good2] = (106, "Suite") };
        public Dictionary<string, int> Retired { get; } = new(StringComparer.Ordinal) { [Old] = 105 };
        public Dictionary<int, int> RetiredAttempts { get; } = [];
        public Dictionary<int, (int Accepted, int Refused)> Day { get; } = [];
        public int Lookups { get; private set; }
        public List<DateOnly> SlotDays { get; } = [];
        public DateOnly CardsDay { get; private set; }

        public Task<SurveyTokenHit?> FindAsync(int propertyId, string token, CancellationToken ct = default)
        {
            Lookups++;
            return Task.FromResult(Current.TryGetValue(token, out var t) ? new SurveyTokenHit(t.RoomId, t.Type) : null);
        }

        public Task NoteRetiredAttemptAsync(int propertyId, string token, CancellationToken ct = default)
        {
            if (Retired.TryGetValue(token, out var room)) RetiredAttempts[room] = RetiredAttempts.GetValueOrDefault(room) + 1;
            return Task.CompletedTask;
        }

        public Task<bool> TakeDaySlotAsync(ICommandTransaction tx, int roomId, DateOnly day, int cap, DateTime nowUtc, CancellationToken ct = default)
        {
            SlotDays.Add(day);
            var d = Day.GetValueOrDefault(roomId);
            if (d.Accepted < cap) { Day[roomId] = (d.Accepted + 1, d.Refused); return Task.FromResult(true); }
            Day[roomId] = (d.Accepted, d.Refused + 1);
            return Task.FromResult(false);
        }

        public Task<IReadOnlyList<MeasSurveyCardView>> CardsAsync(int propertyId, DateOnly today, CancellationToken ct = default)
        {
            CardsDay = today;
            return Task.FromResult<IReadOnlyList<MeasSurveyCardView>>([.. Current.Select(kv => new MeasSurveyCardView(kv.Value.RoomId.ToString(System.Globalization.CultureInfo.InvariantCulture), kv.Value.Type, kv.Key))]);
        }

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

    private int _bodyReads;

    private Task<QrOutcome> Send(PublicSurveyRequest b, System.Net.IPAddress? ip = null, string? key = null) =>
        _svc.SubmitAsync(Property, ip ?? Ip1, key ?? Guid.NewGuid().ToString("N"), _ => { _bodyReads++; return Task.FromResult(b); }, Ct);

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
        Assert.Equal(QrOutcomeKind.Closed, (await _svc.SubmitAsync(_ => Task.FromResult<(int, string)?>(null), Ip1, "k", _ => Task.FromResult(Body()), Ct)).Kind);   // no property: closed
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
        // FindAsync, NoteRetiredAttemptAsync, TakeDaySlotAsync: every SQL the public path runs
        var lookup = sql[sql.IndexOf("FindAsync", StringComparison.Ordinal)..sql.IndexOf("private static string? Utc", StringComparison.Ordinal)];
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

    // ───────────── fix round 1 (audit findings 1-5 and notes) ─────────────

    private static async Task<(string What, string? Reason)> Outcome(Task<QrOutcome> t)
    {
        try { return ((await t).Kind.ToString(), null); }
        catch (HccException e) { return (e.Code + ":" + e.Message, Reason(e)); }
    }

    [Fact]
    public async Task SF3_QRSURVEY_FIX1_a_valid_and_an_unknown_token_get_identical_results_for_every_check_that_can_refuse()
    {
        SwitchOn();
        var longKey = new string('k', 81);
        static string U(int i) => "Nobody-" + i.ToString("D15", System.Globalization.CultureInfo.InvariantCulture);   // one unknown token per scenario: the token limit counts every attempt
        // normal
        Assert.Equal(await Outcome(Send(Body(Good), Ip1)), await Outcome(Send(Body(U(1)), Ip2)));
        // over-long Idempotency-Key: the same refusal, decided before the token is looked up
        var a = await Outcome(Send(Body(Good2), Ip1, longKey));
        var b = await Outcome(Send(Body(U(2)), Ip2, longKey));
        Assert.Equal(a, b);
        Assert.StartsWith("VALIDATION:", a.What, StringComparison.Ordinal);
        // a key reused with DIFFERENT answers: both end in the same thanks (never IDEMPOTENCY_MISMATCH)
        var other = Body(Good) with { Overall = 1 };
        Assert.Equal(await Outcome(Send(Body(Good), Ip1, "same-key")), await Outcome(Send(Body(U(3)), Ip2, "same-key")));
        Assert.Equal(await Outcome(Send(other, Ip1, "same-key")), await Outcome(Send(other with { Token = U(3) }, Ip2, "same-key")));
        Assert.Equal(1, _guest.Rows.Count(r => r.ClientId.StartsWith("qr-same-key", StringComparison.Ordinal)));   // the second answer of the reused key was not stored
        // over-long comment and an extra member: the same refusal for both
        Assert.Equal(await Outcome(Send(Body(Good2, new string('a', 301)), Ip1)), await Outcome(Send(Body(U(4), new string('a', 301)), Ip2)));
        var extra = new PublicSurveyRequest(Good2, 5, 4, 5, 4, null, 9, null, true) { Extra = new() { ["phone"] = JsonSerializer.SerializeToElement("x") } };
        Assert.Equal(await Outcome(Send(extra, Ip1)), await Outcome(Send(extra with { Token = U(5) }, Ip2)));
    }

    [Fact]
    public async Task SF3_QRSURVEY_FIX2_an_attempt_with_a_retired_card_is_counted_for_staff_and_gets_the_same_thanks()
    {
        SwitchOn();
        var valid = await Send(Body(Good));
        var retired = await Send(Body(Old), Ip2);
        var unknown = await Send(Body(Unknown), Ip2);
        Assert.Equal(valid, retired);
        Assert.Equal(valid, unknown);
        Assert.Equal(1, _tokens.RetiredAttempts[105]);   // only the retired card is counted
        Assert.Single(_guest.Rows);                       // nothing stored for it
    }

    [Fact]
    public async Task SF3_QRSURVEY_FIX3_cards_are_refused_until_the_guest_address_is_a_reachable_one()
    {
        var req = new MeasSurveyCardsIssueRequest(null);
        foreach (var (addr, expected) in new[]
        {
            ("", GuestRules.AddressMissing), ("   ", GuestRules.AddressMissing), ("hcc-hotel:5443", GuestRules.AddressScheme), ("capacitor://localhost", GuestRules.AddressScheme),
            ("file:///E:/x.html", GuestRules.AddressScheme), ("http://localhost:4173/", GuestRules.AddressLocal), ("https://127.0.0.1:5443", GuestRules.AddressLocal),
            ("https://[::1]:5443", GuestRules.AddressLocal), ("https://x.localhost", GuestRules.AddressLocal),
        })
        {
            _settings.Texts[GuestRules.GuestAddressKey] = addr;
            var e = await Assert.ThrowsAsync<HccException>(() => _svc.IssueCardsAsync(new CommandContext(1, Owner, "x", "k-" + addr.Length), req, Ct));
            Assert.Equal(("MEAS_ADDRESS", expected), (Reason(e), e.Message));
        }

        foreach (var good in new[] { "https://hcc-hotel:5443", "http://192.168.1.20:5000/", "https://hotel.example/app?x=1" })
        {
            _settings.Texts[GuestRules.GuestAddressKey] = good;
            Assert.Null(GuestRules.GuestAddressProblem(good));
            await _svc.IssueCardsAsync(new CommandContext(1, Owner, "x", "g-" + good.Length), req, Ct);
        }
    }

    [Fact]
    public async Task SF3_QRSURVEY_FIX4_a_daily_cap_per_card_is_counted_from_stored_data_over_it_the_guest_still_sees_the_thanks()
    {
        SwitchOn();
        _settings.Numbers[GuestRules.QrDailyCapKey] = 3;
        var results = new List<QrOutcome>();
        for (var i = 0; i < 4; i++) results.Add(await Send(Body(Good)));
        Assert.All(results, r => Assert.Equal(QrOutcomeKind.Thanks, r.Kind));   // the 4th looks the same to the guest
        Assert.Equal(3, _guest.Rows.Count);
        Assert.Equal((3, 1), _tokens.Day[105]);                                   // accepted 3, dropped 1: what staff see next to the card
        Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body(Good2))).Kind);       // another card has its own count
        Assert.Equal(4, _guest.Rows.Count);
        Assert.Equal(3, await _svc.DailyCapAsync(1, Ct));
        _settings.Numbers.Remove(GuestRules.QrDailyCapKey);
        Assert.Equal(20, await _svc.DailyCapAsync(1, Ct));
        _settings.Numbers[GuestRules.QrDailyCapKey] = 100000;
        Assert.Equal(500, await _svc.DailyCapAsync(1, Ct));
        Assert.Equal(20, GuestRules.QrDailyCapDefault);
    }

    [Theory]
    [InlineData("2026-12-19T18:29:59Z", "2026-12-19")]   // 23:59:59 in the hotel
    [InlineData("2026-12-19T18:30:00Z", "2026-12-20")]   // 00:00 in the hotel: the new day
    [InlineData("2026-12-19T23:59:59Z", "2026-12-20")]   // 05:29:59 in the hotel
    [InlineData("2026-12-20T00:00:00Z", "2026-12-20")]   // 05:30 in the hotel (UTC midnight): still the same day
    public async Task SF3_QRSURVEY_the_cap_day_is_the_hotel_day_for_counting_and_for_the_card_list(string utc, string day)
    {
        SwitchOn();
        _clock.Now = DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture);
        await Send(Body(Good));
        await _svc.CardsForAsync(1, Owner, Ct);
        var expected = DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, Assert.Single(_tokens.SlotDays));
        Assert.Equal(expected, _tokens.CardsDay);
    }

    [Fact]
    public async Task SF3_QRSURVEY_FIX5_a_closed_or_limited_route_never_reads_the_body()
    {
        Assert.Equal(QrOutcomeKind.Closed, (await Send(Body())).Kind);
        Assert.Equal(0, _bodyReads);
        SwitchOn();
        for (var i = 0; i < GuestRules.QrIpMax; i++) await Send(Body("Guess-" + i.ToString("D16", System.Globalization.CultureInfo.InvariantCulture)));
        var reads = _bodyReads;
        Assert.Equal(QrOutcomeKind.Limited, (await Send(Body(Good))).Kind);
        Assert.Equal(reads, _bodyReads);   // the address limit ran before the body was read
    }

    [Fact]
    public async Task SF3_QRSURVEY_NOTE11_a_phone_number_or_an_e_mail_in_the_comment_is_refused_with_the_same_words()
    {
        SwitchOn();
        var n = 0;
        string Fresh() => "Probe-" + (++n).ToString("D16", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var bad in new[] { "call me 98765 43210", "my number +91 98765-43210 thanks", "0987654321", "mail asha.rao@example.com please", "(022) 2345 6789" })
        {
            var e = await Refused(Send(Body(Fresh(), bad), Ip2));
            Assert.Equal(("MEAS_ID_DATA", GuestRules.ContactInComment), (Reason(e), e.Message));
            Assert.True(GuestRules.LooksLikeContact(bad), bad);
        }

        foreach (var ok in new[] { "Room 105 was great in 2026", "Breakfast 7 to 10, 4 stars", "Paid 1,250 for 2 nights", "only 123456789 here" })
        {
            Assert.False(GuestRules.LooksLikeContact(ok), ok);
            Assert.Equal(QrOutcomeKind.Thanks, (await Send(Body(Fresh(), ok), Ip2)).Kind);
        }
    }
}

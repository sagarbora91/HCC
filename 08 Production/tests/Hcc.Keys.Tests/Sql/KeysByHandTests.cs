using Hcc.Contracts;
using Hcc.Contracts.Keys;
using Hcc.Domain.Errors;
using Hcc.Keys.Tests.Harness;

namespace Hcc.Keys.Tests.Sql;

/// <summary>Records made by hand (extra card, lost card, key returned / cancelled), cancel by room, the check-out hook per room, late results and the card list.</summary>
[Trait("Category", "Sql")]
public sealed class KeysByHandTests : IAsyncLifetime
{
    private KeysWorld _w = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _w = await KeysWorld.CreateAsync(Ct);

    public async ValueTask DisposeAsync() => await _w.DisposeAsync();

    private Task<Hcc.Application.Commands.CommandResult<KeyJobView>> Issue(string booking = "BK-1", string ev = "issued", string? reason = null, int cards = 1) =>
        _w.Commands.RequestKeyAsync(_w.Ctx("reception"), new RequestKeyRequest(_w.Bookings[booking], ev, reason, null, cards), Ct);

    private Task<Hcc.Application.Commands.CommandResult<KeyJobView>> Manual(string booking = "BK-1", string ev = "issued", string? reason = null, bool extra = false, int cards = 1, string? room = null, string? note = null, string user = "reception") =>
        _w.Commands.RecordManualKeyAsync(_w.Ctx(user), new RecordManualKeyRequest(_w.Bookings[booking], ev, reason, note, extra, cards, room), Ct);

    private Task<Hcc.Application.Commands.CommandResult<KeyJobView>> ByHand(string booking = "BK-1", string? room = null) => Manual(booking, "cancelled", room: room);

    private Task<Hcc.Application.Commands.CommandResult<KeyJobView>> Cancel(string booking = "BK-1", string? room = null) =>
        _w.Commands.CancelKeyAsync(_w.Ctx("reception"), new CancelKeyRequest(_w.Bookings[booking], room), Ct);

    private Task<bool> CheckOutHook(string booking = "BK-1") =>
        _w.Commands.CancelForDepartureAsync(_w.PropertyId, _w.Bookings[booking], _w.Users["reception"], "keys:checkout:" + booking, Ct);

    private Task<KeyPanelView> Panel(string booking = "BK-1") => _w.Queries.PanelAsync(_w.PropertyId, _w.Users["manager"], _w.Bookings[booking], Ct);

    private Task<KeyLogView> Log() => _w.Queries.LogAsync(_w.PropertyId, _w.Users["manager"], null, null, null, null, null, null, Ct);

    private Task<int> Count(string where) => _w.CountAsync("SELECT COUNT(*) FROM " + where + ";", Ct);

    private async Task<string> Cards() => (string)(await _w.ScalarAsync(
        "SELECT ISNULL(STRING_AGG(CONCAT(r.room_no, ':', ISNULL(c.card_no, 'hand'), ':', c.status), ' ') WITHIN GROUP (ORDER BY c.card_id), '') FROM ops.key_card c JOIN inv.room r ON r.room_id = c.room_id;", Ct))!;

    private Task Depart(string booking) => _w.ExecAsync($"UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id = {_w.Bookings[booking]};", Ct);

    private Task Move(string booking, string room) => _w.ExecAsync($"UPDATE inv.reservation SET room_id = {_w.Rooms[room]} WHERE reservation_id = {_w.Bookings[booking]};", Ct);

    private async Task Answer(FakeAgent agent, string code, params string[] numbers)
    {
        _w.Clock.Advance(TimeSpan.FromSeconds(1));
        await agent.HeartbeatAsync(true, Ct);
        var job = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, job.JobId, Result(code, numbers), Ct);
    }

    private static AgentResultRequest Result(string code, params string[] numbers) =>
        new(code, null, numbers.FirstOrDefault(), numbers.FirstOrDefault(), "1.0", numbers.Length == 0 ? null : numbers.Select(n => new AgentCard(n, n)).ToList());

    private static async Task<HccException> Refused(HccErrorCode code, Func<Task> act)
    {
        var e = await Assert.ThrowsAsync<HccException>(act);
        Assert.Equal(code, e.Code);
        return e;
    }

    // ── extra and lost cards recorded by hand ──

    [Fact]
    public async Task Extra_cards_recorded_by_hand_replace_nothing_and_a_replacement_still_supersedes()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Refused(HccErrorCode.INVALID_TRANSITION, () => Manual(extra: true)); // no card to copy
        await Issue(cards: 2);
        await Answer(agent, "Ok", "A1", "A2");
        await Refused(HccErrorCode.VALIDATION, () => Manual(extra: true, reason: "lost"));
        await Refused(HccErrorCode.VALIDATION, () => Manual(ev: "reissued", reason: "other", extra: true));
        await Refused(HccErrorCode.VALIDATION, () => Manual(cards: 5));
        await Refused(HccErrorCode.VALIDATION, () => Manual(cards: 0));
        await Refused(HccErrorCode.VALIDATION, () => Manual(room: "301"));
        var view = (await Manual(extra: true, cards: 2, room: "201")).Value;
        Assert.True(view.ExtraCard);
        Assert.Equal(2, view.CardsWritten);
        Assert.Equal("201:A1:active 201:A2:active 201:hand:manual 201:hand:manual", await Cards());
        var totals = (await Log()).Totals;
        Assert.Equal((1, 0, 2, 4), (totals.Issued, totals.Reissued, totals.ExtraCards, totals.Cards));
        Assert.Equal(1, await Count("ops.key_card WHERE status = 'manual' AND end_at = (SELECT MAX(end_at) FROM ops.key_card WHERE card_no = 'A2') AND card_id = (SELECT MAX(card_id) FROM ops.key_card)"));

        await Manual(ev: "reissued", reason: "damaged");
        Assert.Equal("201:A1:superseded 201:A2:superseded 201:hand:superseded 201:hand:superseded 201:hand:manual", await Cards());
    }

    [Fact]
    public async Task A_lost_card_replaced_by_hand_is_recorded_as_lost()
    {
        await Manual();
        await Manual(ev: "reissued", reason: "lost");
        Assert.Equal("201:hand:lost 201:hand:manual", await Cards());
    }

    // ── key returned / cancelled by hand ──

    [Fact]
    public async Task Cancelled_by_hand_closes_this_bookings_cards_of_a_departed_stay_with_the_encoder_offline()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await Answer(agent, "VerifyFailed", "W1");
        await Issue();
        await Answer(agent, "Ok", "A1");
        await Manual(extra: true);
        await Depart("BK-1");
        await Move("BK-4", "201");
        await Issue("BK-4"); // the next guest of the room: recorded as a card of BK-4
        await Answer(agent, "Ok", "N1");
        // N1 superseded BK-1's cards; put them back as a record that was never tidied.
        await _w.ExecAsync("UPDATE ops.key_card SET status = CASE WHEN card_no = 'A1' THEN 'active' ELSE 'manual' END WHERE status = 'superseded';", Ct);
        _w.Clock.Advance(TimeSpan.FromMinutes(5)); // encoder offline

        await Refused(HccErrorCode.VALIDATION, () => Manual(ev: "cancelled", reason: "lost"));
        await Refused(HccErrorCode.VALIDATION, () => Manual(ev: "cancelled", extra: true));
        await Refused(HccErrorCode.VALIDATION, () => Manual(ev: "cancelled", note: new string('n', 101)));
        await Refused(HccErrorCode.FORBIDDEN, () => Manual(ev: "cancelled", user: "housekeeper"));
        var view = (await Manual(ev: "cancelled", note: "cards returned at the desk")).Value;

        Assert.Equal(("manual", "cancelled", "done", "201"), (view.Kind, view.Event, view.State, view.RoomNo));
        Assert.Equal("201:W1:failed 201:A1:checked_out 201:hand:checked_out 201:N1:active", await Cards());
        Assert.Empty((await Panel()).ActiveCards); // the wrong card's alert is cleared too
        Assert.Single((await Panel("BK-4")).ActiveCards);
        Assert.Equal(1, await Count("plat.audit_event WHERE action = 'KEY_MANUAL' AND detail LIKE '%by hand%'"));
        var log = await Log();
        Assert.Equal((1, 2), (log.Totals.Cancelled, log.Totals.Issued)); // the wrongly written job is still no issue
        Assert.Equal(1, log.Rows.Count(r => r.Wrong));
        await Refused(HccErrorCode.INVALID_TRANSITION, () => ByHand()); // nothing left to close
    }

    [Fact]
    public async Task Cancelled_by_hand_works_for_a_room_without_a_lock_and_can_be_limited_to_one_room()
    {
        await Manual("BK-2");
        await Depart("BK-2");
        await ByHand("BK-2");
        Assert.Equal("106:hand:checked_out", await Cards());

        await Manual();
        await Move("BK-1", "101");
        await Manual();
        await Refused(HccErrorCode.INVALID_TRANSITION, () => ByHand(room: "301"));
        await ByHand(room: "201");
        Assert.Equal("106:hand:checked_out 201:hand:checked_out 101:hand:manual", await Cards());
        await Manual();
        await Move("BK-1", "201");
        await Manual();
        await ByHand(); // every room
        Assert.Equal(0, await Count("ops.key_card WHERE status <> 'checked_out' AND status <> 'superseded'"));
    }

    // ── cancel at the encoder ──

    [Fact]
    public async Task Cancel_goes_to_the_stray_room_first_or_to_the_room_asked_for()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await Answer(agent, "VerifyFailed", "W1");
        await Move("BK-1", "101");
        await Issue();
        await Answer(agent, "Ok", "G1");

        Assert.Equal("101", (await Cancel(room: "101")).Value.RoomNo);
        await Answer(agent, "NotSupported");
        Assert.Equal("201", (await Cancel()).Value.RoomNo);
        await Answer(agent, "Ok");
        Assert.Equal("101:G1:active", string.Join(" ", (await Panel()).ActiveCards.Select(c => $"{c.RoomNo}:{c.CardNo}:{c.Status}")));
        Assert.Equal("101", (await Cancel()).Value.RoomNo);
        await Refused(HccErrorCode.INVALID_TRANSITION, () => Cancel(room: "301")); // never a card there
    }

    [Fact]
    public async Task Cancel_is_refused_when_another_guest_is_in_that_room_also_for_a_departed_booking()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await Answer(agent, "VerifyFailed", "W1");
        await Depart("BK-1");
        await Move("BK-4", "201");
        await Issue("BK-4");
        await Answer(agent, "Ok", "N1");

        var e = await Refused(HccErrorCode.INVALID_TRANSITION, () => Cancel());
        Assert.Contains("cancel the old card in BIS by hand, then record it here", e.Message, StringComparison.Ordinal);
        await Refused(HccErrorCode.INVALID_TRANSITION, () => Cancel(room: "201"));
        Assert.Equal(0, await Count("ops.key_job WHERE kind = 'cancel'"));
        await ByHand();
        Assert.Empty((await Panel()).ActiveCards);
        Assert.Single((await Panel("BK-4")).ActiveCards);
    }

    // ── check-out hook ──

    [Fact]
    public async Task Check_out_queues_one_cancel_per_room_with_live_cards_including_hand_and_wrong_cards()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await Answer(agent, "VerifyFailed", "W1"); // 201: only a wrongly written card
        await Move("BK-1", "101");
        await Manual();                            // 101: only a card recorded by hand
        await Depart("BK-1");
        Assert.True(await CheckOutHook());
        Assert.True(await CheckOutHook());
        Assert.Equal(2, await Count("ops.key_job WHERE kind = 'cancel' AND state = 'queued'"));
        Assert.Equal(1, await Count($"ops.key_job WHERE kind = 'cancel' AND room_id = {_w.Rooms["201"]}"));
        Assert.Equal(1, await Count($"ops.key_job WHERE kind = 'cancel' AND room_id = {_w.Rooms["101"]}"));
    }

    [Fact]
    public async Task Check_out_skips_and_audits_a_room_with_another_guest_and_a_hand_card_of_a_room_without_a_lock()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await Answer(agent, "Ok", "A1");
        await Depart("BK-1");
        await Move("BK-4", "201");
        Assert.True(await CheckOutHook());
        await Manual("BK-2");
        await Depart("BK-2");
        Assert.True(await CheckOutHook("BK-2"));
        Assert.Equal(0, await Count("ops.key_job WHERE kind = 'cancel'"));
        Assert.Equal(1, await Count("plat.audit_event WHERE action = 'KEY_CANCEL_SKIP' AND detail LIKE '%201%another guest%'"));
        Assert.Equal(1, await Count("plat.audit_event WHERE action = 'KEY_CANCEL_SKIP' AND detail LIKE '%106%no lock%'"));
    }

    // ── late results ──

    private async Task<(FakeAgent Agent, AgentJob Job)> Abandoned(string ev = "issued", string? reason = null)
    {
        var first = await _w.OnlineAgentAsync(ct: Ct);
        await Issue(ev: ev, reason: reason);
        var job = (await _w.Agent.NextJobAsync(first.EncoderId, first.Token, Ct))!;
        _w.Clock.Advance(TimeSpan.FromMinutes(20));
        await _w.Agent.NextJobAsync(first.EncoderId, first.Token, Ct); // the sweep gives the job up
        return (first, job);
    }

    [Fact]
    public async Task A_newer_wrong_card_does_not_make_a_late_good_card_superseded()
    {
        var (first, job) = await Abandoned();
        var second = await _w.OnlineAgentAsync("FRONTDESK-2", Ct);
        await Issue();
        await Answer(second, "VerifyFailed", "W1");
        await _w.Agent.ResultAsync(first.EncoderId, first.Token, job.JobId, Result("Ok", "G1"), Ct);
        Assert.Equal("201:W1:failed 201:G1:active", await Cards());
    }

    [Fact]
    public async Task A_late_card_does_not_supersede_a_card_written_after_its_request()
    {
        await Manual();
        var (first, job) = await Abandoned("reissued", "damaged");
        _w.Clock.Advance(TimeSpan.FromSeconds(1));
        await Manual(extra: true);
        await _w.Agent.ResultAsync(first.EncoderId, first.Token, job.JobId, Result("Ok", "R1"), Ct);
        Assert.Equal("201:hand:superseded 201:hand:manual 201:R1:active", await Cards());
    }

    // ── card list, hints ──

    [Fact]
    public async Task The_card_list_has_every_card_that_still_counts_and_no_names()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await Answer(agent, "VerifyFailed", "W1");
        await Issue("BK-4", cards: 2);
        await Answer(agent, "WriteFailed", "P1");
        await Manual("BK-2");
        await Manual("BK-2", "reissued", "other");

        var items = (await _w.Queries.CardsAsync(_w.PropertyId, _w.Users["reception"], Ct)).Items;
        Assert.Equal(["201:W1:failed", "301:P1:active", "106::manual"], items.Select(c => $"{c.RoomNo}:{c.CardNo}:{c.Status}"));
        Assert.Equal((true, false, false), (items[0].Wrong, items[0].Partial, items[0].ExtraCard));
        Assert.Equal((false, true, true), (items[1].Wrong, items[1].Partial, items[1].Late));
        Assert.Equal((_w.Bookings["BK-2"], "reissued", "2026-11-04T12:00"), (items[2].ReservationId, items[2].EventType, items[2].EndAt));
        await Refused(HccErrorCode.FORBIDDEN, () => _w.Queries.CardsAsync(_w.PropertyId, _w.Users["housekeeper"], Ct));
    }

    [Fact]
    public async Task A_cancel_that_fails_carries_the_by_hand_hint_on_the_log_row_and_the_job()
    {
        const string Hint = "Cancel the card in BIS by hand, then use Key returned / cancelled by hand here.";
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await Answer(agent, "Ok", "A1");
        var job = (await Cancel()).Value;
        await Answer(agent, "NotSupported");
        Assert.Equal(Hint, (await _w.Queries.JobAsync(_w.PropertyId, _w.Users["manager"], job.JobId, Ct)).Hint);
        Assert.Equal(Hint, (await Log()).Rows.Single(r => r.Event == "cancelled").Hint);
        _w.Clock.Advance(TimeSpan.FromMinutes(5));
        var offline = (await Cancel()).Value;
        Assert.Equal(("EncoderOffline", Hint, Hint), (offline.ErrorCode, offline.Hint, offline.Message));
        var issue = (await Issue()).Value;
        Assert.Contains("key issued manually", issue.Hint, StringComparison.Ordinal);
        Assert.Equal(issue.Hint, (await Log()).Rows.Single(r => r.JobId == issue.JobId).Hint);
    }
}

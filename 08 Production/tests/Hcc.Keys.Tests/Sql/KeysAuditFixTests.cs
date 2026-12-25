using Hcc.Application.Keys;
using Hcc.Contracts;
using Hcc.Contracts.Keys;
using Hcc.Domain.Errors;
using Hcc.Domain.Keys;
using Hcc.Keys.Tests.Harness;

namespace Hcc.Keys.Tests.Sql;

/// <summary>Findings of the audit of claude/keys2: damaged JSON, late cards after check-out, token replace during a job, two encoders on one room.</summary>
public sealed class KeysAuditFixTests : IAsyncLifetime
{
    private KeysWorld _w = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _w = await KeysWorld.CreateAsync(Ct);

    public async ValueTask DisposeAsync() => await _w.DisposeAsync();

    private Task<Hcc.Application.Commands.CommandResult<KeyJobView>> Issue(string booking = "BK-1") =>
        _w.Commands.RequestKeyAsync(_w.Ctx("reception"), new RequestKeyRequest(_w.Bookings[booking], "issued", null, null), Ct);

    private Task<KeyLogView> Log() => _w.Queries.LogAsync(_w.PropertyId, _w.Users["manager"], null, null, null, null, null, null, Ct);

    private Task<KeyPanelView> Panel(string booking = "BK-1") => _w.Queries.PanelAsync(_w.PropertyId, _w.Users["manager"], _w.Bookings[booking], Ct);

    private Task<int> Count(string where) => _w.CountAsync("SELECT COUNT(*) FROM " + where + ";", Ct);

    [Fact]
    public async Task A_long_read_note_is_refused_and_does_not_break_polls_or_the_log()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        try
        {
            await _w.Commands.ReadKeyAsync(_w.Ctx("reception"), new ReadKeyRequest(new string('n', 1100)), Ct);
        }
        catch (HccException e)
        {
            Assert.Equal(HccErrorCode.VALIDATION, e.Code);
        }

        await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct);
        await Log();
        Assert.Equal(0, await Count("ops.key_job WHERE ISJSON(payload_json) <> 1"));
        await Assert.ThrowsAsync<HccException>(() => _w.Commands.ReadKeyAsync(_w.Ctx("reception"), new ReadKeyRequest(new string('n', 101)), Ct));
    }

    [Fact]
    public async Task A_row_with_damaged_json_stays_readable()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await _w.ExecAsync($$"""
            INSERT ops.key_job(job_id, property_id, kind, event_type, reservation_id, room_id, payload_json, requested_by, requested_utc, state, result_json, timeout_utc, encoder_id, picked_utc)
            VALUES (NEWID(), {{_w.PropertyId}}, 'issue_guest', 'issued', {{_w.Bookings["BK-1"]}}, {{_w.Rooms["201"]}}, '{"note":"cut', {{_w.Users["reception"]}}, SYSUTCDATETIME(), 'failed', '{"code":"cut', SYSUTCDATETIME(), '{{agent.EncoderId}}', SYSUTCDATETIME());
            """, Ct);
        await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct);
        Assert.Single((await Log()).Rows);
        Assert.Single((await Panel()).Jobs);
    }

    [Fact]
    public async Task A_long_non_ASCII_agent_message_keeps_the_result_readable()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        var job = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        var message = "Room \"201\" has occupied " + string.Concat(Enumerable.Repeat("कार्ड \"\\\u0001😀", 60));
        var view = await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, job.JobId, new AgentResultRequest("WriteFailed", message, new string('1', 500), new string('क', 500), new string('v', 500)), Ct);
        Assert.StartsWith("Room \"201\"", view.Message, StringComparison.Ordinal);
        Assert.Equal(0, await Count("ops.key_job WHERE ISJSON(result_json) <> 1"));
        Assert.Single((await Log()).Rows);
        Assert.Single((await Panel()).Jobs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_late_card_after_check_out_queues_a_cancel_and_staff_can_cancel_it(bool abandonedFirst)
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        var job = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        if (abandonedFirst)
        {
            await _w.ExecAsync("UPDATE ops.key_job SET picked_utc = DATEADD(second, -300, picked_utc) WHERE state = 'picked';", Ct);
            await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct);
        }

        await _w.ExecAsync($"UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id = {_w.Bookings["BK-1"]};", Ct);
        var result = new AgentResultRequest("Ok", null, "4711", "9", null);
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, job.JobId, result, Ct);
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, job.JobId, result, Ct);
        Assert.Equal(1, await Count("ops.key_job WHERE kind = 'cancel' AND state = 'queued'"));

        // The automatic cancel fails at the encoder: the desk can still send one for the departed booking.
        var auto = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, auto.JobId, new AgentResultRequest("NotSupported", null, null, null, null), Ct);
        Assert.Single((await Panel()).ActiveCards);
        await _w.Commands.CancelKeyAsync(_w.Ctx("reception"), new CancelKeyRequest(_w.Bookings["BK-1"]), Ct);
        var again = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, again.JobId, new AgentResultRequest("Ok", null, null, null, null), Ct);
        Assert.Empty((await Panel()).ActiveCards);
    }

    [Fact]
    public async Task A_late_card_after_a_room_change_cancels_the_old_room_but_never_another_guests_room()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        var job = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        await _w.ExecAsync($"UPDATE inv.reservation SET room_id = {_w.Rooms["101"]} WHERE reservation_id = {_w.Bookings["BK-1"]};", Ct);
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, job.JobId, new AgentResultRequest("Ok", null, "1", "1", null), Ct);
        Assert.Equal(1, await Count($"ops.key_job WHERE kind = 'cancel' AND state = 'queued' AND room_id = {_w.Rooms["201"]}"));

        // BK-4 (room 301): the old room has a new guest by the time the card is reported.
        var cancel = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, cancel.JobId, new AgentResultRequest("Ok", null, null, null, null), Ct);
        await Issue("BK-4");
        var other = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        await _w.ExecAsync($"UPDATE inv.reservation SET status = 'Departed' WHERE reservation_id = {_w.Bookings["BK-4"]};", Ct);
        await _w.ExecAsync($"UPDATE inv.reservation SET room_id = {_w.Rooms["301"]} WHERE reservation_id = {_w.Bookings["BK-1"]};", Ct);
        await _w.Agent.ResultAsync(agent.EncoderId, agent.Token, other.JobId, new AgentResultRequest("Ok", null, "2", "2", null), Ct);
        Assert.Equal(0, await Count($"ops.key_job WHERE kind = 'cancel' AND room_id = {_w.Rooms["301"]}"));
    }

    private async Task<(FakeAgent Agent, AgentJob Job)> Pick(int cards, string booking = "BK-1")
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await _w.Commands.RequestKeyAsync(_w.Ctx("reception"), new RequestKeyRequest(_w.Bookings[booking], "issued", null, null, cards), Ct);
        return (agent, (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!);
    }

    private static AgentResultRequest Answer(string code, params string[] numbers) =>
        new(code, null, numbers.FirstOrDefault(), numbers.FirstOrDefault(), "1.0", numbers.Length == 0 ? null : numbers.Select(n => new AgentCard(n, n)).ToList());

    private Task<KeyJobView> Result(FakeAgent a, AgentJob job, AgentResultRequest answer) => _w.Agent.ResultAsync(a.EncoderId, a.Token, job.JobId, answer, Ct);

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Every_written_card_gets_a_row_once(int cards)
    {
        var (agent, job) = await Pick(cards);
        var numbers = Enumerable.Range(1, cards).Select(i => $"9000000000000000000{i}").ToArray();
        var answer = Answer("Ok", [.. numbers, numbers[0]]); // a repeated number is ignored
        var view = await Result(agent, job, answer);
        await Result(agent, job, answer);
        Assert.Equal(cards, await Count("ops.key_card WHERE status = 'active'"));
        Assert.Equal(numbers, view.CardNos);
        Assert.Equal(string.Join(", ", numbers), Assert.Single((await Log()).Rows).CardNo);
        var panel = await Panel();
        Assert.Equal(numbers, panel.ActiveCards.Select(c => c.CardNo));
        Assert.Equal((1, cards), (panel.BookingCounts.Issued, panel.BookingCounts.Cards));
        Assert.Equal(1, await Count("ops.key_job WHERE ISJSON(result_json) = 1"));
    }

    [Fact]
    public async Task An_older_agent_without_the_array_records_one_card_and_a_count_other_than_asked_is_shown()
    {
        var (agent, job) = await Pick(3);
        await Result(agent, job, new AgentResultRequest("Ok", null, "77", "77", null));
        Assert.Equal(1, await Count("ops.key_card"));
        var row = Assert.Single((await Log()).Rows);
        Assert.Equal((3, 1), (row.Cards, row.CardsWritten));
    }

    [Theory]
    [InlineData("WriteFailed")]
    [InlineData("UiTimeout")]
    public async Task A_partly_failed_job_records_the_confirmed_cards_for_checking(string code)
    {
        var (agent, job) = await Pick(4);
        var answer = Answer(code, "11", "12");
        var view = await Result(agent, job, answer);
        await Result(agent, job, answer);
        Assert.Equal("failed", view.State);
        Assert.StartsWith(KeyRules.PartWrittenWarning, view.Warning, StringComparison.Ordinal);
        Assert.Equal(2, await Count("ops.key_card WHERE status = 'active'"));
        Assert.All((await Panel()).ActiveCards, c => Assert.True(c.PartWritten));
        var log = await Log();
        Assert.True(Assert.Single(log.Rows).PartWritten);
        Assert.Equal((1, 2, 1), (log.Totals.Issued, log.Totals.Cards, log.Totals.Late));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Wrongly_written_cards_are_recorded_but_never_valid_and_replace_nothing(bool late)
    {
        var (agent, first) = await Pick(1);
        await Result(agent, first, Answer("Ok", "1"));
        await _w.Commands.RequestKeyAsync(_w.Ctx("reception"), new RequestKeyRequest(_w.Bookings["BK-1"], "reissued", "lost", null, 2), Ct);
        var job = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        if (late)
        {
            await _w.ExecAsync("UPDATE ops.key_job SET picked_utc = DATEADD(second, -900, picked_utc) WHERE state = 'picked';", Ct);
            await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct);
        }

        var answer = Answer("VerifyFailed", "2", "3");
        var view = await Result(agent, job, answer);
        await Result(agent, job, answer);
        Assert.StartsWith(KeyRules.WrongCardWarning, view.Warning, StringComparison.Ordinal);
        Assert.Equal(2, await Count("ops.key_card WHERE status = 'failed'"));
        Assert.Equal(1, await Count("ops.key_card WHERE status = 'active' AND card_no = '1'")); // the good card stays
        var panel = await Panel();
        Assert.Equal(["2", "3"], panel.ActiveCards.Where(c => c.Wrong).Select(c => c.CardNo));
        var log = await Log();
        Assert.Single(log.Rows, r => r.Wrong); // the test clock stands still, so the row order is not fixed
        Assert.Equal((1, 0, 3, 1), (log.Totals.Issued, log.Totals.Reissued, log.Totals.Cards, log.Totals.Late));

        await _w.Commands.CancelKeyAsync(_w.Ctx("reception"), new CancelKeyRequest(_w.Bookings["BK-1"]), Ct);
        var cancel = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        await Result(agent, cancel, new AgentResultRequest("Ok", null, null, null, null));
        Assert.Empty((await Panel()).ActiveCards);
    }

    [Fact]
    public async Task A_late_report_of_four_cards_records_each_once()
    {
        var (agent, job) = await Pick(4);
        await _w.ExecAsync("UPDATE ops.key_job SET picked_utc = DATEADD(second, -900, picked_utc) WHERE state = 'picked';", Ct);
        await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct);
        await Result(agent, job, Answer("UiTimeout", "1", "2"));
        await Result(agent, job, Answer("Ok", "1", "2", "3", "4"));
        await Result(agent, job, Answer("Ok", "1", "2", "3", "4"));
        Assert.Equal(4, await Count("ops.key_card WHERE status = 'active'"));
        Assert.Equal((1, 4, 1), await Log() is var l ? (l.Totals.Issued, l.Totals.Cards, l.Totals.Late) : default);
    }

    [Fact]
    public async Task The_agent_gets_the_saved_door_name_and_the_event_and_a_replacement_gets_no_extra_card_hint()
    {
        var room = (await _w.Queries.LocksAsync(_w.PropertyId, _w.Users["manager"], Ct)).Locks.Single(l => l.RoomNo == "201");
        await _w.Commands.SaveLockAsync(_w.Ctx("manager"), new SaveKeyLockRequest(room.RoomId, true, null, null, "201-NEW", null, room.Version), Ct);
        var (agent, job) = await Pick(1);
        Assert.Equal(("201-NEW", "issued"), (job.DoorName, job.Event));
        var occupied = new AgentResultRequest("UiTimeout", "Room \"201\" has occupied", null, null, null);
        Assert.Equal(KeyRules.RoomOccupiedHint, (await Result(agent, job, occupied)).Hint);
        await _w.Commands.RequestKeyAsync(_w.Ctx("reception"), new RequestKeyRequest(_w.Bookings["BK-1"], "reissued", "damaged", null), Ct);
        var again = (await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct))!;
        Assert.Equal("reissued", again.Event);
        Assert.Null((await Result(agent, again, occupied)).Hint);
    }

    [Fact]
    public async Task A_token_is_not_replaced_while_a_job_is_running()
    {
        var agent = await _w.OnlineAgentAsync(ct: Ct);
        await Issue();
        await _w.Agent.NextJobAsync(agent.EncoderId, agent.Token, Ct);
        Task Replace() => _w.Commands.RegisterEncoderAsync(_w.Ctx("manager"), new RegisterKeyEncoderRequest(agent.EncoderId, "PC-2", true), Ct);
        Assert.Equal(HccErrorCode.INVALID_TRANSITION, (await Assert.ThrowsAsync<HccException>(Replace)).Code);
        await _w.ExecAsync("UPDATE ops.key_job SET picked_utc = DATEADD(second, -300, picked_utc) WHERE state = 'picked';", Ct);
        await Replace(); // the job has timed out
    }

    [Fact]
    public async Task Two_encoders_finishing_the_same_room_together_leave_one_active_card()
    {
        var a = await _w.OnlineAgentAsync(ct: Ct);
        var b = await _w.OnlineAgentAsync("FRONTDESK-2", Ct);
        for (var i = 0; i < 25; i++)
        {
            await Issue();
            await Issue();
            var one = (await _w.Agent.NextJobAsync(a.EncoderId, a.Token, Ct))!;
            var two = (await _w.Agent.NextJobAsync(b.EncoderId, b.Token, Ct))!;
            await Task.WhenAll(
                Task.Run(() => _w.Agent.ResultAsync(a.EncoderId, a.Token, one.JobId, new AgentResultRequest("Ok", null, "a" + i, "1", null), Ct), Ct),
                Task.Run(() => _w.Agent.ResultAsync(b.EncoderId, b.Token, two.JobId, new AgentResultRequest("Ok", null, "b" + i, "1", null), Ct), Ct));
            Assert.Equal(1, await Count("ops.key_card WHERE status = 'active'"));
        }
    }
}

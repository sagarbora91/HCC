using System.Data;
using System.Text.Json;
using Hcc.Application.Access;
using Hcc.Application.Closing;
using Hcc.Application.Commands;
using Hcc.Application.Expenses;
using Hcc.Application.Pos;
using Hcc.Application.Reporting;
using Hcc.Closing.Tests.Harness;
using Hcc.Contracts;
using Hcc.Contracts.Closing;
using Hcc.Contracts.Expenses;
using Hcc.Contracts.Pos;
using Hcc.Domain.Closing;
using Hcc.Domain.Errors;
using Hcc.Infrastructure.SqlServer.Outbox;
using Hcc.Infrastructure.SqlServer.Reporting;

namespace Hcc.Closing.Tests.Sql;

/// <summary>
/// SF2A-CLOSEBLOCK (owner answer QWQ-1, 2 Dec 2026): open POS checks, key cards of departed rooms not cancelled and a backup that is not OK block
/// RunBusinessDayClose, each with its own typed reason (details.reason CLOSE_POS_OPEN / CLOSE_KEYS_OPEN / CLOSE_BACKUP_NOT_OK) and a plain message; an Owner or
/// Manager passes them with a written reason (at least 10 characters) which is logged (cls.close_override, the audit log, the closing record) and printed
/// on the Owner digest of that date; the override never passes any other blocker. Twin of the prototype's tests/stream-close-override.mjs.
/// The Hotel harness records a good backup on every business date, so every other close test has a genuinely clear backup.
/// </summary>
[Trait("Category", "Sql")]
public sealed class CloseBlockerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateOnly D24 = new(2026, 10, 24);

    private const string Reason = "Backup runs at 02:00; closing now";

    private static Task<CommandResult<CloseRunResult>> CloseWithAsync(Hotel h, int who, string? reason, string? runId = null)
        => h.Closing.RunBusinessDayCloseAsync(h.As(who), Hotel.Key(), new RunBusinessDayCloseRequest(Hotel.Day1, runId ?? "run-" + Guid.NewGuid().ToString("N")[..12], reason), Ct);

    /// <summary>A guest who left today (stay CheckedOut on the business date) with a live key card on the room.</summary>
    private static async Task DepartedWithCardAsync(Hotel h, string roomNo, string status = "active")
    {
        var (res, stay, _) = await h.SeedInHouseAsync(roomNo, "2026-10-24", "2026-10-26", ct: Ct);
        await h.ScalarAsync($"UPDATE gst.stay SET status = 'CheckedOut', checked_out_date = '2026-10-24', checked_out_utc = SYSUTCDATETIME(), checked_out_by = {h.Reception} WHERE stay_id = {stay}; SELECT 1;", Ct);
        await h.ScalarAsync($"""
            INSERT ops.key_card(property_id, event_type, card_no, reservation_id, room_id, begin_at, end_at, issued_by, issued_utc, status)
            VALUES ({h.PropertyId}, 'issued', 'C-{roomNo}', {res}, {h.Rooms[roomNo]}, '2026-10-24 12:00', '2026-10-26 11:00', {h.Reception}, SYSUTCDATETIME(), '{status}'); SELECT 1;
            """, Ct);
    }

    private sealed record PosWorld(Hotel H, PosService Pos, PosCaller Caller, int Outlet, int Thali);

    private static async Task<long> OpenPosCheckAsync(Hotel h)
    {
        var pos = h.Get<PosService>();
        var caller = new PosCaller(h.PropertyId, h.Owner);
        var outlet = (await pos.CreateOutletAsync(caller, Hotel.Key(), new CreateOutletRequest("REST", "Restaurant", "table", ["T1", "T2"]), Ct)).Value.OutletId;
        var thali = (await pos.SaveMenuItemAsync(caller, Hotel.Key(), new SaveMenuItemRequest(null, "THALI", "Thali", "Main", 42000, true, [outlet], null), Ct)).Value.ItemId;
        var o = (await pos.OpenCheckAsync(caller, Hotel.Key(), new OpenCheckRequest(outlet, "T2", null, 2, "Guest"), Ct)).Value;
        await pos.AddItemAsync(caller, Hotel.Key(), new AddCheckItemRequest(o.OrderId, thali, 4, null), Ct);
        await pos.SendKotAsync(caller, Hotel.Key(), new SendKotRequest(o.OrderId, null), Ct);
        return o.OrderId;
    }

    private static async Task<HccException> RefusedAsync(Hotel h, int who, string? reason)
        => await Expect.Fails(HccErrorCode.INVALID_TRANSITION, () => CloseWithAsync(h, who, reason));

    private static string? ReasonOf(HccException ex) => ex.Details!.TryGetValue("reason", out var r) ? r.GetString() : null;

    private static string[] BlockerIds(HccException ex) => [.. ex.Details!["blockers"].EnumerateArray().Select(b => b.GetProperty("id").GetString()!)];

    private static async Task<long> CountAsync(Hotel h, string sql) => await h.LongAsync(sql, Ct);

    [Fact]
    public async Task Key_cards_of_a_departed_room_block_the_close_alone_with_their_own_code_and_a_plain_message()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101");
        var ex = await RefusedAsync(h, h.Manager, null);
        Assert.Equal("CLOSE_KEYS_OPEN", ReasonOf(ex));
        Assert.True(ex.Details!["overridable"].GetBoolean());
        Assert.Equal(["keys"], BlockerIds(ex));
        Assert.Contains("cancel the key cards", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("An Owner or Manager can close with a written reason.", ex.Message, StringComparison.Ordinal);
        var keys = (await h.Closing.GetPreflightAsync(h.As(h.Owner), D24, Ct)).Checks.Single(c => c.Id == "keys");
        Assert.Equal(("Key cards cancelled for departed rooms", true), (keys.Title, keys.Blocking));
        Assert.Equal(["Room 101 · departed, key card still active"], keys.Items.Select(i => i.Label));

        // A cancelled card is history: the same close now runs.
        await h.ScalarAsync("UPDATE ops.key_card SET status = 'checked_out'; SELECT 1;", Ct);
        Assert.Equal("Completed", (await CloseWithAsync(h, h.Manager, null)).Value.Status);
    }

    [Fact]
    public async Task A_wrongly_written_card_of_a_departed_room_blocks_until_it_is_recorded_as_cancelled_by_hand()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101", "failed");
        Assert.Equal("CLOSE_KEYS_OPEN", ReasonOf(await RefusedAsync(h, h.Manager, null)));

        // What "Key returned / cancelled by hand" writes: a done manual job of event 'cancelled' for this booking and room; the card keeps its status.
        await h.ScalarAsync($"""
            INSERT ops.key_job(job_id, property_id, kind, event_type, reservation_id, room_id, payload_json, requested_by, requested_utc, state, timeout_utc, finished_utc)
            SELECT NEWID(), property_id, 'manual', 'cancelled', reservation_id, room_id, '', issued_by, SYSUTCDATETIME(), 'done', SYSUTCDATETIME(), SYSUTCDATETIME() FROM ops.key_card;
            SELECT 1;
            """, Ct);
        Assert.Equal("Completed", (await CloseWithAsync(h, h.Manager, null)).Value.Status);
    }

    [Fact]
    public async Task A_backup_that_is_not_OK_blocks_the_close_alone_missing_failed_or_older_than_the_business_date()
    {
        await using var h = await Hotel.CreateAsync(Ct);

        // Not configured at all (a Trial install): blocks, override available.
        await h.DeleteBackupsAsync(Ct);
        var ex = await RefusedAsync(h, h.Manager, null);
        Assert.Equal(("CLOSE_BACKUP_NOT_OK", true), (ReasonOf(ex), ex.Details!["overridable"].GetBoolean()));
        Assert.Equal(["backup"], BlockerIds(ex));
        Assert.Contains("check the backup", ex.Message, StringComparison.OrdinalIgnoreCase);
        var check = (await h.Closing.GetPreflightAsync(h.As(h.Owner), D24, Ct)).Checks.Single(c => c.Id == "backup");
        Assert.Equal(["No backup recorded"], check.Items.Select(i => i.Label));

        // A good backup from the day before (10-23 12:00 UTC = 17:30 IST) is not today's; a restore drill never counts.
        await h.RecordBackupAsync("Full", true, "2026-10-23 12:00:00", Ct);
        await h.RecordBackupAsync("RestoreDrill", true, "2026-10-24 07:00:00", Ct);
        check = (await h.Closing.GetPreflightAsync(h.As(h.Owner), D24, Ct)).Checks.Single(c => c.Id == "backup");
        Assert.Equal(["Last good backup 2026-10-23 17:30"], check.Items.Select(i => i.Label));
        Assert.Equal(["backup"], BlockerIds(await RefusedAsync(h, h.Manager, null)));

        // A good one today, then a later run that failed: not OK.
        await h.RecordBackupAsync("Full", true, "2026-10-24 06:00:00", Ct);
        Assert.Empty((await h.Closing.GetPreflightAsync(h.As(h.Owner), D24, Ct)).Checks.Single(c => c.Id == "backup").Items);
        await h.RecordBackupAsync("Differential", false, "2026-10-24 09:00:00", Ct);
        check = (await h.Closing.GetPreflightAsync(h.As(h.Owner), D24, Ct)).Checks.Single(c => c.Id == "backup");
        Assert.Equal(["The last backup run failed · last good backup 2026-10-24 11:30"], check.Items.Select(i => i.Label));
        Assert.Equal(["backup"], BlockerIds(await RefusedAsync(h, h.Manager, null)));

        // A newer good run clears it.
        await h.RecordBackupAsync("Differential", true, "2026-10-24 10:00:00", Ct);
        Assert.Equal("Completed", (await CloseWithAsync(h, h.Manager, null)).Value.Status);
    }

    [Fact]
    public async Task The_backup_is_judged_per_database_a_failed_main_backup_is_not_hidden_by_a_good_documents_backup()
    {
        // (a) failed Hcc Full, then a good HccDocuments Full the same date: blocked.
        await using (var h = await Hotel.CreateAsync(Ct))
        {
            await h.DeleteBackupsAsync(Ct);
            await h.RecordBackupAsync("Hcc", "Full", false, "2026-10-24 06:00:00", Ct);
            await h.RecordBackupAsync("HccDocuments", "Full", true, "2026-10-24 07:00:00", Ct);
            Assert.Equal(["backup"], BlockerIds(await RefusedAsync(h, h.Manager, null)));
        }

        // (b) good Hcc, failed HccDocuments (the later run): blocked.
        await using (var h = await Hotel.CreateAsync(Ct))
        {
            await h.DeleteBackupsAsync(Ct);
            await h.RecordBackupAsync("Hcc", "Full", true, "2026-10-24 06:00:00", Ct);
            await h.RecordBackupAsync("HccDocuments", "Full", false, "2026-10-24 07:00:00", Ct);
            Assert.Equal(["backup"], BlockerIds(await RefusedAsync(h, h.Manager, null)));
        }

        // A database whose only good run is from the day before blocks as well.
        await using (var h = await Hotel.CreateAsync(Ct))
        {
            await h.DeleteBackupsAsync(Ct);
            await h.RecordBackupAsync("Hcc", "Full", true, "2026-10-24 06:00:00", Ct);
            await h.RecordBackupAsync("HccDocuments", "Full", true, "2026-10-23 06:00:00", Ct);
            Assert.Equal(["backup"], BlockerIds(await RefusedAsync(h, h.Manager, null)));
        }

        // (c) both good: closes.
        await using (var h = await Hotel.CreateAsync(Ct))
        {
            await h.DeleteBackupsAsync(Ct);
            await h.RecordBackupAsync("Hcc", "Full", true, "2026-10-24 06:00:00", Ct);
            await h.RecordBackupAsync("HccDocuments", "Full", true, "2026-10-24 07:00:00", Ct);
            Assert.Equal("Completed", (await CloseWithAsync(h, h.Manager, null)).Value.Status);
        }
    }

    [Fact]
    public async Task The_override_record_is_append_only_and_tied_to_its_run()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101");
        await CloseWithAsync(h, h.Manager, Reason);
        Assert.Equal(1, await CountAsync(h, "SELECT COUNT(*) FROM cls.close_override"));
        var upd = await Assert.ThrowsAnyAsync<Exception>(() => h.ScalarAsync("UPDATE cls.close_override SET reason = N'edited afterwards, long enough'; SELECT 1;", Ct));
        Assert.Contains("append-only", upd.Message, StringComparison.Ordinal);
        var del = await Assert.ThrowsAnyAsync<Exception>(() => h.ScalarAsync("DELETE cls.close_override; SELECT 1;", Ct));
        Assert.Contains("append-only", del.Message, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(h, "SELECT COUNT(*) FROM cls.close_override"));
        // run_id must be a real close run.
        await Assert.ThrowsAnyAsync<Exception>(() => h.ScalarAsync(
            $"INSERT cls.close_override(property_id, business_date, run_id, overridden_by, overridden_utc, open_checks, detail, reason) VALUES ({h.PropertyId}, '2026-10-24', 999999, {h.Manager}, SYSUTCDATETIME(), 'pos', N'x', N'a long enough reason'); SELECT 1;", Ct));
    }

    [Fact]
    public async Task Open_pos_checks_block_the_close_alone_with_their_own_code()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await OpenPosCheckAsync(h);
        var ex = await RefusedAsync(h, h.Manager, null);
        Assert.Equal(("CLOSE_POS_OPEN", true), (ReasonOf(ex), ex.Details!["overridable"].GetBoolean()));
        Assert.Equal(["pos"], BlockerIds(ex));
        Assert.Contains("Settle each open check", ex.Message, StringComparison.Ordinal);
        Assert.Contains("An Owner or Manager can close with a written reason.", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Manager_overrides_all_three_with_a_reason_and_it_is_logged_in_the_audit_log_the_record_and_the_owner_digest()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101");
        await h.DeleteBackupsAsync(Ct);
        var check = await OpenPosCheckAsync(h);
        Assert.Equal(["backup", "keys", "pos"], BlockerIds(await RefusedAsync(h, h.Manager, null)).Order(StringComparer.Ordinal));

        var r = (await CloseWithAsync(h, h.Manager, "  " + Reason + "  ", "override-run")).Value;
        Assert.Equal(("Completed", D24.AddDays(1)), (r.Status, r.NextBusinessDate));

        // cls.close_override: who, when, which of the three were open, the trimmed reason.
        var rows = await h.RowsAsync($"SELECT overridden_by, open_checks, detail, reason, overridden_utc FROM cls.close_override WHERE property_id = {h.PropertyId} AND business_date = '2026-10-24'",
            rd => (rd.GetInt32(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetDateTime(4)), Ct);
        var row = Assert.Single(rows);
        Assert.Equal((h.Manager, "pos,keys,backup", Reason), (row.Item1, row.Item2, row.Item4));
        Assert.Equal("POS checks (1), key cards (rooms 101), backup not OK", row.Item3);
        Assert.True(row.Item5 > DateTime.UtcNow.AddMinutes(-10));

        // Audit log.
        var audit = await h.RowsAsync($"SELECT principal_id, detail FROM plat.audit_event WHERE action = 'DAY_CLOSE_OVERRIDE' AND property_id = {h.PropertyId}", rd => (rd.GetInt32(0), rd.GetString(1)), Ct);
        var a = Assert.Single(audit);
        Assert.Equal(h.Manager, a.Item1);
        Assert.Contains("closed past: POS checks (1), key cards (rooms 101), backup not OK", a.Item2, StringComparison.Ordinal);
        Assert.Contains("reason: " + Reason, a.Item2, StringComparison.Ordinal);

        // Closing record exception line.
        var snap = await h.Closing.GetSnapshotAsync(h.As(h.Owner), D24, Ct);
        Assert.Contains(snap.Record.Exceptions, e => e.StartsWith($"Close override by user {h.Manager}: closed past POS checks (1), key cards (rooms 101), backup not OK · reason: {Reason}", StringComparison.Ordinal));

        // Owner digest of that date: the e-mail names who, when and why; WhatsApp only counts.
        await using (var conn = await h.Platform.Connections.OpenAsync(Ct))
        await using (var tx = conn.BeginTransaction())
        {
            var evt = new OutboxEvent(1, DigestDraftProjector.BusinessDayClosed, h.PropertyId, JsonSerializer.Serialize(new { propertyId = h.PropertyId, businessDate = "2026-10-24" }), DateTime.UtcNow);
            await h.Get<DigestDraftProjector>().ApplyAsync(evt, conn, tx, Ct);
            tx.Commit();
        }

        var email = (string)(await h.ScalarAsync($"SELECT body FROM digest.draft WHERE property_id = {h.PropertyId} AND business_date = '2026-10-24' AND channel = 'Email'", Ct))!;
        Assert.Contains("Day close overrides: 1\n  Meera (Manager) at ", email, StringComparison.Ordinal);
        Assert.Contains(" · closed past POS checks (1), key cards (rooms 101), backup not OK · reason: " + Reason, email, StringComparison.Ordinal);
        var wa = (string)(await h.ScalarAsync($"SELECT body FROM digest.draft WHERE property_id = {h.PropertyId} AND business_date = '2026-10-24' AND channel = 'WhatsApp'", Ct))!;
        Assert.Contains("Day close overrides 1", wa, StringComparison.Ordinal);
        Assert.DoesNotContain("Meera", wa, StringComparison.Ordinal);
        Assert.DoesNotContain(Reason, wa, StringComparison.Ordinal);
        _ = check;
    }

    [Fact]
    public async Task A_normal_close_has_no_override_line_and_an_override_with_nothing_open_records_nothing()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        Assert.Equal("Completed", (await CloseWithAsync(h, h.Owner, Reason)).Value.Status);   // an override reason with nothing open: closes normally
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM cls.close_override"));
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM plat.audit_event WHERE action = 'DAY_CLOSE_OVERRIDE'"));
        await using var conn = await h.Platform.Connections.OpenAsync(Ct);
        var lines = await SqlCloseOverrideDigest.LinesAsync(h.Platform.Connections, conn, null, h.PropertyId, D24, Ct);
        Assert.Empty(lines);
        Assert.DoesNotContain("override", Hcc.Domain.Reporting.DigestBodies.Email(await FactsAsync(h)), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<Hcc.Domain.Reporting.DigestFacts> FactsAsync(Hotel h)
    {
        var data = await h.Get<IReportSource>().LoadAsync(null, h.PropertyId, D24, D24, Ct);
        var cat = await h.Get<IRevenueCategorySource>().LoadAsync(h.PropertyId, D24, D24, Ct);
        return new Hcc.Domain.Reporting.DigestFacts(D24, Hcc.Domain.Reporting.DailyPackCalculator.Compute(data, D24, D24),
            Hcc.Domain.Reporting.RevenueByCategoryCalculator.Compute(data, cat, D24, D24), 0, 0);
    }

    [Fact]
    public async Task Reception_and_cashier_cannot_override_and_the_override_grant_is_the_Owners_and_Managers_only()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101");
        foreach (var who in new[] { h.Reception, h.Cashier, h.Accountant })
        {
            var ex = await Expect.Fails(HccErrorCode.FORBIDDEN, () => CloseWithAsync(h, who, Reason));
            Assert.NotEmpty(ex.Message);
        }

        var policy = h.Get<IAccessPolicy>();
        Assert.True(await policy.HasAsync(h.PropertyId, h.Owner, ClosingPermissions.CloseOverride, ct: Ct));
        Assert.True(await policy.HasAsync(h.PropertyId, h.Manager, ClosingPermissions.CloseOverride, ct: Ct));
        foreach (var who in new[] { h.Reception, h.Cashier, h.Accountant })
            Assert.False(await policy.HasAsync(h.PropertyId, who, ClosingPermissions.CloseOverride, ct: Ct));
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM cls.close_override"));
        // Nothing was closed: the Owner's override still works.
        Assert.Equal("Completed", (await CloseWithAsync(h, h.Owner, Reason)).Value.Status);
        Assert.Equal(h.Owner, (int)await CountAsync(h, "SELECT overridden_by FROM cls.close_override"));
    }

    [Fact]
    public async Task A_reason_under_ten_characters_after_trimming_is_refused_and_ten_pass()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101");
        foreach (var bad in new[] { "", "   ", "too short", "   123456789   " })
        {
            var ex = await Expect.Fails(HccErrorCode.VALIDATION, () => CloseWithAsync(h, h.Manager, bad));
            Assert.Contains("at least 10 characters", ex.Message, StringComparison.Ordinal);
        }

        await Expect.Fails(HccErrorCode.VALIDATION, () => CloseWithAsync(h, h.Manager, new string('x', 301)));
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM cls.business_day"));
        Assert.Equal("Completed", (await CloseWithAsync(h, h.Manager, "  1234567890 ")).Value.Status);
    }

    [Fact]
    public async Task The_override_does_not_pass_an_older_blocker_pending_expenses_or_an_open_cash_shift()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101");
        await h.DeleteBackupsAsync(Ct);

        // A pending expense: still blocked, listed beside the overridable ones; the typed reason is absent and overridable = false.
        var e = (await h.Get<ExpenseCommands>().SubmitAsync(h.Ctx(h.Reception, ExpenseCommands.OpSubmit), new SubmitExpenseRequest("Aqua Water Cans", "Supplies", 30_000, "UPI", false, Description: "Aqua bill"), Ct)).Value.Expense;
        var ex = await RefusedAsync(h, h.Owner, Reason);
        Assert.Equal(["expenses"], BlockerIds(ex));
        Assert.Null(ReasonOf(ex));
        Assert.False(ex.Details!["overridable"].GetBoolean());
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM cls.close_override"));
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM cls.business_day"));
        await h.Get<ExpenseCommands>().DecideAsync(h.Ctx(h.Manager, ExpenseCommands.OpDecide), new DecideExpenseRequest(e.ExpenseId, e.Version, true, null), Ct);

        // An open cash shift (the cash step, after the preflight the override passed): still blocked, nothing recorded.
        await h.OpenTillAsync(0, Ct);
        var shift = await RefusedAsync(h, h.Owner, Reason);
        Assert.Equal(["shift"], BlockerIds(shift));
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM cls.close_override"));
        Assert.Equal(0, await CountAsync(h, "SELECT COUNT(*) FROM cls.business_day"));
    }

    [Fact]
    public async Task The_night_audit_lines_block_and_agree_with_the_close()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await DepartedWithCardAsync(h, "101");
        await h.DeleteBackupsAsync(Ct);
        await OpenPosCheckAsync(h);
        var audit = await h.Get<NightAuditService>().GetAsync(h.As(h.Owner), null, Ct);
        foreach (var key in new[] { "na.keys", "na.backup", "na.pos" })
        {
            var line = audit.Lines.Single(l => l.Key == key);
            Assert.False(line.Ok, key);
            Assert.True(line.Blocking, key);
        }

        Assert.Equal("1 room still with an active card", audit.Lines.Single(l => l.Key == "na.keys").Detail);
        Assert.Equal("No backup recorded", audit.Lines.Single(l => l.Key == "na.backup").Detail);
        var pre = await h.Closing.GetPreflightAsync(h.As(h.Owner), D24, Ct);
        Assert.Equal(["backup", "keys", "pos"], pre.Checks.Where(c => c.Blocking).Select(c => c.Id).Order(StringComparer.Ordinal));
    }
}

/// <summary>SF2A-CLOSEBLOCK: the pure rules (no database).</summary>
public sealed class CloseOverrideRulesTests
{
    private static readonly DateOnly D = new(2026, 10, 24);

    [Fact]
    public void Only_pos_keys_and_backup_are_overridable_and_each_has_its_own_code()
    {
        Assert.Equal(["backup", "keys", "pos"], CloseRules.Overridable.Order(StringComparer.Ordinal));
        Assert.Equal(("CLOSE_POS_OPEN", "CLOSE_KEYS_OPEN", "CLOSE_BACKUP_NOT_OK"), (CloseOverrideRules.ReasonCode("pos"), CloseOverrideRules.ReasonCode("keys"), CloseOverrideRules.ReasonCode("backup")));
        foreach (var id in new[] { "arrivals", "departures", "holds", "nights", "approvals", "expenses", "posVoids", "shift", "reopened" })
        {
            Assert.DoesNotContain(id, CloseRules.Overridable);
            Assert.Null(CloseOverrideRules.ReasonCode(id));
        }

        Assert.Contains("keys", CloseRules.PreflightBlocking);
        Assert.Contains("backup", CloseRules.PreflightBlocking);
    }

    [Fact]
    public void Blockers_with_an_override_drop_only_the_three()
    {
        PreflightCheck C(string id) => new(id, id, "", true, [new PreflightItem("x", null)]);
        var checks = new[] { C("arrivals"), C("pos"), C("keys"), C("backup"), C("expenses"), C("shift") };
        Assert.Equal(["arrivals", "pos", "keys", "backup", "expenses", "shift"], CloseRules.Blockers(checks).Select(c => c.Id));
        Assert.Equal(["arrivals", "expenses", "shift"], CloseRules.Blockers(checks, null, overridden: true).Select(c => c.Id));
        Assert.Equal(["arrivals", "pos", "keys", "backup", "expenses"], CloseRules.Blockers(checks, CloseRules.PreflightBlocking).Select(c => c.Id));
    }

    [Fact]
    public void The_reason_is_trimmed_and_needs_ten_characters()
    {
        Assert.Equal("1234567890", CloseOverrideRules.EnsureReason("  1234567890  "));
        foreach (var bad in new[] { null, "", "   ", "123456789", "  123456789  " })
            Assert.Equal(Hcc.Contracts.HccErrorCode.VALIDATION, Assert.Throws<Hcc.Domain.Errors.HccException>(() => CloseOverrideRules.EnsureReason(bad)).Code);
        Assert.Throws<Hcc.Domain.Errors.HccException>(() => CloseOverrideRules.EnsureReason(new string('x', 301)));
    }

    [Fact]
    public void Backup_state_boundaries_are_the_business_date_in_hotel_time_a_failed_run_and_no_record()
    {
        Assert.Equal((true, "Backup at 02:00"), CloseOverrideRules.BackupState(new DateTime(2026, 10, 24, 2, 0, 0), false, D));
        Assert.Equal((true, "Backup at 23:59"), CloseOverrideRules.BackupState(new DateTime(2026, 10, 24, 23, 59, 0), false, D));
        Assert.Equal((false, "Last good backup 2026-10-23 23:59"), CloseOverrideRules.BackupState(new DateTime(2026, 10, 23, 23, 59, 0), false, D));
        Assert.Equal((true, "Backup at 00:30"), CloseOverrideRules.BackupState(new DateTime(2026, 10, 25, 0, 30, 0), false, D));   // a close after midnight sees the next calendar day's run
        Assert.Equal((false, "No backup recorded"), CloseOverrideRules.BackupState(null, false, D));
        Assert.Equal((false, "The last backup run failed; no good backup recorded"), CloseOverrideRules.BackupState(null, true, D));
        Assert.Equal((false, "The last backup run failed · last good backup 2026-10-24 02:00"), CloseOverrideRules.BackupState(new DateTime(2026, 10, 24, 2, 0, 0), true, D));
    }

    [Fact]
    public void Describe_lists_what_was_open_in_plain_words()
    {
        var open = new[]
        {
            new CloseOverrideRules.PreflightCheckSummary("pos", 2, ["a", "b"]),
            new CloseOverrideRules.PreflightCheckSummary("keys", 2, ["Room 101 · departed, key card still active", "Room 102 · departed, key card still active"]),
            new CloseOverrideRules.PreflightCheckSummary("backup", 1, ["No backup recorded"]),
        };
        Assert.Equal("POS checks (2), key cards (rooms 101, 102), backup not OK", CloseOverrideRules.Describe(open));
    }

    [Fact]
    public void The_blocked_error_carries_the_typed_reason_of_an_overridable_first_blocker()
    {
        PreflightCheck C(string id) => new(id, id, "hint", true, [new PreflightItem("x", null)]);
        var ex = CloseRules.Blocked(D, [C("keys")]);
        Assert.Equal("CLOSE_KEYS_OPEN", ex.Details!["reason"].GetString());
        Assert.True(ex.Details["overridable"].GetBoolean());
        var mixed = CloseRules.Blocked(D, [C("arrivals"), C("keys")]);
        Assert.False(mixed.Details!.ContainsKey("reason"));
        Assert.False(mixed.Details["overridable"].GetBoolean());
    }
}

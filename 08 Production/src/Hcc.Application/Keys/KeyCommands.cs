using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hcc.Application.Access;
using Hcc.Application.Commands;
using Hcc.Application.Stays;
using Hcc.Contracts;
using Hcc.Contracts.Keys;
using Hcc.Domain.Errors;
using Hcc.Domain.Keys;

namespace Hcc.Application.Keys;

/// <summary>
/// Staff side of the room keys (spec §3-§6): RequestKey (issue / re-issue / extend / reactivate / lost card), CancelKey, ReadKey, RecordManualKey,
/// SaveKeyLock, RegisterKeyEncoder. A request never talks to the encoder: it writes a job the front-desk agent polls. Failures that need no agent
/// (room without a lock, encoder offline) are written as failed jobs at once so the log shows them and the manual-key button appears.
/// Key problems never throw into check-in / check-out: <see cref="CancelForDepartureAsync"/> swallows everything.
/// </summary>
public sealed class KeyCommands(ICommandRunner runner, IAccessPolicy policy, IKeyStore store, TimeProvider clock)
{
    public const string OpRequestKey = "RequestKey";
    public const string OpCancelKey = "CancelKey";
    public const string OpReadKey = "ReadKey";
    public const string OpManualKey = "RecordManualKey";
    public const string OpSaveLock = "SaveKeyLock";
    public const string OpRegisterEncoder = "RegisterKeyEncoder";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc.AddHours(5.5), DateTimeKind.Unspecified);

    public static string Wire(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public async Task<CommandResult<KeyJobView>> RequestKeyAsync(CommandContext ctx, RequestKeyRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, KeyPermissions.Issue, null, null, ct).ConfigureAwait(false);
        var ev = req.Event?.Trim().ToLowerInvariant();
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim().ToLowerInvariant();
        KeyRules.ValidateEvent(ev, reason);
        if (ev is KeyEvents.Cancelled or KeyEvents.Read) throw HccException.Validation("Use the cancel or read action for this event.");
        if (req.Cards is < 1 or > KeyRules.MaxCards) throw HccException.Validation("Cards must be 1 to 4.");
        if (req.ExtraCard && (ev != KeyEvents.Issued || reason is not null)) throw HccException.Validation("An extra card is an issue without a reason.");
        return await runner.RunAsync(ctx with { Operation = OpRequestKey }, req, async (tx, c) =>
        {
            var res = await store.LockReservationAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Booking not found.");
            if (res.Status != "InHouse") throw new HccException(HccErrorCode.INVALID_TRANSITION, "A key can only be issued for an in-house stay.");
            var roomId = res.RoomId ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, "The booking has no room.");
            var nowLocal = Local(UtcNow);
            var today = DateOnly.FromDateTime(nowLocal);
            var lastDay = req.ValidTo is null ? res.Departure : ParseDay(req.ValidTo);
            if (req.ExtraCard)
            {
                var end = await store.CurrentCardEndAsync(tx, ctx.PropertyId, res.ReservationId, roomId, nowLocal, c).ConfigureAwait(false)
                    ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, $"Extra card needs a valid card of this guest for room {res.RoomNo}. Use Issue key.");
                var current = DateOnly.FromDateTime(end);
                if (req.ValidTo is not null && lastDay != current) throw HccException.Validation("An extra card keeps the valid-until of the current card.");
                lastDay = current;
            }

            if (lastDay <= today) throw HccException.Validation("The key must be valid until a day after today.");
            if (lastDay > today.AddDays(60)) throw HccException.Validation("A key can be valid for at most 60 days.");
            var checkout = await store.FolioCheckoutAsync(tx, ctx.PropertyId, c).ConfigureAwait(false);
            var warning = KeyRules.MismatchWarning(lastDay, checkout);
            var payload = new { room = res.RoomNo, validFrom = nowLocal.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), validTo = KeyRules.CardExpiry(lastDay).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), cards = req.Cards, guestRef = res.PublicNo, extraCard = req.ExtraCard };
            var job = await EnqueueAsync(tx, ctx, KeyRules.KindFor(ev!), ev!, reason, res.ReservationId, roomId, res.RoomNo, payload, warning, null, c).ConfigureAwait(false);
            await tx.AuditAsync("KEY_REQUEST", "key-job-" + job.JobId.ToString("N")[..12], $"{(req.ExtraCard ? $"extra card x{req.Cards}" : ev)} · {reason ?? "-"} · room {res.RoomNo} · {res.PublicNo} · {job.State}{(job.ErrorCode is null ? "" : " " + job.ErrorCode)}", c).ConfigureAwait(false);
            return await ViewAsync(job, c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<KeyJobView>> CancelKeyAsync(CommandContext ctx, CancelKeyRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, KeyPermissions.Cancel, null, null, ct).ConfigureAwait(false);
        return await runner.RunAsync(ctx with { Operation = OpCancelKey }, req, async (tx, c) =>
        {
            var res = await store.LockReservationAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Booking not found.");
            var (roomId, roomNo) = await CancelRoomAsync(tx, ctx.PropertyId, res, Trim(req.RoomNo, 10), c).ConfigureAwait(false);
            // The cancel is per room: it would also end the key of another guest who is in that room.
            if ((roomId != res.RoomId || res.Status != "InHouse") && await store.HasOtherGuestAsync(tx, ctx.PropertyId, roomId, res.ReservationId, c).ConfigureAwait(false))
                throw new HccException(HccErrorCode.INVALID_TRANSITION, $"Room {roomNo} has another guest now: cancel the old card in BIS by hand, then record it here.");

            var job = await EnqueueAsync(tx, ctx, KeyKinds.Cancel, KeyEvents.Cancelled, null, res.ReservationId, roomId, roomNo, new { room = roomNo, guestRef = res.PublicNo }, null, null, c).ConfigureAwait(false);
            await tx.AuditAsync("KEY_CANCEL", "key-job-" + job.JobId.ToString("N")[..12], $"room {roomNo} · {res.PublicNo} · {job.State}", c).ConfigureAwait(false);
            return await ViewAsync(job, c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>The room a cancel goes to: the one asked for; else, while the stay is in house, a card left in another room; else the present room.</summary>
    private async Task<(int RoomId, string? RoomNo)> CancelRoomAsync(ICommandTransaction tx, int propertyId, KeyReservation res, string? asked, CancellationToken ct)
    {
        if (asked is not null && asked == res.RoomNo && res.RoomId is { } present) return (present, res.RoomNo);
        var rooms = await store.CardRoomsAsync(tx, propertyId, res.ReservationId, ct).ConfigureAwait(false);
        if (asked is not null)
        {
            var room = rooms.FirstOrDefault(r => r.RoomNo == asked) ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, $"No key card of this booking is on record for room {asked}.");
            return (room.RoomId, room.RoomNo);
        }

        if (res.Status == "InHouse" && rooms.FirstOrDefault(r => r.RoomId != res.RoomId) is { } stray) return (stray.RoomId, stray.RoomNo);
        return (res.RoomId ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, "The booking has no room."), res.RoomNo);
    }

    public async Task<CommandResult<KeyJobView>> ReadKeyAsync(CommandContext ctx, ReadKeyRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, KeyPermissions.Read, null, null, ct).ConfigureAwait(false);
        if (req.Note is { Length: > KeyRules.MaxReadNote }) throw HccException.Validation("The note is at most 100 characters.");
        return await runner.RunAsync(ctx with { Operation = OpReadKey }, req, async (tx, c) =>
        {
            var job = await EnqueueAsync(tx, ctx, KeyKinds.Read, KeyEvents.Read, null, null, null, null, new { note = req.Note }, null, null, c).ConfigureAwait(false);
            await tx.AuditAsync("KEY_READ", "key-job-" + job.JobId.ToString("N")[..12], "read the card on the encoder · " + job.State, c).ConfigureAwait(false);
            return await ViewAsync(job, c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Offline fallback: the receptionist made the card in BIS by hand; HCC records "key issued manually" (counts like the same event).
    /// Event "cancelled" records a key returned or cancelled by hand.</summary>
    public async Task<CommandResult<KeyJobView>> RecordManualKeyAsync(CommandContext ctx, RecordManualKeyRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        var ev = req.Event?.Trim().ToLowerInvariant();
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, ev == KeyEvents.Cancelled ? KeyPermissions.Cancel : KeyPermissions.Issue, null, null, ct).ConfigureAwait(false);
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? null : req.Reason.Trim().ToLowerInvariant();
        KeyRules.ValidateEvent(ev, reason);
        if (ev == KeyEvents.Read) throw HccException.Validation("A manual record is for issued, reissued, extended, reactivated or cancelled.");
        if (req.Cards is < 1 or > KeyRules.MaxCards) throw HccException.Validation("Cards must be 1 to 4.");
        if (req.ExtraCard && (ev != KeyEvents.Issued || reason is not null)) throw HccException.Validation("An extra card is an issue without a reason.");
        if (ev == KeyEvents.Cancelled)
        {
            if (reason is not null) throw HccException.Validation("A cancel by hand has no reason.");
            if (req.Note?.Trim().Length > KeyRules.MaxReadNote) throw HccException.Validation("The note is at most 100 characters.");
        }

        return await runner.RunAsync(ctx with { Operation = OpManualKey }, req, async (tx, c) =>
        {
            var res = await store.LockReservationAsync(tx, ctx.PropertyId, req.ReservationId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Booking not found.");
            if (ev == KeyEvents.Cancelled) return await CancelledByHandAsync(tx, ctx, res, Trim(req.RoomNo, 10), Trim(req.Note, KeyRules.MaxReadNote), c).ConfigureAwait(false);
            if (res.Status != "InHouse") throw new HccException(HccErrorCode.INVALID_TRANSITION, "A key can only be recorded for an in-house stay.");
            var roomId = res.RoomId ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, "The booking has no room.");
            if (Trim(req.RoomNo, 10) is { } asked && asked != res.RoomNo) throw HccException.Validation($"A key is recorded for the present room, {res.RoomNo}.");
            var now = UtcNow;
            var end = req.ExtraCard
                ? await store.CurrentCardEndAsync(tx, ctx.PropertyId, res.ReservationId, roomId, Local(now), c).ConfigureAwait(false)
                    ?? throw new HccException(HccErrorCode.INVALID_TRANSITION, $"Extra card needs a valid card of this guest for room {res.RoomNo}. Record the key itself first.")
                : KeyRules.CardExpiry(res.Departure);
            var job = ManualJob(ctx, ev!, reason, res.ReservationId, roomId, res.RoomNo,
                new { room = res.RoomNo, guestRef = res.PublicNo, note = Trim(req.Note, 200), cards = req.Cards, extraCard = req.ExtraCard }, "key issued manually", now);
            await store.InsertJobAsync(tx, job, null, c).ConfigureAwait(false);
            await store.InsertManualCardAsync(tx, ctx.PropertyId, job.JobId, ev!, reason, res.ReservationId, roomId, Local(now), end, ctx.PrincipalId, now, req.Cards, req.ExtraCard, c).ConfigureAwait(false);
            await tx.AuditAsync("KEY_MANUAL", "key-job-" + job.JobId.ToString("N")[..12], $"{(req.ExtraCard ? "extra card" : ev)} x{req.Cards} manually · {reason ?? "-"} · room {res.RoomNo} · {res.PublicNo}", c).ConfigureAwait(false);
            return await ViewAsync(job with { CardsWritten = req.Cards }, c).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>"Key returned / cancelled by hand": closes this booking's cards only (never another reservation's), one done job per room. Needs no encoder and no lock.</summary>
    private async Task<KeyJobView> CancelledByHandAsync(ICommandTransaction tx, CommandContext ctx, KeyReservation res, string? roomNo, string? note, CancellationToken ct)
    {
        if (res.Status is not ("InHouse" or "Departed")) throw new HccException(HccErrorCode.INVALID_TRANSITION, "A key can only be cancelled for an in-house or departed stay.");
        var rooms = (await store.CardRoomsAsync(tx, ctx.PropertyId, res.ReservationId, ct).ConfigureAwait(false))
            .Where(r => roomNo is null || r.RoomNo == roomNo).OrderByDescending(r => r.RoomId == res.RoomId).ToList();
        if (rooms.Count == 0) throw new HccException(HccErrorCode.INVALID_TRANSITION, roomNo is null ? "No key card is on record for this booking." : $"No key card of this booking is on record for room {roomNo}.");
        var now = UtcNow;
        KeyJobRec? first = null;
        foreach (var room in rooms)
        {
            var job = ManualJob(ctx, KeyEvents.Cancelled, null, res.ReservationId, room.RoomId, room.RoomNo, new { room = room.RoomNo, guestRef = res.PublicNo, note }, "key returned / cancelled by hand", now);
            await store.InsertJobAsync(tx, job, null, ct).ConfigureAwait(false);
            await store.CloseCardsAsync(tx, ctx.PropertyId, res.ReservationId, room.RoomId, ct).ConfigureAwait(false);
            await tx.AuditAsync("KEY_MANUAL", "key-job-" + job.JobId.ToString("N")[..12], $"cancelled by hand · room {room.RoomNo} · {res.PublicNo} · {room.Cards} card(s)", ct).ConfigureAwait(false);
            first ??= job;
        }

        return KeyViews.Job(first!);
    }

    private static KeyJobRec ManualJob(CommandContext ctx, string ev, string? reason, long reservationId, int roomId, string? roomNo, object payload, string message, DateTime now) =>
        new(Guid.NewGuid(), ctx.PropertyId, KeyKinds.Manual, ev, reason, reservationId, roomId, roomNo, KeyJson.Payload(payload), ctx.PrincipalId, string.Empty, now, null,
            KeyStates.Done, null, JsonSerializer.Serialize(new { code = KeyCodes.Ok, message }, Json), now, now, null);

    public async Task<CommandResult<KeyLockView>> SaveLockAsync(CommandContext ctx, SaveKeyLockRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, KeyPermissions.Configure, null, null, ct).ConfigureAwait(false);
        var expected = VersionToken.Parse(req.ExpectedVersion);
        var door = Trim(req.DoorName, 20);
        if (req.HasLock && string.IsNullOrEmpty(door)) throw HccException.Validation("A room with a lock needs the BIS door name.");
        if (req.DoorId is { Length: > 6 }) throw HccException.Validation("Door ID is at most 6 characters.");
        return await runner.RunAsync(ctx with { Operation = OpSaveLock }, req, async (tx, c) =>
        {
            var cur = await store.LockOfRoomAsync(tx, ctx.PropertyId, req.RoomId, c).ConfigureAwait(false) ?? throw new HccException(HccErrorCode.NOT_FOUND, "Room not found.");
            VersionToken.EnsureMatches(cur.Version, expected, "This lock mapping");
            var saved = await store.SaveLockAsync(tx, ctx.PropertyId, req with { DoorName = door, Note = Trim(req.Note, 200) }, expected, ctx.PrincipalId, UtcNow, c).ConfigureAwait(false)
                ?? throw new HccException(HccErrorCode.STALE_VERSION, "This lock mapping changed. Reload and try again.");
            await tx.AuditAsync("KEY_LOCK", "room-" + req.RoomId.ToString(CultureInfo.InvariantCulture), $"room {saved.RoomNo} · {(saved.HasLock ? "lock " + saved.DoorName : "no lock (manual key)")}", c).ConfigureAwait(false);
            return new KeyLockView(saved.RoomId, saved.RoomNo, saved.HasLock, saved.LockNo, saved.DoorId, saved.DoorName, saved.Note, VersionToken.ToWire(saved.Version));
        }, ct).ConfigureAwait(false);
    }

    public async Task<CommandResult<RegisterKeyEncoderResult>> RegisterEncoderAsync(CommandContext ctx, RegisterKeyEncoderRequest req, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(req);
        await policy.RequireAsync(ctx.PropertyId, ctx.PrincipalId, KeyPermissions.Configure, null, null, ct).ConfigureAwait(false);
        var id = req.EncoderId?.Trim() ?? string.Empty;
        if (id.Length is < 3 or > 40 || !id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-')) throw HccException.Validation("Encoder ID is 3-40 letters, digits or dashes (e.g. FRONTDESK-1).");
        var pc = Trim(req.PcName, 80);
        if (string.IsNullOrEmpty(pc)) throw HccException.Validation("Enter the PC name.");
        // The token is shown once: only its hash is stored, and the stored command result has no token.
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        if (req.Replace) await store.ExpireAsync(ctx.PropertyId, UtcNow, ct).ConfigureAwait(false); // a job past its time limit is over
        var result = await runner.RunAsync(ctx with { Operation = OpRegisterEncoder }, req, async (tx, c) =>
        {
            if (req.Replace && await store.HasRunningJobAsync(tx, id, c).ConfigureAwait(false))
                throw new HccException(HccErrorCode.INVALID_TRANSITION, "A key is being written on this encoder. Wait until it ends or times out, then replace the token.");
            if (!req.Replace) await store.InsertEncoderAsync(tx, ctx.PropertyId, id, pc, HashToken(token), c).ConfigureAwait(false);
            else if (!await store.ReplaceEncoderTokenAsync(tx, ctx.PropertyId, id, pc, HashToken(token), c).ConfigureAwait(false))
                throw new HccException(HccErrorCode.NOT_FOUND, "Encoder not found.");
            await tx.AuditAsync("KEY_ENCODER", "encoder-" + id, req.Replace ? $"encoder {id} token replaced, PC {pc}" : $"encoder {id} registered on {pc}", c).ConfigureAwait(false);
            return new RegisterKeyEncoderResult(id, null);
        }, ct).ConfigureAwait(false);
        return result.Replayed ? result : new CommandResult<RegisterKeyEncoderResult>(result.Value with { Token = token }, false);
    }

    /// <summary>
    /// Check-out hook (outbox consumer of StayDeparted): queue a software cancel for each room where the booking still has cards. A room with another guest,
    /// and hand-recorded cards of a room without a lock, are skipped and audited. NEVER throws: a failure leaves HCC check-out untouched (spec §6.8);
    /// an offline encoder leaves a failed cancel job as the reconciliation task.
    /// </summary>
    public async Task<bool> CancelForDepartureAsync(int propertyId, long reservationId, int principalId, string idemKey, CancellationToken ct = default)
    {
        try
        {
            var ctx = new CommandContext(propertyId, principalId, OpCancelKey, idemKey);
            await runner.RunAsync(ctx, new { reservationId, idemKey }, async (tx, c) =>
            {
                var target = "reservation-" + reservationId.ToString(CultureInfo.InvariantCulture);
                var res = await store.LockReservationAsync(tx, propertyId, reservationId, c).ConfigureAwait(false);
                if (res is null)
                {
                    await tx.AuditAsync("KEY_CANCEL_SKIP", target, "check-out: booking not found, no key to cancel", c).ConfigureAwait(false);
                    return new KeyHookResult(false);
                }

                var rooms = await store.CardRoomsAsync(tx, propertyId, reservationId, c).ConfigureAwait(false);
                if (rooms.Count == 0) await tx.AuditAsync("KEY_CANCEL_SKIP", target, $"check-out: room {res.RoomNo} has no key card on record", c).ConfigureAwait(false);
                var queued = false;
                foreach (var room in rooms)
                {
                    string? skip = null;
                    if (await store.HasOtherGuestAsync(tx, propertyId, room.RoomId, reservationId, c).ConfigureAwait(false))
                        skip = "has another guest now: cancel the old card in BIS by hand, then record it in HCC";
                    else if (room.HandOnly && (await store.LockOfRoomAsync(tx, propertyId, room.RoomId, c).ConfigureAwait(false)) is not { HasLock: true })
                        skip = "has no lock: collect the key and record it in HCC";
                    if (skip is not null)
                    {
                        await tx.AuditAsync("KEY_CANCEL_SKIP", target, $"check-out: room {room.RoomNo} {skip}", c).ConfigureAwait(false);
                        continue;
                    }

                    var job = await EnqueueAsync(tx, ctx, KeyKinds.Cancel, KeyEvents.Cancelled, null, res.ReservationId, room.RoomId, room.RoomNo, new { room = room.RoomNo, guestRef = res.PublicNo }, null,
                        idemKey + ":" + room.RoomId.ToString(CultureInfo.InvariantCulture), c).ConfigureAwait(false);
                    await tx.AuditAsync("KEY_CANCEL", "key-job-" + job.JobId.ToString("N")[..12], $"check-out · room {room.RoomNo} · {res.PublicNo} · {job.State}", c).ConfigureAwait(false);
                    queued = true;
                }

                return new KeyHookResult(queued);
            }, ct).ConfigureAwait(false);
            return true;
        }
#pragma warning disable CA1031 // The hook must never block check-out.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    public sealed record KeyHookResult(bool Queued);

    internal async Task<KeyJobRec> EnqueueAsync(ICommandTransaction tx, CommandContext ctx, string kind, string ev, string? reason, long? reservationId, int? roomId, string? roomNo, object payload, string? warning, string? idem, CancellationToken ct)
    {
        var now = UtcNow;
        string? failCode = null;
        string? doorName = null;
        if (roomId is { } rid && kind != KeyKinds.Read)
        {
            var lk = await store.LockOfRoomAsync(tx, ctx.PropertyId, rid, ct).ConfigureAwait(false);
            doorName = lk?.DoorName;
            if (lk is null || !lk.HasLock) failCode = KeyCodes.NoLockRoom;
        }

        if (failCode is null && await store.OnlineEncoderAsync(tx, ctx.PropertyId, now, ct).ConfigureAwait(false) is null) failCode = KeyCodes.EncoderOffline;
        var state = failCode is null ? KeyStates.Queued : KeyStates.Failed;
        var body = JsonSerializer.SerializeToNode(payload, Json)!.AsObject();
        if (doorName is not null) body["doorName"] = doorName; // the Manager's mapping as it is now
        var json = KeyJson.Payload(body);
        var result = failCode is null ? null : JsonSerializer.Serialize(new { code = failCode, message = KeyRules.Hint(kind, failCode) }, Json);
        var job = new KeyJobRec(Guid.NewGuid(), ctx.PropertyId, kind, ev, reason, reservationId, roomId, roomNo, json, ctx.PrincipalId, string.Empty, now, null, state, failCode, result,
            now + KeyRules.QueueTtl, failCode is null ? null : now, warning);
        await store.InsertJobAsync(tx, job, idem, ct).ConfigureAwait(false);
        return job;
    }

    internal static Task<KeyJobView> ViewAsync(KeyJobRec j, CancellationToken ct) => Task.FromResult(KeyViews.Job(j));

    private static DateOnly ParseDay(string v) => DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : throw HccException.Validation("Valid-to must be a date yyyy-MM-dd.");

    private static string? Trim(string? v, int max) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().Length > max ? v.Trim()[..max] : v.Trim();

    public static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}

public static class KeyViews
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public static KeyJobView Job(KeyJobRec j)
    {
        var answer = KeyJson.Read(j.ResultJson);
        string? message = answer.Text("message"), cardNo = answer.Text("cardNo");

        var warning = j.Warning;
        var numbers = j.CardNos?.Split(',') ?? [];
        cardNo ??= numbers.Length > 0 ? numbers[0] : null;
        if (j.CardsWrong > 0)
        {
            warning = warning is null ? KeyRules.WrongCardWarning : KeyRules.WrongCardWarning + " " + warning;
        }
        else if (j.WrittenLate)
        {
            var check = answer.TryGetProperty("cards", out _) ? KeyRules.PartWrittenWarning : KeyRules.WrittenLateWarning;
            warning = warning is null ? check : check + " " + warning;
        }

        var extra = KeyJson.Read(j.PayloadJson).Flag("extraCard");
        return new KeyJobView(j.JobId.ToString(), j.Kind, j.Event, j.Reason, j.ReservationId, j.RoomId, j.RoomNo, j.State, j.ErrorCode, message, cardNo, j.RequestedBy, j.RequestedByName,
            KeyCommands.Wire(j.RequestedUtc), KeyCommands.Wire(j.TimeoutUtc), j.FinishedUtc is { } f ? KeyCommands.Wire(f) : null, j.EncoderId, warning, Hint(j.Kind, j.Event, j.State, j.ErrorCode, message), extra, numbers, j.CardsWritten);
    }

    /// <summary>What staff should do, beside the agent's own message; null when there is nothing to do.</summary>
    public static string? Hint(string kind, string ev, string state, string? errorCode, string? message)
    {
        // Only for a new issue: a replacement in an occupied room is made by hand (the agent says so), an extra card would be the wrong advice.
        var hint = KeyRules.IsRoomOccupied(message) && state == KeyStates.Failed && ev == KeyEvents.Issued ? KeyRules.RoomOccupiedHint : errorCode is { } e ? KeyRules.Hint(kind, e) : string.Empty;
        return hint.Length == 0 ? null : hint;
    }

    public static KeyEncoderView Encoder(KeyEncoderRec? e, DateTime utcNow) => e is null
        ? new KeyEncoderView(null, null, false, null, "No encoder registered", null)
        : new KeyEncoderView(e.EncoderId, e.PcName, e.Enabled && e.Online && e.LastSeenUtc is { } t && utcNow - t <= KeyRules.HeartbeatStale, e.Adapter, e.Detail, e.LastSeenUtc is { } l ? KeyCommands.Wire(l) : null);

    public static string Serialize(object o) => JsonSerializer.Serialize(o, Web);
}

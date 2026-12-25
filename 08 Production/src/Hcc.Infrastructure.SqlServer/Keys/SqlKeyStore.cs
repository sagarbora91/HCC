using System.Data;
using System.Globalization;
using System.Text.Json;
using Hcc.Application.Commands;
using Hcc.Application.Keys;
using Hcc.Contracts;
using Hcc.Contracts.Keys;
using Hcc.Domain.Errors;
using Hcc.Domain.Keys;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Keys;

/// <summary>SQL adapter of the room-key port (migration 4720: ops.key_lock, key_encoder, key_job, key_card).</summary>
public sealed class SqlKeyStore(SqlConnectionFactory connections) : IKeyStore
{
    private const string JobSelect = """
        SELECT j.job_id, j.property_id, j.kind, j.event_type, j.reason, j.reservation_id, j.room_id, rm.room_no, j.payload_json, j.requested_by, COALESCE(u.display_name, N''),
               j.requested_utc, j.encoder_id, j.state, j.error_code, j.result_json, j.timeout_utc, j.finished_utc, j.warning,
               k.cards, k.numbers, k.wrong
          FROM ops.key_job j LEFT JOIN inv.room rm ON rm.room_id = j.room_id LEFT JOIN plat.app_user u ON u.user_id = j.requested_by
        """ + CardList;

    /// <summary>The cards written by a job. Card rows on a failed job = written late, or part-written (then result_json lists them).</summary>
    private const string CardList = " OUTER APPLY (SELECT COUNT(*) AS cards, ISNULL(SUM(CASE WHEN c.status = 'failed' THEN 1 ELSE 0 END), 0) AS wrong, STRING_AGG(c.card_no, ',') WITHIN GROUP (ORDER BY c.card_id) AS numbers FROM ops.key_card c WHERE c.job_id = j.job_id) k";

    // A damaged document reads as empty (JSON_VALUE on it would fail the whole statement).
    private const string Payload = "CASE WHEN ISJSON(j.payload_json) = 1 THEN j.payload_json END";
    private const string Result = "CASE WHEN ISJSON(j.result_json) = 1 THEN j.result_json END";

    /// <summary>The room the booking's stay is in now (last segment, else the reservation's room).</summary>
    private const string CurrentRoom = "COALESCE((SELECT TOP (1) g.room_id FROM gst.stay s JOIN gst.stay_segment g ON g.stay_id = s.stay_id WHERE s.reservation_id = r.reservation_id ORDER BY g.seq DESC), r.room_id)";

    /// <summary>A card (alias c) that still counts: active, recorded by hand, or written wrongly with no later done cancel of its room
    /// (at the encoder, or by hand for its booking). Also used by the night-audit / Close-day signal.</summary>
    internal const string LiveCard = """
        (c.status IN ('active', 'manual') OR (c.status = 'failed' AND NOT EXISTS (SELECT 1 FROM ops.key_job x
           WHERE x.property_id = c.property_id AND x.room_id = c.room_id AND x.state = 'done' AND x.finished_utc >= c.issued_utc
             AND (x.kind = 'cancel' OR (x.kind = 'manual' AND x.event_type = 'cancelled' AND x.reservation_id = c.reservation_id)))))
        """;

    private static SqlCommandTransaction Sql(ICommandTransaction tx) => tx as SqlCommandTransaction ?? throw new InvalidOperationException("The key store needs the SQL command transaction.");

    private static void P(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        p.Value = value ?? DBNull.Value;
    }

    private static string? Str(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : rd.GetString(i);

    private static DateTime Utc(SqlDataReader rd, int i) => DateTime.SpecifyKind(rd.GetDateTime(i), DateTimeKind.Utc);

    private static DateTime? UtcN(SqlDataReader rd, int i) => rd.IsDBNull(i) ? null : Utc(rd, i);

    private static KeyJobRec Job(SqlDataReader rd) => new(rd.GetGuid(0), rd.GetInt32(1), rd.GetString(2), rd.GetString(3), Str(rd, 4), rd.IsDBNull(5) ? null : rd.GetInt64(5), rd.IsDBNull(6) ? null : rd.GetInt32(6),
        Str(rd, 7), rd.GetString(8), rd.GetInt32(9), rd.GetString(10), Utc(rd, 11), Str(rd, 12), rd.GetString(13), Str(rd, 14), Str(rd, 15), Utc(rd, 16), UtcN(rd, 17), Str(rd, 18), rd.GetString(13) == KeyStates.Failed && rd.GetInt32(19) > 0, Str(rd, 20), rd.GetInt32(19), rd.GetInt32(21));

    private async Task<T> ReadAsync<T>(Func<SqlConnection, Task<T>> f, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        return await f(conn).ConfigureAwait(false);
    }

    // ── reservation / settings ──
    private const string ReservationSql = """
        SELECT r.reservation_id, r.public_no, r.status, r.arrival, r.departure, COALESCE(seg.room_id, r.room_id), rm.room_no, s.stay_id
          FROM inv.reservation r {0}
          LEFT JOIN gst.stay s ON s.reservation_id = r.reservation_id
          OUTER APPLY (SELECT TOP 1 g.room_id FROM gst.stay_segment g WHERE g.stay_id = s.stay_id ORDER BY g.seq DESC) seg
          LEFT JOIN inv.room rm ON rm.room_id = COALESCE(seg.room_id, r.room_id)
         WHERE r.property_id = @p AND r.reservation_id = @r;
        """;

    private static async Task<KeyReservation?> ReadReservationAsync(SqlCommand cmd, int propertyId, long reservationId, CancellationToken ct)
    {
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false)
            ? new KeyReservation(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), DateOnly.FromDateTime(rd.GetDateTime(3)), DateOnly.FromDateTime(rd.GetDateTime(4)), rd.IsDBNull(5) ? null : rd.GetInt32(5), Str(rd, 6), rd.IsDBNull(7) ? null : rd.GetInt64(7))
            : null;
    }

    public async Task<KeyReservation?> LockReservationAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command(string.Format(CultureInfo.InvariantCulture, ReservationSql, "WITH (UPDLOCK, ROWLOCK)"));
        return await ReadReservationAsync(cmd, propertyId, reservationId, ct).ConfigureAwait(false);
    }

    public Task<KeyReservation?> ReservationAsync(int propertyId, long reservationId, CancellationToken ct = default) => ReadAsync(async conn =>
    {
        await using var cmd = connections.Command(string.Format(CultureInfo.InvariantCulture, ReservationSql, string.Empty), conn);
        return await ReadReservationAsync(cmd, propertyId, reservationId, ct).ConfigureAwait(false);
    }, ct);

    private static async Task<TimeOnly> CheckoutAsync(SqlCommand cmd, int propertyId, CancellationToken ct)
    {
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@d", SqlDbType.Date, DateTime.UtcNow.AddHours(5.5).Date);
        var json = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as string;
        if (json is not null)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.String && TimeOnly.TryParseExact(doc.RootElement.GetString(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return t;
            }
            catch (JsonException)
            {
                // fall through to the default
            }
        }

        return KeyRules.DefaultFolioCheckout;
    }

    private const string CheckoutSql = "SELECT TOP 1 value_json FROM cfg.setting_change WHERE property_id = @p AND setting_key = 'checkout' AND withdrawn_utc IS NULL AND effective_from <= @d ORDER BY effective_from DESC, change_id DESC;";

    public async Task<TimeOnly> FolioCheckoutAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command(CheckoutSql);
        return await CheckoutAsync(cmd, propertyId, ct).ConfigureAwait(false);
    }

    public Task<TimeOnly> FolioCheckoutAsync(int propertyId, CancellationToken ct = default) => ReadAsync(async conn =>
    {
        await using var cmd = connections.Command(CheckoutSql, conn);
        return await CheckoutAsync(cmd, propertyId, ct).ConfigureAwait(false);
    }, ct);

    // ── locks ──
    private const string LockSelect = "SELECT l.room_id, r.room_no, l.has_lock, l.lock_no, l.door_id, l.door_name, l.note, l.row_ver FROM ops.key_lock l {0} JOIN inv.room r ON r.room_id = l.room_id WHERE l.property_id = @p {1};";

    private static KeyLockRec Lock(SqlDataReader rd) => new(rd.GetInt32(0), rd.GetString(1), rd.GetBoolean(2), rd.IsDBNull(3) ? null : rd.GetInt32(3), Str(rd, 4)?.TrimEnd(), Str(rd, 5), Str(rd, 6), (byte[])rd[7]);

    public async Task<KeyLockRec?> LockOfRoomAsync(ICommandTransaction tx, int propertyId, int roomId, CancellationToken ct = default)
    {
        var t = Sql(tx);
        var sql = string.Format(CultureInfo.InvariantCulture, LockSelect, "WITH (UPDLOCK, ROWLOCK)", "AND l.room_id = @r");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using (var cmd = t.Command(sql))
            {
                P(cmd, "@p", SqlDbType.Int, propertyId);
                P(cmd, "@r", SqlDbType.Int, roomId);
                await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                if (await rd.ReadAsync(ct).ConfigureAwait(false)) return Lock(rd);
            }

            // Missing row (room added after the seed): create it from the BIS default map.
            await using var ins = t.Command("""
                INSERT ops.key_lock(property_id, room_id, door_name, has_lock, note)
                SELECT r.property_id, r.room_id, CASE WHEN r.room_no IN (SELECT value FROM STRING_SPLIT(@doors, ',')) THEN r.room_no END,
                       CASE WHEN r.room_no IN (SELECT value FROM STRING_SPLIT(@locks, ',')) THEN 1 ELSE 0 END,
                       CASE WHEN r.room_no = '106' THEN N'Owner ruling: no working lock, manual key' WHEN r.room_no NOT IN (SELECT value FROM STRING_SPLIT(@doors, ',')) THEN N'No BIS door known; the Manager can map it' END
                  FROM inv.room r WHERE r.property_id = @p AND r.room_id = @r;
                """);
            P(ins, "@p", SqlDbType.Int, propertyId);
            P(ins, "@r", SqlDbType.Int, roomId);
            P(ins, "@doors", SqlDbType.VarChar, string.Join(',', AllDoors), -1);
            P(ins, "@locks", SqlDbType.VarChar, string.Join(',', AllDoors.Where(KeyRules.DefaultHasLock)), -1);
            if (await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 0) return null;
        }

        return null;
    }

    private static IEnumerable<string> AllDoors => Enumerable.Range(101, 7).Concat(Enumerable.Range(201, 14)).Concat(Enumerable.Range(301, 14)).Select(r => r.ToString(CultureInfo.InvariantCulture));

    public Task<KeyLockRec?> LockOfRoomAsync(int propertyId, int roomId, CancellationToken ct = default) => ReadAsync<KeyLockRec?>(async conn =>
    {
        await using var cmd = connections.Command("SELECT r.room_id, r.room_no, l.has_lock, l.lock_no, l.door_id, l.door_name, l.note, l.row_ver FROM inv.room r LEFT JOIN ops.key_lock l ON l.room_id = r.room_id WHERE r.property_id = @p AND r.room_id = @r;", conn);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@r", SqlDbType.Int, roomId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return rd.IsDBNull(2) ? DefaultLock(rd.GetInt32(0), rd.GetString(1)) : Lock(rd);
    }, ct);

    /// <summary>The BIS default for a room that has no key_lock row yet (rooms added after the migration seed): door = room number, 106 and rooms without a door have no lock.</summary>
    private static KeyLockRec DefaultLock(int roomId, string roomNo) => new(roomId, roomNo, KeyRules.DefaultHasLock(roomNo), null, null, KeyRules.BisDoorExists(roomNo) ? roomNo : null,
        roomNo == "106" ? "Owner ruling: no working lock, manual key" : KeyRules.BisDoorExists(roomNo) ? null : "No BIS door known; the Manager can map it", new byte[8]);

    public Task<IReadOnlyList<KeyLockRec>> LocksAsync(int propertyId, CancellationToken ct = default) => ReadAsync<IReadOnlyList<KeyLockRec>>(async conn =>
    {
        // Rooms added after the migration seed get their default row first, so the mapping screen always has a row (and a version) to edit.
        await using (var ins = connections.Command("""
            INSERT ops.key_lock(property_id, room_id, door_name, has_lock, note)
            SELECT r.property_id, r.room_id, CASE WHEN r.room_no IN (SELECT value FROM STRING_SPLIT(@doors, ',')) THEN r.room_no END,
                   CASE WHEN r.room_no IN (SELECT value FROM STRING_SPLIT(@locks, ',')) THEN 1 ELSE 0 END,
                   CASE WHEN r.room_no = '106' THEN N'Owner ruling: no working lock, manual key' WHEN r.room_no NOT IN (SELECT value FROM STRING_SPLIT(@doors, ',')) THEN N'No BIS door known; the Manager can map it' END
              FROM inv.room r WHERE r.property_id = @p AND NOT EXISTS (SELECT 1 FROM ops.key_lock l WHERE l.room_id = r.room_id);
            """, conn))
        {
            P(ins, "@p", SqlDbType.Int, propertyId);
            P(ins, "@doors", SqlDbType.VarChar, string.Join(',', AllDoors));
            P(ins, "@locks", SqlDbType.VarChar, string.Join(',', AllDoors.Where(KeyRules.DefaultHasLock)));
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using var cmd = connections.Command(string.Format(CultureInfo.InvariantCulture, LockSelect, string.Empty, "ORDER BY r.room_no"), conn);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        var list = new List<KeyLockRec>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(Lock(rd));
        return list;
    }, ct);

    public async Task<KeyLockRec?> SaveLockAsync(ICommandTransaction tx, int propertyId, SaveKeyLockRequest req, byte[] expected, int by, DateTime utc, CancellationToken ct = default)
    {
        await using (var cmd = Sql(tx).Command("""
            UPDATE ops.key_lock SET has_lock = @h, lock_no = @n, door_id = @i, door_name = @d, note = @t, updated_by = @u, updated_utc = @utc
             WHERE property_id = @p AND room_id = @r AND row_ver = @v;
            """))
        {
            P(cmd, "@h", SqlDbType.Bit, req.HasLock);
            P(cmd, "@n", SqlDbType.Int, req.LockNo);
            P(cmd, "@i", SqlDbType.Char, string.IsNullOrWhiteSpace(req.DoorId) ? null : req.DoorId.Trim(), 6);
            P(cmd, "@d", SqlDbType.VarChar, req.DoorName, 20);
            P(cmd, "@t", SqlDbType.NVarChar, req.Note, 200);
            P(cmd, "@u", SqlDbType.Int, by);
            P(cmd, "@utc", SqlDbType.DateTime2, utc);
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@r", SqlDbType.Int, req.RoomId);
            P(cmd, "@v", SqlDbType.Binary, expected, 8);
            if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 0) return null;
        }

        return await LockOfRoomAsync(tx, propertyId, req.RoomId, ct).ConfigureAwait(false);
    }

    // ── encoders ──
    private static KeyEncoderRec Encoder(SqlDataReader rd) => new(rd.GetString(0), rd.GetInt32(1), rd.GetString(2), Str(rd, 3), rd.GetString(4) == "online", Str(rd, 5), UtcN(rd, 6), rd.GetBoolean(7));

    private const string EncoderSelect = "SELECT encoder_id, property_id, pc_name, adapter, status, detail, last_seen_utc, enabled FROM ops.key_encoder";

    public async Task<KeyEncoderRec?> OnlineEncoderAsync(ICommandTransaction tx, int propertyId, DateTime utcNow, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command(EncoderSelect + " WHERE property_id = @p AND enabled = 1 AND status = 'online' AND last_seen_utc >= @since ORDER BY last_seen_utc DESC;");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@since", SqlDbType.DateTime2, utcNow - KeyRules.HeartbeatStale);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? Encoder(rd) : null;
    }

    public async Task<DateTime?> CurrentCardEndAsync(ICommandTransaction tx, int propertyId, long reservationId, int roomId, DateTime nowLocal, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("""
            SELECT TOP (1) c.end_at FROM ops.key_card c
             WHERE c.property_id = @p AND c.reservation_id = @res AND c.room_id = @room AND c.status IN ('active', 'manual') AND c.end_at > @now
               AND NOT EXISTS (SELECT 1 FROM ops.key_card o WHERE o.property_id = @p AND o.reservation_id = @res AND o.room_id <> @room AND o.card_id > c.card_id)
             ORDER BY c.card_id DESC;
            """);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@res", SqlDbType.BigInt, reservationId);
        P(cmd, "@room", SqlDbType.Int, roomId);
        P(cmd, "@now", SqlDbType.DateTime2, nowLocal);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as DateTime?;
    }

    public async Task<IReadOnlyList<KeyCardRoom>> CardRoomsAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("""
            SELECT c.room_id, rm.room_no, COUNT(*), CAST(MIN(CASE WHEN c.status = 'manual' THEN 1 ELSE 0 END) AS BIT)
              FROM ops.key_card c JOIN inv.room rm ON rm.room_id = c.room_id
             WHERE c.property_id = @p AND c.reservation_id = @res AND {LIVE}
             GROUP BY c.room_id, rm.room_no ORDER BY MAX(c.card_id) DESC;
            """.Replace("{LIVE}", LiveCard, StringComparison.Ordinal));
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@res", SqlDbType.BigInt, reservationId);
        var list = new List<KeyCardRoom>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(new KeyCardRoom(rd.GetInt32(0), rd.GetString(1), rd.GetInt32(2), rd.GetBoolean(3)));
        return list;
    }

    public async Task<bool> HasOtherGuestAsync(ICommandTransaction tx, int propertyId, int roomId, long reservationId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM inv.reservation r WHERE r.property_id = @p AND r.reservation_id <> @res AND r.status = 'InHouse' AND {ROOM} = @room;".Replace("{ROOM}", CurrentRoom, StringComparison.Ordinal));
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@res", SqlDbType.BigInt, reservationId);
        P(cmd, "@room", SqlDbType.Int, roomId);
        return (int)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))! > 0;
    }

    public async Task CloseCardsAsync(ICommandTransaction tx, int propertyId, long reservationId, int roomId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("UPDATE ops.key_card SET status = 'checked_out' WHERE property_id = @p AND reservation_id = @res AND room_id = @room AND status IN ('active', 'manual');");
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@res", SqlDbType.BigInt, reservationId);
        P(cmd, "@room", SqlDbType.Int, roomId);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<bool> HasRunningJobAsync(ICommandTransaction tx, string encoderId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("SELECT COUNT(*) FROM ops.key_job WHERE encoder_id = @e AND state IN ('picked', 'waiting_card');");
        P(cmd, "@e", SqlDbType.VarChar, encoderId, 40);
        return (int)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))! > 0;
    }

    public async Task InsertEncoderAsync(ICommandTransaction tx, int propertyId, string encoderId, string pcName, string tokenHash, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("""
            IF EXISTS (SELECT 1 FROM ops.key_encoder WHERE encoder_id = @id) THROW 51020, 'Encoder ID already registered.', 1;
            INSERT ops.key_encoder(encoder_id, property_id, pc_name, token_hash) VALUES (@id, @p, @pc, @h);
            """);
        P(cmd, "@id", SqlDbType.VarChar, encoderId, 40);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@pc", SqlDbType.NVarChar, pcName, 80);
        P(cmd, "@h", SqlDbType.Char, tokenHash, 64);
        try
        {
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (SqlException e) when (e.Number == 51020)
        {
            throw HccException.Validation("This encoder ID is already registered.");
        }
    }

    public async Task<bool> ReplaceEncoderTokenAsync(ICommandTransaction tx, int propertyId, string encoderId, string pcName, string tokenHash, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("UPDATE ops.key_encoder SET token_hash = @h, pc_name = @pc, status = 'offline' WHERE encoder_id = @id AND property_id = @p;");
        P(cmd, "@id", SqlDbType.VarChar, encoderId, 40);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@pc", SqlDbType.NVarChar, pcName, 80);
        P(cmd, "@h", SqlDbType.Char, tokenHash, 64);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) == 1;
    }

    public Task<IReadOnlyList<KeyEncoderRec>> EncodersAsync(int propertyId, CancellationToken ct = default) => ReadAsync<IReadOnlyList<KeyEncoderRec>>(async conn =>
    {
        await using var cmd = connections.Command(EncoderSelect + " WHERE property_id = @p ORDER BY encoder_id;", conn);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        var list = new List<KeyEncoderRec>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(Encoder(rd));
        return list;
    }, ct);

    public Task<KeyEncoderRec?> AuthenticateAsync(string encoderId, string tokenHash, CancellationToken ct = default) => ReadAsync<KeyEncoderRec?>(async conn =>
    {
        await using var cmd = connections.Command(EncoderSelect + " WHERE encoder_id = @id AND token_hash = @h;", conn);
        P(cmd, "@id", SqlDbType.VarChar, encoderId, 40);
        P(cmd, "@h", SqlDbType.Char, tokenHash, 64);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? Encoder(rd) : null;
    }, ct);

    public Task HeartbeatAsync(string encoderId, string? adapter, bool online, string? detail, bool? x86, DateTime utc, CancellationToken ct = default) => ReadAsync(async conn =>
    {
        await using var cmd = connections.Command("UPDATE ops.key_encoder SET last_seen_utc = @utc, status = @s, adapter = @a, detail = @d, x86 = @x WHERE encoder_id = @id;", conn);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        P(cmd, "@s", SqlDbType.VarChar, online ? "online" : "offline", 10);
        P(cmd, "@a", SqlDbType.VarChar, adapter, 40);
        P(cmd, "@d", SqlDbType.NVarChar, detail is { Length: > 300 } ? detail[..300] : detail, 300);
        P(cmd, "@x", SqlDbType.Bit, x86);
        P(cmd, "@id", SqlDbType.VarChar, encoderId, 40);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return true;
    }, ct);

    // ── jobs ──
    public async Task InsertJobAsync(ICommandTransaction tx, KeyJobRec job, string? idemKey, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("""
            INSERT ops.key_job(job_id, property_id, kind, event_type, reason, reservation_id, room_id, payload_json, requested_by, requested_utc, state, error_code, result_json, timeout_utc, finished_utc, idem_key, warning)
            VALUES (@id, @p, @k, @e, @r, @res, @room, @pl, @by, @utc, @st, @ec, @rj, @to, @fin, @ik, @w);
            """);
        P(cmd, "@id", SqlDbType.UniqueIdentifier, job.JobId);
        P(cmd, "@p", SqlDbType.Int, job.PropertyId);
        P(cmd, "@k", SqlDbType.VarChar, job.Kind, 12);
        P(cmd, "@e", SqlDbType.VarChar, job.Event, 12);
        P(cmd, "@r", SqlDbType.VarChar, job.Reason, 12);
        P(cmd, "@res", SqlDbType.BigInt, job.ReservationId);
        P(cmd, "@room", SqlDbType.Int, job.RoomId);
        P(cmd, "@pl", SqlDbType.NVarChar, job.PayloadJson, 1000);
        P(cmd, "@by", SqlDbType.Int, job.RequestedBy);
        P(cmd, "@utc", SqlDbType.DateTime2, job.RequestedUtc);
        P(cmd, "@st", SqlDbType.VarChar, job.State, 12);
        P(cmd, "@ec", SqlDbType.VarChar, job.ErrorCode, 20);
        P(cmd, "@rj", SqlDbType.NVarChar, job.ResultJson, 1000);
        P(cmd, "@to", SqlDbType.DateTime2, job.TimeoutUtc);
        P(cmd, "@fin", SqlDbType.DateTime2, job.FinishedUtc);
        P(cmd, "@ik", SqlDbType.VarChar, idemKey, 80);
        P(cmd, "@w", SqlDbType.NVarChar, job.Warning, 300);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task InsertManualCardAsync(ICommandTransaction tx, int propertyId, Guid jobId, string ev, string? reason, long reservationId, int roomId, DateTime beginAt, DateTime endAt, int by, DateTime utc, int cards, bool extraCard, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("""
            IF @extra = 0
              UPDATE ops.key_card SET status = CASE WHEN @r = 'lost' THEN 'lost' ELSE 'superseded' END WHERE property_id = @p AND room_id = @room AND status IN ('active', 'manual');
            INSERT ops.key_card(property_id, job_id, event_type, reason, reservation_id, room_id, begin_at, end_at, issued_by, issued_utc, status)
            SELECT TOP (@n) @p, @j, @e, @r, @res, @room, @b, @en, @by, @utc, 'manual' FROM (VALUES (1), (2), (3), (4)) v(n);
            """);
        P(cmd, "@n", SqlDbType.Int, cards);
        P(cmd, "@extra", SqlDbType.Bit, extraCard);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@j", SqlDbType.UniqueIdentifier, jobId);
        P(cmd, "@e", SqlDbType.VarChar, ev, 12);
        P(cmd, "@r", SqlDbType.VarChar, reason, 12);
        P(cmd, "@res", SqlDbType.BigInt, reservationId);
        P(cmd, "@room", SqlDbType.Int, roomId);
        P(cmd, "@b", SqlDbType.DateTime2, beginAt);
        P(cmd, "@en", SqlDbType.DateTime2, endAt);
        P(cmd, "@by", SqlDbType.Int, by);
        P(cmd, "@utc", SqlDbType.DateTime2, utc);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public Task<int> ExpireAsync(int propertyId, DateTime utcNow, CancellationToken ct = default) => ReadAsync(async conn =>
    {
        await using var cmd = connections.Command("""
            UPDATE ops.key_job SET state = 'expired', error_code = 'Expired', finished_utc = @now, result_json = N'{"code":"Expired","message":"No encoder took the job within 2 minutes."}'
             WHERE property_id = @p AND state = 'queued' AND timeout_utc <= @now;
            DECLARE @a INT = @@ROWCOUNT;
            UPDATE ops.key_job SET state = 'failed', error_code = 'UiTimeout', finished_utc = @now, result_json = N'{"code":"UiTimeout","message":"The agent did not report a result. A card may or may not have been written: read it."}'
             WHERE property_id = @p AND state IN ('picked', 'waiting_card') -- the limit is KeyRules.AbandonedAfter(cards), counted from pick-up
               AND ISNULL(picked_utc, timeout_utc) < DATEADD(second, -(@one + @extra * (ISNULL(TRY_CAST(JSON_VALUE(CASE WHEN ISJSON(payload_json) = 1 THEN payload_json END, '$.cards') AS INT), 1) - 1)), @now);
            SELECT @a + @@ROWCOUNT;
            """, conn);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@now", SqlDbType.DateTime2, utcNow);
        P(cmd, "@one", SqlDbType.Int, (int)KeyRules.AbandonedAfter(1).TotalSeconds);
        P(cmd, "@extra", SqlDbType.Int, KeyRules.AgentExtraCardSeconds);
        return (int)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }, ct);

    public Task<KeyJobRec?> ClaimNextAsync(string encoderId, int propertyId, DateTime utcNow, CancellationToken ct = default) => ReadAsync<KeyJobRec?>(async conn =>
    {
        Guid? id;
        await using (var cmd = connections.Command("""
            DECLARE @t TABLE(job_id UNIQUEIDENTIFIER);
            WITH n AS (SELECT TOP (1) * FROM ops.key_job WITH (UPDLOCK, READPAST, ROWLOCK)
                        WHERE property_id = @p AND state = 'queued' AND timeout_utc > @now
                          AND NOT EXISTS (SELECT 1 FROM ops.key_job x WHERE x.encoder_id = @e AND x.state IN ('picked', 'waiting_card'))
                        ORDER BY requested_utc)
            UPDATE n SET state = 'picked', encoder_id = @e, picked_utc = @now OUTPUT INSERTED.job_id INTO @t;
            SELECT job_id FROM @t;
            """, conn))
        {
            P(cmd, "@p", SqlDbType.Int, propertyId);
            P(cmd, "@e", SqlDbType.VarChar, encoderId, 40);
            P(cmd, "@now", SqlDbType.DateTime2, utcNow);
            id = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as Guid?;
        }

        return id is { } g ? await GetJobAsync(g, ct).ConfigureAwait(false) : null;
    }, ct);

    public Task<KeyJobRec?> GetJobAsync(Guid jobId, CancellationToken ct = default) => ReadAsync<KeyJobRec?>(async conn =>
    {
        await using var cmd = connections.Command(JobSelect + " WHERE j.job_id = @id;", conn);
        P(cmd, "@id", SqlDbType.UniqueIdentifier, jobId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? Job(rd) : null;
    }, ct);

    public Task<bool> MoveStateAsync(Guid jobId, string encoderId, string from, string to, DateTime utc, CancellationToken ct = default) => ReadAsync(async conn =>
    {
        await using var cmd = connections.Command("UPDATE ops.key_job SET state = @to WHERE job_id = @id AND encoder_id = @e AND state = @from;", conn);
        P(cmd, "@to", SqlDbType.VarChar, to, 12);
        P(cmd, "@from", SqlDbType.VarChar, from, 12);
        P(cmd, "@id", SqlDbType.UniqueIdentifier, jobId);
        P(cmd, "@e", SqlDbType.VarChar, encoderId, 40);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0;
    }, ct);

    private static bool IsExtraCard(KeyJobRec job) => KeyJson.Read(job.PayloadJson).Flag("extraCard");

    private static (DateTime From, DateTime To) Validity(KeyJobRec job)
    {
        var p = KeyJson.Read(job.PayloadJson);
        return (DateTime.Parse(p.Text("validFrom")!, CultureInfo.InvariantCulture), DateTime.Parse(p.Text("validTo")!, CultureInfo.InvariantCulture));
    }

    /// <summary>Card writes of one room run one after the other (two encoders finishing together); taken before any row lock.</summary>
    private async Task LockRoomAsync(SqlConnection conn, SqlTransaction tx, int roomId, CancellationToken ct)
    {
        await using var cmd = connections.Command("DECLARE @r INT; EXEC @r = sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000; IF @r < 0 THROW 51021, 'Room key lock not granted.', 1;", conn, tx);
        P(cmd, "@res", SqlDbType.NVarChar, "keyroom:" + roomId.ToString(CultureInfo.InvariantCulture), 255);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    /// <summary>A card just recorded for a stay that has left the room (check-out, room change) gets a software cancel, unless another guest is in
    /// that room now (the cancel is per room and would end their key). Once per job (idem_key).</summary>
    private async Task CancelIfStayLeftAsync(SqlConnection conn, SqlTransaction tx, KeyJobRec job, DateTime utcNow, CancellationToken ct)
    {
        await using var cmd = connections.Command("""
            IF EXISTS (SELECT 1 FROM ops.key_card WHERE job_id = @j AND status = 'active')
               AND EXISTS (SELECT 1 FROM inv.reservation r WHERE r.reservation_id = @res AND (r.status <> 'InHouse' OR {ROOM} <> @room))
               AND NOT EXISTS (SELECT 1 FROM inv.reservation r WHERE r.property_id = @p AND r.reservation_id <> @res AND r.status = 'InHouse' AND {ROOM} = @room)
               AND NOT EXISTS (SELECT 1 FROM ops.key_job WHERE property_id = @p AND idem_key = @ik)
            BEGIN
              DECLARE @on BIT = CASE WHEN EXISTS (SELECT 1 FROM ops.key_encoder WHERE property_id = @p AND enabled = 1 AND status = 'online' AND last_seen_utc >= @since) THEN 1 ELSE 0 END;
              INSERT ops.key_job(job_id, property_id, kind, event_type, reservation_id, room_id, payload_json, requested_by, requested_utc, state, error_code, result_json, timeout_utc, finished_utc, idem_key)
              VALUES (NEWID(), @p, 'cancel', 'cancelled', @res, @room, @pl, @by, @now, CASE WHEN @on = 1 THEN 'queued' ELSE 'failed' END,
                      CASE WHEN @on = 0 THEN 'EncoderOffline' END, CASE WHEN @on = 0 THEN N'{"code":"EncoderOffline"}' END, @to, CASE WHEN @on = 0 THEN @now END, @ik);
              INSERT plat.audit_event(property_id, principal_id, action, target, detail, operation) VALUES (@p, @by, 'KEY_CANCEL', @t, @d, 'KeyAgent');
            END
            """.Replace("{ROOM}", CurrentRoom, StringComparison.Ordinal), conn, tx);
        P(cmd, "@p", SqlDbType.Int, job.PropertyId);
        P(cmd, "@j", SqlDbType.UniqueIdentifier, job.JobId);
        P(cmd, "@res", SqlDbType.BigInt, job.ReservationId);
        P(cmd, "@room", SqlDbType.Int, job.RoomId);
        P(cmd, "@pl", SqlDbType.NVarChar, KeyJson.Payload(new { room = job.RoomNo, doorName = KeyJson.Read(job.PayloadJson).Text("doorName"), guestRef = KeyJson.Read(job.PayloadJson).Text("guestRef") }), 1000);
        P(cmd, "@by", SqlDbType.Int, job.RequestedBy);
        P(cmd, "@now", SqlDbType.DateTime2, utcNow);
        P(cmd, "@since", SqlDbType.DateTime2, utcNow - KeyRules.HeartbeatStale);
        P(cmd, "@to", SqlDbType.DateTime2, utcNow + KeyRules.QueueTtl);
        P(cmd, "@ik", SqlDbType.VarChar, "stray-" + job.JobId.ToString("N"), 80);
        P(cmd, "@t", SqlDbType.VarChar, "key-job-" + job.JobId.ToString("N")[..12], 60);
        P(cmd, "@d", SqlDbType.NVarChar, $"room {job.RoomNo} · card written after the guest left the room: cancel sent", 1000);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task RecordLateCardAsync(KeyJobRec job, string encoderId, IReadOnlyList<AgentCard> cards, bool wrong, DateTime utcNow, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockRoomAsync(conn, tx, job.RoomId!.Value, ct).ConfigureAwait(false);
        // A card issued for the room after this request stays the current one. A newer extra card replaces nothing, so it does not count.
        bool newer;
        await using (var cmd = connections.Command("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM ops.key_card k LEFT JOIN ops.key_job o ON o.job_id = k.job_id
               WHERE k.property_id = @p AND k.room_id = @room AND k.status <> 'failed' AND k.issued_utc > @req AND ISNULL(k.job_id, 0x0) <> @j
                 AND ISNULL(JSON_VALUE(CASE WHEN ISJSON(o.payload_json) = 1 THEN o.payload_json END, '$.extraCard'), 'false') <> 'true') THEN 1 ELSE 0 END;
            """, conn, tx))
        {
            P(cmd, "@p", SqlDbType.Int, job.PropertyId);
            P(cmd, "@room", SqlDbType.Int, job.RoomId);
            P(cmd, "@req", SqlDbType.DateTime2, job.RequestedUtc);
            P(cmd, "@j", SqlDbType.UniqueIdentifier, job.JobId);
            newer = (int)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))! == 1;
        }

        var added = await InsertCardsAsync(conn, tx, job, encoderId, cards, wrong ? "failed" : newer ? "superseded" : "active", utcNow, ct).ConfigureAwait(false);
        if (added.Count > 0)
        {
            if (!newer && !wrong) await SupersedeAsync(conn, tx, job, job.RequestedUtc, ct).ConfigureAwait(false);
            await using var audit = connections.Command("INSERT plat.audit_event(property_id, principal_id, action, target, detail, operation) VALUES (@p, @by, 'KEY_RESULT_LATE', @t, @d, 'KeyAgent');", conn, tx);
            P(audit, "@p", SqlDbType.Int, job.PropertyId);
            P(audit, "@by", SqlDbType.Int, job.RequestedBy);
            P(audit, "@t", SqlDbType.VarChar, "key-job-" + job.JobId.ToString("N")[..12], 60);
            P(audit, "@d", SqlDbType.NVarChar, $"{job.Event} · room {job.RoomNo} · card {string.Join(", ", added.Select(c => c.CardNo ?? "?"))} {(wrong ? "written with wrong dates or room, cancel the card" : "written late, check the card")} · encoder {encoderId}", 1000);
            await audit.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await CancelIfStayLeftAsync(conn, tx, job, utcNow, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>One key_card row per card. A number the job already has is not added again; a card without a number only when the job has no card yet.</summary>
    private async Task<List<AgentCard>> InsertCardsAsync(SqlConnection conn, SqlTransaction tx, KeyJobRec job, string encoderId, IReadOnlyList<AgentCard> cards, string status, DateTime utcNow, CancellationToken ct)
    {
        var (fromAt, toAt) = Validity(job);
        var added = new List<AgentCard>();
        var hadCards = false;
        await using (var had = connections.Command("SELECT COUNT(*) FROM ops.key_card WHERE job_id = @j;", conn, tx))
        {
            P(had, "@j", SqlDbType.UniqueIdentifier, job.JobId);
            hadCards = (int)(await had.ExecuteScalarAsync(ct).ConfigureAwait(false))! > 0;
        }

        foreach (var card in cards)
        {
            await using var cmd = connections.Command("""
                IF (@cn IS NULL AND @had = 0) OR (@cn IS NOT NULL AND NOT EXISTS (SELECT 1 FROM ops.key_card WHERE job_id = @j AND card_no = @cn))
                  INSERT ops.key_card(property_id, job_id, event_type, reason, card_no, reservation_id, room_id, guest_sn, begin_at, end_at, issued_by, issued_utc, encoder_id, status)
                  VALUES (@p, @j, @ev, @rs, @cn, @res, @room, @sn, @b, @en, @by, @now, @e, @st);
                """, conn, tx);
            P(cmd, "@p", SqlDbType.Int, job.PropertyId);
            P(cmd, "@j", SqlDbType.UniqueIdentifier, job.JobId);
            P(cmd, "@ev", SqlDbType.VarChar, job.Event, 12);
            P(cmd, "@rs", SqlDbType.VarChar, job.Reason, 12);
            P(cmd, "@cn", SqlDbType.VarChar, card.CardNo, 20);
            P(cmd, "@res", SqlDbType.BigInt, job.ReservationId);
            P(cmd, "@room", SqlDbType.Int, job.RoomId);
            P(cmd, "@sn", SqlDbType.VarChar, card.GuestSn, 20);
            P(cmd, "@b", SqlDbType.DateTime2, fromAt);
            P(cmd, "@en", SqlDbType.DateTime2, toAt);
            P(cmd, "@by", SqlDbType.Int, job.RequestedBy);
            P(cmd, "@now", SqlDbType.DateTime2, utcNow);
            P(cmd, "@e", SqlDbType.VarChar, encoderId, 40);
            P(cmd, "@st", SqlDbType.VarChar, status, 12);
            P(cmd, "@had", SqlDbType.Bit, hadCards);
            if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) > 0) added.Add(card);
        }

        return added;
    }

    /// <summary>The older cards of the room stop being current. An extra card replaces nothing. A late result passes <paramref name="issuedUpTo"/> (its request time):
    /// cards written after it stay.</summary>
    private async Task SupersedeAsync(SqlConnection conn, SqlTransaction tx, KeyJobRec job, DateTime? issuedUpTo, CancellationToken ct)
    {
        if (IsExtraCard(job)) return;
        await using var cmd = connections.Command("""
            UPDATE ops.key_card SET status = CASE WHEN @lost = 1 THEN 'lost' ELSE 'superseded' END
             WHERE property_id = @p AND room_id = @room AND status IN ('active', 'manual') AND (job_id IS NULL OR job_id <> @j)
               AND (@upTo IS NULL OR issued_utc <= @upTo);
            """, conn, tx);
        P(cmd, "@upTo", SqlDbType.DateTime2, issuedUpTo);
        P(cmd, "@p", SqlDbType.Int, job.PropertyId);
        P(cmd, "@room", SqlDbType.Int, job.RoomId);
        P(cmd, "@j", SqlDbType.UniqueIdentifier, job.JobId);
        P(cmd, "@lost", SqlDbType.Bit, job.Reason == KeyReasons.Lost);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<KeyJobRec> CompleteAsync(KeyJobRec job, string encoderId, string code, string? message, string? cardNo, string? guestSn, string? agentVersion, DateTime utcNow, IReadOnlyList<AgentCard>? cards = null, CancellationToken ct = default)
    {
        var ok = code == KeyCodes.Ok;
        var result = KeyJson.Result(code, message, cardNo, guestSn, agentVersion, cards);
        // Every written card gets a row, also those of a job that failed part-way.
        var written = KeyJson.Cards(cards);
        if (ok) written ??= [new AgentCard(KeyJson.Number(cardNo), KeyJson.Number(guestSn))];
        var wrong = code == KeyCodes.VerifyFailed; // written with a wrong room or date: on record, never valid, replaces nothing
        await using (var conn = await connections.OpenAsync(ct).ConfigureAwait(false))
        {
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            if (job.RoomId is { } lockRoom) await LockRoomAsync(conn, tx, lockRoom, ct).ConfigureAwait(false);
            int rows;
            await using (var cmd = connections.Command("""
                UPDATE ops.key_job SET state = @st, error_code = @ec, result_json = @rj, finished_utc = @now, encoder_id = @e
                 WHERE job_id = @id AND state IN ('picked', 'waiting_card');
                """, conn, tx))
            {
                P(cmd, "@st", SqlDbType.VarChar, ok ? KeyStates.Done : KeyStates.Failed, 12);
                P(cmd, "@ec", SqlDbType.VarChar, ok ? null : code, 20);
                P(cmd, "@rj", SqlDbType.NVarChar, result, 1000);
                P(cmd, "@now", SqlDbType.DateTime2, utcNow);
                P(cmd, "@e", SqlDbType.VarChar, encoderId, 40);
                P(cmd, "@id", SqlDbType.UniqueIdentifier, job.JobId);
                rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            if (rows > 0 && job.RoomId is { } room)
            {
                if (written is not null && job.Kind is KeyKinds.IssueGuest or KeyKinds.Extend)
                {
                    await InsertCardsAsync(conn, tx, job, encoderId, written, wrong ? "failed" : "active", utcNow, ct).ConfigureAwait(false);
                    if (!wrong) await SupersedeAsync(conn, tx, job, null, ct).ConfigureAwait(false);
                    await CancelIfStayLeftAsync(conn, tx, job, utcNow, ct).ConfigureAwait(false);
                }
                else if (ok && job.Kind == KeyKinds.Cancel)
                {
                    await using var cmd = connections.Command("UPDATE ops.key_card SET status = 'checked_out' WHERE property_id = @p AND room_id = @room AND status IN ('active', 'manual');", conn, tx);
                    P(cmd, "@p", SqlDbType.Int, job.PropertyId);
                    P(cmd, "@room", SqlDbType.Int, room);
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            if (rows > 0)
            {
                await using var audit = connections.Command("""
                    INSERT plat.audit_event(property_id, principal_id, action, target, detail, operation) VALUES (@p, @by, 'KEY_RESULT', @t, @d, 'KeyAgent');
                    """, conn, tx);
                P(audit, "@p", SqlDbType.Int, job.PropertyId);
                P(audit, "@by", SqlDbType.Int, job.RequestedBy);
                P(audit, "@t", SqlDbType.VarChar, "key-job-" + job.JobId.ToString("N")[..12], 60);
                P(audit, "@d", SqlDbType.NVarChar, $"{job.Event} · room {job.RoomNo} · {code} · encoder {encoderId}", 1000);
                await audit.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
        }

        return (await GetJobAsync(job.JobId, ct).ConfigureAwait(false))!;
    }

    private static string? Clip(string? v, int max) => v is { } s && s.Length > max ? s[..max] : v;

    // ── reads ──
    public Task<IReadOnlyList<KeyJobRec>> JobsOfReservationAsync(int propertyId, long reservationId, int? roomId, int limit, CancellationToken ct = default) => ReadAsync<IReadOnlyList<KeyJobRec>>(async conn =>
    {
        await using var cmd = connections.Command(JobSelect.Replace("SELECT j.job_id", "SELECT TOP (@lim) j.job_id", StringComparison.Ordinal) + " WHERE j.property_id = @p AND j.reservation_id = @r ORDER BY j.requested_utc DESC;", conn);
        P(cmd, "@lim", SqlDbType.Int, limit);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        var list = new List<KeyJobRec>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(Job(rd));
        return list;
    }, ct);

    private const string CardRead = """
        SELECT {TOP} c.card_id, c.card_no, c.room_id, r.room_no, c.event_type, c.reason, c.begin_at, c.end_at, c.status, c.issued_by, c.issued_utc,
               CAST(CASE WHEN j.state = 'failed' THEN 1 ELSE 0 END AS BIT),
               CAST(CASE WHEN JSON_VALUE(CASE WHEN ISJSON(j.payload_json) = 1 THEN j.payload_json END, '$.extraCard') = 'true' THEN 1 ELSE 0 END AS BIT),
               CAST(CASE WHEN c.status <> 'failed' AND j.state = 'failed' AND JSON_QUERY(CASE WHEN ISJSON(j.result_json) = 1 THEN j.result_json END, '$.cards') IS NOT NULL THEN 1 ELSE 0 END AS BIT),
               c.reservation_id
          FROM ops.key_card c JOIN inv.room r ON r.room_id = c.room_id LEFT JOIN ops.key_job j ON j.job_id = c.job_id
         WHERE c.property_id = @p AND {LIVE}
        """;

    private static KeyCardRec Card(SqlDataReader rd) => new(rd.GetInt64(0), Str(rd, 1), rd.GetInt32(2), rd.GetString(3), rd.GetString(4), Str(rd, 5), rd.GetDateTime(6), rd.GetDateTime(7), rd.GetString(8), rd.GetInt32(9), Utc(rd, 10), rd.GetBoolean(11), rd.GetBoolean(12), rd.GetBoolean(13));

    public Task<IReadOnlyList<KeyCardRec>> ActiveCardsAsync(int propertyId, long reservationId, CancellationToken ct = default) => ReadAsync<IReadOnlyList<KeyCardRec>>(async conn =>
    {
        await using var cmd = connections.Command(CardRead.Replace("{TOP}", string.Empty, StringComparison.Ordinal).Replace("{LIVE}", LiveCard, StringComparison.Ordinal)
            + " AND c.reservation_id = @r ORDER BY c.card_id;", conn);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        var list = new List<KeyCardRec>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(Card(rd));
        return list;
    }, ct);

    public Task<IReadOnlyList<KeyLiveCardRec>> LiveCardsAsync(int propertyId, int limit, CancellationToken ct = default) => ReadAsync<IReadOnlyList<KeyLiveCardRec>>(async conn =>
    {
        await using var cmd = connections.Command(CardRead.Replace("{TOP}", "TOP (@lim)", StringComparison.Ordinal).Replace("{LIVE}", LiveCard, StringComparison.Ordinal)
            + " ORDER BY c.card_id DESC;", conn);
        P(cmd, "@lim", SqlDbType.Int, limit);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        var list = new List<KeyLiveCardRec>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(new KeyLiveCardRec(rd.IsDBNull(14) ? null : rd.GetInt64(14), Card(rd)));
        list.Reverse();
        return list;
    }, ct);

    private const string ExtraCardsKey = "extra", LateKey = "late", CardsKey = "cards";

    /// <summary>Grouped columns for the counts: event, extra card, written late, succeeded, rows, cards.</summary>
    private static readonly string CountColumns = "SELECT g.event_type, g.extra, g.late, g.ok, COUNT(*), SUM(g.cards) FROM (SELECT j.event_type, "
        + "CASE WHEN JSON_VALUE(" + Payload + ", '$.extraCard') = 'true' THEN 1 ELSE 0 END AS extra, "
        + "CASE WHEN j.state = 'failed' AND k.cards > 0 THEN 1 ELSE 0 END AS late, "
        + "CASE WHEN j.state = 'done' OR (j.state = 'failed' AND k.cards > k.wrong) THEN 1 WHEN j.state = 'failed' AND k.cards > 0 THEN 2 ELSE 0 END AS ok, "
        + "k.cards";

    private const string CountGroup = ") g GROUP BY g.event_type, g.extra, g.late, g.ok;";

    /// <summary>Reads the grouped count rows: adds the successful ones to <paramref name="d"/> and returns the number of log rows seen.</summary>
    private static async Task<int> AddCountsAsync(SqlCommand cmd, Dictionary<string, int> d, CancellationToken ct)
    {
        var total = 0;
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
        {
            var n = rd.GetInt32(4);
            total += n;
            var ok = rd.GetInt32(3);
            if (ok == 2)
            {
                d[CardsKey] = d.GetValueOrDefault(CardsKey) + rd.GetInt32(5);
                d[LateKey] = d.GetValueOrDefault(LateKey) + n;
            }

            if (ok != 1) continue;
            var extra = rd.GetInt32(1) == 1;
            d[CardsKey] = d.GetValueOrDefault(CardsKey) + rd.GetInt32(5);
            var key = extra ? ExtraCardsKey : rd.GetString(0);
            d[key] = d.GetValueOrDefault(key) + (extra ? rd.GetInt32(5) : n);
            if (rd.GetInt32(2) == 1) d[LateKey] = d.GetValueOrDefault(LateKey) + n;
        }

        return total;
    }

    private static KeyCountsView Counts(Dictionary<string, int> d) =>
        new(d.GetValueOrDefault(KeyEvents.Issued), d.GetValueOrDefault(KeyEvents.Reissued), d.GetValueOrDefault(KeyEvents.Extended), d.GetValueOrDefault(KeyEvents.Reactivated), d.GetValueOrDefault(KeyEvents.Cancelled), d.GetValueOrDefault(KeyEvents.Read),
            d.GetValueOrDefault(ExtraCardsKey), d.GetValueOrDefault(LateKey), d.GetValueOrDefault(CardsKey));

    public Task<KeyCountsView> CountsAsync(int propertyId, long? reservationId, int? roomId, CancellationToken ct = default) => ReadAsync(async conn =>
    {
        await using var cmd = connections.Command(CountColumns
            + " FROM ops.key_job j" + CardList + " WHERE j.property_id = @p AND (@res IS NULL OR j.reservation_id = @res) AND (@room IS NULL OR j.room_id = @room)" + CountGroup, conn);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        P(cmd, "@res", SqlDbType.BigInt, reservationId);
        P(cmd, "@room", SqlDbType.Int, roomId);
        var d = new Dictionary<string, int>();
        await AddCountsAsync(cmd, d, ct).ConfigureAwait(false);
        return Counts(d);
    }, ct);

    public Task<(IReadOnlyList<KeyLogRow> Rows, KeyCountsView Totals, int Total)> LogAsync(int propertyId, KeyLogFilter f, CancellationToken ct = default) => ReadAsync(async conn =>
    {
        const string Where = """
             WHERE j.property_id = @p AND (@from IS NULL OR CAST(DATEADD(minute, 330, j.requested_utc) AS DATE) >= @from) AND (@to IS NULL OR CAST(DATEADD(minute, 330, j.requested_utc) AS DATE) <= @to)
               AND (@room IS NULL OR rm.room_no = @room) AND (@bk IS NULL OR rs.public_no = @bk OR CAST(j.reservation_id AS VARCHAR(20)) = @bk)
               AND (@user IS NULL OR j.requested_by = @user) AND (@ev IS NULL OR j.event_type = @ev)
            """;
        const string From = " FROM ops.key_job j LEFT JOIN inv.room rm ON rm.room_id = j.room_id LEFT JOIN inv.reservation rs ON rs.reservation_id = j.reservation_id LEFT JOIN plat.app_user u ON u.user_id = j.requested_by";
        void Bind(SqlCommand c)
        {
            P(c, "@p", SqlDbType.Int, propertyId);
            P(c, "@from", SqlDbType.Date, f.From?.ToDateTime(TimeOnly.MinValue));
            P(c, "@to", SqlDbType.Date, f.To?.ToDateTime(TimeOnly.MinValue));
            P(c, "@room", SqlDbType.VarChar, f.Room, 10);
            P(c, "@bk", SqlDbType.VarChar, f.Booking, 20);
            P(c, "@user", SqlDbType.Int, f.User);
            P(c, "@ev", SqlDbType.VarChar, f.Event, 12);
        }

        var rows = new List<KeyLogRow>();
        await using (var cmd = connections.Command("SELECT TOP (@lim) j.job_id, j.requested_utc, j.event_type, j.reason, rm.room_no, rs.public_no, j.reservation_id, j.requested_by, COALESCE(u.display_name, N''), j.state, j.error_code, COALESCE(k.numbers, JSON_VALUE(" + Result + ", '$.cardNo')), k.cards, JSON_VALUE(" + Payload + ", '$.extraCard'), JSON_VALUE(" + Payload + ", '$.cards'), JSON_VALUE(" + Result + ", '$.message'), CASE WHEN JSON_QUERY(" + Result + ", '$.cards') IS NULL THEN 0 ELSE 1 END, k.wrong, j.kind"
            + From + CardList + Where + " ORDER BY j.requested_utc DESC, j.job_id;", conn))
        {
            Bind(cmd);
            P(cmd, "@lim", SqlDbType.Int, f.Limit);
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false))
                rows.Add(new KeyLogRow(rd.GetGuid(0).ToString(), KeyCommands.Wire(Utc(rd, 1)), rd.GetString(2), Str(rd, 3), Str(rd, 4), Str(rd, 5), rd.IsDBNull(6) ? null : rd.GetInt64(6), rd.GetInt32(7), rd.GetString(8), rd.GetString(9), Str(rd, 10), Str(rd, 11)?.Replace(",", ", ", StringComparison.Ordinal), rd.GetString(9) == KeyStates.Failed && rd.GetInt32(12) > 0, Str(rd, 13) == "true", int.TryParse(Str(rd, 14), NumberStyles.Integer, CultureInfo.InvariantCulture, out var nc) ? nc : 1, Str(rd, 15), rd.GetInt32(12), rd.GetString(9) == KeyStates.Failed && rd.GetInt32(12) > 0 && rd.GetInt32(16) == 1 && rd.GetInt32(17) == 0, rd.GetInt32(17) > 0, KeyViews.Hint(rd.GetString(18), rd.GetString(2), rd.GetString(9), Str(rd, 10), Str(rd, 15))));
        }

        var counts = new Dictionary<string, int>();
        int total;
        await using (var cmd = connections.Command(CountColumns + From + CardList + Where + CountGroup, conn))
        {
            Bind(cmd);
            total = await AddCountsAsync(cmd, counts, ct).ConfigureAwait(false);
        }

        return ((IReadOnlyList<KeyLogRow>)rows, Counts(counts), total);
    }, ct);
}

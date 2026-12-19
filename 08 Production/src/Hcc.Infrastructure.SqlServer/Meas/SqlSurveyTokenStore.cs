// SF3 lane C2 qrsurvey: SQL adapter of the guest QR survey token table (migration 4988, meas.survey_token). The public lookup reads this table and
// inv.room / inv.room_type only: never a reservation, a stay or a guest.
using System.Data;
using Hcc.Application.Commands;
using Hcc.Application.Meas;
using Hcc.Contracts.Meas;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Stays;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Meas;

public sealed class SqlSurveyTokenStore(SqlConnectionFactory connections) : IMeasSurveyTokenStore
{
    public async Task<SurveyTokenHit?> FindAsync(int propertyId, string token, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT t.room_id, rt.code FROM meas.survey_token t
              JOIN inv.room r ON r.room_id = t.room_id JOIN inv.room_type rt ON rt.room_type_id = r.room_type_id
             WHERE t.property_id = @p AND t.token = @t;
            """, conn);
        cmd.Add("@p", SqlDbType.Int, propertyId); cmd.Add("@t", SqlDbType.VarChar, token, 32);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? new SurveyTokenHit(rd.GetInt32(0), rd.GetString(1).TrimEnd()) : null;
    }

    public async Task NoteRetiredAttemptAsync(int propertyId, string token, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            UPDATE t SET retired_attempts = retired_attempts + 1 FROM meas.survey_token t
              JOIN meas.survey_token_retired x ON x.property_id = t.property_id AND x.room_id = t.room_id
             WHERE x.property_id = @p AND x.token = @t;
            """, conn);
        cmd.Add("@p", SqlDbType.Int, propertyId); cmd.Add("@t", SqlDbType.VarChar, token, 32);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<bool> TakeDaySlotAsync(ICommandTransaction tx, int roomId, DateOnly day, int cap, DateTime nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        await using var cmd = P3Sql.Sql(tx).Command("""
            DECLARE @a INT = 0;
            SELECT @a = accepted FROM meas.survey_token_day WITH (UPDLOCK, HOLDLOCK) WHERE property_id = @p AND room_id = @r AND day = @d;
            IF @@ROWCOUNT = 0 INSERT meas.survey_token_day(property_id, room_id, day, accepted, refused) VALUES (@p, @r, @d, 0, 0);
            IF @a < @cap
            BEGIN
              UPDATE meas.survey_token_day SET accepted = accepted + 1 WHERE property_id = @p AND room_id = @r AND day = @d;
              UPDATE meas.survey_token SET last_used_utc = @now WHERE property_id = @p AND room_id = @r;
              SELECT 1;
            END
            ELSE
            BEGIN
              UPDATE meas.survey_token_day SET refused = refused + 1 WHERE property_id = @p AND room_id = @r AND day = @d;
              SELECT 0;
            END
            """);
        cmd.Add("@p", SqlDbType.Int, tx.Context.PropertyId); cmd.Add("@r", SqlDbType.Int, roomId); cmd.Add("@d", SqlDbType.Date, day.ToDateTime(TimeOnly.MinValue));
        cmd.Add("@cap", SqlDbType.Int, cap); cmd.Add("@now", SqlDbType.DateTime2, nowUtc);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    private static string? Utc(SqlDataReader rd, int i) =>
        rd.IsDBNull(i) ? null : DateTime.SpecifyKind(rd.GetDateTime(i), DateTimeKind.Utc).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<IReadOnlyList<MeasSurveyCardView>> CardsAsync(int propertyId, DateOnly today, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT r.room_no, rt.code, t.token, t.made_utc, t.renewed_utc, t.last_used_utc, ISNULL(d.accepted, 0), ISNULL(d.refused, 0), t.retired_attempts
              FROM meas.survey_token t
              JOIN inv.room r ON r.room_id = t.room_id JOIN inv.room_type rt ON rt.room_type_id = r.room_type_id
              LEFT JOIN meas.survey_token_day d ON d.property_id = t.property_id AND d.room_id = t.room_id AND d.day = @d
             WHERE t.property_id = @p ORDER BY r.room_no;
            """, conn);
        cmd.Add("@p", SqlDbType.Int, propertyId); cmd.Add("@d", SqlDbType.Date, today.ToDateTime(TimeOnly.MinValue));
        var list = new List<MeasSurveyCardView>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new MeasSurveyCardView(rd.GetString(0).TrimEnd(), rd.GetString(1).TrimEnd(), rd.GetString(2).TrimEnd(), Utc(rd, 3), Utc(rd, 4), Utc(rd, 5), rd.GetInt32(6), rd.GetInt32(7), rd.GetInt32(8)));
        return list;
    }

    public async Task<(int Created, int Rotated, IReadOnlyList<string> Unknown)> IssueAsync(ICommandTransaction tx, IReadOnlyList<string> rotate, Func<string> newToken, int by, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(newToken);
        var sql = P3Sql.Sql(tx);
        var rooms = new List<(int Id, string No, bool Has)>();
        await using (var cmd = sql.Command("""
            SELECT r.room_id, r.room_no, CASE WHEN t.room_id IS NULL THEN 0 ELSE 1 END FROM inv.room r
              LEFT JOIN meas.survey_token t WITH (UPDLOCK, HOLDLOCK) ON t.property_id = r.property_id AND t.room_id = r.room_id
             WHERE r.property_id = @p ORDER BY r.room_no;
            """))
        {
            cmd.Add("@p", SqlDbType.Int, tx.Context.PropertyId);
            await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rd.ReadAsync(ct).ConfigureAwait(false)) rooms.Add((rd.GetInt32(0), rd.GetString(1).TrimEnd(), rd.GetInt32(2) == 1));
        }

        var wanted = new HashSet<string>(rotate, StringComparer.Ordinal);
        var unknown = wanted.Where(w => rooms.All(r => r.No != w)).OrderBy(x => x, StringComparer.Ordinal).ToList();
        int created = 0, rotated = 0;
        foreach (var (id, no, has) in rooms)
        {
            var rot = has && wanted.Contains(no);
            if (has && !rot) continue;
            await using var cmd = sql.Command(rot ? """
                INSERT meas.survey_token_retired(property_id, token, room_id) SELECT property_id, token, room_id FROM meas.survey_token WHERE property_id = @p AND room_id = @r;
                UPDATE meas.survey_token SET token = @t, issued_utc = SYSUTCDATETIME(), issued_by = @by, renewed_utc = SYSUTCDATETIME(), retired_attempts = 0 WHERE property_id = @p AND room_id = @r;
                """ : """
                INSERT meas.survey_token(property_id, room_id, token, issued_by, made_utc) VALUES (@p, @r, @t, @by, SYSUTCDATETIME());
                """);
            cmd.Add("@p", SqlDbType.Int, tx.Context.PropertyId); cmd.Add("@r", SqlDbType.Int, id); cmd.Add("@t", SqlDbType.VarChar, newToken(), 32); cmd.Add("@by", SqlDbType.Int, by);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (rot) rotated++; else created++;
        }

        return (created, rotated, unknown);
    }
}

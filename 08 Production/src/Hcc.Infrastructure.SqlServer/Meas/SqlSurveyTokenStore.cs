// SF3 lane C2 qrsurvey: SQL adapter of the guest QR survey token table (migration 4988, meas.survey_token). The public lookup reads this table and
// inv.room / inv.room_type only: never a reservation, a stay or a guest.
using System.Data;
using Hcc.Application.Commands;
using Hcc.Application.Meas;
using Hcc.Contracts.Meas;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Stays;

namespace Hcc.Infrastructure.SqlServer.Meas;

public sealed class SqlSurveyTokenStore(SqlConnectionFactory connections) : IMeasSurveyTokenStore
{
    public async Task<string?> RoomTypeOfTokenAsync(int propertyId, string token, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT rt.code FROM meas.survey_token t
              JOIN inv.room r ON r.room_id = t.room_id JOIN inv.room_type rt ON rt.room_type_id = r.room_type_id
             WHERE t.property_id = @p AND t.token = @t;
            """, conn);
        cmd.Add("@p", SqlDbType.Int, propertyId); cmd.Add("@t", SqlDbType.VarChar, token, 32);
        var v = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return v is null or DBNull ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)!.TrimEnd();
    }

    public async Task<IReadOnlyList<MeasSurveyCardView>> CardsAsync(int propertyId, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT r.room_no, rt.code, t.token FROM meas.survey_token t
              JOIN inv.room r ON r.room_id = t.room_id JOIN inv.room_type rt ON rt.room_type_id = r.room_type_id
             WHERE t.property_id = @p ORDER BY r.room_no;
            """, conn);
        cmd.Add("@p", SqlDbType.Int, propertyId);
        var list = new List<MeasSurveyCardView>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(new MeasSurveyCardView(rd.GetString(0).TrimEnd(), rd.GetString(1).TrimEnd(), rd.GetString(2).TrimEnd()));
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
            await using var cmd = sql.Command("""
                MERGE meas.survey_token AS t USING (SELECT @p AS property_id, @r AS room_id) AS s ON t.property_id = s.property_id AND t.room_id = s.room_id
                WHEN MATCHED THEN UPDATE SET token = @t, issued_utc = SYSUTCDATETIME(), issued_by = @by
                WHEN NOT MATCHED THEN INSERT (property_id, room_id, token, issued_by) VALUES (@p, @r, @t, @by);
                """);
            cmd.Add("@p", SqlDbType.Int, tx.Context.PropertyId); cmd.Add("@r", SqlDbType.Int, id); cmd.Add("@t", SqlDbType.VarChar, newToken(), 32); cmd.Add("@by", SqlDbType.Int, by);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (rot) rotated++; else created++;
        }

        return (created, rotated, unknown);
    }
}

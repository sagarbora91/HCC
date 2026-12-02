using System.Data;
using Hcc.Domain.Reporting;
using Hcc.Infrastructure.SqlServer.Connection;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Reporting;

/// <summary>
/// SF2A-CLOSEBLOCK (owner answer QWQ-1): the day closes of one business date that passed the overridable blockers (migration 4943
/// <c>cls.close_override</c>), with the person's name and the hotel-local time, for the owner digest's e-mail draft (the WhatsApp draft carries only their count).
/// </summary>
public static class SqlCloseOverrideDigest
{
    private const string Sql = """
        SELECT COALESCE(u.display_name, CAST(o.overridden_by AS NVARCHAR(20))), o.overridden_utc, o.detail, o.reason
          FROM cls.close_override o
          LEFT JOIN plat.app_user u ON u.user_id = o.overridden_by
         WHERE o.property_id = @p AND o.business_date = @d
         ORDER BY o.override_id;
        """;

    private static readonly TimeZoneInfo Hotel = Zone();

    private static TimeZoneInfo Zone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
    }

    public static async Task<IReadOnlyList<CloseOverrideLine>> LinesAsync(SqlConnectionFactory connections, SqlConnection connection, SqlTransaction? transaction, int propertyId, DateOnly date, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(connections);
        await using var cmd = connections.Command(Sql, connection, transaction);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        cmd.Parameters.Add("@d", SqlDbType.Date).Value = date.ToDateTime(TimeOnly.MinValue);
        var list = new List<CloseOverrideLine>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(rd.GetDateTime(1), DateTimeKind.Utc), Hotel);
            list.Add(new CloseOverrideLine(rd.GetString(0), local.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), rd.GetString(2), rd.GetString(3)));
        }

        return list;
    }
}

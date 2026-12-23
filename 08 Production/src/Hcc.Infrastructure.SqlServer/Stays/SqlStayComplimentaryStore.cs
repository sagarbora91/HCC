using System.Data;
using Hcc.Application.Commands;
using Hcc.Application.Stays;
using Hcc.Contracts.Stays;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Stays;

/// <summary>SF3 compstay SQL adapter (gst.stay_complimentary, gst.stay_complimentary_request, bill.charge_memo; migrations 4982-4985). The tx methods run inside the command transaction; the tables are append-only.</summary>
public sealed class SqlStayComplimentaryStore(SqlConnectionFactory connections) : IStayComplimentaryStore
{
    private static SqlCommandTransaction Sql(ICommandTransaction tx) =>
        tx as SqlCommandTransaction ?? throw new InvalidOperationException("The complimentary stay store needs the SQL command transaction.");

    private static void P(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        p.Value = value ?? DBNull.Value;
    }

    private static string InList(IReadOnlyList<long> ids) => string.Join(",", ids.Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    public async Task<CompReservationRow?> ReservationAsync(ICommandTransaction tx, int propertyId, long reservationId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            SELECT r.property_id, r.reservation_id, r.status, r.arrival, r.departure, r.nightly_rate_paise,
                   (SELECT s.stay_id FROM gst.stay s WHERE s.reservation_id = r.reservation_id), r.company_id
              FROM inv.reservation r WHERE r.reservation_id = @r AND r.property_id = @p;
            """);
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        P(cmd, "@p", SqlDbType.Int, propertyId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return new CompReservationRow(rd.GetInt32(0), rd.GetInt64(1), rd.GetString(2), DateOnly.FromDateTime(rd.GetDateTime(3)), DateOnly.FromDateTime(rd.GetDateTime(4)),
            rd.IsDBNull(5) ? null : rd.GetInt64(5), rd.IsDBNull(6) ? null : rd.GetInt64(6), rd.IsDBNull(7) ? null : rd.GetInt64(7));
    }

    private static CompRecordRow Row(SqlDataReader rd) => new(rd.GetInt64(0), rd.GetString(1), DateOnly.FromDateTime(rd.GetDateTime(2)), rd.GetString(3), rd.GetInt32(4), rd.GetInt32(5),
        DateTime.SpecifyKind(rd.GetDateTime(6), DateTimeKind.Utc), DateTime.SpecifyKind(rd.GetDateTime(7), DateTimeKind.Utc), rd.GetInt64(8), rd.IsDBNull(9) ? null : rd.GetInt64(9), rd.IsDBNull(10) ? null : rd.GetInt64(10));

    private const string RecordColumns = "record_id, kind, from_date, reason, requested_by, approved_by, requested_utc, approved_utc, approval_id, memo_paise, stay_id";

    public async Task<IReadOnlyList<CompRecordRow>> RecordsAsync(ICommandTransaction tx, long reservationId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command($"SELECT {RecordColumns} FROM gst.stay_complimentary WITH (UPDLOCK, HOLDLOCK) WHERE reservation_id = @r ORDER BY record_id;");
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        var list = new List<CompRecordRow>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(Row(rd));
        return list;
    }

    public async Task<long> InsertRecordAsync(ICommandTransaction tx, NewCompRecord r, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            INSERT gst.stay_complimentary(property_id, stay_id, reservation_id, kind, from_date, reason, requested_by, approved_by, requested_utc, approved_utc, approval_id, memo_paise)
            OUTPUT INSERTED.record_id
            VALUES (@p, @s, @r, @k, @f, @why, @rb, @ab, @ru, @au, @a, @m);
            """);
        P(cmd, "@p", SqlDbType.Int, r.PropertyId);
        P(cmd, "@s", SqlDbType.BigInt, r.StayId);
        P(cmd, "@r", SqlDbType.BigInt, r.ReservationId);
        P(cmd, "@k", SqlDbType.VarChar, r.Kind, 8);
        P(cmd, "@f", SqlDbType.Date, r.From.ToDateTime(TimeOnly.MinValue));
        P(cmd, "@why", SqlDbType.NVarChar, r.Reason, 200);
        P(cmd, "@rb", SqlDbType.Int, r.RequestedBy);
        P(cmd, "@ab", SqlDbType.Int, r.ApprovedBy);
        P(cmd, "@ru", SqlDbType.DateTime2, r.RequestedUtc);
        P(cmd, "@au", SqlDbType.DateTime2, r.ApprovedUtc);
        P(cmd, "@a", SqlDbType.BigInt, r.ApprovalId);
        P(cmd, "@m", SqlDbType.BigInt, r.MemoPaise);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    public async Task InsertRequestAsync(ICommandTransaction tx, long approvalId, long reservationId, string direction, DateOnly from, string scope, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("INSERT gst.stay_complimentary_request(approval_id, reservation_id, direction, from_date, scope) VALUES (@a, @r, @d, @f, @s);");
        P(cmd, "@a", SqlDbType.BigInt, approvalId);
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        P(cmd, "@d", SqlDbType.VarChar, direction, 8);
        P(cmd, "@f", SqlDbType.Date, from.ToDateTime(TimeOnly.MinValue));
        P(cmd, "@s", SqlDbType.VarChar, scope, 12);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<CompRequestRow?> RequestAsync(ICommandTransaction tx, long approvalId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT direction, from_date, scope FROM gst.stay_complimentary_request WHERE approval_id = @a;");
        P(cmd, "@a", SqlDbType.BigInt, approvalId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return new CompRequestRow(rd.GetString(0), DateOnly.FromDateTime(rd.GetDateTime(1)), rd.GetString(2));
    }

    public async Task InsertMemoAsync(ICommandTransaction tx, long chargeId, long memoPaise, long recordId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("INSERT bill.charge_memo(charge_id, memo_paise, record_id) VALUES (@c, @m, @r);");
        P(cmd, "@c", SqlDbType.BigInt, chargeId);
        P(cmd, "@m", SqlDbType.BigInt, memoPaise);
        P(cmd, "@r", SqlDbType.BigInt, recordId);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<long, long>> MemosAsync(ICommandTransaction tx, IReadOnlyList<long> folioIds, CancellationToken ct)
    {
        var result = new Dictionary<long, long>();
        if (folioIds.Count == 0) return result;
        await using var cmd = Sql(tx).Command($"SELECT m.charge_id, m.memo_paise FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id WHERE c.folio_id IN ({InList(folioIds)});");
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) result[rd.GetInt64(0)] = rd.GetInt64(1);
        return result;
    }

    public async Task<long?> InForceRecordAsync(ICommandTransaction tx, long reservationId, DateOnly night, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            SELECT TOP (1) CASE WHEN kind = 'set' THEN record_id END
              FROM gst.stay_complimentary WHERE reservation_id = @r AND from_date <= @n ORDER BY record_id DESC; -- SF3-C1 fix B1: the LAST APPROVED record whose from-date has come decides (as the prototype and StayComplimentaryRules.NightOn)
            """);
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        P(cmd, "@n", SqlDbType.Date, night.ToDateTime(TimeOnly.MinValue));
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is long id ? id : null;
    }

    public async Task<bool> HasMemoAsync(ICommandTransaction tx, long chargeId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("SELECT CASE WHEN EXISTS (SELECT 1 FROM bill.charge_memo WHERE charge_id = @c) THEN 1 ELSE 0 END;");
        P(cmd, "@c", SqlDbType.BigInt, chargeId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    public async Task<bool> AnyFolioInvoicedAsync(ICommandTransaction tx, long reservationId, CancellationToken ct)
    {
        await using var cmd = Sql(tx).Command("""
            SELECT CASE WHEN EXISTS (SELECT 1 FROM ivc.invoice i JOIN bill.folio f ON f.folio_id = i.source_id WHERE i.source_kind = 'folio' AND f.reservation_id = @r) THEN 1 ELSE 0 END;
            """);
        P(cmd, "@r", SqlDbType.BigInt, reservationId);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1;
    }

    public async Task<IReadOnlyDictionary<long, long>> MemosForFolioAsync(long folioId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqlCommand("SELECT m.charge_id, m.memo_paise FROM bill.charge_memo m JOIN bill.charge c ON c.charge_id = m.charge_id WHERE c.folio_id = @f;", conn);
        cmd.Parameters.Add("@f", SqlDbType.BigInt).Value = folioId;
        var result = new Dictionary<long, long>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) result[rd.GetInt64(0)] = rd.GetInt64(1);
        return result;
    }

    public async Task<IReadOnlyList<StayComplimentaryView>> LogAsync(long reservationId, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new SqlCommand("SELECT kind, from_date, reason, requested_by, approved_by, approved_utc, memo_paise FROM gst.stay_complimentary WHERE reservation_id = @r ORDER BY record_id;", conn);
        cmd.Parameters.Add("@r", SqlDbType.BigInt).Value = reservationId;
        var list = new List<StayComplimentaryView>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new StayComplimentaryView(rd.GetString(0), DateOnly.FromDateTime(rd.GetDateTime(1)), rd.GetString(2), rd.GetInt32(3), rd.GetInt32(4), DateTime.SpecifyKind(rd.GetDateTime(5), DateTimeKind.Utc), rd.IsDBNull(6) ? null : rd.GetInt64(6)));
        return list;
    }
}

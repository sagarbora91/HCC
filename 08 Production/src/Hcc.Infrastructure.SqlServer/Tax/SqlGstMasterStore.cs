using System.Data;
using Hcc.Application.Commands;
using Hcc.Application.Tax;
using Hcc.Contracts;
using Hcc.Domain.Errors;
using Hcc.Domain.Money;
using Hcc.Domain.Tax;
using Hcc.Infrastructure.SqlServer.Commands;
using Hcc.Infrastructure.SqlServer.Connection;
using Microsoft.Data.SqlClient;

namespace Hcc.Infrastructure.SqlServer.Tax;

/// <summary>SQL adapter of the GST master (migration 0600, schema <c>tax</c>) and the per-charge GST snapshot.</summary>
public sealed class SqlGstMasterStore(SqlConnectionFactory connections) : IGstMasterStore, IGstChargeSnapshots
{
    private const string ActiveSql = """
        SELECT setting_key, effective_from, value,
               -- same effective date: property change over seed, then the later change
               CAST(CASE WHEN property_id IS NULL THEN 0 ELSE 1 END AS BIGINT) * CAST(1000000000000 AS BIGINT) + version_id
        FROM tax.gst_setting_version {0}
        WHERE status = 'active' AND (property_id IS NULL OR property_id = @p);
        """;

    private static SqlCommandTransaction Sql(ICommandTransaction tx) =>
        tx as SqlCommandTransaction ?? throw new InvalidOperationException("The GST store needs the SQL command transaction.");

    private static void Add(SqlCommand cmd, string name, SqlDbType type, object? value, int size = 0)
    {
        var p = size > 0 ? cmd.Parameters.Add(name, type, size) : cmd.Parameters.Add(name, type);
        p.Value = value ?? DBNull.Value;
    }

    private async Task<T> WithCommandAsync<T>(ICommandTransaction? tx, string sql, Func<SqlCommand, Task<T>> run, CancellationToken ct)
    {
        if (tx is not null)
        {
            await using var c = Sql(tx).Command(sql);
            return await run(c).ConfigureAwait(false);
        }

        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command(sql, conn);
        return await run(cmd).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<GstSettingVersion>> ReadVersionsAsync(SqlCommand cmd, int propertyId, CancellationToken ct)
    {
        Add(cmd, "@p", SqlDbType.Int, propertyId);
        var list = new List<GstSettingVersion>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
            list.Add(new GstSettingVersion(rd.GetString(0), DateOnly.FromDateTime(rd.GetDateTime(1)), rd.GetInt64(2), rd.GetInt64(3)));
        return list;
    }

    public Task<IReadOnlyList<GstSettingVersion>> ActiveVersionsAsync(ICommandTransaction? tx, int propertyId, CancellationToken ct = default)
        => WithCommandAsync(tx, string.Format(System.Globalization.CultureInfo.InvariantCulture, ActiveSql, ""), c => ReadVersionsAsync(c, propertyId, ct), ct);

    public async Task<IReadOnlyList<GstSettingVersion>> LockActiveVersionsAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command(string.Format(System.Globalization.CultureInfo.InvariantCulture, ActiveSql, "WITH (UPDLOCK, HOLDLOCK)"));
        return await ReadVersionsAsync(cmd, propertyId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The highest per-unit price the property offered or charged in [@from, @to] ("specified premises" for the next FY, DEC-069). Per
    /// room type that has at least one unit: the tariff in force on the first day (latest dated tariff on or before it, else the rack
    /// rate), any dated tariff that starts inside the year, and any room night actually charged in the year. A night that was reversed
    /// (posted by mistake and corrected) was not supplied at that price: neither it nor its reversal counts (A03a-02).
    /// Wave C7 (performance): the charged-night branch walks <c>IX_charge_room_night_amount</c> (room nights that are not reversals, highest
    /// amount first) and stops at the first night of the year that belongs to the property and has no reversal (<c>IX_charge_reverses</c>),
    /// instead of joining every night of the year to its folio and reservation (migration 3951). TOP (1) by amount = the MAX of before;
    /// no night → NULL, which MAX ignores, as before.
    /// </summary>
    public const string MaxUnitTariffSql = """
        SELECT MAX(v) FROM (
          SELECT COALESCE((SELECT TOP (1) t.rate_paise FROM inv.room_type_tariff t
                           WHERE t.room_type_id = rt.room_type_id AND t.effective_from <= @from ORDER BY t.effective_from DESC), rt.rack_rate_paise) AS v
          FROM inv.room_type rt WHERE rt.property_id = @p AND EXISTS (SELECT 1 FROM inv.room r WHERE r.room_type_id = rt.room_type_id)
          UNION ALL
          SELECT t.rate_paise FROM inv.room_type_tariff t JOIN inv.room_type rt ON rt.room_type_id = t.room_type_id
          WHERE rt.property_id = @p AND t.effective_from > @from AND t.effective_from <= @to
            AND EXISTS (SELECT 1 FROM inv.room r WHERE r.room_type_id = rt.room_type_id)
          UNION ALL
          SELECT (SELECT TOP (1) c.amount_paise + COALESCE((SELECT SUM(rr.amount_paise) FROM bill.charge rr WHERE rr.night_rest_of_charge_id = c.charge_id AND rr.reverses_charge_id IS NULL AND NOT EXISTS (SELECT 1 FROM bill.charge rv WHERE rv.reverses_charge_id = rr.charge_id)), 0) -- SF2B-CAP: the unit tariff of a capped night is the SUM of the pair, never a part
                  FROM bill.charge c WITH (INDEX(IX_charge_room_night_amount))
                  JOIN bill.folio f ON f.folio_id = c.folio_id JOIN inv.reservation res ON res.reservation_id = f.reservation_id
                  WHERE c.kind = 'room' AND c.reverses_charge_id IS NULL AND c.service_date BETWEEN @from AND @to AND res.property_id = @p
                    AND NOT EXISTS (SELECT 1 FROM bill.charge r WHERE r.reverses_charge_id IS NOT NULL AND r.reverses_charge_id = c.charge_id)
                    AND c.night_rest_of_charge_id IS NULL
                  ORDER BY c.amount_paise DESC)
          UNION ALL
          -- SF2B-CAP: a capped night's tariff is the SUM of its pair; the pairs are few and read through the filtered IX_charge_night_rest, so the index-ordered branch above stays a plain TOP (1)
          SELECT MAX(c.amount_paise + rs.s)
          FROM (SELECT rr.night_rest_of_charge_id AS cap_id, SUM(rr.amount_paise) AS s FROM bill.charge rr
                WHERE rr.night_rest_of_charge_id IS NOT NULL AND rr.reverses_charge_id IS NULL
                  AND NOT EXISTS (SELECT 1 FROM bill.charge rv WHERE rv.reverses_charge_id = rr.charge_id)
                GROUP BY rr.night_rest_of_charge_id) rs
          JOIN bill.charge c ON c.charge_id = rs.cap_id
          JOIN bill.folio f ON f.folio_id = c.folio_id JOIN inv.reservation res ON res.reservation_id = f.reservation_id
          WHERE c.kind = 'room' AND c.reverses_charge_id IS NULL AND c.service_date BETWEEN @from AND @to AND res.property_id = @p
            AND NOT EXISTS (SELECT 1 FROM bill.charge r WHERE r.reverses_charge_id = c.charge_id)
        ) x;
        """;

    public Task<long> MaxUnitTariffAsync(ICommandTransaction? tx, int propertyId, DateOnly from, DateOnly to, CancellationToken ct = default)
        => WithCommandAsync(tx, MaxUnitTariffSql, async c =>
        {
            Add(c, "@p", SqlDbType.Int, propertyId);
            Add(c, "@from", SqlDbType.Date, from.ToDateTime(TimeOnly.MinValue));
            Add(c, "@to", SqlDbType.Date, to.ToDateTime(TimeOnly.MinValue));
            return await c.ExecuteScalarAsync(ct).ConfigureAwait(false) is long v ? v : 0L;
        }, ct);

    private const string RowColumns = "version_id, property_id, setting_key, effective_from, value, source, status, reason, changed_by, changed_utc, withdrawn_by, withdrawn_utc";

    private static GstVersionRow ReadRow(SqlDataReader rd) => new(rd.GetInt64(0), rd.IsDBNull(1) ? null : rd.GetInt32(1), rd.GetString(2),
        DateOnly.FromDateTime(rd.GetDateTime(3)), rd.GetInt64(4), rd.GetString(5), rd.GetString(6), rd.IsDBNull(7) ? null : rd.GetString(7),
        rd.IsDBNull(8) ? null : rd.GetInt32(8), rd.GetDateTime(9), rd.IsDBNull(10) ? null : rd.GetInt32(10), rd.IsDBNull(11) ? null : rd.GetDateTime(11));

    public async Task<IReadOnlyList<GstVersionRow>> HistoryAsync(int propertyId, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command($"SELECT {RowColumns} FROM tax.gst_setting_version WHERE property_id IS NULL OR property_id = @p ORDER BY version_id DESC;", conn);
        Add(cmd, "@p", SqlDbType.Int, propertyId);
        var list = new List<GstVersionRow>();
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) list.Add(ReadRow(rd));
        return list;
    }

    public async Task<DateOnly> BusinessDateAsync(ICommandTransaction tx, int propertyId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("SELECT business_date FROM inv.property WHERE property_id = @p;");
        Add(cmd, "@p", SqlDbType.Int, propertyId);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is DateTime d
            ? DateOnly.FromDateTime(d)
            : throw new HccException(HccErrorCode.NOT_FOUND, "Property not found.");
    }

    public async Task<long> InsertVersionAsync(ICommandTransaction tx, int propertyId, string key, DateOnly effectiveFrom, long value, string reason, int principalId,
        DateTime utc, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("""
            INSERT tax.gst_setting_version(property_id, setting_key, effective_from, value, source, reason, changed_by, changed_utc)
            OUTPUT INSERTED.version_id VALUES (@p, @k, @from, @v, 'owner', @r, @u, @utc);
            """);
        Add(cmd, "@p", SqlDbType.Int, propertyId);
        Add(cmd, "@k", SqlDbType.VarChar, key, 40);
        Add(cmd, "@from", SqlDbType.Date, effectiveFrom.ToDateTime(TimeOnly.MinValue));
        Add(cmd, "@v", SqlDbType.BigInt, value);
        Add(cmd, "@r", SqlDbType.NVarChar, reason, 200);
        Add(cmd, "@u", SqlDbType.Int, principalId);
        Add(cmd, "@utc", SqlDbType.DateTime2, utc);
        return (long)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    public async Task<GstVersionRow?> LockVersionAsync(ICommandTransaction tx, long versionId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command($"SELECT {RowColumns} FROM tax.gst_setting_version WITH (UPDLOCK, ROWLOCK) WHERE version_id = @id;");
        Add(cmd, "@id", SqlDbType.BigInt, versionId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await rd.ReadAsync(ct).ConfigureAwait(false) ? ReadRow(rd) : null;
    }

    public async Task WithdrawVersionAsync(ICommandTransaction tx, long versionId, int principalId, DateTime utc, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("""
            UPDATE tax.gst_setting_version SET status = 'withdrawn', withdrawn_by = @u, withdrawn_utc = @utc
            WHERE version_id = @id AND status = 'active' AND source = 'owner';
            """);
        Add(cmd, "@id", SqlDbType.BigInt, versionId);
        Add(cmd, "@u", SqlDbType.Int, principalId);
        Add(cmd, "@utc", SqlDbType.DateTime2, utc);
        if (await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false) != 1)
            throw new HccException(HccErrorCode.INVALID_TRANSITION, "This GST change can no longer be withdrawn.");
    }

    // ── Per-charge snapshot ──

    public async Task RecordAsync(ICommandTransaction tx, GstChargeSnapshot snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await using var cmd = Sql(tx).Command("""
            INSERT tax.charge_gst(charge_id, category, tax_bps, itc, tax_paise, cgst_paise, sgst_paise, rule_text)
            VALUES (@c, @cat, @bps, @itc, @tax, @cgst, @sgst, @rule);
            """);
        Add(cmd, "@c", SqlDbType.BigInt, snapshot.ChargeId);
        Add(cmd, "@cat", SqlDbType.VarChar, GstCategories.Code(snapshot.Category), 8);
        Add(cmd, "@bps", SqlDbType.Int, snapshot.Bps);
        Add(cmd, "@itc", SqlDbType.Bit, snapshot.Itc);
        Add(cmd, "@tax", SqlDbType.BigInt, snapshot.Tax.Value);
        Add(cmd, "@cgst", SqlDbType.BigInt, snapshot.Cgst.Value);
        Add(cmd, "@sgst", SqlDbType.BigInt, snapshot.Sgst.Value);
        Add(cmd, "@rule", SqlDbType.NVarChar, snapshot.Rule.Length <= 80 ? snapshot.Rule : snapshot.Rule[..80], 80);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<GstChargeSnapshot?> FindAsync(ICommandTransaction tx, long chargeId, CancellationToken ct = default)
    {
        await using var cmd = Sql(tx).Command("SELECT category, tax_bps, itc, tax_paise, cgst_paise, sgst_paise, rule_text FROM tax.charge_gst WHERE charge_id = @c;");
        Add(cmd, "@c", SqlDbType.BigInt, chargeId);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await rd.ReadAsync(ct).ConfigureAwait(false)) return null;
        return new GstChargeSnapshot(chargeId, GstCategories.Parse(rd.GetString(0)), rd.GetInt32(1), rd.GetBoolean(2), new Paise(rd.GetInt64(3)),
            new Paise(rd.GetInt64(4)), new Paise(rd.GetInt64(5)), rd.GetString(6));
    }
}

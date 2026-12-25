using System.Data;
using Hcc.Application.Closing;
using Hcc.Infrastructure.SqlServer.Connection;
using Hcc.Infrastructure.SqlServer.Keys;

namespace Hcc.Infrastructure.SqlServer.Closing;

/// <summary>
/// F8 (f8-int, QW-NA wiring): the two extra night-audit signals the pure rules need. Keys: rooms of stays checked out on the business date
/// that still hold an <c>active</c> or <c>manual</c> card, or a wrongly written one not yet cancelled (<c>ops.key_card</c>, migration 4720; the prototype's <c>naDepartedWithKeys</c>).
/// Backup: the last successful backup (<c>plat.backup_run</c>, migration 3920, same query as System health) in hotel local time.
/// SF2A-CLOSEBLOCK (QWQ-1): these two signals now block the close (an Owner or Manager may pass them with a written reason); the same reads feed the
/// close preflight (<see cref="ICloseSignalSource"/>) and the night-audit lines. Backup: <c>LastRunFailed</c> = the latest non-drill run failed.
/// </summary>
public sealed class SqlNightAuditSignals(SqlConnectionFactory connections) : ICloseSignalSource
{
    private static readonly TimeZoneInfo Hotel = Zone();

    private static TimeZoneInfo Zone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time"); }
    }

    public async Task<NightAuditSignals> ReadAsync(int propertyId, DateOnly businessDate, CancellationToken ct = default)
    {
        await using var conn = await connections.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = connections.Command("""
            SELECT DISTINCT rm.room_no
              FROM ops.key_card c
              JOIN gst.stay s ON s.reservation_id = c.reservation_id
              JOIN inv.room rm ON rm.room_id = c.room_id
             WHERE c.property_id = @p AND {LIVE}
               AND s.status = 'CheckedOut' AND s.checked_out_date = @d
             ORDER BY rm.room_no;
            -- One row per database that has backup runs (Hcc, HccDocuments, ...; migration 4671): its last good run and whether its own latest run failed.
            SELECT (SELECT MAX(g.finished_utc) FROM plat.backup_run g WHERE g.database_name = d.database_name AND g.kind <> 'RestoreDrill' AND g.succeeded = 1),
                   (SELECT TOP (1) l.succeeded FROM plat.backup_run l WHERE l.database_name = d.database_name AND l.kind <> 'RestoreDrill' ORDER BY l.finished_utc DESC, l.run_id DESC)
              FROM (SELECT DISTINCT database_name FROM plat.backup_run WHERE kind <> 'RestoreDrill') d;
            """.Replace("{LIVE}", SqlKeyStore.LiveCard, StringComparison.Ordinal), conn);
        cmd.Parameters.Add("@p", SqlDbType.Int).Value = propertyId;
        cmd.Parameters.Add("@d", SqlDbType.Date).Value = businessDate.ToDateTime(TimeOnly.MinValue);
        await using var rd = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var rooms = new List<string>();
        while (await rd.ReadAsync(ct).ConfigureAwait(false)) rooms.Add(rd.GetString(0));
        await rd.NextResultAsync(ct).ConfigureAwait(false);
        // Every database needs its own good run; the line is judged on the oldest of them, and a failed latest run of ANY database blocks.
        DateTime? backup = null;
        var lastRunFailed = false;
        var any = false;
        var missing = false;
        while (await rd.ReadAsync(ct).ConfigureAwait(false))
        {
            any = true;
            if (rd.IsDBNull(0)) missing = true;
            else
            {
                var at = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(rd.GetDateTime(0), DateTimeKind.Utc), Hotel);
                if (backup is null || at < backup) backup = at;
            }

            if (!rd.IsDBNull(1) && !rd.GetBoolean(1)) lastRunFailed = true;
        }

        if (any && missing) backup = null;
        return new NightAuditSignals(rooms.Count, backup, lastRunFailed, rooms);
    }
}

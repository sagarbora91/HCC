using Hcc.Application.Health;
using Hcc.Closing.Tests.Harness;

namespace Hcc.Closing.Tests.Sql;

/// <summary>
/// SF3 lane A3 (smallfix): GET /admin/system-health reports the backup of each database on its own (BackupOk + BackupDatabases). A database whose latest backup
/// failed, or that has no good backup, is not OK even when the other database is fine; the panel's older fields (LastBackup, LastSuccessfulBackupUtc) are unchanged.
/// Same wording as the Close day blocker. Runs on SQL Server through the real store.
/// </summary>
[Trait("Category", "Sql")]
public sealed class Sf3SystemHealthBackupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The documents database's own name on this server (the backup script records it as database_name; the test hotel names it per run).</summary>
    private static async Task<string> DocumentsNameAsync(Hotel h) =>
        (await h.Get<SystemHealthService>().HealthAsync(h.PropertyId, h.Owner, Ct)).Databases?.FirstOrDefault(d => d.Kind != "main")?.Name ?? "HccDocuments";

    [Fact]
    public async Task One_database_with_a_failed_latest_backup_makes_the_check_not_OK_although_the_other_is_OK()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await h.DeleteBackupsAsync(Ct);
        var svc = h.Get<SystemHealthService>();
        var docs = await DocumentsNameAsync(h);
        await h.RecordBackupAsync("Hcc", "Full", true, "2026-10-24 06:00:00", Ct);
        await h.RecordBackupAsync(docs, "Full", true, "2026-10-24 06:05:00", Ct);
        var ok = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.True(ok.BackupOk);
        Assert.Equal(new[] { "Hcc", docs }.Order(StringComparer.OrdinalIgnoreCase), ok.BackupDatabases!.Select(d => d.Database));
        Assert.All(ok.BackupDatabases!, d => Assert.True(d.Ok));

        // the documents database's latest run fails; the main one stays good
        await h.RecordBackupAsync(docs, "Differential", false, "2026-10-24 09:00:00", Ct);
        var bad = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.False(bad.BackupOk);
        Assert.True(bad.BackupDatabases!.Single(d => d.Database == "Hcc").Ok);
        var row = bad.BackupDatabases!.Single(d => d.Database == docs);
        Assert.False(row.Ok);
        Assert.StartsWith("The last backup run failed · last good backup ", row.Detail, StringComparison.Ordinal);
        Assert.NotNull(row.LastSuccessfulUtc);
        Assert.False(row.LastBackup!.Succeeded);
        Assert.NotNull(bad.LastBackup); // the panel's older fields stay
        Assert.NotNull(bad.LastSuccessfulBackupUtc);
    }

    [Fact]
    public async Task A_database_with_only_failed_backups_is_not_OK_and_no_backups_at_all_is_not_OK()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await h.DeleteBackupsAsync(Ct);
        var svc = h.Get<SystemHealthService>();
        var docs = await DocumentsNameAsync(h);
        var none = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.False(none.BackupOk); // nothing recorded at all: not OK (backups not configured)
        Assert.All(none.BackupDatabases ?? [], d => Assert.False(d.Ok));

        await h.RecordBackupAsync("Hcc", "Full", true, "2026-10-24 06:00:00", Ct);
        await h.RecordBackupAsync(docs, "Full", false, "2026-10-24 06:05:00", Ct);
        var v = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.False(v.BackupOk);
        var row = v.BackupDatabases!.Single(d => d.Database == docs);
        Assert.False(row.Ok);
        Assert.Equal("The last backup run failed; no good backup recorded", row.Detail);
        Assert.Null(row.LastSuccessfulUtc);
    }
}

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

    [Fact]
    public async Task One_database_with_a_failed_latest_backup_makes_the_check_not_OK_although_the_other_is_OK()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await h.DeleteBackupsAsync(Ct);
        await h.RecordBackupAsync("Hcc", "Full", true, "2026-10-24 06:00:00", Ct);
        await h.RecordBackupAsync("HccDocuments", "Full", true, "2026-10-24 06:05:00", Ct);
        var svc = h.Get<SystemHealthService>();
        var ok = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.True(ok.BackupOk);
        Assert.Equal(["Hcc", "HccDocuments"], ok.BackupDatabases!.Select(d => d.Database));
        Assert.All(ok.BackupDatabases!, d => Assert.True(d.Ok));

        // the documents database's latest run fails; the main one stays good
        await h.RecordBackupAsync("HccDocuments", "Differential", false, "2026-10-24 09:00:00", Ct);
        var bad = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.False(bad.BackupOk);
        Assert.True(bad.BackupDatabases!.Single(d => d.Database == "Hcc").Ok);
        var docs = bad.BackupDatabases!.Single(d => d.Database == "HccDocuments");
        Assert.False(docs.Ok);
        Assert.StartsWith("The last backup run failed · last good backup ", docs.Detail, StringComparison.Ordinal);
        Assert.NotNull(docs.LastSuccessfulUtc);
        Assert.False(docs.LastBackup!.Succeeded);
        Assert.NotNull(bad.LastBackup); // the panel's older fields stay
        Assert.NotNull(bad.LastSuccessfulBackupUtc);
    }

    [Fact]
    public async Task A_database_with_only_failed_backups_is_not_OK_and_no_backups_at_all_is_not_OK()
    {
        await using var h = await Hotel.CreateAsync(Ct);
        await h.DeleteBackupsAsync(Ct);
        var svc = h.Get<SystemHealthService>();
        var none = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.False(none.BackupOk); // nothing recorded at all: not OK (backups not configured)
        Assert.All(none.BackupDatabases ?? [], d => Assert.False(d.Ok));

        await h.RecordBackupAsync("Hcc", "Full", true, "2026-10-24 06:00:00", Ct);
        await h.RecordBackupAsync("HccDocuments", "Full", false, "2026-10-24 06:05:00", Ct);
        var v = await svc.HealthAsync(h.PropertyId, h.Owner, Ct);
        Assert.False(v.BackupOk);
        var docs = v.BackupDatabases!.Single(d => d.Database == "HccDocuments");
        Assert.False(docs.Ok);
        Assert.Equal("The last backup run failed; no good backup recorded", docs.Detail);
        Assert.Null(docs.LastSuccessfulUtc);
    }
}

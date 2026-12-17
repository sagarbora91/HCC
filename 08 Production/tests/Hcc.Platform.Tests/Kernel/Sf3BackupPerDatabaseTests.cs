using Hcc.Application.Health;

namespace Hcc.Platform.Tests.Kernel;

/// <summary>
/// SF3 lane A3 (smallfix): the System health backup check is judged per database. A database with no successful backup, or whose latest run failed, is not OK
/// even when another database is fine; a database the panel lists but that has no run at all is "No backup recorded". Pure rule, no SQL.
/// </summary>
public sealed class Sf3BackupPerDatabaseTests
{
    private static BackupRunRec Run(bool ok, DateTime utc) => new("Full", ok, utc, utc, "x.bak", 1000, ok ? null : "failed");

    private static readonly DateTime T = new(2026, 10, 24, 6, 0, 0, DateTimeKind.Utc); // 11:30 hotel time

    private static DatabaseBackupRec Good(string db) => new(db, Run(true, T), T);

    [Fact]
    public void A_good_database_is_ok_with_the_close_blockers_words()
    {
        var (ok, detail) = BackupHealthRules.Judge(Good("Hcc"));
        Assert.True(ok);
        Assert.Equal("Backup at 11:30", detail);
    }

    [Fact]
    public void One_database_without_a_good_backup_is_not_OK_even_when_the_other_is_OK()
    {
        var docs = new DatabaseBackupRec("HccDocuments", Run(false, T.AddHours(1)), null); // only ever failed
        var (ok, detail) = BackupHealthRules.Judge(docs);
        Assert.False(ok);
        Assert.Equal("The last backup run failed; no good backup recorded", detail);
        Assert.False(BackupHealthRules.AllOk([Good("Hcc"), docs]));
        Assert.True(BackupHealthRules.AllOk([Good("Hcc"), Good("HccDocuments")]));
    }

    [Fact]
    public void A_failed_latest_run_after_a_good_one_is_not_OK_and_a_newer_good_run_clears_it()
    {
        var failedAfterGood = new DatabaseBackupRec("Hcc", Run(false, T.AddHours(3)), T);
        var (ok, detail) = BackupHealthRules.Judge(failedAfterGood);
        Assert.False(ok);
        Assert.Equal("The last backup run failed · last good backup 2026-10-24 11:30", detail);
        Assert.True(BackupHealthRules.Judge(new DatabaseBackupRec("Hcc", Run(true, T.AddHours(4)), T.AddHours(4))).Ok);
    }

    [Fact]
    public void A_listed_database_with_no_backup_run_at_all_is_not_OK_and_is_added_to_the_list()
    {
        var all = BackupHealthRules.WithExpected([Good("Hcc")], ["Hcc", "HccDocuments"]);
        Assert.Equal(["Hcc", "HccDocuments"], all.Select(d => d.Database));
        var docs = all.Single(d => d.Database == "HccDocuments");
        Assert.Null(docs.LastBackup);
        var (ok, detail) = BackupHealthRules.Judge(docs);
        Assert.False(ok);
        Assert.Equal("No backup recorded", detail);
        Assert.False(BackupHealthRules.AllOk(all));
        Assert.True(BackupHealthRules.AllOk(BackupHealthRules.WithExpected([Good("Hcc")], ["Hcc"])), "a single database that is fine stays fine");
    }
}

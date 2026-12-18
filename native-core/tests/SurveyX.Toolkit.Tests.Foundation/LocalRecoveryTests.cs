using Microsoft.Data.Sqlite;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class LocalRecoveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "surveyx-recovery-" + Guid.NewGuid().ToString("N"));
    private string Original => Path.Combine(_root, "toolkit-preview.sqlite3");
    private string Pointer => Path.Combine(_root, "active-storage.txt");

    private static T Ok<T>(LocalResult<T> result) => Assert.IsType<LocalResult<T>.Success>(result).Value;
    private static void Error<T>(LocalFailure reason, LocalResult<T> result) =>
        Assert.Equal(reason, Assert.IsType<LocalResult<T>.Failure>(result).Code);

    private LocalToolkitDatabase Database()
    {
        var db = new LocalToolkitDatabase(_root);
        Ok(db.Initialize());
        return db;
    }
    private string Backup(LocalToolkitDatabase db, string? root = null) =>
        Path.Combine(root ?? _root, "Backups", Ok(db.CreateBackup()).FileName);
    private static void Execute(string file, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void RestoreUsesSeparateGenerationAndRebuildsValidatedRecords()
    {
        var db = Database();
        var job = Ok(db.CreateJob(Guid.NewGuid(), DurableJobKind.Calculation));
        Ok(db.UpdateJob(job.Id, job.Revision, DurableJobState.Running, 30));
        var draft = Ok(LegacyPreferenceReader.Parse("""{"flutter.toolkit.settings":"{\"theme\":\"dark\"}"}"""u8.ToArray()));
        Ok(db.ApplyImport(draft, 0));
        string file = Backup(db);
        byte[] backupBytes = File.ReadAllBytes(file);
        Ok(db.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Light }, 1));
        byte[] original = File.ReadAllBytes(Original);
        var recovery = new LocalBackupRecovery(_root);
        var reviewed = Ok(recovery.ReviewBackup(file));
        Assert.Equal(ThemePreference.Dark, reviewed.Theme);
        Assert.Equal(1, reviewed.JobCount);
        Assert.Equal(1, reviewed.UnfinishedJobCount);
        Assert.True(reviewed.HasImportReceipt);
        Assert.Equal(_root, Ok(recovery.ResolveActiveDirectory()));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_root, "Recovery")));
        Ok(recovery.ScheduleRestore(file, reviewed));
        string restored = Ok(new LocalBackupRecovery(_root).ResolveActiveDirectory());
        Assert.NotEqual(_root, restored);
        Assert.Equal(original, File.ReadAllBytes(Original));
        Assert.Equal(backupBytes, File.ReadAllBytes(file));
        var recovered = new LocalToolkitDatabase(restored);
        Assert.Equal(ThemePreference.Dark, Ok(recovered.ReadPreferences()).Preferences.Theme);
        Assert.Equal(1, Ok(recovered.MarkInterruptedJobs()));
        Assert.Equal(30, Ok(recovered.ReadJob(job.Id)).Progress);
        Assert.Equal(DurableJobState.Interrupted, Ok(recovered.ReadJob(job.Id)).State);
        Assert.Equal(ThemePreference.System, Ok(recovered.RollbackImport(1)).Preferences.Theme);
        Assert.Equal(ThemePreference.Light, Ok(db.ReadPreferences()).Preferences.Theme);
    }

    [Fact]
    public void ChangedBackupCannotBeActivatedAfterReview()
    {
        var db = Database();
        string first = Backup(db);
        var recover = new LocalBackupRecovery(_root);
        var reviewed = Ok(recover.ReviewBackup(first));
        Ok(db.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Dark }, 0));
        File.Copy(Backup(db), first, overwrite: true); // synthetic fixture modification
        Error(LocalFailure.Conflict, recover.ScheduleRestore(first, reviewed));
        Assert.False(File.Exists(Pointer));
        Assert.Equal(_root, Ok(recover.ResolveActiveDirectory()));
        Assert.Equal(ThemePreference.Dark, Ok(db.ReadPreferences()).Preferences.Theme);
    }

    [Fact]
    public void RejectsExtraSchemaAndInvalidJobMetadata()
    {
        var db = Database();
        var job = Ok(db.CreateJob(Guid.NewGuid(), DurableJobKind.Calculation));
        string suspicious = Backup(db);
        Execute(suspicious, "CREATE TRIGGER unexpected AFTER UPDATE ON local_preferences BEGIN SELECT 1; END;");
        var recovery = new LocalBackupRecovery(_root);
        Error(LocalFailure.UnsupportedSchema, recovery.ReviewBackup(suspicious));
        string invalid = Backup(db);
        Execute(invalid, "UPDATE durable_job SET state=2,progress=50;");
        Error(LocalFailure.Corrupt, recovery.ReviewBackup(invalid));
        Assert.False(File.Exists(Pointer));
        Assert.Equal(DurableJobState.Queued, Ok(db.ReadJob(job.Id)).State);
    }

    [Fact]
    public void RecoveryCanReplaceSelectionButPreservesEachGenerationAndCorruptOriginal()
    {
        var db = Database();
        Ok(db.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Dark }, 0));
        string backup = Backup(db);
        byte[] invalid = "synthetic corrupt original"u8.ToArray();
        File.WriteAllBytes(Original, invalid);
        var recovery = new LocalBackupRecovery(_root);
        var reviewed = Ok(recovery.ReviewBackup(backup));
        Ok(recovery.ScheduleRestore(backup, reviewed));
        string first = Ok(recovery.ResolveActiveDirectory());
        string marker = File.ReadAllText(Pointer);
        var restored = new LocalToolkitDatabase(first);
        Ok(restored.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Light }, 1));
        string backup2 = Backup(restored, first);
        Ok(recovery.ScheduleRestore(backup2, Ok(recovery.ReviewBackup(backup2))));
        string second = Ok(recovery.ResolveActiveDirectory());
        Assert.NotEqual(first, second);
        Assert.Equal(marker, File.ReadAllText(Path.Combine(second, "previous-selection.txt")));
        Assert.Equal(invalid, File.ReadAllBytes(Original));
        Assert.Equal(ThemePreference.Light, Ok(restored.ReadPreferences()).Preferences.Theme);
        Assert.Equal(ThemePreference.Light, Ok(new LocalToolkitDatabase(second).ReadPreferences()).Preferences.Theme);
        File.WriteAllText(Pointer, "../traversal");
        Error(LocalFailure.Corrupt, recovery.ResolveActiveDirectory());
        Assert.Equal(invalid, File.ReadAllBytes(Original));
    }

    [Fact]
    public void RejectsForeignSourceAndSidecarsWithoutChangingActiveSelection()
    {
        var db = Database();
        string backup = Backup(db);
        var recovery = new LocalBackupRecovery(_root);
        Error(LocalFailure.InvalidInput, recovery.ReviewBackup(Original));
        File.WriteAllText(backup + "-wal", "fixture");
        Error(LocalFailure.Conflict, recovery.ReviewBackup(backup));
        Assert.False(File.Exists(Pointer));
        File.Delete(backup + "-wal");
        File.WriteAllBytes(backup, new byte[512]);
        Error(LocalFailure.Corrupt, recovery.ReviewBackup(backup));
        Assert.Equal(_root, Ok(recovery.ResolveActiveDirectory()));
    }

    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance() => _ticks += TimeSpan.TicksPerSecond;
    }

    [Fact]
    public void ProgressCheckpointsThrottleAndRemainMonotonic()
    {
        var db = Database();
        var queued = Ok(db.CreateJob(Guid.NewGuid(), DurableJobKind.Calculation));
        var running = Ok(db.UpdateJob(queued.Id, 0, DurableJobState.Running, 0));
        var clock = new Clock();
        var checkpoint = new DurableJobCheckpoint(db, running, clock);
        Assert.Equal(0, Ok(checkpoint.Report(30)).Progress);
        clock.Advance();
        Assert.Equal(30, Ok(checkpoint.Report(25)).Progress);
        Assert.Equal(30, Ok(checkpoint.Report(70)).Progress);
        clock.Advance();
        Assert.Equal(70, Ok(checkpoint.Report(70)).Progress);
        Assert.Equal(70, Ok(db.ReadJob(queued.Id)).Progress);
        Assert.Equal(100, Ok(checkpoint.Finish(DurableJobState.Completed)).Progress);
        Error(LocalFailure.InvalidInput, checkpoint.Report(100));
    }

    [Fact]
    public void InterruptedCheckpointPersistsWithoutAutomaticResume()
    {
        var db = Database();
        var queued = Ok(db.CreateJob(Guid.NewGuid(), DurableJobKind.Calculation));
        var running = Ok(db.UpdateJob(queued.Id, 0, DurableJobState.Running, 0));
        var clock = new Clock();
        var checkpoint = new DurableJobCheckpoint(db, running, clock);
        clock.Advance();
        Ok(checkpoint.Report(45));
        var reopened = new LocalToolkitDatabase(_root);
        Assert.Equal(1, Ok(reopened.MarkInterruptedJobs()));
        var job = Ok(reopened.ReadJob(queued.Id));
        Assert.Equal(45, job.Progress);
        Assert.Equal(DurableJobState.Interrupted, job.State);
        clock.Advance();
        Error(LocalFailure.Conflict, checkpoint.Report(60));
        Error(LocalFailure.Conflict, checkpoint.Finish(DurableJobState.Completed));
    }

    [Fact]
    public void FailedIntermediateCheckpointCannotPublishCompletion()
    {
        var db = Database();
        var queued = Ok(db.CreateJob(Guid.NewGuid(), DurableJobKind.Calculation));
        var running = Ok(db.UpdateJob(queued.Id, 0, DurableJobState.Running, 0));
        var clock = new Clock();
        var checkpoint = new DurableJobCheckpoint(db, running, clock);
        Execute(Original, "CREATE TRIGGER reject_fixture BEFORE UPDATE ON durable_job BEGIN SELECT RAISE(ABORT,'fixture'); END;");
        clock.Advance();
        Error(LocalFailure.Conflict, checkpoint.Report(50));
        Execute(Original, "DROP TRIGGER reject_fixture;");
        var terminal = Ok(checkpoint.Finish(DurableJobState.Completed));
        Assert.Equal(DurableJobState.Failed, terminal.State);
        Assert.Equal(50, terminal.Progress);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive:true);
    }
}

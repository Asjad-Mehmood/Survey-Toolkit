using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Xunit;

namespace SurveyX.Toolkit.Tests.Foundation;

public sealed class LocalStorageTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "surveyx-local-fixture-" + Guid.NewGuid().ToString("N"));
    private string Root => Path.Combine(_temp, "native");
    private string DbFile => Path.Combine(Root, "toolkit-preview.sqlite3");

    private static T Ok<T>(LocalResult<T> result) => Assert.IsType<LocalResult<T>.Success>(result).Value;
    private static void Error<T>(LocalFailure expected, LocalResult<T> result) =>
        Assert.Equal(expected, Assert.IsType<LocalResult<T>.Failure>(result).Code);

    private LocalToolkitDatabase Database()
    {
        var db = new LocalToolkitDatabase(Root);
        Assert.Equal(1, Ok(db.Initialize()));
        return db;
    }

    private static byte[] LegacyFixture(string secret = "private-fixture-token") =>
        JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["flutter.toolkit.settings"] = """{"theme":"dark"}""",
            ["flutter.toolkit.sidebar-pinned"] = "no",
            ["flutter.toolkit.workspace-last"] = "traverse",
            ["flutter.toolkit.updates"] = """{"modes":{"slope":"ask","roadpro":"automatic","unknown":"automatic"}}""",
            ["flutter.toolkit.folder-manager-folder"] = @"C:\Survey Projects\Folder Manager",
            ["flutter.toolkit.device"] = "pc-fixture-123456",
            ["flutter.toolkit.account"] = JsonSerializer.Serialize(new { token = secret, user = "fixture@example.invalid", tester = true }),
            ["flutter.toolkit.feed"] = "untrusted cache",
            ["flutter.toolkit.activity"] = "private activity"
        });

    [Fact]
    public void DryRunImportsAuditedFieldsAndSkipsCredentialCacheAndPrivateReferencesByDefault()
    {
        var draft = Ok(LegacyPreferenceReader.Parse(LegacyFixture()));
        Assert.Equal(ThemePreference.Dark, draft.Theme);
        Assert.True(draft.CompactNavigation);
        Assert.Equal("tools/traverse", draft.LastWorkspace);
        Assert.Equal(LocalUpdateMode.Ask, draft.UpdateModes["slope"]);
        Assert.Equal(LocalUpdateMode.Automatic, draft.UpdateModes["roadpro"]);
        Assert.Equal(2, draft.UpdateModes.Count);
        Assert.Null(draft.FolderReference);
        Assert.Null(draft.LegacyDeviceId);
        Assert.Equal(1, draft.RejectedFields);
        Assert.Equal(5, draft.SkippedFields);
        Assert.DoesNotContain("private-fixture-token", JsonSerializer.Serialize(draft));
    }

    [Fact]
    public void SensitiveReferencesRequireOptInAndNeverGrantFileAccess()
    {
        var draft = Ok(LegacyPreferenceReader.Parse(LegacyFixture(), includeFolder: true, includeDevice: true));
        Assert.Equal(@"C:\Survey Projects\Folder Manager", draft.FolderReference);
        Assert.Equal("pc-fixture-123456", draft.LegacyDeviceId);
        Assert.DoesNotContain("pc-fixture", draft.ToString());
        var invalid = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
        {
            ["flutter.toolkit.device"] = "invalid device!",
            ["flutter.toolkit.folder-manager-folder"] = @"C:\Windows\..\other",
            ["flutter.toolkit.workspace-last"] = "https://example.invalid"
        });
        var bad = Ok(LegacyPreferenceReader.Parse(invalid, true, true));
        Assert.Null(bad.FolderReference);
        Assert.Null(bad.LegacyDeviceId);
        Assert.Null(bad.LastWorkspace);
        Assert.Equal(3, bad.RejectedFields);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("not-json")]
    [InlineData("""{"flutter.toolkit.settings":"{}","flutter.toolkit.settings":"{}"}""")]
    public void MalformedAndDuplicateOuterKeysRejected(string input) =>
        Error(LocalFailure.Corrupt, LegacyPreferenceReader.Parse(Encoding.UTF8.GetBytes(input)));

    [Fact]
    public void LegacySourceIsNeverModifiedAndIsSizeBounded()
    {
        Directory.CreateDirectory(_temp);
        string file = Path.Combine(_temp, "shared_preferences.json");
        byte[] bytes = LegacyFixture();
        File.WriteAllBytes(file, bytes);
        var draft = Ok(LegacyPreferenceReader.ReadFile(file));
        Assert.Equal(ThemePreference.Dark, draft.Theme);
        Assert.Equal(bytes, File.ReadAllBytes(file));
        Error(LocalFailure.InvalidInput, LegacyPreferenceReader.ReadFile(Path.Combine(_temp, "wrong.json")));
        File.Delete(file);
        Error(LocalFailure.Missing, LegacyPreferenceReader.ReadFile(file));
        Error(LocalFailure.InvalidInput, LegacyPreferenceReader.Parse(new byte[LegacyPreferenceReader.MaxBytes + 1]));
    }

    [Fact]
    public void SQLiteSettingsSurviveReopenAndRejectStaleWrites()
    {
        var db = Database();
        var initial = Ok(db.ReadPreferences());
        Assert.Equal(0, initial.Revision);
        Assert.Equal(ThemePreference.System, initial.Preferences.Theme);
        var next = Ok(db.WritePreferences(initial.Preferences with { Theme = ThemePreference.Dark }, initial.Revision));
        Assert.Equal(1, next.Revision);
        var reopened = new LocalToolkitDatabase(Root);
        Assert.Equal(1, Ok(reopened.Initialize()));
        Assert.Equal(ThemePreference.Dark, Ok(reopened.ReadPreferences()).Preferences.Theme);
        Error(LocalFailure.Conflict, reopened.WritePreferences(initial.Preferences, 0));
        Error(LocalFailure.InvalidInput, reopened.WritePreferences(initial.Preferences with { LastWorkspace = "file:///bad" }, 1));
        Assert.Equal(1, Ok(reopened.ReadPreferences()).Revision);
    }

    [Fact]
    public void ImportIsIdempotentAcrossRestartAndSecretChangesAndCanRollback()
    {
        var db = Database();
        var saved = Ok(db.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Light }, 0));
        var draft = Ok(LegacyPreferenceReader.Parse(LegacyFixture()));
        var first = Ok(db.ApplyImport(draft, saved.Revision));
        Assert.Equal(ImportDisposition.Applied, first.Disposition);
        Assert.Equal(2, first.Revision);
        Assert.Equal(ThemePreference.Dark, Ok(db.ReadPreferences()).Preferences.Theme);
        var reopened = new LocalToolkitDatabase(Root);
        var repeated = Ok(reopened.ApplyImport(Ok(LegacyPreferenceReader.Parse(LegacyFixture("changed-secret"))), 0));
        Assert.Equal(ImportDisposition.AlreadyApplied, repeated.Disposition);
        Assert.Equal(2, repeated.Revision);
        Assert.Equal(2, Ok(reopened.ReadPreferences()).Revision);
        var restored = Ok(reopened.RollbackImport(2));
        Assert.Equal(ThemePreference.Light, restored.Preferences.Theme);
        Assert.Equal(3, restored.Revision);
        Assert.Empty(restored.Preferences.UpdateModes);
        // No raw credential or cached account identity must appear in SQLite.
        byte[] sqlite = File.ReadAllBytes(DbFile);
        Assert.Equal(-1, sqlite.AsSpan().IndexOf(Encoding.UTF8.GetBytes("private-fixture-token")));
        Assert.Equal(-1, sqlite.AsSpan().IndexOf(Encoding.UTF8.GetBytes("fixture@example.invalid")));
    }

    [Fact]
    public void RollbackNeverOverwritesNativeEditsAndDifferentImportRequiresReview()
    {
        var db = Database();
        var draft = Ok(LegacyPreferenceReader.Parse(LegacyFixture()));
        Ok(db.ApplyImport(draft, 0));
        Error(LocalFailure.Conflict, db.ApplyImport(draft with { Theme = ThemePreference.Light }, 1));
        var after = Ok(db.ReadPreferences());
        Ok(db.WritePreferences(after.Preferences with { Theme = ThemePreference.System }, after.Revision));
        Error(LocalFailure.Conflict, db.RollbackImport(1));
        Assert.Equal(ThemePreference.System, Ok(db.ReadPreferences()).Preferences.Theme);
    }

    [Fact]
    public void ImportTransactionRollsBackWhenReceiptCannotBeWritten()
    {
        var db = Database();
        using (var connection = Raw(DbFile))
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TRIGGER fixture_abort BEFORE INSERT ON import_receipt
                BEGIN SELECT RAISE(ABORT,'fixture interruption'); END;
                """;
            cmd.ExecuteNonQuery();
        }
        var draft = Ok(LegacyPreferenceReader.Parse(LegacyFixture()));
        Error(LocalFailure.Conflict, db.ApplyImport(draft, 0));
        var state = Ok(db.ReadPreferences());
        Assert.Equal(ThemePreference.System, state.Preferences.Theme);
        Assert.Equal(0, state.Revision);
    }

    [Fact]
    public void ConsistentBackupCanBeOpenedSeparatelyWithoutChangingSource()
    {
        var db = Database();
        Ok(db.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Dark }, 0));
        var backup = Ok(db.CreateBackup());
        Assert.True(backup.Bytes > 0);
        Assert.StartsWith("toolkit-backup-", backup.FileName);
        Ok(db.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Light }, 1));
        string recovered = Path.Combine(_temp, "recovered");
        Directory.CreateDirectory(recovered);
        File.Copy(Path.Combine(Root, "Backups", backup.FileName), Path.Combine(recovered, "toolkit-preview.sqlite3"));
        var copy = new LocalToolkitDatabase(recovered);
        Assert.Equal(ThemePreference.Dark, Ok(copy.ReadPreferences()).Preferences.Theme);
        Assert.Equal(ThemePreference.Light, Ok(db.ReadPreferences()).Preferences.Theme);
    }

    [Fact]
    public void CorruptOrUnrelatedDatabaseIsNotReplaced()
    {
        Directory.CreateDirectory(Root);
        byte[] original = Encoding.UTF8.GetBytes("not a SQLite database");
        File.WriteAllBytes(DbFile, original);
        Assert.IsType<LocalResult<int>.Failure>(new LocalToolkitDatabase(Root).Initialize());
        Assert.Equal(original, File.ReadAllBytes(DbFile));
        File.Delete(DbFile);
        using (var connection = Raw(DbFile))
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE unrelated(data TEXT);";
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(DbFile);
        Error(LocalFailure.UnsupportedSchema, new LocalToolkitDatabase(Root).Initialize());
        Assert.Equal(before, File.ReadAllBytes(DbFile));
    }

    [Fact]
    public void DurableJobStateEnforcesRevisionAndNeverReplaysInterruptedJobs()
    {
        var db = Database();
        var one = Guid.NewGuid();
        var two = Guid.NewGuid();
        var finished = Guid.NewGuid();
        Ok(db.CreateJob(one, DurableJobKind.Calculation));
        Ok(db.CreateJob(two, DurableJobKind.DataImport));
        Ok(db.CreateJob(finished, DurableJobKind.Calculation));
        Error(LocalFailure.Conflict, db.CreateJob(one, DurableJobKind.Calculation));
        var running = Ok(db.UpdateJob(one, 0, DurableJobState.Running, 25));
        Assert.Equal(1, running.Revision);
        Error(LocalFailure.Conflict, db.UpdateJob(one, 0, DurableJobState.Running, 50));
        Error(LocalFailure.InvalidInput, db.UpdateJob(one, 1, DurableJobState.Running, 15));
        Ok(db.UpdateJob(finished, 0, DurableJobState.Running, 0));
        Error(LocalFailure.InvalidInput, db.UpdateJob(finished, 1, DurableJobState.Completed, 50));
        Ok(db.UpdateJob(finished, 1, DurableJobState.Completed, 100));
        var reopened = new LocalToolkitDatabase(Root);
        Assert.Equal(2, Ok(reopened.MarkInterruptedJobs()));
        Assert.Equal(DurableJobState.Interrupted, Ok(reopened.ReadJob(one)).State);
        Assert.Equal(DurableJobState.Interrupted, Ok(reopened.ReadJob(two)).State);
        Assert.Equal(DurableJobState.Completed, Ok(reopened.ReadJob(finished)).State);
        Assert.Equal(0, Ok(reopened.MarkInterruptedJobs()));
        Error(LocalFailure.InvalidInput, reopened.UpdateJob(one, 2, DurableJobState.Running, 25));
    }

    [Fact]
    public void RecentJobHistoryIsBoundedAndReflectsRestartRecovery()
    {
        var db = Database();
        var one = Guid.NewGuid();
        var two = Guid.NewGuid();
        Ok(db.CreateJob(one, DurableJobKind.Calculation));
        Ok(db.CreateJob(two, DurableJobKind.Calculation));
        Ok(db.UpdateJob(one, 0, DurableJobState.Running, 75));
        Error(LocalFailure.InvalidInput, db.ReadRecentJobs(0));
        Error(LocalFailure.InvalidInput, db.ReadRecentJobs(51));
        Assert.Single(Ok(db.ReadRecentJobs(1)));
        var reopened = new LocalToolkitDatabase(Root);
        Ok(reopened.MarkInterruptedJobs());
        var history = Ok(reopened.ReadRecentJobs());
        Assert.Equal(2, history.Length);
        Assert.All(history, job => Assert.Equal(DurableJobState.Interrupted, job.State));
        Assert.Equal(75, history.Single(job => job.Id == one).Progress);
    }

    private static SqliteConnection Raw(string path)
    {
        var result = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        result.Open();
        return result;
    }

    public void Dispose()
    {
        if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true);
    }
}

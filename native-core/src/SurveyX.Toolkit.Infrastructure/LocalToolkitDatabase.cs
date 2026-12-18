using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Versioned preview-only SQLite database for settings and non-secret durable job metadata.
/// Explicit initialization and backup; corruption is reported, never silently replaced.
/// Call from a worker thread; the Windows host supplies a separate preview-owned directory.</summary>
public sealed partial class LocalToolkitDatabase
{
    public const int SchemaVersion = 1;
    private const int ApplicationId = 0x53584B54;
    private const long MaxDatabaseBytes = 64 * 1024 * 1024;
    private readonly string _root, _file;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();

    public LocalToolkitDatabase(string root, TimeProvider? clock = null)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("A fully qualified preview data directory is required.", nameof(root));
        _root = Path.GetFullPath(root);
        _file = Path.Combine(_root, "toolkit-preview.sqlite3");
        _clock = clock ?? TimeProvider.System;
    }

    public LocalResult<int> Initialize()
    {
        lock (_gate)
        {
            try
            {
                RequireSafePaths();
                if (File.Exists(_file))
                {
                    using var existing = Connect();
                    return Ok(SchemaVersion);
                }
                Directory.CreateDirectory(_root);
                RequireSafePaths();
                // The new database is created exclusively. An interrupted initialization leaves
                // evidence rather than adopting or replacing an existing foreign/corrupt database.
                using (var exclusive = new FileStream(_file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    exclusive.Flush(flushToDisk: true);
                using var connection = Open(_file, SqliteOpenMode.ReadWrite);
                using var tx = connection.BeginTransaction();
                Exec(connection, tx, $"""
                    PRAGMA application_id={ApplicationId};
                    CREATE TABLE local_preferences (
                        id INTEGER PRIMARY KEY CHECK(id=1),
                        data TEXT NOT NULL CHECK(length(data)<=32768),
                        revision INTEGER NOT NULL CHECK(revision>=0)
                    );
                    CREATE TABLE import_receipt (
                        id INTEGER PRIMARY KEY CHECK(id=1),
                        fingerprint TEXT NOT NULL CHECK(length(fingerprint)=64),
                        prior_data TEXT NOT NULL CHECK(length(prior_data)<=32768),
                        applied_revision INTEGER NOT NULL CHECK(applied_revision>=1)
                    );
                    CREATE TABLE durable_job (
                        id TEXT PRIMARY KEY CHECK(length(id)=36),
                        kind INTEGER NOT NULL CHECK(kind BETWEEN 0 AND 1),
                        state INTEGER NOT NULL CHECK(state BETWEEN 0 AND 5),
                        progress INTEGER NOT NULL CHECK(progress BETWEEN 0 AND 100),
                        revision INTEGER NOT NULL CHECK(revision>=0),
                        created_ms INTEGER NOT NULL,
                        updated_ms INTEGER NOT NULL
                    );
                    PRAGMA user_version={SchemaVersion};
                    """);
                Exec(connection, tx, "INSERT INTO local_preferences(id,data,revision) VALUES(1,$data,0)",
                    ("$data", JsonSerializer.Serialize(LocalPreferences.Default)));
                tx.Commit();
                Verify(connection);
                return Ok(SchemaVersion);
            }
            catch (Exception e) when (StorageError(e)) { return Fail<int>(Map(e)); }
        }
    }

    public LocalResult<LocalPreferencesVersion> ReadPreferences() => WithConnection(c => ReadPreferences(c, null));

    public LocalResult<LocalPreferencesVersion> WritePreferences(LocalPreferences preferences, long expectedRevision)
    {
        if (!LocalPreferenceRules.Valid(preferences) || expectedRevision < 0)
            return Fail<LocalPreferencesVersion>(LocalFailure.InvalidInput);
        return WithConnection(c =>
        {
            using var tx = c.BeginTransaction();
            var next = Write(c, tx, preferences, expectedRevision);
            tx.Commit();
            return next;
        });
    }

    /// <summary>Transactional, idempotent import. Only validated fields reach SQLite.
    /// Prior native preferences are captured in the same transaction as the receipt and changes.
    /// Caller obtains/accepts the dry run before applying it.</summary>
    public LocalResult<ImportReceipt> ApplyImport(LegacyImportDraft draft, long expectedRevision)
    {
        if (!LocalPreferenceRules.Valid(draft) || expectedRevision < 0 ||
            (draft.Theme is null && draft.CompactNavigation is null && draft.LastWorkspace is null &&
             draft.UpdateModes.Count == 0 && draft.FolderReference is null && draft.LegacyDeviceId is null))
            return Fail<ImportReceipt>(LocalFailure.InvalidInput);

        return WithConnection(c =>
        {
            using var tx = c.BeginTransaction();
            var current = ReadPreferences(c, tx);
            string fingerprint = Fingerprint(draft);
            var existing = Scalar(c, tx, "SELECT fingerprint FROM import_receipt WHERE id=1") as string;
            if (existing is not null)
            {
                if (existing != fingerprint) throw new StoreFault(LocalFailure.Conflict);
                return new ImportReceipt(ImportDisposition.AlreadyApplied, current.Revision);
            }
            if (current.Revision != expectedRevision) throw new StoreFault(LocalFailure.Conflict);
            var old = current.Preferences;
            var imported = old with
            {
                Theme = draft.Theme ?? old.Theme,
                CompactNavigation = draft.CompactNavigation ?? old.CompactNavigation,
                LastWorkspace = draft.LastWorkspace ?? old.LastWorkspace,
                UpdateModes = old.UpdateModes.SetItems(draft.UpdateModes),
                FolderReference = draft.FolderReference ?? old.FolderReference,
                LegacyDeviceId = draft.LegacyDeviceId ?? old.LegacyDeviceId
            };
            var next = Write(c, tx, imported, expectedRevision);
            Exec(c, tx, "INSERT INTO import_receipt(id,fingerprint,prior_data,applied_revision) VALUES(1,$fingerprint,$prior,$rev)",
                ("$fingerprint", fingerprint), ("$prior", JsonSerializer.Serialize(old)), ("$rev", next.Revision));
            tx.Commit();
            return new ImportReceipt(ImportDisposition.Applied, next.Revision);
        });
    }

    /// <summary>Explicit rollback only if no native preference edit occurred after import.
    /// A later user edit is never silently overwritten. Original Flutter source is not touched.</summary>
    public LocalResult<LocalPreferencesVersion> RollbackImport(long expectedRevision)
    {
        if (expectedRevision < 0) return Fail<LocalPreferencesVersion>(LocalFailure.InvalidInput);
        return WithConnection(c =>
        {
            using var tx = c.BeginTransaction();
            var current = ReadPreferences(c, tx);
            string prior;
            long applied;
            using (var cmd = Command(c, tx, "SELECT prior_data,applied_revision FROM import_receipt WHERE id=1"))
            using (var reader = cmd.ExecuteReader())
            {
                if (!reader.Read()) throw new StoreFault(LocalFailure.Missing);
                prior = reader.GetString(0);
                applied = reader.GetInt64(1);
            }
            if (applied != expectedRevision || current.Revision != expectedRevision)
                throw new StoreFault(LocalFailure.Conflict);
            var next = Write(c, tx, DecodePreferences(prior), expectedRevision);
            Exec(c, tx, "DELETE FROM import_receipt WHERE id=1");
            tx.Commit();
            return next;
        });
    }

    /// <summary>Consistent SQLite backup through the provider, not a raw copy of an open DB.
    /// A unique verified copy is published atomically; no backup or existing data is overwritten.</summary>
    public LocalResult<LocalBackupReceipt> CreateBackup()
    {
        lock (_gate)
        {
            string? temporary = null;
            try
            {
                using var source = Connect();
                string backups = Path.Combine(_root, "Backups");
                if (!LocalPreferenceRules.SafePath(backups)) return Fail<LocalBackupReceipt>(LocalFailure.Unavailable);
                Directory.CreateDirectory(backups);
                if (!LocalPreferenceRules.SafePath(backups)) return Fail<LocalBackupReceipt>(LocalFailure.Unavailable);
                if (Directory.EnumerateFiles(backups, "toolkit-backup-*.sqlite3").Take(10).Count() >= 10)
                    return Fail<LocalBackupReceipt>(LocalFailure.LimitReached);
                string id = Guid.NewGuid().ToString("N");
                string name = "toolkit-backup-" + id + ".sqlite3";
                temporary = Path.Combine(backups, "." + id + ".tmp");
                using (var exclusive = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    exclusive.Flush(flushToDisk: true);
                using (var destination = Open(temporary, SqliteOpenMode.ReadWrite))
                {
                    source.BackupDatabase(destination);
                    Verify(destination);
                }
                long bytes = new FileInfo(temporary).Length;
                if (bytes is <= 0 or > MaxDatabaseBytes) return Fail<LocalBackupReceipt>(LocalFailure.LimitReached);
                if (!LocalPreferenceRules.SafePath(backups) || !LocalPreferenceRules.SafePath(temporary))
                    return Fail<LocalBackupReceipt>(LocalFailure.Unavailable);
                File.Move(temporary, Path.Combine(backups, name), overwrite: false);
                temporary = null;
                return Ok(new LocalBackupReceipt(name, bytes));
            }
            catch (Exception e) when (StorageError(e)) { return Fail<LocalBackupReceipt>(Map(e)); }
            finally
            {
                if (temporary is not null)
                    try { if (LocalPreferenceRules.SafePath(temporary)) File.Delete(temporary); }
                    catch (Exception e) when (StorageError(e)) { }
            }
        }
    }

    public LocalResult<DurableJob> CreateJob(Guid id, DurableJobKind kind)
    {
        if (id == Guid.Empty || !Enum.IsDefined(kind)) return Fail<DurableJob>(LocalFailure.InvalidInput);
        return WithConnection(c =>
        {
            using var tx = c.BeginTransaction();
            if (Convert.ToInt64(Scalar(c, tx, "SELECT COUNT(*) FROM durable_job")) >= 10000)
                throw new StoreFault(LocalFailure.LimitReached);
            long now = _clock.GetUtcNow().ToUnixTimeMilliseconds();
            Exec(c, tx, "INSERT INTO durable_job VALUES($id,$kind,0,0,0,$time,$time)",
                ("$id", id.ToString("D")), ("$kind", (int)kind), ("$time", now));
            tx.Commit();
            return new DurableJob(id, kind, DurableJobState.Queued, 0, 0, now, now);
        });
    }

    public LocalResult<DurableJob> ReadJob(Guid id) => WithConnection(c => ReadJob(c, null, id));

    /// <summary>Bounded history containing no job payloads, paths or survey data.</summary>
    public LocalResult<ImmutableArray<DurableJob>> ReadRecentJobs(int limit = 20)
    {
        if (limit is < 1 or > 50) return Fail<ImmutableArray<DurableJob>>(LocalFailure.InvalidInput);
        return WithConnection(c =>
        {
            var jobs = ImmutableArray.CreateBuilder<DurableJob>();
            using var cmd = Command(c, null,
                "SELECT id,kind,state,progress,revision,created_ms,updated_ms FROM durable_job ORDER BY updated_ms DESC, id DESC LIMIT $limit",
                ("$limit", limit));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!Guid.TryParseExact(reader.GetString(0), "D", out var id) || id == Guid.Empty)
                    throw new StoreFault(LocalFailure.Corrupt);
                jobs.Add(new(id, (DurableJobKind)reader.GetInt32(1), (DurableJobState)reader.GetInt32(2),
                    reader.GetInt32(3), reader.GetInt64(4), reader.GetInt64(5), reader.GetInt64(6)));
            }
            return jobs.ToImmutable();
        });
    }

    public LocalResult<DurableJob> UpdateJob(Guid id, long expectedRevision, DurableJobState next, int progress)
    {
        if (id == Guid.Empty || expectedRevision < 0 || !Enum.IsDefined(next) || progress is < 0 or > 100)
            return Fail<DurableJob>(LocalFailure.InvalidInput);
        return WithConnection(c =>
        {
            using var tx = c.BeginTransaction();
            var current = ReadJob(c, tx, id);
            if (current.Revision != expectedRevision) throw new StoreFault(LocalFailure.Conflict);
            bool allowed = current.State switch
            {
                DurableJobState.Queued => next is DurableJobState.Running or DurableJobState.Cancelled,
                DurableJobState.Running => next is DurableJobState.Running or DurableJobState.Completed or DurableJobState.Failed or DurableJobState.Cancelled,
                _ => false
            };
            if (!allowed || progress < current.Progress || (next == DurableJobState.Completed && progress != 100))
                throw new StoreFault(LocalFailure.InvalidInput);
            long time = Math.Max(_clock.GetUtcNow().ToUnixTimeMilliseconds(), current.UpdatedUnixMs);
            long revision = checked(expectedRevision + 1);
            if (Exec(c, tx, "UPDATE durable_job SET state=$state,progress=$progress,revision=$next,updated_ms=$time WHERE id=$id AND revision=$current",
                ("$state", (int)next), ("$progress", progress), ("$next", revision), ("$time", time),
                ("$id", id.ToString("D")), ("$current", expectedRevision)) != 1) throw new StoreFault(LocalFailure.Conflict);
            tx.Commit();
            return current with { State = next, Progress = progress, Revision = revision, UpdatedUnixMs = time };
        });
    }

    /// <summary>Call only after owning the preview single-instance lease and confirming no prior
    /// worker remains. Interrupted jobs are never automatically replayed.</summary>
    public LocalResult<int> MarkInterruptedJobs() => WithConnection(c =>
    {
        using var tx = c.BeginTransaction();
        int count = Exec(c, tx, "UPDATE durable_job SET state=5, revision=revision+1, updated_ms=MAX(updated_ms,$time) WHERE state IN (0,1)",
            ("$time", _clock.GetUtcNow().ToUnixTimeMilliseconds()));
        tx.Commit();
        return count;
    });

    private LocalResult<T> WithConnection<T>(Func<SqliteConnection, T> work)
    {
        lock (_gate)
        {
            try { using var connection = Connect(); return Ok(work(connection)); }
            catch (Exception e) when (StorageError(e)) { return Fail<T>(Map(e)); }
        }
    }

    private SqliteConnection Connect()
    {
        RequireSafePaths();
        if (!File.Exists(_file)) throw new StoreFault(LocalFailure.Missing);
        if (new FileInfo(_file).Length is <= 0 or > MaxDatabaseBytes) throw new StoreFault(LocalFailure.Corrupt);
        var connection = Open(_file, SqliteOpenMode.ReadWrite);
        try { Verify(connection); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private void RequireSafePaths()
    {
        if (!LocalPreferenceRules.SafePath(_root) || !LocalPreferenceRules.SafePath(_file) ||
            new[] { "-journal", "-wal", "-shm" }.Any(suffix => !LocalPreferenceRules.SafePath(_file + suffix)))
            throw new StoreFault(LocalFailure.Unavailable);
    }

    private static SqliteConnection Open(string file, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file, Mode = mode, Pooling = false, DefaultTimeout = 5, ForeignKeys = true
        }.ToString());
        try
        {
            connection.Open();
            Exec(connection, null, "PRAGMA trusted_schema=OFF; PRAGMA synchronous=FULL;");
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private static void Verify(SqliteConnection connection)
    {
        if (Convert.ToInt64(Scalar(connection, null, "PRAGMA application_id")) != ApplicationId)
            throw new StoreFault(LocalFailure.UnsupportedSchema);
        if (Convert.ToInt64(Scalar(connection, null, "PRAGMA user_version")) != SchemaVersion)
            throw new StoreFault(LocalFailure.UnsupportedSchema);
        if (!string.Equals(Scalar(connection, null, "PRAGMA quick_check(1)") as string, "ok", StringComparison.Ordinal))
            throw new StoreFault(LocalFailure.Corrupt);
        _ = ReadPreferences(connection, null);
    }

    private static LocalPreferencesVersion ReadPreferences(SqliteConnection c, SqliteTransaction? tx)
    {
        using var cmd = Command(c, tx, "SELECT data,revision FROM local_preferences WHERE id=1");
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new StoreFault(LocalFailure.Corrupt);
        return new(DecodePreferences(reader.GetString(0)), reader.GetInt64(1));
    }

    private static LocalPreferences DecodePreferences(string data)
    {
        if (data.Length > 32768) throw new StoreFault(LocalFailure.Corrupt);
        var value = JsonSerializer.Deserialize<LocalPreferences>(data);
        return value is not null && LocalPreferenceRules.Valid(value) ? value : throw new StoreFault(LocalFailure.Corrupt);
    }

    private static LocalPreferencesVersion Write(SqliteConnection c, SqliteTransaction tx, LocalPreferences value, long expected)
    {
        long next = checked(expected + 1);
        if (Exec(c, tx, "UPDATE local_preferences SET data=$data,revision=$next WHERE id=1 AND revision=$expected",
            ("$data", JsonSerializer.Serialize(value)), ("$next", next), ("$expected", expected)) != 1)
            throw new StoreFault(LocalFailure.Conflict);
        return new(value, next);
    }

    private static string Fingerprint(LegacyImportDraft draft)
    {
        // Hash only normalized allowlisted values, not the raw legacy file or account token.
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            draft.Theme, draft.CompactNavigation, draft.LastWorkspace,
            Modes = draft.UpdateModes.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray(),
            draft.FolderReference, draft.LegacyDeviceId
        });
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static DurableJob ReadJob(SqliteConnection c, SqliteTransaction? tx, Guid id)
    {
        using var cmd = Command(c, tx, "SELECT kind,state,progress,revision,created_ms,updated_ms FROM durable_job WHERE id=$id", ("$id", id.ToString("D")));
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new StoreFault(LocalFailure.Missing);
        return new(id, (DurableJobKind)reader.GetInt32(0), (DurableJobState)reader.GetInt32(1),
            reader.GetInt32(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt64(5));
    }

    private static SqliteCommand Command(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Key, object Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (key, value) in parameters) cmd.Parameters.AddWithValue(key, value);
        return cmd;
    }

    private static int Exec(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Key, object Value)[] parameters)
    { using var cmd = Command(c, tx, sql, parameters); return cmd.ExecuteNonQuery(); }
    private static object? Scalar(SqliteConnection c, SqliteTransaction? tx, string sql)
    { using var cmd = Command(c, tx, sql); return cmd.ExecuteScalar(); }

    private sealed class StoreFault(LocalFailure code) : Exception { public LocalFailure Code { get; } = code; }
    private static bool StorageError(Exception e) => e is StoreFault or SqliteException or IOException or
        UnauthorizedAccessException or System.Security.SecurityException or JsonException or OverflowException;
    private static LocalFailure Map(Exception e) => e switch
    {
        StoreFault fault => fault.Code,
        SqliteException { SqliteErrorCode: 5 or 6 } => LocalFailure.Busy,
        SqliteException { SqliteErrorCode: 11 or 26 } or JsonException => LocalFailure.Corrupt,
        SqliteException { SqliteErrorCode: 19 } or OverflowException => LocalFailure.Conflict,
        _ => LocalFailure.Unavailable
    };
    private static LocalResult<T> Ok<T>(T value) => new LocalResult<T>.Success(value);
    private static LocalResult<T> Fail<T>(LocalFailure reason) => new LocalResult<T>.Failure(reason);
}

using Microsoft.Data.Sqlite;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

public sealed partial class LocalToolkitDatabase
{
    // The caller owns a fresh directory containing only a private snapshot and the
    // clean reconstructed database. Never attach or execute SQL from the backup.
    internal LocalResult<LocalRecoveryReview> RebuildFromSnapshot(string snapshot, string digest, long bytes)
    {
        try
        {
            if (Initialize() is LocalResult<int>.Failure error)
                return Fail<LocalRecoveryReview>(error.Code);
            using var target = Connect();
            using var source = Open(snapshot, SqliteOpenMode.ReadOnly);
            if (Convert.ToInt64(Scalar(source, null, "PRAGMA application_id")) != ApplicationId ||
                Convert.ToInt64(Scalar(source, null, "PRAGMA user_version")) != SchemaVersion)
                return Fail<LocalRecoveryReview>(LocalFailure.UnsupportedSchema);
            if (!Schema(source).SequenceEqual(Schema(target)))
                return Fail<LocalRecoveryReview>(LocalFailure.UnsupportedSchema);
            Verify(source);
            // SQLite affinity alone does not ensure stored values have their intended type.
            if (Convert.ToInt64(Scalar(source, null, "SELECT COUNT(*) FROM local_preferences WHERE typeof(data)<>'text' OR typeof(revision)<>'integer'")) != 0 ||
                Convert.ToInt64(Scalar(source, null, "SELECT COUNT(*) FROM import_receipt WHERE typeof(fingerprint)<>'text' OR typeof(prior_data)<>'text' OR typeof(applied_revision)<>'integer'")) != 0 ||
                Convert.ToInt64(Scalar(source, null, "SELECT COUNT(*) FROM durable_job WHERE typeof(id)<>'text' OR typeof(kind)<>'integer' OR typeof(state)<>'integer' OR typeof(progress)<>'integer' OR typeof(revision)<>'integer' OR typeof(created_ms)<>'integer' OR typeof(updated_ms)<>'integer'")) != 0)
                return Fail<LocalRecoveryReview>(LocalFailure.Corrupt);
            if (!string.Equals(Scalar(source, null, "PRAGMA integrity_check(1)") as string, "ok", StringComparison.Ordinal))
                return Fail<LocalRecoveryReview>(LocalFailure.Corrupt);
            using var tx = target.BeginTransaction();
            var prefs = ReadPreferences(source, null);
            if (prefs.Revision < 0 || prefs.Revision == long.MaxValue ||
                Convert.ToInt64(Scalar(source, null, "SELECT COUNT(*) FROM local_preferences")) != 1)
                throw new StoreFault(LocalFailure.Corrupt);
            // Serialize only the known fields. Hidden/free pages, triggers and raw JSON
            // never reach the recovered DB.
            Exec(target, tx, "UPDATE local_preferences SET data=$data,revision=$revision WHERE id=1",
                ("$data", JsonSerializer.Serialize(prefs.Preferences)), ("$revision", prefs.Revision));
            bool receipt = false;
            using (var command = Command(source, null, "SELECT id,fingerprint,prior_data,applied_revision FROM import_receipt"))
            using (var row = command.ExecuteReader())
            {
                if (row.Read())
                {
                    string fingerprint = row.GetString(1);
                    long applied = row.GetInt64(3);
                    if (row.GetInt64(0) != 1 || fingerprint.Length != 64 || !fingerprint.All(char.IsAsciiHexDigit) ||
                        applied < 1 || applied > prefs.Revision) throw new StoreFault(LocalFailure.Corrupt);
                    var prior = DecodePreferences(row.GetString(2));
                    Exec(target, tx, "INSERT INTO import_receipt VALUES(1,$fingerprint,$prior,$revision)",
                        ("$fingerprint", fingerprint), ("$prior", JsonSerializer.Serialize(prior)), ("$revision", applied));
                    receipt = true;
                    if (row.Read()) throw new StoreFault(LocalFailure.Corrupt);
                }
            }
            int count = 0, unfinished = 0;
            using (var command = Command(source, null, "SELECT id,kind,state,progress,revision,created_ms,updated_ms FROM durable_job"))
            using (var row = command.ExecuteReader())
            {
                while (row.Read())
                {
                    if (++count > 10000) throw new StoreFault(LocalFailure.LimitReached);
                    if (!Guid.TryParseExact(row.GetString(0), "D", out var id) || id == Guid.Empty)
                        throw new StoreFault(LocalFailure.Corrupt);
                    long kind = row.GetInt64(1), state = row.GetInt64(2), progress = row.GetInt64(3),
                        revision = row.GetInt64(4), created = row.GetInt64(5), updated = row.GetInt64(6);
                    if (kind is < 0 or > 1 || state is < 0 or > 5 || progress is < 0 or > 100 ||
                        revision < 0 || revision == long.MaxValue || created < 0 || updated < created ||
                        updated > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
                        (state == (int)DurableJobState.Completed && progress != 100) ||
                        (state == (int)DurableJobState.Queued && progress != 0))
                        throw new StoreFault(LocalFailure.Corrupt);
                    if (state == (int)DurableJobState.Queued || state == (int)DurableJobState.Running) unfinished++;
                    Exec(target, tx, "INSERT INTO durable_job VALUES($id,$kind,$state,$progress,$rev,$created,$updated)",
                        ("$id", id.ToString("D")), ("$kind", kind), ("$state", state), ("$progress", progress),
                        ("$rev", revision), ("$created", created), ("$updated", updated));
                }
            }
            tx.Commit();
            Verify(target);
            return Ok(new LocalRecoveryReview(digest, bytes, prefs.Preferences.Theme, prefs.Preferences.CompactNavigation, count, unfinished, receipt));
        }
        catch (Exception e) when (StorageError(e) || e is InvalidCastException or InvalidOperationException or FormatException)
        { return Fail<LocalRecoveryReview>(Map(e)); }
    }

    private static List<(string Type, string Name, string Table, string? Sql)> Schema(SqliteConnection connection)
    {
        using var command = Command(connection, null, "SELECT type,name,tbl_name,sql FROM sqlite_schema ORDER BY type,name");
        using var row = command.ExecuteReader();
        var schema = new List<(string, string, string, string?)>();
        while (row.Read())
        {
            if (schema.Count >= 4) throw new StoreFault(LocalFailure.UnsupportedSchema);
            schema.Add((row.GetString(0), row.GetString(1), row.GetString(2),
                row.IsDBNull(3) ? null : string.Join(" ", row.GetString(3).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))));
        }
        return schema;
    }
}

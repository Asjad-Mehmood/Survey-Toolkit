using System.Security.Cryptography;
using System.Text;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>
/// Creates a clean generation from a verified backup, preserving the current database and sidecars.
/// The caller must own the preview's process-wide single-instance lease and stop all local writes
/// before scheduling activation. No database is replaced in place.
/// </summary>
public sealed class LocalBackupRecovery
{
    private const long MaxBytes = 64 * 1024 * 1024;
    private readonly string _root;
    private string Recovery => Path.Combine(_root, "Recovery");
    private string Pointer => Path.Combine(_root, "active-storage.txt");
    public LocalBackupRecovery(string root)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("Fully qualified preview data directory required.", nameof(root));
        _root = Path.GetFullPath(root);
    }

    public LocalResult<string> ResolveActiveDirectory()
    {
        try
        {
            RequireSafe(_root); RequireSafe(Pointer);
            try
            {
                if ((File.GetAttributes(Pointer) & FileAttributes.Directory) != 0)
                    return Fail<string>(LocalFailure.Corrupt);
            }
            catch (FileNotFoundException) { return Ok(_root); }
            catch (DirectoryNotFoundException) { return Ok(_root); }
            using var stream = new FileStream(Pointer, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != 32) return Fail<string>(LocalFailure.Corrupt);
            byte[] data = new byte[32];
            stream.ReadExactly(data);
            if (stream.ReadByte() != -1) return Fail<string>(LocalFailure.Conflict);
            string id = Encoding.ASCII.GetString(data);
            if (!Guid.TryParseExact(id, "N", out var guid) || guid == Guid.Empty || id != guid.ToString("N"))
                return Fail<string>(LocalFailure.Corrupt);
            string path = Path.Combine(Recovery, "generation-" + id);
            RequireSafe(path);
            string db = Path.Combine(path, "toolkit-preview.sqlite3");
            RequireSafe(db);
            return File.Exists(db) ? Ok(path) : Fail<string>(LocalFailure.Missing);
        }
        catch (Exception e) when (FileError(e)) { return Fail<string>(LocalFailure.Unavailable); }
    }

    public LocalResult<LocalRecoveryReview> ReviewBackup(string sourcePath)
    {
        try { return Rebuild(sourcePath, null, false); }
        catch (Exception e) when (FileError(e)) { return Fail<LocalRecoveryReview>(LocalFailure.Unavailable); }
    }

    /// <summary>Re-read and hash the same selected bytes; only an identical valid backup can be activated.</summary>
    public LocalResult<LocalRecoveryReview> ScheduleRestore(string sourcePath, LocalRecoveryReview reviewed)
    {
        if (reviewed is null || reviewed.Digest.Length != 64 ||
            !reviewed.Digest.All(char.IsAsciiHexDigit)) return Fail<LocalRecoveryReview>(LocalFailure.InvalidInput);
        try { return Rebuild(sourcePath, reviewed, true); }
        catch (Exception e) when (FileError(e)) { return Fail<LocalRecoveryReview>(LocalFailure.Unavailable); }
    }

    private LocalResult<LocalRecoveryReview> Rebuild(string sourcePath, LocalRecoveryReview? reviewed, bool activate)
    {
        if (!Path.IsPathFullyQualified(sourcePath)) return Fail<LocalRecoveryReview>(LocalFailure.InvalidInput);
        string name = Path.GetFileName(sourcePath);
        const string prefix = "toolkit-backup-", suffix = ".sqlite3";
        if (!name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name[prefix.Length..^suffix.Length], "N", out var sourceId) || sourceId == Guid.Empty)
            return Fail<LocalRecoveryReview>(LocalFailure.InvalidInput);
        RequireSafe(sourcePath);
        foreach (var suffixPath in new[] { "-journal", "-wal", "-shm" })
        {
            RequireSafe(sourcePath + suffixPath);
            if (File.Exists(sourcePath + suffixPath)) return Fail<LocalRecoveryReview>(LocalFailure.Conflict);
        }
        RequireSafe(Recovery); RequireSafe(Pointer);
        Directory.CreateDirectory(Recovery);
        RequireSafe(Recovery);
        // Keep every activated generation. Explicit maintenance will be required at this cap.
        if (activate && Directory.EnumerateDirectories(Recovery, "generation-*").Take(10).Count() >= 10)
            return Fail<LocalRecoveryReview>(LocalFailure.LimitReached);
        string id = Guid.NewGuid().ToString("N");
        string folder = Path.Combine(Recovery, (activate ? "generation-" : ".review-") + id);
        string? pointerTemp = null;
        bool preserveGeneration = false, createdFolder = false;
        try
        {
            RequireSafe(folder);
            if (Directory.Exists(folder)) return Fail<LocalRecoveryReview>(LocalFailure.Conflict);
            Directory.CreateDirectory(folder);
            createdFolder = true;
            RequireSafe(folder);
            string snapshot = Path.Combine(folder, "source.snapshot");
            long bytes;
            string digest;
            using (var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bytes = input.Length;
                if (bytes is < 100 or > MaxBytes) return Fail<LocalRecoveryReview>(LocalFailure.InvalidInput);
                // Standalone rollback-journal SQLite files only; never copy a live WAL database.
                byte[] header = new byte[100];
                input.ReadExactly(header);
                if (!header.AsSpan(0, 16).SequenceEqual("SQLite format 3\0"u8) || header[18] != 1 || header[19] != 1)
                    return Fail<LocalRecoveryReview>(LocalFailure.Corrupt);
                input.Position = 0;
                using (var output = new FileStream(snapshot, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[65536];
                    long remaining = bytes;
                    while (remaining > 0)
                    {
                        int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                        if (n == 0) return Fail<LocalRecoveryReview>(LocalFailure.Conflict);
                        output.Write(buffer, 0, n);
                        remaining -= n;
                    }
                    if (input.ReadByte() != -1) return Fail<LocalRecoveryReview>(LocalFailure.Conflict);
                    output.Flush(flushToDisk: true);
                }
            }
            using (var input = File.OpenRead(snapshot)) digest = Convert.ToHexString(SHA256.HashData(input));
            if (reviewed is not null && (digest != reviewed.Digest || bytes != reviewed.Bytes))
                return Fail<LocalRecoveryReview>(LocalFailure.Conflict);
            var db = new LocalToolkitDatabase(folder);
            var result = db.RebuildFromSnapshot(snapshot, digest, bytes);
            if (result is not LocalResult<LocalRecoveryReview>.Success success) return result;
            File.Delete(snapshot); // private temporary copy only
            if (!activate) return result;
            if (success.Value != reviewed) return Fail<LocalRecoveryReview>(LocalFailure.Conflict);
            // Write/flush the new selection before publishing it. Do not remove the generation
            // once publication is attempted; even an ambiguous I/O failure preserves all data.
            pointerTemp = Path.Combine(_root, ".active-" + id + ".tmp");
            RequireSafe(pointerTemp); RequireSafe(Pointer);
            using (var output = new FileStream(pointerTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(Encoding.ASCII.GetBytes(id));
                output.Flush(flushToDisk: true);
            }
            preserveGeneration = true;
            if (File.Exists(Pointer))
                File.Replace(pointerTemp, Pointer, Path.Combine(folder, "previous-selection.txt"));
            else
                File.Move(pointerTemp, Pointer, overwrite: false);
            pointerTemp = null;
            return result;
        }
        catch (FileNotFoundException) { return Fail<LocalRecoveryReview>(LocalFailure.Missing); }
        catch (DirectoryNotFoundException) { return Fail<LocalRecoveryReview>(LocalFailure.Missing); }
        finally
        {
            try
            {
                if (pointerTemp is not null && LocalPreferenceRules.SafePath(pointerTemp)) File.Delete(pointerTemp);
                // Remove only files created in this operation, never an earlier database or source backup.
                if (createdFolder && !preserveGeneration && Directory.Exists(folder) && LocalPreferenceRules.SafePath(folder))
                    Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (FileError(e)) { }
        }
    }

    private static void RequireSafe(string path)
    {
        if (!LocalPreferenceRules.SafePath(path)) throw new IOException("Unsafe recovery path.");
    }
    private static bool FileError(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException;
    private static LocalResult<T> Ok<T>(T value) => new LocalResult<T>.Success(value);
    private static LocalResult<T> Fail<T>(LocalFailure code) => new LocalResult<T>.Failure(code);
}

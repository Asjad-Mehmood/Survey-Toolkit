using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

internal static class PreviewLocalStorageProbe
{
    // Disposable CI fixture only; no actual legacy or preview preferences are read or changed.
    internal static bool Run()
    {
        string folder = Path.Combine(PreviewPaths.Root, "Data", "ci-db-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (!PreviewUiPreferences.SafePath(folder)) return false;
            var db = new LocalToolkitDatabase(folder);
            if (db.Initialize() is not LocalResult<int>.Success ||
                db.WritePreferences(LocalPreferences.Default with { Theme = ThemePreference.Dark }, 0)
                    is not LocalResult<LocalPreferencesVersion>.Success { Value.Revision: 1 } ||
                db.CreateBackup() is not LocalResult<LocalBackupReceipt>.Success)
                return false;
            var jobId = Guid.NewGuid();
            if (db.CreateJob(jobId, DurableJobKind.Calculation) is not LocalResult<DurableJob>.Success ||
                db.UpdateJob(jobId, 0, DurableJobState.Running, 25) is not LocalResult<DurableJob>.Success)
                return false;
            var reopened = new LocalToolkitDatabase(folder);
            if (reopened.MarkInterruptedJobs() is not LocalResult<int>.Success { Value: 1 } ||
                reopened.ReadJob(jobId) is not LocalResult<DurableJob>.Success
                    { Value.State: DurableJobState.Interrupted, Value.Progress: 25 })
                return false;
            if (reopened.ReadPreferences() is not LocalResult<LocalPreferencesVersion>.Success
                { Value.Revision: 1, Value.Preferences.Theme: ThemePreference.Dark } ||
                reopened.CreateBackup() is not LocalResult<LocalBackupReceipt>.Success backup)
                return false;
            string original = Path.Combine(folder, "toolkit-preview.sqlite3");
            string source = Path.Combine(folder, "Backups", backup.Value.FileName);
            byte[] before = File.ReadAllBytes(original);
            var recovery = new LocalBackupRecovery(folder);
            if (recovery.ReviewBackup(source) is not LocalResult<LocalRecoveryReview>.Success review ||
                review.Value.JobCount != 1 || recovery.ScheduleRestore(source, review.Value) is not LocalResult<LocalRecoveryReview>.Success ||
                recovery.ResolveActiveDirectory() is not LocalResult<string>.Success active ||
                active.Value == folder || !before.AsSpan().SequenceEqual(File.ReadAllBytes(original)))
                return false;
            var recovered = new LocalToolkitDatabase(active.Value);
            if (recovered.ReadJob(jobId) is not LocalResult<DurableJob>.Success
                { Value.State: DurableJobState.Interrupted, Value.Progress: 25 } ||
                recovered.ReadPreferences() is not LocalResult<LocalPreferencesVersion>.Success
                { Value.Revision: 1, Value.Preferences.Theme: ThemePreference.Dark } ||
                recovered.CreateBackup() is not LocalResult<LocalBackupReceipt>.Success second)
                return false;
            string next = Path.Combine(active.Value, "Backups", second.Value.FileName);
            return recovery.ReviewBackup(next) is LocalResult<LocalRecoveryReview>.Success nextReview &&
                recovery.ScheduleRestore(next, nextReview.Value) is LocalResult<LocalRecoveryReview>.Success &&
                recovery.ResolveActiveDirectory() is LocalResult<string>.Success newer &&
                newer.Value != active.Value && File.Exists(Path.Combine(newer.Value, "previous-selection.txt"));
        }
        catch (Exception) { return false; }
        finally
        {
            try
            {
                if (PreviewUiPreferences.SafePath(folder) && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
    }
}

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
            var reopened = new LocalToolkitDatabase(folder);
            return reopened.ReadPreferences() is LocalResult<LocalPreferencesVersion>.Success
                { Value.Revision: 1, Value.Preferences.Theme: ThemePreference.Dark };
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

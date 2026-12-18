using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Strictly scoped non-secret UI preferences; no legacy Toolkit files are read.</summary>
internal static class PreviewUiPreferences
{
    private static string Folder => Path.Combine(PreviewPaths.Root, "Data");
    private static string FilePath => Path.Combine(Folder, "ui-preferences.json");
    private sealed record PreferencesFile(int Schema, ThemePreference Theme, bool CompactNavigation);

    public static ToolkitSettings Load()
    {
        try
        {
            if (!SafePath(Folder) || !File.Exists(FilePath) || !SafePath(FilePath)) return ToolkitSettings.Default;
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 4096) return ToolkitSettings.Default;
            var value = JsonSerializer.Deserialize<PreferencesFile>(stream);
            if (value is { Schema: 1 } && Enum.IsDefined(value.Theme))
                return new(value.Theme, value.CompactNavigation);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
        {
            // Invalid or unreadable preview preferences never prevent startup.
        }
        return ToolkitSettings.Default;
    }

    public static bool Save(ToolkitSettings settings)
    {
        string? temp = null;
        try
        {
            if (!Enum.IsDefined(settings.Theme) || !SafePath(Folder) || !SafePath(FilePath)) return false;
            Directory.CreateDirectory(Folder);
            if (!SafePath(Folder)) return false;
            temp = Path.Combine(Folder, ".ui-" + Guid.NewGuid().ToString("N") + ".tmp");
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new PreferencesFile(1, settings.Theme, settings.CompactNavigation));
                stream.Flush(flushToDisk: true);
            }
            if (!SafePath(FilePath)) return false;
            File.Move(temp, FilePath, overwrite: true);
            temp = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
        finally
        {
            if (temp is not null)
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }
    }

    internal static bool SafePath(string path)
    {
        // Refuse existing symlinks/junctions in the local preference path. Not a sandbox for hostile
        // concurrent local processes; the preview's existing single-instance mutex avoids own races.
        string? current = Path.GetFullPath(path);
        while (current is not null)
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            current = Path.GetDirectoryName(current);
        }
        return true;
    }
}

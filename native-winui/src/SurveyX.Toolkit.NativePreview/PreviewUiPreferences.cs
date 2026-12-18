using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Strictly scoped non-secret UI preferences; no legacy Toolkit files are read.</summary>
internal static class PreviewUiPreferences
{
    private static string Folder => Path.Combine(PreviewPaths.Root, "Data");
    private static string FilePath => Path.Combine(Folder, "ui-preferences.json");
    private sealed record PreferencesFile(int Schema, ThemePreference Theme, bool CompactNavigation);

    public static ToolkitSettings Load() => TryLoad(out var settings) ? settings : ToolkitSettings.Default;

    public static bool TryLoad(out ToolkitSettings settings)
    {
        settings = ToolkitSettings.Default;
        try
        {
            if (!SafePath(Folder) || !File.Exists(FilePath) || !SafePath(FilePath)) return false;
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > 4096) return false;
            var value = JsonSerializer.Deserialize<PreferencesFile>(stream);
            if (value is { Schema: 1 } && Enum.IsDefined(value.Theme))
            {
                settings = new(value.Theme, value.CompactNavigation);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
        {
            // Invalid or unreadable preview preferences never prevent startup.
        }
        return false;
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

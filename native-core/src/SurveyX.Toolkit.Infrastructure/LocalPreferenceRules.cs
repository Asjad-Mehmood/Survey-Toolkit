using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

internal static class LocalPreferenceRules
{
    internal static readonly HashSet<string> ToolIds = new(StringComparer.Ordinal)
    { "excel-to-kml", "traverse", "slope", "auto-draft", "folder-manager", "roadpro" };

    internal static bool Workspace(string? value) => value == "home" ||
        (value is not null && value.StartsWith("tools/", StringComparison.Ordinal) && ToolIds.Contains(value[6..]));

    internal static bool DeviceId(string? value) => value is null ||
        value.Length is >= 8 and <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    // Validate as reference text only. No access to a referenced directory ever occurs here.
    // Scope the first migration to drive-qualified Windows paths; UNC/device paths are not imported.
    internal static bool FolderReference(string? value)
    {
        if (value is null) return true;
        if (value.Length is < 3 or > 1024 || !char.IsAsciiLetter(value[0]) || value[1] != ':' ||
            value[2] != '\\' || value.Any(c => char.IsControl(c) || c is '<' or '>' or '"' or '|' or '?' or '*' or '/'))
            return false;
        if (value.Length == 3) return true;
        return value[3..].TrimEnd('\\').Split('\\').All(part =>
            part.Length > 0 && part is not "." and not ".." && !part.EndsWith(' ') &&
            !part.EndsWith('.') && !part.Contains(':'));
    }

    internal static bool Valid(LocalPreferences value) => Enum.IsDefined(value.Theme) &&
        Workspace(value.LastWorkspace) && value.UpdateModes is not null && value.UpdateModes.Count <= 6 &&
        value.UpdateModes.All(p => ToolIds.Contains(p.Key) && Enum.IsDefined(p.Value)) &&
        FolderReference(value.FolderReference) && DeviceId(value.LegacyDeviceId);

    internal static bool Valid(LegacyImportDraft draft) =>
        (!draft.Theme.HasValue || Enum.IsDefined(draft.Theme.Value)) &&
        (draft.LastWorkspace is null || Workspace(draft.LastWorkspace)) &&
        draft.UpdateModes is not null && draft.UpdateModes.Count <= 6 &&
        draft.UpdateModes.All(p => ToolIds.Contains(p.Key) && Enum.IsDefined(p.Value)) &&
        FolderReference(draft.FolderReference) && DeviceId(draft.LegacyDeviceId) &&
        draft.RejectedFields >= 0 && draft.SkippedFields >= 0;

    internal static bool SafePath(string path)
    {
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

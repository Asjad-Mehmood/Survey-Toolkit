using System.Text.Json;
using Microsoft.Win32;

namespace SurveyX.Toolkit.NativePreview;

internal static class PreviewBuild
{
    public const string Version = "0.11.0-preview";
    public const string Channel = "Internal native preview";
}

/// <summary>Explicit, per-user startup registration. Never registers a portable build,
/// overwrites a foreign command, or touches the legacy Toolkit's startup entry.</summary>
internal static class PreviewStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "SurveyXToolkitNativePreview";
    private static string InstalledExe => Path.Combine(PreviewPaths.Root, "Program", "SurveyX.Toolkit.NativePreview.exe");
    private static string Command => "\"" + InstalledExe + "\"";
    internal enum State { Disabled, Enabled, Conflict, Unavailable }
    internal static bool IsInstalled
    {
        get
        {
            try
            {
                return string.Equals(Environment.ProcessPath, InstalledExe, StringComparison.OrdinalIgnoreCase)
                    && PreviewUiPreferences.SafePath(InstalledExe) && File.Exists(InstalledExe);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
        }
    }

    internal static State Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return Read(key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return State.Unavailable; }
    }

    private static State Read(RegistryKey? key)
    {
        var value = key?.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null) return State.Disabled;
        return value is string text && key!.GetValueKind(Name) == RegistryValueKind.String &&
            string.Equals(text, Command, StringComparison.OrdinalIgnoreCase) ? State.Enabled : State.Conflict;
    }

    internal static bool Set(bool enabled)
    {
        if (PreviewBootDiagnostics.Enabled || (enabled && !IsInstalled)) return false;
        try
        {
            using var key = enabled ? Registry.CurrentUser.CreateSubKey(RunKey) : Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            var state = Read(key);
            if (state is State.Conflict or State.Unavailable) return false;
            if (enabled && state == State.Disabled) key!.SetValue(Name, Command, RegistryValueKind.String);
            if (!enabled && state == State.Enabled) key!.DeleteValue(Name, throwOnMissingValue: false);
            return Read(key) == (enabled ? State.Enabled : State.Disabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
}

internal sealed record PreviewUpdatePreferences(
    int Schema = 1, bool AutomaticChecks = false, bool Notifications = false,
    DateTimeOffset? LastAttempt = null, DateTimeOffset? LastSuccess = null,
    DateTimeOffset? NextCheck = null, int ConsecutiveFailures = 0, string? LastNotification = null)
{
    internal PreviewUpdatePreferences RecordAttempt(DateTimeOffset now, bool success)
    {
        int failures = success ? 0 : Math.Min(6, ConsecutiveFailures + 1);
        return this with
        {
            LastAttempt = now,
            LastSuccess = success ? now : LastSuccess,
            ConsecutiveFailures = failures,
            NextCheck = now + (success ? TimeSpan.FromHours(24) : TimeSpan.FromMinutes(Math.Min(360, 15 * (1 << (failures - 1)))))
        };
    }
}

/// <summary>Small, non-secret, bounded file separate from project data and the legacy application.</summary>
internal static class PreviewUpdateStore
{
    private static string Folder => Path.Combine(PreviewPaths.Root, "Data");
    private static string FilePath => Path.Combine(Folder, "windows-updates.json");

    internal static PreviewUpdatePreferences Load()
    {
        try
        {
            if (!PreviewUiPreferences.SafePath(FilePath) || !File.Exists(FilePath)) return new();
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > 4096) return new();
            var value = JsonSerializer.Deserialize<PreviewUpdatePreferences>(stream);
            var now = DateTimeOffset.UtcNow;
            if (value is { Schema: 1, ConsecutiveFailures: >= 0 and <= 6 } &&
                (value.LastAttempt is null || value.LastAttempt <= now.AddMinutes(5)) &&
                (value.LastSuccess is null || value.LastSuccess <= now.AddMinutes(5)) &&
                (value.NextCheck is null || value.NextCheck <= now.AddHours(25)) &&
                (value.LastNotification is null || (value.LastNotification.Length == 64 && value.LastNotification.All(Uri.IsHexDigit))))
                return value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException) { }
        // Unknown or invalid preferences fail closed to manual-only.
        return new();
    }

    internal static bool Save(PreviewUpdatePreferences value)
    {
        string? temporary = null;
        try
        {
            if (PreviewBootDiagnostics.Enabled || !PreviewUiPreferences.SafePath(FilePath)) return false;
            Directory.CreateDirectory(Folder);
            if (!PreviewUiPreferences.SafePath(FilePath)) return false;
            temporary = Path.Combine(Folder, ".update-" + Guid.NewGuid().ToString("N") + ".tmp");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!PreviewUiPreferences.SafePath(FilePath)) return false;
            File.Move(temporary, FilePath, overwrite: true);
            temporary = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
        finally
        {
            try { if (temporary is not null && PreviewUiPreferences.SafePath(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
    }
}

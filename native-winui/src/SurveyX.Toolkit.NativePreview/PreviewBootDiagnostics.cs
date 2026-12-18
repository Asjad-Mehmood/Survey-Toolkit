using System.Globalization;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Opt-in temporary startup trace for the disposable CI launch probe. No credentials,
/// user files, request bodies or arbitrary output path are accepted.</summary>
internal static class PreviewBootDiagnostics
{
    internal static bool Enabled => string.Equals(
        Environment.GetEnvironmentVariable("SURVEYX_PREVIEW_LAUNCH_PROBE"), "1", StringComparison.Ordinal);

    internal static string FilePath => Path.Combine(PreviewPaths.Root, "Data", "ci-launch-trace.txt");

    internal static void Mark(string stage, Exception? exception = null)
    {
        if (!Enabled) return;
        try
        {
            string folder = Path.GetDirectoryName(FilePath)!;
            if (!PreviewUiPreferences.SafePath(folder) || !PreviewUiPreferences.SafePath(FilePath)) return;
            Directory.CreateDirectory(folder);
            if (!PreviewUiPreferences.SafePath(FilePath)) return;
            // the message and where it happened (the CI probe only: no user data is in it)
            string detail = exception is null ? "" :
                " | " + new string(exception.Message.Take(1024).Select(c => char.IsControl(c) ? ' ' : c).ToArray()) +
                " | " + string.Join(" <- ", (exception.StackTrace ?? "").Split('\n').Where(l => l.Contains("SurveyX", StringComparison.Ordinal)).Take(6).Select(l => l.Trim()));
            string error = exception is null ? "" :
                $" | {exception.GetType().FullName} | 0x{exception.HResult.ToString("X8", CultureInfo.InvariantCulture)}" + detail;
            File.AppendAllText(FilePath, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) +
                " | " + stage + error + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Diagnostics must never cause an application failure.
        }
    }
}

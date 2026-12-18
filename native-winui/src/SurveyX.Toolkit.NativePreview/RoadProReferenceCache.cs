using System.Text.Json;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

internal static class RoadProReferenceCache
{
    private static string FilePath => Path.Combine(PreviewPaths.Root, "Data", "roadpro-reference.json");
    internal static RoadProReference? Read()
    {
        try
        {
            if (!PreviewUiPreferences.SafePath(FilePath) || !File.Exists(FilePath)) return null;
            using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is <= 0 or > 128 * 1024) return null;
            byte[] bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
            return RoadProIntegration.Parse(bytes);
        }
        catch (Exception ex) when (WindowsCompanionBridge.AccessError(ex)) { return null; }
    }

    internal static void Save(RoadProReference reference)
    {
        string? temp = null;
        try
        {
            if (!PreviewUiPreferences.SafePath(FilePath)) return;
            string dir = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(dir);
            if (!PreviewUiPreferences.SafePath(FilePath)) return;
            temp = Path.Combine(dir, ".roadpro-" + Guid.NewGuid().ToString("N"));
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, version = reference.Version,
                commands = reference.Commands.Select(c => new { @short = c.Shortcut, full = c.FullName, text = c.Description }) });
            if (bytes.Length > 128 * 1024) return;
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            if (!PreviewUiPreferences.SafePath(FilePath)) return;
            File.Move(temp, FilePath, overwrite: true); temp = null;
        }
        catch (Exception ex) when (WindowsCompanionBridge.AccessError(ex)) { }
        finally
        {
            try { if (temp is not null && PreviewUiPreferences.SafePath(temp)) File.Delete(temp); }
            catch (Exception ex) when (WindowsCompanionBridge.AccessError(ex)) { }
        }
    }
}

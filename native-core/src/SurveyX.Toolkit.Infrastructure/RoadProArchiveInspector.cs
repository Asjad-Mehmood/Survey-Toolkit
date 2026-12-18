using System.IO.Compression;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Strict bounded extraction into an isolated, inert staging directory. No install,
/// archive-provided paths, activation, LISP evaluation or writes to Autodesk directories.</summary>
internal static class RoadProArchiveInspector
{
    private const long MaxExpanded = 24L * 1024 * 1024;
    private const long MaxEntry = 16L * 1024 * 1024;
    private static readonly string[] Required = ["RoadPro.lsp", "RP_PAVER.pat", "README.txt"];

    public static async Task InspectAsync(string archivePath, string destination, CancellationToken token)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        if (zip.Entries.Count is < 3 or > 8) throw new InvalidDataException("Invalid archive entry count.");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        string? commonFolder = null;
        bool folderSelected = false;
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var name = entry.FullName;
            if (name.Length is < 1 or > 128 || name.Contains('\\') || name.StartsWith('/') ||
                name.Any(c => char.IsControl(c) || c == ':' || c == '%' || c == '*'))
                throw new InvalidDataException("Unsafe archive path.");
            // Reject Unix links/devices and Windows reparse points.
            int mode = (entry.ExternalAttributes >> 16) & 0xF000;
            if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                mode is not (0 or 0x8000 or 0x4000)) throw new InvalidDataException("Unsafe archive entry type.");
            if (name.EndsWith('/'))
            {
                string dir = name[..^1];
                if (!SafeSegment(dir) || entry.Length != 0 || mode == 0x8000) throw new InvalidDataException("Invalid directory.");
                if (folderSelected && commonFolder != dir) throw new InvalidDataException("Mixed archive roots.");
                commonFolder = dir;
                folderSelected = true;
                continue;
            }
            if (mode == 0x4000 || (entry.ExternalAttributes & (int)FileAttributes.Directory) != 0)
                throw new InvalidDataException("Invalid file entry.");
            var parts = name.Split('/');
            if (parts.Length is < 1 or > 2 || parts.Any(p => !SafeSegment(p)))
                throw new InvalidDataException("Invalid archive path.");
            string? parent = parts.Length == 2 ? parts[0] : null;
            if (folderSelected && parent != commonFolder) throw new InvalidDataException("Mixed archive roots.");
            commonFolder = parent; folderSelected = true;
            string file = parts[^1];
            if (!Required.Contains(file, StringComparer.Ordinal) || !entries.TryAdd(file, entry) ||
                entry.Length is <= 0 or > MaxEntry || entry.CompressedLength is <= 0 or > PackageReleasePolicy.MaxArchiveBytes ||
                entry.Length > entry.CompressedLength * 250L || (total += entry.Length) > MaxExpanded)
                throw new InvalidDataException("Unexpected file, duplicate or archive expansion limit.");
        }
        if (entries.Count != Required.Length || Required.Any(f => !entries.ContainsKey(f)))
            throw new InvalidDataException("Required RoadPro contents are missing.");

        Directory.CreateDirectory(destination);
        long expanded = 0;
        byte[] buffer = new byte[64 * 1024];
        foreach (string file in Required)
        {
            var entry = entries[file];
            // Only hard-coded names, inert extensions, exclusive writes.
            await using var output = new FileStream(Path.Combine(destination, file + ".staged"), FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length, true);
            await using var input = entry.Open();
            long written = 0;
            int count;
            while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                written += count; expanded += count;
                if (written > entry.Length || written > MaxEntry || expanded > MaxExpanded)
                    throw new InvalidDataException("Archive exceeded declared expansion.");
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            }
            if (written != entry.Length) throw new InvalidDataException("Truncated archive entry.");
            await output.FlushAsync(token).ConfigureAwait(false);
            output.Flush(flushToDisk: true);
        }
    }

    private static bool SafeSegment(string value) => value.Length is >= 1 and <= 80 &&
        value is not ("." or "..") && !value.EndsWith('.') && !value.EndsWith(' ') &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_' or '.');
}

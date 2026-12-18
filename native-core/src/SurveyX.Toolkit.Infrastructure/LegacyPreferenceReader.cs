using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Dry run for Flutter SharedPreferences Windows file. Only audited keys are read.
/// Secrets, account identity, cached feed, WebView, project contents and unknown fields are ignored.
/// Folder and old device references require explicit opt-in; nothing is written to the legacy source.</summary>
public static class LegacyPreferenceReader
{
    public const int MaxBytes = 2 * 1024 * 1024;
    private const string Prefix = "flutter.toolkit.";

    public static LocalResult<LegacyImportDraft> ReadFile(string sourcePath, bool includeFolder = false, bool includeDevice = false)
    {
        byte[]? data = null;
        try
        {
            if (!Path.IsPathFullyQualified(sourcePath) ||
                !string.Equals(Path.GetFileName(sourcePath), "shared_preferences.json", StringComparison.OrdinalIgnoreCase) ||
                !LocalPreferenceRules.SafePath(sourcePath))
                return Fail(LocalFailure.InvalidInput);
            using var input = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.Length is <= 0 or > MaxBytes) return Fail(LocalFailure.InvalidInput);
            data = new byte[(int)input.Length];
            input.ReadExactly(data);
            if (input.ReadByte() != -1) return Fail(LocalFailure.Conflict);
            return Parse(data, includeFolder, includeDevice);
        }
        catch (FileNotFoundException) { return Fail(LocalFailure.Missing); }
        catch (DirectoryNotFoundException) { return Fail(LocalFailure.Missing); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        { return Fail(LocalFailure.Unavailable); }
        finally { if (data is not null) CryptographicOperations.ZeroMemory(data); }
    }

    public static LocalResult<LegacyImportDraft> Parse(ReadOnlyMemory<byte> source, bool includeFolder = false, bool includeDevice = false)
    {
        if (source.Length is <= 0 or > MaxBytes) return Fail(LocalFailure.InvalidInput);
        try
        {
            using var doc = JsonDocument.Parse(source, new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            if (!UniqueObject(root)) return Fail(LocalFailure.Corrupt);

            int rejected = 0, skipped = 0;
            ThemePreference? theme = null;
            bool? compact = null;
            string? workspace = null, folder = null, device = null;
            var updates = ImmutableDictionary.CreateBuilder<string, LocalUpdateMode>(StringComparer.Ordinal);

            foreach (var item in root.EnumerateObject())
            {
                // Existing legacy Store calls SharedPreferences.getString; structured values are
                // JSON strings inside the outer preference dictionary, not direct JSON objects.
                if (!item.Name.StartsWith(Prefix, StringComparison.Ordinal)) { skipped++; continue; }
                var key = item.Name[Prefix.Length..];
                if (key == "settings")
                {
                    if (ParseObjectString(item.Value) is JsonElement settings &&
                        settings.TryGetProperty("theme", out var t) && TryTheme(t, out var parsed))
                        theme = parsed;
                    else rejected++;
                }
                else if (key == "sidebar-pinned")
                {
                    var value = String(item.Value);
                    if (value is "yes" or "no") compact = value == "no";
                    else rejected++;
                }
                else if (key == "workspace-last")
                {
                    var value = String(item.Value);
                    if (value == "home") workspace = "home";
                    else if (value is not null && LocalPreferenceRules.ToolIds.Contains(value)) workspace = "tools/" + value;
                    else rejected++;
                }
                else if (key == "updates")
                {
                    if (ParseObjectString(item.Value) is not JsonElement preferences ||
                        !preferences.TryGetProperty("modes", out var modes) || !UniqueObject(modes))
                    { rejected++; continue; }
                    foreach (var mode in modes.EnumerateObject())
                    {
                        if (!LocalPreferenceRules.ToolIds.Contains(mode.Name)) { rejected++; continue; }
                        var value = String(mode.Value);
                        if (value is "ask" or "automatic") updates.Add(mode.Name, value == "ask" ? LocalUpdateMode.Ask : LocalUpdateMode.Automatic);
                        else rejected++;
                    }
                }
                else if (key == "folder-manager-folder" && includeFolder)
                {
                    var value = String(item.Value);
                    if (value is not null && LocalPreferenceRules.FolderReference(value)) folder = value;
                    else rejected++;
                }
                else if (key == "device" && includeDevice)
                {
                    var value = String(item.Value);
                    if (value is not null && LocalPreferenceRules.DeviceId(value)) device = value;
                    else rejected++;
                }
                else skipped++;
            }

            return new LocalResult<LegacyImportDraft>.Success(new(theme, compact, workspace,
                updates.ToImmutable(), folder, device, rejected, skipped));
        }
        catch (JsonException) { return Fail(LocalFailure.Corrupt); }
    }

    private static string? String(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement? ParseObjectString(JsonElement value)
    {
        string? text = String(value);
        if (text is null || text.Length > 8192) return null;
        try
        {
            using var nested = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 8 });
            return UniqueObject(nested.RootElement) ? nested.RootElement.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool UniqueObject(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return false;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in element.EnumerateObject()) if (!keys.Add(item.Name)) return false;
        return true;
    }

    private static bool TryTheme(JsonElement value, out ThemePreference theme)
    {
        theme = String(value) switch
        {
            "system" => ThemePreference.System, "light" => ThemePreference.Light, "dark" => ThemePreference.Dark,
            _ => (ThemePreference)(-1)
        };
        return Enum.IsDefined(theme);
    }

    private static LocalResult<LegacyImportDraft> Fail(LocalFailure code) => new LocalResult<LegacyImportDraft>.Failure(code);
}

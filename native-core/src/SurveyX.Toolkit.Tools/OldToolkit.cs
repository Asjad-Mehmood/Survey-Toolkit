using System.Text.Json;
using System.Text.Json.Nodes;

namespace SurveyX.Toolkit.Tools;

/// <summary>Carries over what the current (Flutter) Survey Toolkit remembers on this PC, once: the update
/// choice for each tool, the Project Folder Manager folder, recent activity, the PC's id, versions Windows
/// blocked, the last feed, and light or dark. Flutter keeps these in
/// %APPDATA%\Excel to KML\Survey Toolkit\shared_preferences.json as "flutter.toolkit.&lt;key&gt;" strings.
/// Nothing already set in the new Toolkit is overwritten, and the old file is only read.</summary>
public static class OldToolkit
{
    public const string DoneKey = "imported-old-toolkit";
    private const string Prefix = "flutter.toolkit.";
    private const long MaxBytes = 4 * 1024 * 1024;
    /// <summary>Kept as they are: the same keys and formats in both Toolkits.</summary>
    internal static readonly string[] SameKeys = ["updates", "folder-manager-folder", "activity", "device", "windows-blocked", "feed", "checked"];

    public static string PrefsFile(string appData) => Path.Combine(appData, "Excel to KML", "Survey Toolkit", "shared_preferences.json");

    /// <summary>What was carried over: the setting keys, and the sign-in token if there was one (to be
    /// checked with the website and then kept in Windows' protected storage, never in the store).</summary>
    public sealed record Result(IReadOnlyList<string> Keys, string? SignInToken);

    /// <summary>Reads the old file once; later calls do nothing.</summary>
    public static Result ImportOnce(ToolkitStore store, string appData)
    {
        if (store.Read(DoneKey) is not null) return new([], null);
        string? json = null;
        try
        {
            var file = new FileInfo(PrefsFile(appData));
            if (file.Exists && file.Length is > 0 and <= MaxBytes) json = File.ReadAllText(file.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        var r = json is null ? new Result([], null) : Import(store, json);
        store.Write(DoneKey, DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        return r;
    }

    internal static Result Import(ToolkitStore store, string json)
    {
        JsonObject? prefs;
        try { prefs = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return new([], null); }
        if (prefs is null) return new([], null);
        string? Old(string key) => prefs.TryGetPropertyValue(Prefix + key, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : null;

        var keys = new List<string>();
        foreach (var key in SameKeys)
            if (Old(key) is { Length: > 0 } v && store.Read(key) is null) { store.Write(key, v); keys.Add(key); }

        string? theme = Obj(Old("settings"))?["theme"] is JsonValue th && th.TryGetValue<string>(out var name) ? name : null;
        if (store.Read("theme") is null && theme is "dark" or "light") { store.Write("theme", theme); keys.Add("theme"); }

        // the community invitation is shown once per person: not again in the new Toolkit
        if (store.Read("community-intro") is null && prefs.TryGetPropertyValue("flutter.sx.community.intro", out var seen) && seen is JsonValue sv && sv.TryGetValue<bool>(out bool was) && was)
        { store.Write("community-intro", "shown"); keys.Add("community-intro"); }

        string? token = Obj(Old("account"))?["token"] is JsonValue t && t.TryGetValue<string>(out var tok) && tok.Length is > 10 and < 4096 ? tok : null;
        return new(keys, token);
    }

    private static JsonObject? Obj(string? raw)
    {
        if (raw is null) return null;
        try { return JsonNode.Parse(raw) as JsonObject; }
        catch (JsonException) { return null; }
    }
}

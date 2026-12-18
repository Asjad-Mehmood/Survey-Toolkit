using System.Text.Json;
using System.Text.Json.Nodes;

namespace SurveyX.Toolkit.Tools;

/// <summary>What the Toolkit remembers on this PC (lib/src/state/store.dart): string values by key, kept
/// in one JSON file written atomically. A file that can't be read or written leaves it working from memory.</summary>
public sealed class ToolkitStore
{
    private readonly string? _file;
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>A store that forgets everything when the program closes: tests and blocked storage.</summary>
    public static ToolkitStore Memory() => new(null);

    public ToolkitStore(string? file)
    {
        _file = file;
        if (file is null) return;
        try
        {
            if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject o)
                foreach (var (k, v) in o)
                    if (v is JsonValue s && s.TryGetValue(out string? text)) _values[k] = text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }

    public string? Read(string key)
    {
        lock (_gate) return _values.TryGetValue(key, out var v) ? v : null;
    }

    public void Write(string key, string value)
    {
        lock (_gate)
        {
            _values[key] = value;
            Save();
        }
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            if (_values.Remove(key)) Save();
        }
    }

    public JsonObject? ReadJson(string key)
    {
        string? raw = Read(key);
        if (raw is null) return null;
        try { return JsonNode.Parse(raw) as JsonObject; }
        catch (JsonException) { return null; }
    }

    public void WriteJson(string key, JsonObject value) => Write(key, value.ToJsonString());

    private void Save()
    {
        if (_file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var o = new JsonObject();
            foreach (var (k, v) in _values) o[k] = v;
            string temp = _file + ".tmp";
            File.WriteAllText(temp, o.ToJsonString());
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // kept for this session only
    }
}

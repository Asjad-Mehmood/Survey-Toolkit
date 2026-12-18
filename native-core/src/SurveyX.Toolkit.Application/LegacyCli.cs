using System.Collections.Immutable;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Application;

/// <summary>Safe isolated CLI parser and result formatting. Never runs an installer, writes a
/// file, opens an account, modifies startup, or accesses the registry. Dispatch belongs to
/// later Windows service phases. Conflicting commands are rejected instead of precedence guessing.</summary>
public static class LegacyCli
{
    private static readonly string[] Commands =
        ["detect", "install", "uninstall", "auto-update", "start-with-windows", "app-code"];

    private static readonly HashSet<string> SignInTools = new(StringComparer.Ordinal)
        { "excel-to-kml", "traverse", "slope", "auto-draft" };

    public static CliParseResult Parse(IEnumerable<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        bool sawUnknown = false;
        foreach (string arg in args)
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                sawUnknown = true;
                continue;
            }
            var pair = arg[2..].Split('=', 2);
            if (!Commands.Contains(pair[0], StringComparer.Ordinal) &&
                pair[0] is not ("feed" or "result" or "ask"))
            {
                sawUnknown = true;
                continue;
            }
            if (!options.TryAdd(pair[0], pair.Length == 2 ? pair[1] : null))
                return new(CliParseState.Invalid);
        }

        var commands = Commands.Where(options.ContainsKey).ToArray();
        if (commands.Length == 0) return new(CliParseState.NotCommand);
        if (sawUnknown || commands.Length != 1) return new(CliParseState.Invalid);
        var command = commands[0];
        var target = options[command];
        string? feed = options.GetValueOrDefault("feed"), result = options.GetValueOrDefault("result");
        if (options.Any(p => p.Key != "auto-update" && string.IsNullOrWhiteSpace(p.Value)))
            return new(CliParseState.Invalid);
        if (options.ContainsKey("auto-update") && target is not null) return new(CliParseState.Invalid);
        var ask = options.TryGetValue("ask", out var list) ?
            list!.Split(',').ToImmutableArray() : ImmutableArray<string>.Empty;
        bool ValidTool(string? id) => ModuleCatalog.BuiltIn.Any(m => m.Id == id);
        if (ask.Any(id => !ValidTool(id)) || (ask.Length != 0 && command != "auto-update"))
            return new(CliParseState.Invalid);

        var action = command switch
        {
            "detect" when feed is null && result is null => CliAction.Detect,
            "install" when feed is not null && ValidTool(target) => CliAction.Install,
            "uninstall" when feed is not null && ValidTool(target) => CliAction.Uninstall,
            "auto-update" when feed is not null => CliAction.AutoUpdate,
            "start-with-windows" when feed is null && target is "on" or "off" => CliAction.Startup,
            "app-code" when feed is null && target is not null && SignInTools.Contains(target) => CliAction.AppCode,
            _ => (CliAction?)null
        };
        return action is CliAction valid
            ? new(CliParseState.Valid, new(valid, target, feed, result, ask))
            : new(CliParseState.Invalid);
    }

    // Preserve the legacy wire shape without any execution or file I/O.
    public static (int ExitCode, string Json) PackageResult(bool ok, bool blocked, string message, string? version) =>
        (ok ? 0 : blocked ? 3 : 1,
            JsonSerializer.Serialize(new { ok, blocked, message, version }));

    public static (int ExitCode, string Json) StartupResult(bool ok, bool on) =>
        (ok ? 0 : 1, JsonSerializer.Serialize(new { ok, on }));

    public static (int ExitCode, string Json) AppCodeResult(string? code) =>
        (code is null ? 1 : 0, JsonSerializer.Serialize(new { code }));
}

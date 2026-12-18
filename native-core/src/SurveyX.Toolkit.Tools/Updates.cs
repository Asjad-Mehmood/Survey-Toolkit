using System.Collections.Immutable;

namespace SurveyX.Toolkit.Tools;

/// <summary>Automatic (the default): a new version is installed as soon as it is seen, when the tool is
/// closed. Ask me: the card shows Update and nothing happens until it is pressed (lib/src/update/update_prefs.dart).</summary>
public enum UpdateMode { Automatic, Ask }

/// <summary>Why a tool with a new version isn't updated by itself now.</summary>
public enum Waits
{
    AskMe,
    /// <summary>Opens itself after a silent install: updated when opened from the Toolkit.</summary>
    UntilOpened,
    /// <summary>The website couldn't check the download just now.</summary>
    NoDownload,
    /// <summary>Failed too often at this version: the user presses Update.</summary>
    GaveUp,
}

public sealed record UpdatePlan(ImmutableArray<FeedTool> Now, ImmutableDictionary<string, Waits> Waiting);

public static class UpdateRules
{
    public static string Label(this UpdateMode m) => m == UpdateMode.Automatic ? "Automatic" : "Ask me";

    /// <summary>Which installed tools with a new version to update now. A tool not on this PC is never installed by itself.</summary>
    public static UpdatePlan Plan(IEnumerable<FeedTool> tools, Func<string, Installed?> installed, Func<string, UpdateMode> modeOf,
        bool autocad = true, IReadOnlyDictionary<string, string>? gaveUp = null)
    {
        var now = ImmutableArray.CreateBuilder<FeedTool>();
        var waiting = ImmutableDictionary.CreateBuilder<string, Waits>();
        foreach (var t in tools)
        {
            if (ToolStatus.StateOf(t, installed(t.Id), autocad) != ToolState.UpdateAvailable) continue;
            if (modeOf(t.Id) == UpdateMode.Ask) waiting[t.Id] = Waits.AskMe;
            else if (t.Download is null) waiting[t.Id] = Waits.NoDownload;
            else if (gaveUp is not null && gaveUp.TryGetValue(t.Id, out var v) && v == t.Version) waiting[t.Id] = Waits.GaveUp;
            else if (t.Install.OpensAfterSilentInstall) waiting[t.Id] = Waits.UntilOpened;
            else now.Add(t);
        }
        return new UpdatePlan(now.ToImmutable(), waiting.ToImmutable());
    }

    /// <summary>A tool to update on the way to opening it (Automatic, and it opens itself after its installer).</summary>
    public static bool UpdatesWhenOpened(FeedTool t, ToolState state, UpdateMode mode) =>
        state == ToolState.UpdateAvailable && mode == UpdateMode.Automatic && t.Install.OpensAfterSilentInstall && t.Download is not null;

    /// <summary>The notification after automatic updates: "Slope Calculator updated to 1.0.3".</summary>
    public static string? UpdatedText(IReadOnlyList<(string Name, string Version)> done) => done.Count switch
    {
        0 => null,
        1 => $"{done[0].Name} updated to {done[0].Version}",
        _ => "Updated: " + string.Join(", ", done.Select(d => $"{d.Name} {d.Version}")),
    };
}

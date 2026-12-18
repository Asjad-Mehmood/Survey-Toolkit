namespace SurveyX.Toolkit.Tools;

/// <summary>Automatic updates (lib/src/update/auto_update.dart): when the Toolkit starts and every few hours it
/// reads the feed, looks on this PC and updates each tool set to Automatic, one at a time, exactly as the Update
/// button does. A tool that is open is tried again later; after three failures at one version it stops trying
/// and says so once; a version Windows blocked is never tried again by itself; when the user is installing
/// something themselves, the rest waits for the next check.</summary>
public sealed class AutoUpdater(ToolkitModel model, Action<string, string> notify, int maxTries = 3)
{
    private readonly Dictionary<string, int> _failures = new(StringComparer.Ordinal);
    /// <summary>tool id → the version it stopped trying.</summary>
    public Dictionary<string, string> GaveUp { get; } = new(StringComparer.Ordinal);
    public bool Updating { get; private set; }
    public DateTimeOffset? LastCheck { get; private set; }
    /// <summary>A tool was open at the last attempt: try again after a while.</summary>
    public bool RetrySoon { get; private set; }

    /// <summary>Reads the feed, looks on this PC, then updates what is due.</summary>
    public async Task<IReadOnlyList<(FeedTool Tool, JobResult Result)>> CheckAsync(CancellationToken token = default)
    {
        await model.RefreshAsync(token).ConfigureAwait(false);
        LastCheck = DateTimeOffset.Now;
        return await UpdateDueAsync(token).ConfigureAwait(false);
    }

    /// <summary>Updates each tool that is due, one at a time; what was done.</summary>
    public async Task<IReadOnlyList<(FeedTool Tool, JobResult Result)>> UpdateDueAsync(CancellationToken token = default)
    {
        if (Updating || model.Installer is null) return [];
        Updating = true;
        RetrySoon = false;
        var results = new List<(FeedTool, JobResult)>();
        try
        {
            var gaveUp = new Dictionary<string, string>(model.WindowsBlocked, StringComparer.Ordinal);
            foreach (var (k, v) in GaveUp) gaveUp[k] = v;
            var plan = UpdateRules.Plan(model.Tools, model.InstalledOf, model.ModeOf, model.HasAutocad, gaveUp);
            foreach (var t in plan.Now)
            {
                if (model.JobRunning || token.IsCancellationRequested) break; // the user started something
                var r = await model.InstallAsync(t, automatic: true, token).ConfigureAwait(false);
                results.Add((t, r));
                string key = $"{t.Id}@{t.Version}";
                if (r.Blocked) RetrySoon = true;
                else if (r.Ok) _failures.Remove(key);
                else
                {
                    int n = _failures[key] = _failures.GetValueOrDefault(key) + 1;
                    if (n >= maxTries && t.Version is not null)
                    {
                        GaveUp[t.Id] = t.Version;
                        notify($"{t.Name} wasn't updated", $"The Toolkit tried {n} times. Open the Survey Toolkit to see why and update it there.");
                    }
                }
            }
        }
        finally { Updating = false; }
        if (UpdateRules.UpdatedText([.. results.Where(x => x.Item2.Ok).Select(x => (x.Item1.Name, x.Item2.Version ?? x.Item1.Version ?? ""))]) is { } text)
            notify("Survey Toolkit", text);
        return results;
    }
}

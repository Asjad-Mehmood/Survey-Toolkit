using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SurveyX.Toolkit.Tools;

/// <summary>A call to the website that failed: no Status means it couldn't be reached.</summary>
public sealed class ToolkitApiException(string message, int? status = null) : Exception(message)
{
    public int? Status { get; } = status;
}

/// <summary>The website calls the tools page makes. The Windows program passes the signed-in account's.</summary>
public interface IToolkitApi
{
    /// <summary>GET /api/toolkit/feed.</summary>
    Task<JsonNode?> GetFeedAsync(CancellationToken token);
    /// <summary>Testers only report what this PC has (/api/toolkit/event).</summary>
    bool IsTester { get; }
    Task ReportAsync(JsonObject body, CancellationToken token);
    /// <summary>A one-use sign-in code for a program with its own sign-in, or null.</summary>
    Task<string?> AppCodeAsync(string toolId, CancellationToken token);
}

/// <summary>One line of Recent activity: a tool, what happened (installed, updated, uninstalled, failed, opened), the version and when.</summary>
public sealed record ActivityEntry(string ToolId, string Name, string Action, DateTimeOffset At, string? Version)
{
    public static ActivityEntry? From(JsonNode? j)
    {
        if (j is not JsonObject o) return null;
        if (FeedDownload.Str(o["tool"]) is not { } id || FeedDownload.Str(o["name"]) is not { } name ||
            FeedDownload.Str(o["action"]) is not { } action || !DateTimeOffset.TryParse(FeedDownload.Str(o["at"]), out var at)) return null;
        string? v = FeedDownload.Str(o["version"]);
        return new ActivityEntry(id, name, action, at, string.IsNullOrEmpty(v) ? null : v);
    }

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["tool"] = ToolId, ["name"] = Name, ["action"] = Action, ["at"] = At.ToString("O") };
        if (Version is not null) o["version"] = Version;
        return o;
    }
}

/// <summary>The tools page's state (lib/src/toolkit/toolkit_model.dart): the feed, what is installed on this
/// PC, each tool's status, and the install, update or uninstall in progress (one at a time).</summary>
public sealed partial class ToolkitModel
{
    /// <summary>Programs with a sign-in of their own: opened from the Toolkit with a one-use code (--signin-code=).</summary>
    public static readonly ImmutableHashSet<string> SignsInFromToolkit = ["excel-to-kml", "traverse", "slope", "auto-draft"];

    private const string FeedKey = "feed", CheckedKey = "checked", DeviceKey = "device", WindowsBlockedKey = "windows-blocked",
        ActivityKey = "activity", UpdatesKey = "updates";
    public const string FolderKey = "folder-manager-folder";

    private readonly IToolkitApi _api;
    private readonly IDetector _detector;
    private readonly Func<string, IReadOnlyList<string>, string, Task> _start;
    private readonly Dictionary<string, Installed> _installed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UpdateMode> _modes = new(StringComparer.Ordinal);
    private Feed? _feed;
    private bool _autocad = true;

    public ToolkitModel(IToolkitApi api, ToolkitStore store, IDetector detector, ToolInstaller? installer,
        Func<string, IReadOnlyList<string>, string, Task> start, string appVersion)
    {
        _api = api;
        Store = store;
        _detector = detector;
        Installer = installer;
        _start = start;
        AppVersion = appVersion;
        if (Feed.From(store.ReadJson(FeedKey)) is { } kept)
        {
            _feed = kept;
            FromKept = true;
        }
        CheckedAt = DateTimeOffset.TryParse(store.Read(CheckedKey), out var at) ? at : null;
        if (store.ReadJson(UpdatesKey)?["modes"] is JsonObject modes)
            foreach (var (k, v) in modes)
                if (FeedDownload.Str(v) is { } m && Enum.TryParse<UpdateMode>(m, ignoreCase: true, out var mode)) _modes[k] = mode;
    }

    /// <summary>Something on the page changed. Raised on whichever thread did it; the UI moves it to its own.</summary>
    public event Action? Changed;
    private void Notify() => Changed?.Invoke();

    public ToolkitStore Store { get; }
    /// <summary>null: install and uninstall aren't offered (look only).</summary>
    public ToolInstaller? Installer { get; }
    public string AppVersion { get; }

    /// <summary>The tools: from the website's feed, or the built-in list before it has been reached.</summary>
    public ImmutableArray<FeedTool> Tools => _feed?.Tools ?? BuiltInTools.All;
    /// <summary>The feed shown was kept from an earlier check (no connection now).</summary>
    public bool FromKept { get; private set; }
    public bool NoFeed => _feed is null;
    public DateTimeOffset? CheckedAt { get; private set; }
    public bool Busy { get; private set; }
    public string? Problem { get; private set; }
    public bool HasAutocad => _autocad;

    public Installed? InstalledOf(string id) => _installed.TryGetValue(id, out var i) ? i : null;
    public ToolState StateOfTool(FeedTool t) => ToolStatus.StateOf(t, InstalledOf(t.Id), _autocad);
    public int CountIn(ToolState s) => Tools.Count(t => StateOfTool(t) == s);
    public string? FolderManagerFolder => Store.Read(FolderKey);

    // ------------------------------------------------------------------ update choices

    public UpdateMode ModeOf(string toolId) => _modes.TryGetValue(toolId, out var m) ? m : UpdateMode.Automatic;

    public void SetMode(string toolId, UpdateMode mode)
    {
        if (ModeOf(toolId) == mode) return;
        _modes[toolId] = mode;
        var o = new JsonObject();
        foreach (var (k, v) in _modes) o[k] = v == UpdateMode.Automatic ? "automatic" : "ask";
        Store.WriteJson(UpdatesKey, new JsonObject { ["modes"] = o });
        Notify();
    }

    // ------------------------------------------------------------------ checking

    /// <summary>This PC's id for the website: made once, kept.</summary>
    public string DeviceId
    {
        get
        {
            string? kept = Store.Read(DeviceKey);
            if (kept is not null && DeviceIdPattern().IsMatch(kept)) return kept;
            string id = "pc-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
            Store.Write(DeviceKey, id);
            return id;
        }
    }

    /// <summary>Reads the feed and looks on this PC again.</summary>
    public async Task RefreshAsync(CancellationToken token = default)
    {
        if (Busy) return;
        Busy = true;
        Problem = null;
        Notify();
        try
        {
            try
            {
                var j = await _api.GetFeedAsync(token).ConfigureAwait(false);
                if (Feed.From(j) is not { } feed)
                    Problem = "The tool list from surveyxdigital.com could not be read. This Toolkit may need an update.";
                else
                {
                    _feed = feed;
                    FromKept = false;
                    Store.Write(FeedKey, j!.ToJsonString());
                    CheckedAt = DateTimeOffset.Now;
                    Store.Write(CheckedKey, CheckedAt.Value.ToString("O"));
                }
            }
            catch (ToolkitApiException e)
            {
                Problem = e.Status is null ? "No connection to surveyxdigital.com. Showing what was known at the last check." : e.Message;
                if (_feed is not null) FromKept = true;
            }
            await DetectAsync().ConfigureAwait(false);
            _ = ReportAsync([], CancellationToken.None);
        }
        finally
        {
            Busy = false;
            Notify();
        }
    }

    /// <summary>Looks on this PC for each tool.</summary>
    public async Task DetectAsync()
    {
        _autocad = await _detector.HasAutocadAsync().ConfigureAwait(false);
        foreach (var t in Tools)
        {
            try { _installed[t.Id] = await _detector.FindAsync(t).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _installed[t.Id] = Installed.None; }
        }
        Notify();
    }

    /// <summary>What this PC has, for Admin → Toolkit (testers only). Problems are ignored: it is sent again next time.</summary>
    public async Task ReportAsync(IReadOnlyList<JsonObject> events, CancellationToken token)
    {
        if (!_api.IsTester) return;
        var tools = new JsonObject();
        foreach (var t in Tools) tools[t.Id] = InstalledOf(t.Id)?.Version ?? "";
        var body = new JsonObject
        {
            ["device"] = new JsonObject
            {
                ["id"] = DeviceId,
                ["name"] = Safe(() => Environment.MachineName),
                ["windows"] = Safe(() => Environment.OSVersion.VersionString),
                ["toolkitVersion"] = AppVersion,
                ["tools"] = tools,
            },
            ["events"] = new JsonArray([.. events.Select(e => (JsonNode)e.DeepClone())]),
        };
        try { await _api.ReportAsync(body, token).ConfigureAwait(false); }
        catch (ToolkitApiException) { } // offline or refused: the next check sends it again
    }

    private static string Safe(Func<string> read)
    {
        try { return read(); }
        catch (InvalidOperationException) { return ""; }
    }

    // ------------------------------------------------------------------ Windows blocked

    /// <summary>tool id → the version whose installer Windows blocked on this PC. Nothing tries that
    /// version again by itself; pressing Install or Update does, once.</summary>
    public IReadOnlyDictionary<string, string> WindowsBlocked =>
        (Store.ReadJson(WindowsBlockedKey) ?? []).Select(e => (e.Key, V: FeedDownload.Str(e.Value)))
            .Where(e => e.V is not null).ToDictionary(e => e.Key, e => e.V!, StringComparer.Ordinal);

    private bool BlockedNow(FeedTool t) => t.Version is not null && WindowsBlocked.TryGetValue(t.Id, out var v) && v == t.Version;

    private void NoteWindowsBlocked(FeedTool t, JobResult r)
    {
        var m = WindowsBlocked.ToDictionary(StringComparer.Ordinal);
        if (r.ByWindows && t.Version is not null) m[t.Id] = t.Version;
        else if (r.Ok) m.Remove(t.Id);
        else return;
        var o = new JsonObject();
        foreach (var (k, v) in m) o[k] = v;
        Store.WriteJson(WindowsBlockedKey, o);
    }

    // ------------------------------------------------------------------ opening

    /// <summary>Opening it from the Toolkit updates it first (Automatic, and its installer opens it anyway).</summary>
    public bool UpdatesOnOpen(FeedTool t) =>
        Installer is not null && !JobRunning && !BlockedNow(t) && UpdateRules.UpdatesWhenOpened(t, StateOfTool(t), ModeOf(t.Id));

    /// <summary>Opens an installed program; one that updates on open is updated first, and its installer opens the new version.</summary>
    public async Task<bool> OpenAsync(FeedTool t, CancellationToken token = default)
    {
        if (UpdatesOnOpen(t))
        {
            var r = await InstallAsync(t, automatic: true, token).ConfigureAwait(false);
            if (r.Ok) return true; // open, or the update failed: the version that is there opens
        }
        string? program = InstalledOf(t.Id)?.Program;
        if (program is null || !File.Exists(program)) return false;
        string? code = SignsInFromToolkit.Contains(t.Id) ? await _api.AppCodeAsync(t.Id, token).ConfigureAwait(false) : null;
        try { await _start(program, code is null ? [] : [$"--signin-code={code}"], Path.GetDirectoryName(program)!).ConfigureAwait(false); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return false; }
        _ = ReportAsync([new JsonObject { ["tool"] = t.Id, ["action"] = "opened", ["to"] = InstalledOf(t.Id)?.Version ?? "" }], CancellationToken.None);
        return true;
    }

    /// <summary>The user points at the Project Folder Manager they unzipped themselves.</summary>
    public async Task SetFolderManagerFolderAsync(string folder)
    {
        Store.Write(FolderKey, folder);
        foreach (var t in Tools.Where(t => t.Install.Kind == "zip")) _installed[t.Id] = await _detector.FindAsync(t).ConfigureAwait(false);
        Notify();
    }

    // ------------------------------------------------------------------ recent activity

    /// <summary>What the Toolkit did on this PC, newest first; the last 30.</summary>
    public ImmutableArray<ActivityEntry> Activity =>
        Store.ReadJson(ActivityKey)?["items"] is JsonArray a ? [.. a.Select(ActivityEntry.From).OfType<ActivityEntry>()] : [];

    private void LogActivity(FeedTool t, string action, string? version)
    {
        var items = new JsonArray([new ActivityEntry(t.Id, t.Name, action, DateTimeOffset.Now, version).ToJson(),
            .. Activity.Take(29).Select(a => (JsonNode)a.ToJson())]);
        Store.WriteJson(ActivityKey, new JsonObject { ["items"] = items });
    }

    // ------------------------------------------------------------------ install, update, uninstall

    /// <summary>The tool with a job running, and how far it is.</summary>
    public string? JobTool { get; private set; }
    public JobProgress? JobProgress { get; private set; }
    /// <summary>The last job's result on each tool's card, until the next one.</summary>
    public Dictionary<string, JobResult> Results { get; } = new(StringComparer.Ordinal);
    public bool JobRunning => JobTool is not null;

    public bool CanInstall(FeedTool t) => Installer is not null && t.Download is not null && t.Version is not null && !JobRunning;

    public string? CannotUninstall(FeedTool t) =>
        Installer is null || InstalledOf(t.Id) is not { } i ? "Not available" : Installer.CannotUninstall(t, i);

    /// <summary>Installs or updates a tool; automatic when nobody pressed Update.</summary>
    public async Task<JobResult> InstallAsync(FeedTool t, bool automatic = false, CancellationToken token = default)
    {
        if (automatic && BlockedNow(t)) return JobResult.Failed(ToolInstaller.WindowsBlockedText(t.Name), byWindows: true);
        var before = InstalledOf(t.Id);
        var current = before is { Found: true } ? before : null;
        string? from = current?.Version;
        var r = await JobAsync(t, inst => inst.InstallAsync(t, current, Progress, token), r =>
        {
            var e = new JsonObject
            {
                ["tool"] = t.Id, ["action"] = r.Ok ? (from is null ? "installed" : "updated") : "failed",
                ["from"] = from ?? "", ["to"] = r.Version ?? t.Version ?? "",
            };
            if (!r.Ok || automatic) e["message"] = string.Join(": ", new[] { automatic ? "automatic" : null, r.Ok ? null : r.Message }.OfType<string>());
            return e;
        }, showBlocked: !automatic).ConfigureAwait(false);
        NoteWindowsBlocked(t, r);
        return r;
    }

    public Task<JobResult> UninstallAsync(FeedTool t, CancellationToken token = default)
    {
        var before = InstalledOf(t.Id) ?? Installed.None;
        return JobAsync(t, inst => inst.UninstallAsync(t, before, token), r =>
        {
            var e = new JsonObject { ["tool"] = t.Id, ["action"] = r.Ok ? "uninstalled" : "failed", ["from"] = before.Version ?? "" };
            if (!r.Ok) e["message"] = "uninstall: " + r.Message;
            return e;
        });
    }

    private void Progress(JobProgress p)
    {
        JobProgress = p;
        Notify();
    }

    private async Task<JobResult> JobAsync(FeedTool t, Func<ToolInstaller, Task<JobResult>> work, Func<JobResult, JsonObject> evt, bool showBlocked = true)
    {
        if (Installer is not { } inst) return JobResult.Failed("Installing isn't available in this Toolkit.");
        if (JobRunning) return JobResult.BlockedBy("Another tool is being installed. Wait for it to finish.");
        JobTool = t.Id;
        JobProgress = null;
        Results.Remove(t.Id);
        Notify();
        JobResult r;
        try { r = await work(inst).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { r = JobResult.Failed("Something went wrong: " + e.Message); }
        try { _installed[t.Id] = await _detector.FindAsync(t).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // shown as before; the next check looks again
        if (!r.Blocked || showBlocked) Results[t.Id] = r;
        JobTool = null;
        JobProgress = null;
        Notify();
        if (!r.Blocked)
        {
            var e = evt(r);
            LogActivity(t, FeedDownload.Str(e["action"])!, FeedDownload.Str(e["to"]) is { Length: > 0 } to ? to : FeedDownload.Str(e["from"]));
            _ = ReportAsync([e], CancellationToken.None);
        }
        return r;
    }

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex DeviceIdPattern();
}

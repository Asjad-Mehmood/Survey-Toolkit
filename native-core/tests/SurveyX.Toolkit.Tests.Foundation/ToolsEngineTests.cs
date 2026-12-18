using System.ComponentModel;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using SurveyX.Toolkit.Tools;
using Xunit;

// The engine calls here finish in milliseconds against fakes; their optional tokens are left at default.
#pragma warning disable xUnit1051

namespace SurveyX.Toolkit.Tests.Foundation;

/// <summary>The tools engine ported from the Flutter Toolkit (test/logic_test.dart, installer_test.dart,
/// update_test.dart): the same cases, in a temporary folder with a fake website, registry and installers.</summary>
public sealed class ToolsEngineTests
{
    // ------------------------------------------------------------------ helpers

    internal static byte[] ZipOf(Dictionary<string, string> files)
    {
        using var m = new MemoryStream();
        using (var zip = new ZipArchive(m, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in files)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(Encoding.UTF8.GetBytes(text));
            }
        return m.ToArray();
    }

    internal static string ShaOf(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
    const string RoadProUrl = "https://www.surveyxdigital.com/roadpro/RoadPro.zip";
    const string SlopeUrl = "https://github.com/Asjad-Mehmood/Slope-calculator-/releases/download/v1.0.3/SlopeCalculator-Setup.exe";
    static readonly byte[] SlopeSetup = Encoding.UTF8.GetBytes("pretend SlopeCalculator-Setup.exe 1.0.3");

    static byte[] RoadProZip(string v) => ZipOf(new()
    {
        ["RoadPro.lsp"] = $";;;====\n;;;  RoadPro.lsp\n;;;  Version : {v}      Date : 1-Nov-2026\n(defun c:rdp ())\n",
        ["RP_PAVER.pat"] = "*RP_PAVER\n",
        ["README.txt"] = $"RoadPro {v}\n",
    });

    static FeedTool RoadPro(byte[] zip, string version = "3.5", string? sha = null, long? size = null) => BuiltInTools.All[1] with
    {
        Version = version,
        Download = new FeedDownload(RoadProUrl, "RoadPro.zip", size ?? zip.Length, sha ?? ShaOf(zip)),
    };

    static FeedTool Slope(string version = "1.0.3", string? sha = null, IEnumerable<string>? quiet = null) => BuiltInTools.All[4] with
    {
        Version = version,
        Download = new FeedDownload(SlopeUrl, "SlopeCalculator-Setup.exe", SlopeSetup.Length, sha ?? ShaOf(SlopeSetup)),
        Install = BuiltInTools.All[4].Install with { QuietArgs = quiet is null ? [] : [.. quiet] },
    };

    sealed class Served(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage?>? Override { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            if (Override?.Invoke(req) is { } r) return Task.FromResult(r);
            return Task.FromResult(files.TryGetValue(req.RequestUri!.ToString(), out var b)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(b), RequestMessage = req }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = req });
        }
    }

    /// <summary>A PC in a temporary folder with a fake registry, fake running programs and fake installers.</summary>
    sealed class FakePc : IRegistryReader, IProcessHost, IDisposable
    {
        public readonly string Root = Directory.CreateTempSubdirectory("toolkit-test-").FullName;
        public readonly Places Places;
        public readonly Detector Detector;
        public readonly Dictionary<string, Dictionary<string, string>> Registry = new(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Running = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string[]> Runs = [];
        public readonly List<string> Shortcuts = [];
        public readonly Dictionary<string, byte[]> ServedFiles = [];
        public Func<string, IReadOnlyList<string>, int> OnRun = (_, _) => 0;
        public Exception? RunThrows;

        public FakePc()
        {
            Places = new Places(Path.Combine(Root, "Local"), Path.Combine(Root, "Roaming"));
            Detector = new Detector(Places, this);
        }

        public string SlopeFolder => Path.Combine(Places.LocalAppData, "SlopeCalculator");
        public const string SlopeKey = Detector.UninstallRoot + @"\SlopeCalculator";

        public void InstallSlope(string version)
        {
            Directory.CreateDirectory(SlopeFolder);
            File.WriteAllText(Path.Combine(SlopeFolder, "SlopeCalculator.exe"), "exe");
            File.WriteAllText(Path.Combine(SlopeFolder, "Uninstall.exe"), "uninstall");
            Registry[SlopeKey] = new() { ["DisplayVersion"] = version, ["InstallLocation"] = SlopeFolder };
        }

        public ToolInstaller Installer(Served? served = null) =>
            new(Places, Detector, this, served ?? new Served(ServedFiles)) { WaitForInstall = TimeSpan.FromMilliseconds(300), WaitForUninstall = TimeSpan.FromMilliseconds(300), PollEvery = TimeSpan.FromMilliseconds(20) };

        IReadOnlyDictionary<string, string>? IRegistryReader.Read(string key) => Registry.TryGetValue(key, out var v) ? v : null;
        public Task<int> RunAndWaitAsync(string exe, IReadOnlyList<string> args, CancellationToken token)
        {
            if (RunThrows is not null) throw RunThrows;
            Runs.Add([exe, .. args]);
            return Task.FromResult(OnRun(exe, args));
        }
        public Task<bool> IsRunningAsync(string exeName) => Task.FromResult(Running.Contains(exeName));
        public Task MakeShortcutAsync(string link, string target, string folder)
        {
            Shortcuts.Add(link);
            File.WriteAllText(link, target);
            return Task.CompletedTask;
        }
        public void Dispose() { try { Directory.Delete(Root, recursive: true); } catch (IOException) { } }
    }

    static JsonNode FixtureFeed() => JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "toolkit-feed.json")))!;

    // ------------------------------------------------------------------ versions

    [Fact]
    public void Versions_compare_as_the_products_write_them()
    {
        Assert.True(Versions.IsNewer("4.4.0", "4.3.1"));
        Assert.Equal(0, Versions.Compare("3.4", "3.4.0"));
        Assert.True(Versions.IsNewer("10.0", "9.9.9"));
        Assert.True(Versions.Compare("v1.2", "1.3") < 0);
        Assert.False(Versions.IsNewer("6.2", "6.2"));
        Assert.True(Versions.LooksLikeVersion("4.4.0"));
        Assert.True(Versions.LooksLikeVersion(" v3.4 "));
        Assert.False(Versions.LooksLikeVersion("4.4.0-beta"));
        Assert.False(Versions.LooksLikeVersion("latest"));
        Assert.False(Versions.LooksLikeVersion("1.2.3.4.5"));
    }

    // ------------------------------------------------------------------ feed

    [Fact]
    public void Feed_reads_the_websites_six_tools()
    {
        var feed = Feed.From(FixtureFeed())!;
        Assert.Equal(6, feed.Tools.Length);
        Assert.Equal(BuiltInTools.All.Select(t => t.Id).Order(), feed.Tools.Select(t => t.Id).Order());
        var etk = feed.Tools.Single(t => t.Id == "excel-to-kml");
        Assert.Equal("4.4.0", etk.Version);
        Assert.NotNull(etk.Download);
        Assert.Equal("ExcelToKMLPro", etk.Install.RegistryKey);
        Assert.True(etk.Install.OpensAfterSilentInstall);
        Assert.Equal("autocad-bundle", feed.Tools.Single(t => t.Id == "roadpro").Install.Kind);
    }

    [Fact]
    public void Feed_drops_downloads_from_elsewhere_and_odd_values()
    {
        JsonObject Tool(string url) => new()
        {
            ["id"] = "slope", ["name"] = "Slope", ["platform"] = "Windows", ["page"] = "https://www.surveyxdigital.com/slope-calculation",
            ["version"] = "1.0.3",
            ["download"] = new JsonObject { ["url"] = url, ["file"] = "s.exe", ["sha256"] = new string('a', 64) },
            ["install"] = new JsonObject { ["kind"] = "installer", ["registryKey"] = "SlopeCalculator", ["exe"] = new JsonArray("SlopeCalculator.exe", "..\\evil.exe", "a/b.exe") },
        };
        Assert.NotNull(FeedTool.From(Tool("https://github.com/Asjad-Mehmood/x/releases/download/v1/s.exe"))!.Download);
        Assert.Null(FeedTool.From(Tool("http://www.surveyxdigital.com/s.exe"))!.Download);
        Assert.Null(FeedTool.From(Tool("https://evil.example.com/s.exe"))!.Download);
        Assert.Null(FeedTool.From(Tool("https://github.com/someone-else/x/releases/download/v1/s.exe"))!.Download);
        Assert.Equal(["SlopeCalculator.exe"], FeedTool.From(Tool("https://www.surveyxdigital.com/s.exe"))!.Install.Exe.ToArray());
        var badVersion = Tool("https://www.surveyxdigital.com/s.exe");
        badVersion["version"] = "latest";
        Assert.Null(FeedTool.From(badVersion)!.Version);
        Assert.Null(Feed.From(new JsonObject { ["schema"] = 2, ["tools"] = new JsonArray() }));
        Assert.Null(Feed.From(new JsonObject { ["schema"] = 1, ["tools"] = new JsonArray() }));
    }

    [Fact]
    public void Quiet_install_switches_only_plain_ones_with_S()
    {
        JsonObject Install(params string[] args) => new()
        {
            ["kind"] = "installer", ["registryKey"] = "ExcelToKMLPro", ["opensAfterSilentInstall"] = true,
            ["quietArgs"] = new JsonArray([.. args.Select(a => (JsonNode)a)]),
        };
        var good = InstallInfo.From(Install("/S", "/NOLAUNCH"))!;
        Assert.Equal(["/S", "/NOLAUNCH"], good.QuietArgs.ToArray());
        Assert.False(good.OpensAfterSilentInstall); // updates in the background then
        Assert.Empty(InstallInfo.From(Install("/NOLAUNCH"))!.QuietArgs);
        Assert.Empty(InstallInfo.From(Install("/S", "/D=C:\\x"))!.QuietArgs);
        Assert.True(InstallInfo.From(Install("/S", "& calc"))!.OpensAfterSilentInstall);
    }

    [Fact]
    public void Built_in_list_matches_the_feed()
    {
        var feed = Feed.From(FixtureFeed())!;
        foreach (var t in BuiltInTools.All)
        {
            var f = feed.Tools.SingleOrDefault(x => x.Id == t.Id);
            if (f is null) continue;
            Assert.Equal(f.Install.Kind, t.Install.Kind);
            Assert.Equal(f.Install.RegistryKey, t.Install.RegistryKey);
        }
        Assert.Equal(6, BuiltInTools.All.Length);
        Assert.All(BuiltInTools.All, t => Assert.Null(t.Version));
    }

    // ------------------------------------------------------------------ finding tools

    [Fact]
    public void Reads_versions_from_files_and_registry_paths()
    {
        Assert.Equal("3.4", DetectText.LspVersion(";;;  Version : 3.4    Date : 23-Oct-2026"));
        Assert.Null(DetectText.LspVersion(";;; RoadPro"));
        Assert.Equal("6.2", DetectText.HtaVersion("/*\n   PROJECT FOLDER MANAGER  v6.2\n*/"));
        Assert.Equal(@"C:\Program Files\X", DetectText.Unquote("\"C:\\Program Files\\X\""));
        Assert.Equal(@"C:\X", DetectText.Unquote(@" C:\X "));
    }

    [Fact]
    public async Task Finds_installed_programs_and_their_state()
    {
        using var pc = new FakePc();
        var slope = Slope("1.0.3");
        Assert.False((await pc.Detector.FindAsync(slope)).Found);
        Assert.Equal(ToolState.NotInstalled, ToolStatus.StateOf(slope, await pc.Detector.FindAsync(slope)));
        pc.InstallSlope("1.0.2");
        var i = await pc.Detector.FindAsync(slope);
        Assert.Equal("1.0.2", i.Version);
        Assert.EndsWith("SlopeCalculator.exe", i.Program);
        Assert.Equal(ToolState.UpdateAvailable, ToolStatus.StateOf(slope, i));
        Assert.Equal(ToolState.UpToDate, ToolStatus.StateOf(Slope("1.0.2"), i));
        Assert.Equal(ToolState.Unknown, ToolStatus.StateOf(slope with { Version = null }, i));
        Assert.Equal(ToolState.Checking, ToolStatus.StateOf(slope, null));
        Assert.Equal(ToolState.NeedsAutocad, ToolStatus.StateOf(BuiltInTools.All[1], Installed.None, autocad: false));
        Assert.Equal("Update available", ToolState.UpdateAvailable.Label());
    }

    [Fact]
    public async Task Finds_an_old_folder_manager_copy_so_the_update_is_offered()
    {
        using var pc = new FakePc();
        Directory.CreateDirectory(pc.Places.FolderManager);
        foreach (var n in BuiltInTools.FolderManagerZip.Files)
            File.WriteAllText(Path.Combine(pc.Places.FolderManager, n), n.EndsWith(".hta") ? "PROJECT FOLDER MANAGER  v6.2" : "x");
        var i = await pc.Detector.FindAsync(BuiltInTools.All[3]);
        Assert.Equal("6.2", i.Version);
        Assert.True(i.OldCopy);
    }

    // ------------------------------------------------------------------ RoadPro bundle

    [Fact]
    public async Task RoadPro_installs_as_an_AutoCAD_bundle_and_updates_in_place()
    {
        using var pc = new FakePc();
        var zip = RoadProZip("3.5");
        pc.ServedFiles[RoadProUrl] = zip;
        var r = await pc.Installer().InstallAsync(RoadPro(zip));
        Assert.True(r.Ok, r.Message);
        Assert.Equal("3.5", r.Version);
        Assert.True(File.Exists(Path.Combine(pc.Places.RoadProBundle, "Contents", "RP_PAVER.pat")));
        string xml = File.ReadAllText(Path.Combine(pc.Places.RoadProBundle, "PackageContents.xml"));
        Assert.Contains("LoadOnAutoCADStartup=\"True\"", xml);
        Assert.Contains("AppVersion=\"3.5\"", xml);
        var newer = RoadProZip("3.6");
        pc.ServedFiles[RoadProUrl] = newer;
        r = await pc.Installer().InstallAsync(RoadPro(newer, "3.6"), await pc.Detector.FindAsync(BuiltInTools.All[1]));
        Assert.True(r.Ok, r.Message);
        Assert.Equal("3.6", (await pc.Detector.FindAsync(BuiltInTools.All[1])).Version);
        Assert.False(Directory.Exists(pc.Places.RoadProBundle + ".old"));
        Assert.False(Directory.Exists(pc.Places.RoadProBundle + ".new"));
        Assert.True((await pc.Installer().UninstallAsync(BuiltInTools.All[1], await pc.Detector.FindAsync(BuiltInTools.All[1]))).Ok);
        Assert.False(Directory.Exists(pc.Places.RoadProBundle));
    }

    [Fact]
    public async Task RoadPro_with_AutoCAD_open_is_refused_and_nothing_changes()
    {
        using var pc = new FakePc();
        var zip = RoadProZip("3.5");
        pc.ServedFiles[RoadProUrl] = zip;
        pc.Running.Add("acad.exe");
        var r = await pc.Installer().InstallAsync(RoadPro(zip));
        Assert.True(r.Blocked);
        Assert.Contains("Close AutoCAD", r.Message);
        Assert.False(Directory.Exists(pc.Places.RoadProBundle));
    }

    [Fact]
    public async Task Downloads_that_dont_match_are_deleted_and_nothing_is_installed()
    {
        using var pc = new FakePc();
        var zip = RoadProZip("3.5");
        pc.ServedFiles[RoadProUrl] = zip;
        var r = await pc.Installer().InstallAsync(RoadPro(zip, sha: new string('0', 64)));
        Assert.False(r.Ok);
        Assert.Contains("SHA-256", r.Message);
        Assert.Empty(Directory.GetFiles(pc.Places.Downloads));
        r = await pc.Installer().InstallAsync(RoadPro(zip, size: zip.Length + 10));
        Assert.Contains("incomplete", r.Message);
        Assert.False(Directory.Exists(pc.Places.RoadProBundle));
    }

    [Fact]
    public async Task A_dropped_connection_leaves_no_part_file_and_says_so_plainly()
    {
        using var pc = new FakePc();
        var zip = RoadProZip("3.5");
        var served = new Served(pc.ServedFiles) { Override = _ => throw new HttpRequestException("connection reset") };
        var r = await pc.Installer(served).InstallAsync(RoadPro(zip));
        Assert.False(r.Ok);
        Assert.Contains("The download stopped before it finished", r.Message);
        Assert.True(!Directory.Exists(pc.Places.Downloads) || Directory.GetFiles(pc.Places.Downloads).Length == 0);
    }

    [Fact]
    public async Task A_zip_without_the_expected_files_is_refused_and_names_cant_escape()
    {
        using var pc = new FakePc();
        var bad = ZipOf(new() { ["RoadPro.lsp"] = "Version : 3.5", ["../../evil.txt"] = "x" });
        pc.ServedFiles[RoadProUrl] = bad;
        var r = await pc.Installer().InstallAsync(RoadPro(bad));
        Assert.Contains("missing", r.Message);
        Assert.False(File.Exists(Path.Combine(pc.Root, "evil.txt")));
    }

    // ------------------------------------------------------------------ a program with an installer

    [Fact]
    public async Task Updates_with_the_official_installer_silently()
    {
        using var pc = new FakePc();
        pc.InstallSlope("1.0.2");
        pc.ServedFiles[SlopeUrl] = SlopeSetup;
        pc.OnRun = (_, _) => { pc.Registry[FakePc.SlopeKey]["DisplayVersion"] = "1.0.3"; return 0; };
        var r = await pc.Installer().InstallAsync(Slope(), await pc.Detector.FindAsync(Slope()));
        Assert.True(r.Ok, r.Message);
        Assert.Equal("Slope Calculator is updated to 1.0.3.", r.Message);
        Assert.Single(pc.Runs);
        Assert.Equal(["/S"], pc.Runs[0][1..]);
        Assert.StartsWith(pc.Places.Downloads, pc.Runs[0][0]);
        Assert.False(File.Exists(pc.Runs[0][0])); // the installer is deleted afterwards
        Assert.Contains("installer exit 0", File.ReadAllText(pc.Places.Log));
    }

    [Fact]
    public async Task Quiet_switches_from_the_feed_are_used()
    {
        using var pc = new FakePc();
        pc.ServedFiles[SlopeUrl] = SlopeSetup;
        pc.OnRun = (_, _) => { pc.InstallSlope("1.0.3"); return 0; };
        var r = await pc.Installer().InstallAsync(Slope(quiet: ["/S", "/NOLAUNCH"]));
        Assert.True(r.Ok, r.Message);
        Assert.Equal(["/S", "/NOLAUNCH"], pc.Runs[0][1..]);
    }

    [Fact]
    public async Task An_open_program_is_never_installed_over()
    {
        using var pc = new FakePc();
        pc.InstallSlope("1.0.2");
        pc.ServedFiles[SlopeUrl] = SlopeSetup;
        pc.Running.Add("SlopeCalculator.exe");
        var r = await pc.Installer().InstallAsync(Slope(), await pc.Detector.FindAsync(Slope()));
        Assert.True(r.Blocked);
        Assert.Equal("Close Slope Calculator first, then press Update again.", r.Message);
        Assert.Empty(pc.Runs);
    }

    [Fact]
    public async Task Installer_failures_are_said_plainly()
    {
        using var pc = new FakePc();
        pc.ServedFiles[SlopeUrl] = SlopeSetup;
        pc.OnRun = (_, _) => 2;
        Assert.Contains("stopped (code 2)", (await pc.Installer().InstallAsync(Slope())).Message);
        pc.OnRun = (_, _) => { pc.InstallSlope("1.0.1"); return 0; };
        Assert.Contains("the version found is 1.0.1, not 1.0.3", (await pc.Installer().InstallAsync(Slope())).Message);
        pc.Runs.Clear();
        Assert.Contains("SHA-256", (await pc.Installer().InstallAsync(Slope(sha: new string('1', 64)))).Message);
        Assert.Empty(pc.Runs); // a wrong SHA-256: the installer never runs
        Assert.Contains("can't be checked just now", (await pc.Installer().InstallAsync(Slope() with { Download = null })).Message);
    }

    [Fact]
    public async Task Windows_blocking_an_installer_is_said_plainly_and_marked()
    {
        using var pc = new FakePc();
        pc.ServedFiles[SlopeUrl] = SlopeSetup;
        pc.RunThrows = new Win32Exception(4551, "An Application Control policy has blocked this file.");
        var r = await pc.Installer().InstallAsync(Slope());
        Assert.False(r.Ok);
        Assert.True(r.ByWindows);
        Assert.Contains("Smart App Control", r.Message);
        Assert.True(ToolInstaller.BlockedByWindows(new Win32Exception(1260)));
        Assert.False(ToolInstaller.BlockedByWindows(new Win32Exception(2)));
    }

    [Fact]
    public async Task Uninstall_runs_its_uninstaller_and_waits_until_gone()
    {
        using var pc = new FakePc();
        pc.InstallSlope("1.0.3");
        pc.OnRun = (_, _) => { pc.Registry.Remove(FakePc.SlopeKey); return 0; };
        var r = await pc.Installer().UninstallAsync(Slope(), await pc.Detector.FindAsync(Slope()));
        Assert.True(r.Ok, r.Message);
        Assert.EndsWith("Uninstall.exe", pc.Runs[0][0]);
        pc.InstallSlope("1.0.3");
        pc.OnRun = (_, _) => 0;
        r = await pc.Installer().UninstallAsync(Slope(), await pc.Detector.FindAsync(Slope()));
        Assert.Contains("still listed in Windows", r.Message);
    }

    // ------------------------------------------------------------------ automatic updates

    [Fact]
    public void Which_tools_update_by_themselves()
    {
        var etk = Feed.From(FixtureFeed())!.Tools.Single(t => t.Id == "excel-to-kml");
        var slope = Slope();
        var installed = new Dictionary<string, Installed> { ["slope"] = new("1.0.2"), ["excel-to-kml"] = new("4.3.1") };
        var plan = UpdateRules.Plan([slope, etk, BuiltInTools.All[1]], id => installed.GetValueOrDefault(id), _ => UpdateMode.Automatic);
        Assert.Equal(["slope"], plan.Now.Select(t => t.Id).ToArray());
        Assert.Equal(Waits.UntilOpened, plan.Waiting["excel-to-kml"]); // opens itself after a silent install
        plan = UpdateRules.Plan([slope], id => installed.GetValueOrDefault(id), _ => UpdateMode.Ask);
        Assert.Equal(Waits.AskMe, plan.Waiting["slope"]);
        plan = UpdateRules.Plan([slope], id => installed.GetValueOrDefault(id), _ => UpdateMode.Automatic, gaveUp: new Dictionary<string, string> { ["slope"] = "1.0.3" });
        Assert.Equal(Waits.GaveUp, plan.Waiting["slope"]);
        plan = UpdateRules.Plan([slope with { Download = null }], id => installed.GetValueOrDefault(id), _ => UpdateMode.Automatic);
        Assert.Equal(Waits.NoDownload, plan.Waiting["slope"]);
        Assert.True(UpdateRules.UpdatesWhenOpened(etk, ToolState.UpdateAvailable, UpdateMode.Automatic));
        Assert.Equal("Slope Calculator updated to 1.0.3", UpdateRules.UpdatedText([("Slope Calculator", "1.0.3")]));
        Assert.Equal("Updated: A 1, B 2", UpdateRules.UpdatedText([("A", "1"), ("B", "2")]));
        Assert.Null(UpdateRules.UpdatedText([]));
    }

    // ------------------------------------------------------------------ the model

    sealed class FakeApi(JsonNode? feed) : IToolkitApi
    {
        public JsonNode? Feed { get; set; } = feed;
        public bool Offline { get; set; }
        public bool IsTester { get; set; } = true;
        public List<JsonObject> Reports { get; } = [];
        public Task<JsonNode?> GetFeedAsync(CancellationToken token) =>
            Offline ? throw new ToolkitApiException("offline") : Task.FromResult(Feed?.DeepClone());
        public Task ReportAsync(JsonObject body, CancellationToken token) { lock (Reports) Reports.Add(body); return Task.CompletedTask; }
        public Task<string?> AppCodeAsync(string toolId, CancellationToken token) => Task.FromResult<string?>("code-" + toolId);
    }

    [Fact]
    public async Task Model_checks_installs_remembers_and_reports()
    {
        using var pc = new FakePc();
        var feedJson = new JsonObject { ["schema"] = 1, ["tools"] = new JsonArray(JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new
        {
            id = "slope", name = "Slope Calculator", platform = "Web app and Windows", page = "https://www.surveyxdigital.com/slope-calculation",
            version = "1.0.3",
            download = new { url = SlopeUrl, file = "SlopeCalculator-Setup.exe", size = SlopeSetup.Length, sha256 = ShaOf(SlopeSetup) },
            install = new { kind = "installer", registryKey = "SlopeCalculator", exe = new[] { "SlopeCalculator.exe" } },
        }))) };
        var api = new FakeApi(feedJson);
        string storeFile = Path.Combine(pc.Root, "store.json");
        var started = new List<string>();
        var model = new ToolkitModel(api, new ToolkitStore(storeFile), pc.Detector, pc.Installer(),
            (exe, args, _) => { started.Add(exe + " " + string.Join(' ', args)); return Task.CompletedTask; }, "1.0.0");
        Assert.True(model.NoFeed);
        Assert.Equal(6, model.Tools.Length); // the built-in list before the website is reached
        await model.RefreshAsync();
        Assert.False(model.NoFeed);
        var slope = model.Tools.Single();
        Assert.Equal(ToolState.NotInstalled, model.StateOfTool(slope));
        pc.ServedFiles[SlopeUrl] = SlopeSetup;
        pc.OnRun = (_, _) => { pc.InstallSlope("1.0.3"); return 0; };
        var r = await model.InstallAsync(slope);
        Assert.True(r.Ok, r.Message);
        Assert.Equal(ToolState.UpToDate, model.StateOfTool(slope));
        Assert.Equal("installed", model.Activity[0].Action);
        Assert.True(await model.OpenAsync(slope));
        Assert.Contains("--signin-code=code-slope", started.Single());
        model.SetMode("slope", UpdateMode.Ask);

        // a second start reads what was kept, even offline
        api.Offline = true;
        var again = new ToolkitModel(api, new ToolkitStore(storeFile), pc.Detector, pc.Installer(), (_, _, _) => Task.CompletedTask, "1.0.0");
        Assert.False(again.NoFeed);
        Assert.True(again.FromKept);
        Assert.Equal(UpdateMode.Ask, again.ModeOf("slope"));
        Assert.Equal(model.DeviceId, again.DeviceId);
        Assert.Single(again.Activity);
        await again.RefreshAsync();
        Assert.StartsWith("No connection", again.Problem);
        Assert.Equal(ToolState.UpToDate, again.StateOfTool(again.Tools.Single()));
        await Task.Delay(50);
        lock (api.Reports) Assert.Contains(api.Reports, b => b["events"]!.AsArray().Any(e => e!["action"]!.GetValue<string>() == "installed"));
    }

    [Fact]
    public async Task Model_remembers_a_version_Windows_blocked()
    {
        using var pc = new FakePc();
        pc.ServedFiles[SlopeUrl] = SlopeSetup;
        pc.InstallSlope("1.0.2");
        pc.RunThrows = new Win32Exception(4551);
        var model = new ToolkitModel(new FakeApi(null), ToolkitStore.Memory(), pc.Detector, pc.Installer(), (_, _, _) => Task.CompletedTask, "1");
        var slope = Slope();
        await model.DetectAsync();
        var r = await model.InstallAsync(slope);
        Assert.True(r.ByWindows);
        Assert.Equal("1.0.3", model.WindowsBlocked["slope"]);
        pc.Runs.Clear();
        r = await model.InstallAsync(slope, automatic: true);
        Assert.True(r.ByWindows);
        Assert.Empty(pc.Runs); // not tried again by itself
    }
}

public sealed class AutoUpdaterTests
{
    [Fact]
    public async Task Updates_what_is_due_says_so_and_gives_up_after_three_failures()
    {
        var root = Directory.CreateTempSubdirectory("toolkit-auto-").FullName;
        try
        {
            var places = new Places(Path.Combine(root, "Local"), Path.Combine(root, "Roaming"));
            var reg = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var host = new FakeHost(reg);
            var detector = new Detector(places, host);
            var setup = System.Text.Encoding.UTF8.GetBytes("setup");
            const string url = "https://www.surveyxdigital.com/slope/SlopeCalculator-Setup.exe";
            var feed = new System.Text.Json.Nodes.JsonObject
            {
                ["schema"] = 1,
                ["tools"] = new System.Text.Json.Nodes.JsonArray(System.Text.Json.Nodes.JsonNode.Parse($$$"""
                    {"id":"slope","name":"Slope Calculator","platform":"Windows","page":"https://www.surveyxdigital.com/slope-calculation","version":"1.0.3",
                     "download":{"url":"{{{url}}}","file":"SlopeCalculator-Setup.exe","size":{{{setup.Length}}},"sha256":"{{{ToolsEngineTests.ShaOf(setup)}}}"},
                     "install":{"kind":"installer","registryKey":"SlopeCalculator","exe":["SlopeCalculator.exe"]}}
                    """)),
            };
            void Install(string v) { Directory.CreateDirectory(Path.Combine(root, "slope")); reg[Detector.UninstallRoot + @"\SlopeCalculator"] = new() { ["DisplayVersion"] = v, ["InstallLocation"] = Path.Combine(root, "slope") }; }
            Install("1.0.2");
            var installer = new ToolInstaller(places, detector, host, new OneFile(url, setup)) { WaitForInstall = TimeSpan.FromMilliseconds(100), PollEvery = TimeSpan.FromMilliseconds(10) };
            var model = new ToolkitModel(new StaticApi(feed), ToolkitStore.Memory(), detector, installer, (_, _, _) => Task.CompletedTask, "1");
            var said = new List<string>();
            var auto = new AutoUpdater(model, (title, text) => said.Add(title + ": " + text));

            host.OnRun = () => 1; // the installer fails
            for (int i = 0; i < 3; i++) await auto.CheckAsync();
            Assert.Equal("1.0.3", auto.GaveUp["slope"]);
            Assert.Contains(said, s => s.StartsWith("Slope Calculator wasn't updated"));
            Assert.Empty(await auto.CheckAsync()); // gave up: not tried again by itself

            var fresh = new AutoUpdater(model, (title, text) => said.Add(title + ": " + text));
            host.OnRun = () => { Install("1.0.3"); return 0; };
            var done = await fresh.CheckAsync();
            Assert.True(done.Single().Result.Ok);
            Assert.Contains("Survey Toolkit: Slope Calculator updated to 1.0.3", said);

            model.SetMode("slope", UpdateMode.Ask);
            Install("1.0.2");
            Assert.Empty(await fresh.CheckAsync()); // Ask me: left alone
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    sealed class FakeHost(Dictionary<string, Dictionary<string, string>> reg) : IRegistryReader, IProcessHost
    {
        public Func<int> OnRun { get; set; } = () => 0;
        public IReadOnlyDictionary<string, string>? Read(string key) => reg.TryGetValue(key, out var v) ? v : null;
        public Task<int> RunAndWaitAsync(string exe, IReadOnlyList<string> args, CancellationToken token) => Task.FromResult(OnRun());
        public Task<bool> IsRunningAsync(string exeName) => Task.FromResult(false);
        public Task MakeShortcutAsync(string link, string target, string folder) => Task.CompletedTask;
    }

    sealed class OneFile(string url, byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken t) => Task.FromResult(
            r.RequestUri!.ToString() == url ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes), RequestMessage = r } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    sealed class StaticApi(JsonNode feed) : IToolkitApi
    {
        public bool IsTester => false;
        public Task<JsonNode?> GetFeedAsync(CancellationToken token) => Task.FromResult<JsonNode?>(feed.DeepClone());
        public Task ReportAsync(JsonObject body, CancellationToken token) => Task.CompletedTask;
        public Task<string?> AppCodeAsync(string toolId, CancellationToken token) => Task.FromResult<string?>(null);
    }
}

public sealed class OldToolkitTests
{
    private static string Prefs(params (string Key, string Value)[] items) =>
        new System.Text.Json.Nodes.JsonObject(items.Select(i => new KeyValuePair<string, System.Text.Json.Nodes.JsonNode?>("flutter.toolkit." + i.Key, i.Value))).ToJsonString();

    [Fact]
    public void CarriesOverTheSameKeysThemeAndSignIn()
    {
        var store = ToolkitStore.Memory();
        var r = OldToolkit.Import(store, Prefs(
            ("updates", """{"modes":{"slope":"ask"}}"""),
            ("folder-manager-folder", @"D:\Jobs"),
            ("settings", """{"theme":"dark"}"""),
            ("account", """{"token":"abcdefghijklmnop","beta":"unknown"}"""),
            ("tour", "done")));
        Assert.Equal("""{"modes":{"slope":"ask"}}""", store.Read("updates"));
        Assert.Equal(@"D:\Jobs", store.Read("folder-manager-folder"));
        Assert.Equal("dark", store.Read("theme"));
        Assert.Null(store.Read("tour"));
        Assert.Equal("abcdefghijklmnop", r.SignInToken);
        Assert.Contains("theme", r.Keys);
        Assert.Null(store.Read("account")); // the token never goes into the plain store
    }

    [Fact]
    public void TheCommunityInvitationIsNotShownTwice()
    {
        var store = ToolkitStore.Memory();
        var r = OldToolkit.Import(store, """{"flutter.sx.community.intro":true}""");
        Assert.Equal("shown", store.Read("community-intro"));
        Assert.Contains("community-intro", r.Keys);
        var fresh = ToolkitStore.Memory();
        OldToolkit.Import(fresh, """{"flutter.sx.community.intro":false}""");
        Assert.Null(fresh.Read("community-intro"));
    }

    [Fact]
    public void NeverOverwritesWhatTheNewToolkitHas()
    {
        var store = ToolkitStore.Memory();
        store.Write("theme", "light");
        store.Write("folder-manager-folder", @"C:\Mine");
        var r = OldToolkit.Import(store, Prefs(("settings", """{"theme":"dark"}"""), ("folder-manager-folder", @"D:\Old")));
        Assert.Equal("light", store.Read("theme"));
        Assert.Equal(@"C:\Mine", store.Read("folder-manager-folder"));
        Assert.Empty(r.Keys);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"flutter.toolkit.settings":"{broken","flutter.toolkit.account":"{\"token\":5}"}""")]
    public void BadFilesAreIgnored(string json)
    {
        var r = OldToolkit.Import(ToolkitStore.Memory(), json);
        Assert.Empty(r.Keys);
        Assert.Null(r.SignInToken);
    }

    [Fact]
    public void OnlyOnce()
    {
        string dir = Path.Combine(Path.GetTempPath(), "oldtk-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file = OldToolkit.PrefsFile(dir);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Prefs(("folder-manager-folder", @"D:\Jobs")));
            var store = ToolkitStore.Memory();
            Assert.Single(OldToolkit.ImportOnce(store, dir).Keys);
            store.Remove("folder-manager-folder");
            Assert.Empty(OldToolkit.ImportOnce(store, dir).Keys);
            Assert.Null(store.Read("folder-manager-folder"));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class SiteLinkTests
{
    [Theory]
    [InlineData("https://blog.surveyxdigital.com/cut-fill", true)]
    [InlineData("https://community.surveyxdigital.com/surveyor-questions-and-answers/x", true)]
    [InlineData("https://www.surveyxdigital.com/toolkit", true)]
    [InlineData("https://github.com/Asjad-Mehmood/x", true)]
    [InlineData("http://blog.surveyxdigital.com/", false)]
    [InlineData("https://surveyxdigital.com.evil.example/", false)]
    [InlineData("https://evilsurveyxdigital.com/", false)]
    [InlineData("https://blog.surveyxdigital.com:8443/", false)]
    public void LinksOpenOnlyOnTheSitesOwnAddresses(string url, bool ok) => Assert.Equal(ok, SiteHosts.IsAllowedUrl(url));

    [Fact]
    public void DownloadsStayOnTheSiteAndGitHubReleases() =>
        Assert.False(SiteHosts.IsAllowedDownload("https://blog.surveyxdigital.com/setup.exe"));
}

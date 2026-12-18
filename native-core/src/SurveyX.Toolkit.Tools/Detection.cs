using System.Text;
using System.Text.RegularExpressions;

namespace SurveyX.Toolkit.Tools;

/// <summary>What is installed (lib/src/toolkit/detect.dart).</summary>
public sealed record Installed(string? Version = null, string? Folder = null, string? Program = null, string? Note = null, bool OldCopy = false)
{
    /// <summary>Not found on this PC.</summary>
    public static readonly Installed None = new();
    public bool Found => Version is not null;
}

/// <summary>Where things are on this PC: real Windows folders in the program, a temporary folder in tests.</summary>
public sealed record Places(string LocalAppData, string AppData)
{
    public static Places FromEnvironment() =>
        new(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? "", Environment.GetEnvironmentVariable("APPDATA") ?? "");

    /// <summary>The Toolkit's own folder: %LOCALAPPDATA%\Survey Toolkit (shared with the Flutter Toolkit).</summary>
    public string Toolkit => Path.Combine(LocalAppData, "Survey Toolkit");
    public string Downloads => Path.Combine(Toolkit, "downloads");
    public string Log => Path.Combine(Toolkit, "toolkit.log");
    /// <summary>Project Folder Manager 6.2, unzipped by the Toolkit.</summary>
    public string FolderManager => Path.Combine(Toolkit, "apps", "Project Folder Manager");
    /// <summary>RoadPro as an AutoCAD bundle: AutoCAD loads it by itself at start-up.</summary>
    public string RoadProBundle => Path.Combine(AppData, "Autodesk", "ApplicationPlugins", "RoadPro.bundle");
    /// <summary>The Start menu folder for what the Toolkit installs without an installer.</summary>
    public string StartMenu => Path.Combine(AppData, "Microsoft", "Windows", "Start Menu", "Programs", "Survey Toolkit");
}

/// <summary>Reads one registry key's values ("HKCU\Software\..."); null when it isn't there.</summary>
public interface IRegistryReader
{
    IReadOnlyDictionary<string, string>? Read(string key);
}

public interface IDetector
{
    Task<Installed> FindAsync(FeedTool tool);
    /// <summary>Full AutoCAD (or Civil 3D, Map 3D) on this PC: RoadPro needs it.</summary>
    Task<bool> HasAutocadAsync();
}

public static partial class DetectText
{
    /// <summary>RoadPro's version from RoadPro.lsp: ";;;  Version : 3.4    Date : 23-Oct-2026".</summary>
    public static string? LspVersion(string text) => LspPattern().Match(text) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Project Folder Manager's version from its .hta: "PROJECT FOLDER MANAGER  v6.2".</summary>
    public static string? HtaVersion(string text) => HtaPattern().Match(text) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>A path from the registry without the quotes some installers put round it.</summary>
    public static string Unquote(string s)
    {
        string t = s.Trim();
        return t.Length >= 2 && t.StartsWith('"') && t.EndsWith('"') ? t[1..^1] : t;
    }

    [GeneratedRegex(@"Version\s*:\s*(\d+(?:\.\d+){0,3})")]
    private static partial Regex LspPattern();
    [GeneratedRegex(@"PROJECT FOLDER MANAGER\s+v(\d+(?:\.\d+){0,3})", RegexOptions.IgnoreCase)]
    private static partial Regex HtaPattern();
}

/// <summary>Windows: the registry for the installers, files under AppData for RoadPro and Project Folder Manager 6.2.</summary>
public sealed class Detector(Places places, IRegistryReader registry, Func<string?>? folderManagerFolder = null) : IDetector
{
    public const string UninstallRoot = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private readonly Func<string?> _chosenFolder = folderManagerFolder ?? (() => null);

    public Places Places => places;

    public Task<Installed> FindAsync(FeedTool tool) => Task.Run(() => Find(tool));

    public Task<bool> HasAutocadAsync() => Task.FromResult(HasAutocad());

    private bool HasAutocad() =>
        registry.Read(@"HKCU\Software\Autodesk\AutoCAD") is not null || registry.Read(@"HKLM\SOFTWARE\Autodesk\AutoCAD") is not null;

    private Installed Find(FeedTool tool)
    {
        var i = tool.Install;
        switch (i.Kind)
        {
            case "installer":
            {
                var apps = registry.Read($@"{UninstallRoot}\{i.RegistryKey}");
                string? v = apps is not null && apps.TryGetValue("DisplayVersion", out var dv) ? dv : null;
                if (apps is null || v is null || !Versions.LooksLikeVersion(v))
                {
                    if (tool.Id != "folder-manager") return Installed.None;
                    var old = ZipCopy(BuiltInTools.FolderManagerZip);
                    return old.Found
                        ? old with { Note = $"The old version {old.Version}. Update installs the new program; your projects stay as they are.", OldCopy = true }
                        : Installed.None;
                }
                string? folder = apps.TryGetValue("InstallLocation", out var loc) && !string.IsNullOrEmpty(loc) ? loc : null;
                if (folder is null && registry.Read($@"HKCU\Software\{i.RegistryKey}") is { } own && own.TryGetValue("InstallDir", out var dir)) folder = dir;
                folder = folder is null ? null : DetectText.Unquote(folder);
                string? program = folder is null ? null : i.Exe.Select(e => Path.Combine(folder, e)).FirstOrDefault(File.Exists);
                return new Installed(v.Trim(), folder, program);
            }
            case "autocad-bundle":
            {
                string lsp = Path.Combine(places.RoadProBundle, "Contents", i.Main ?? "RoadPro.lsp");
                string? note = HasAutocad() ? null : "AutoCAD not found on this PC";
                if (!File.Exists(lsp)) return new Installed(Note: note);
                return new Installed(DetectText.LspVersion(Head(lsp)) ?? "0", places.RoadProBundle, Note: note);
            }
            case "zip":
                return ZipCopy(i);
        }
        return Installed.None;
    }

    private Installed ZipCopy(InstallInfo i)
    {
        foreach (string? folder in new[] { _chosenFolder(), places.FolderManager })
        {
            if (string.IsNullOrEmpty(folder)) continue;
            string hta = Path.Combine(folder, "Project_Folder_Manager.hta");
            if (!File.Exists(hta)) continue;
            string exe = Path.Combine(folder, i.Main ?? "Project_Folder_Manager.exe");
            return new Installed(DetectText.HtaVersion(Head(hta, 400 * 1024)) ?? "0", folder, File.Exists(exe) ? exe : null);
        }
        return Installed.None;
    }

    /// <summary>The start of a text file (the version is near the top).</summary>
    private static string Head(string file, int max = 8 * 1024)
    {
        try
        {
            using var f = File.OpenRead(file);
            var buffer = new byte[max];
            int n = f.ReadAtLeast(buffer, max, throwOnEndOfStream: false);
            return Encoding.Latin1.GetString(buffer, 0, n);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }
}

using System.Collections.Immutable;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SurveyX.Toolkit.Tools;

/// <summary>The website's addresses (lib/src/site_hosts.dart).</summary>
public static class SiteHosts
{
    public static readonly ImmutableHashSet<string> Site = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase,
        "www.surveyxdigital.com", "surveyxdigital.com", "www.exceltokml.com", "exceltokml.com");
    public static readonly ImmutableHashSet<string> Auth = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase,
        "auth.surveyxdigital.com", "auth.exceltokml.com");

    /// <summary>Links (pages, web apps, release notes, the blog and community) open only on the website, its own
    /// addresses (blog., community., support. …surveyxdigital.com) and GitHub, over HTTPS.</summary>
    public static bool IsAllowedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
        (Site.Contains(u.Host) || u.Host.EndsWith(".surveyxdigital.com", StringComparison.OrdinalIgnoreCase) ||
         u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Downloads (what gets installed) only from the website and the owner's GitHub releases.</summary>
    public static bool IsAllowedDownload(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        if (Site.Contains(u.Host)) return true;
        return u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
               u.AbsolutePath.StartsWith("/Asjad-Mehmood/", StringComparison.Ordinal) &&
               u.AbsolutePath.Contains("/releases/download/", StringComparison.Ordinal);
    }
}

public sealed record FeedDownload(string Url, string File, long? Size, string Sha256)
{
    public static FeedDownload? From(JsonNode? j)
    {
        if (j is not JsonObject o) return null;
        if (Str(o["url"]) is not { } url || Str(o["file"]) is not { } file || Str(o["sha256"]) is not { } sha) return null;
        if (!SiteHosts.IsAllowedDownload(url) || !Regex.IsMatch(sha, "^[0-9a-f]{64}$")) return null;
        long? size = o["size"] is JsonValue v && v.TryGetValue(out long n) ? n : null;
        return new FeedDownload(url, file, size, sha);
    }

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;
}

/// <summary>How a tool is found and installed on a PC.</summary>
public sealed record InstallInfo
{
    /// <summary>installer (NSIS, in the registry), autocad-bundle (RoadPro) or zip (Project Folder Manager 6.2).</summary>
    public required string Kind { get; init; }
    public string? RegistryKey { get; init; }
    public ImmutableArray<string> Exe { get; init; } = [];
    /// <summary>The installer opens the program after a silent install, so it can't update in the background.</summary>
    public bool OpensAfterSilentInstall { get; init; }
    /// <summary>Switches for an install that doesn't open the program (/S /NOLAUNCH). Empty: plain /S.</summary>
    public ImmutableArray<string> QuietArgs { get; init; } = [];
    public ImmutableArray<string> Files { get; init; } = [];
    public ImmutableArray<string> Keep { get; init; } = [];
    public string? Main { get; init; }
    public string? Needs { get; init; }

    private static readonly Regex PlainName = new(@"^[A-Za-z0-9 _.&()-]{1,80}$");
    private static bool Plain(string s) => PlainName.IsMatch(s) && !s.Contains("..", StringComparison.Ordinal);
    private static ImmutableArray<string> Strings(JsonNode? n) =>
        n is JsonArray a ? [.. a.Select(FeedDownload.Str).OfType<string>()] : [];

    public static InstallInfo? From(JsonNode? j)
    {
        if (j is not JsonObject o) return null;
        string? kind = FeedDownload.Str(o["kind"]);
        if (kind is not ("installer" or "autocad-bundle" or "zip")) return null;
        string? key = FeedDownload.Str(o["registryKey"]);
        if (kind == "installer" && (key is null || !Regex.IsMatch(key, @"^[A-Za-z0-9_.-]{1,64}$"))) return null;
        var quiet = Strings(o["quietArgs"]);
        ImmutableArray<string> quietArgs = kind == "installer" && quiet.Length <= 4 && quiet.Contains("/S") &&
            quiet.All(q => Regex.IsMatch(q, "^/[A-Z]{1,16}$")) ? quiet : [];
        string? main = FeedDownload.Str(o["main"]);
        return new InstallInfo
        {
            Kind = kind,
            RegistryKey = key,
            Exe = [.. Strings(o["exe"]).Where(Plain)],
            OpensAfterSilentInstall = o["opensAfterSilentInstall"] is JsonValue b && b.TryGetValue(out bool t) && t && quietArgs.IsEmpty,
            QuietArgs = quietArgs,
            Files = [.. Strings(o["files"]).Where(Plain)],
            Keep = [.. Strings(o["keep"]).Where(Plain)],
            Main = main is not null && Plain(main) ? main : null,
            Needs = FeedDownload.Str(o["needs"]),
        };
    }
}

public sealed record FeedTool
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Platform { get; init; }
    public required string Page { get; init; }
    public required InstallInfo Install { get; init; }
    public string? WebApp { get; init; }
    /// <summary>null when the website couldn't read it just now.</summary>
    public string? Version { get; init; }
    public string? Released { get; init; }
    public string? Notes { get; init; }
    public FeedDownload? Download { get; init; }
    public ImmutableArray<string> Problems { get; init; } = [];

    public static FeedTool? From(JsonNode? j)
    {
        if (j is not JsonObject o) return null;
        string? id = FeedDownload.Str(o["id"]), name = FeedDownload.Str(o["name"]),
            platform = FeedDownload.Str(o["platform"]), page = FeedDownload.Str(o["page"]);
        var install = InstallInfo.From(o["install"]);
        if (id is null || name is null || platform is null || page is null || install is null) return null;
        if (!SiteHosts.IsAllowedUrl(page)) return null;
        string? version = FeedDownload.Str(o["version"]), webApp = FeedDownload.Str(o["webApp"]), notes = FeedDownload.Str(o["notes"]);
        return new FeedTool
        {
            Id = id, Name = name, Platform = platform, Page = page, Install = install,
            WebApp = webApp is not null && SiteHosts.IsAllowedUrl(webApp) ? webApp : null,
            Version = version is not null && Versions.LooksLikeVersion(version) ? version : null,
            Released = FeedDownload.Str(o["released"]),
            Notes = notes is not null && SiteHosts.IsAllowedUrl(notes) ? notes : null,
            Download = FeedDownload.From(o["download"]),
            Problems = o["problems"] is JsonArray p ? [.. p.Select(FeedDownload.Str).OfType<string>()] : [],
        };
    }
}

public sealed record Feed(ImmutableArray<FeedTool> Tools, DateTimeOffset? Generated)
{
    /// <summary>Feed format this Toolkit reads.</summary>
    public const int Schema = 1;

    /// <summary>null when it isn't a feed this Toolkit can read.</summary>
    public static Feed? From(JsonNode? j)
    {
        if (j is not JsonObject o || o["schema"] is not JsonValue s || !s.TryGetValue(out int schema) || schema != Schema) return null;
        if (o["tools"] is not JsonArray list) return null;
        ImmutableArray<FeedTool> tools = [.. list.Select(FeedTool.From).OfType<FeedTool>()];
        if (tools.IsEmpty) return null;
        DateTimeOffset? generated = DateTimeOffset.TryParse(FeedDownload.Str(o["generated"]), out var g) ? g : null;
        return new Feed(tools, generated);
    }
}

/// <summary>The tools built in, with how to find each one but no version, so the Toolkit shows what is
/// installed before it has reached the website (lib/src/toolkit/feed.dart builtInTools).</summary>
public static class BuiltInTools
{
    /// <summary>Project Folder Manager 6.2 and earlier: a zip the Toolkit unzipped into its own folder.</summary>
    public static readonly InstallInfo FolderManagerZip = new()
    {
        Kind = "zip",
        Files = ["Project_Folder_Manager.exe", "Project_Folder_Manager.hta", "READ_ME.txt", "dashboard_icon.ico"],
        Keep = ["Project_Folder_Manager_config.txt"],
        Main = "Project_Folder_Manager.exe",
    };

    public static readonly ImmutableArray<FeedTool> All =
    [
        new() { Id = "excel-to-kml", Name = "Excel to KML", Platform = "Windows", Page = "https://www.surveyxdigital.com/download",
            Install = new() { Kind = "installer", RegistryKey = "ExcelToKMLPro", Exe = ["ExcelToKML.exe", "ExcelToKMLPro.exe"], OpensAfterSilentInstall = true } },
        new() { Id = "roadpro", Name = "RoadPro", Platform = "AutoCAD plugin", Page = "https://www.surveyxdigital.com/roadpro",
            Install = new() { Kind = "autocad-bundle", Files = ["RoadPro.lsp", "RP_PAVER.pat", "README.txt"], Main = "RoadPro.lsp",
                Needs = "Full AutoCAD, Civil 3D or Map 3D 2014 or newer (not AutoCAD LT)" } },
        new() { Id = "traverse", Name = "Traverse & Level", Platform = "Web app and Windows", Page = "https://www.surveyxdigital.com/traverse",
            WebApp = "https://www.surveyxdigital.com/traverse/app",
            Install = new() { Kind = "installer", RegistryKey = "TraversePro", Exe = ["TraverseLevel.exe", "TraversePro.exe"], OpensAfterSilentInstall = true } },
        new() { Id = "folder-manager", Name = "Project Folder Manager", Platform = "Windows", Page = "https://www.surveyxdigital.com/project-folder-manager",
            Install = new() { Kind = "installer", RegistryKey = "ProjectFolderManager", Exe = ["ProjectFolderManager.exe"] } },
        new() { Id = "slope", Name = "Slope Calculator", Platform = "Web app and Windows", Page = "https://www.surveyxdigital.com/slope-calculation",
            WebApp = "https://www.surveyxdigital.com/slope-calculation/app",
            Install = new() { Kind = "installer", RegistryKey = "SlopeCalculator", Exe = ["SlopeCalculator.exe"] } },
        new() { Id = "auto-draft", Name = "Auto Draft", Platform = "Windows", Page = "https://www.surveyxdigital.com/auto-draft",
            Install = new() { Kind = "installer", RegistryKey = "AutoDraft", Exe = ["AutoDraft.exe"] } },
    ];
}

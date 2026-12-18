using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Release metadata is untrusted. Only the audited product repo and exact asset
/// name are allowed; feed install commands and detection hints are never consumed.</summary>
public static class PackageReleasePolicy
{
    public const int MaxFeedBytes = 1024 * 1024;
    public const long MaxInstallerBytes = 512L * 1024 * 1024;
    public const long MaxArchiveBytes = 32L * 1024 * 1024;
    public static readonly TimeSpan Freshness = TimeSpan.FromHours(1);
    private sealed record Rule(string Id, string? Repo, string File);
    private static readonly ImmutableArray<Rule> Rules =
    [
        new("excel-to-kml", "kml-convertor", "ExcelToKML-Setup.exe"),
        new("traverse", "traiverse-realses-", "TraverseLevel-Setup.exe"),
        new("slope", "slope-calculator-releases", "SlopeCalculator-Setup.exe"),
        new("auto-draft", "autodraft-realases-", "AutoDraft-Setup.exe"),
        new("folder-manager", "project-manager-realses-", "ProjectFolderManager-Setup.exe"),
        new("roadpro", null, "RoadPro.zip")
    ];

    public static long MaxBytes(PackageKind kind) => kind == PackageKind.RoadProArchive ? MaxArchiveBytes : MaxInstallerBytes;
    public static bool IsFresh(ReleaseSnapshot snapshot, DateTimeOffset now) =>
        !snapshot.FromCache && snapshot.ReceivedAt <= now && now - snapshot.ReceivedAt <= Freshness &&
        snapshot.Catalog.GeneratedAt <= now.AddMinutes(5) && now - snapshot.Catalog.GeneratedAt <= TimeSpan.FromHours(2);

    public static ProtocolResult<ReleaseCatalog> Parse(ReadOnlyMemory<byte> body, DateTimeOffset now)
    {
        if (body.Length is <= 0 or > MaxFeedBytes) return Fail(ProtocolFailure.ResponseTooLarge);
        try
        {
            using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 20 });
            var root = document.RootElement;
            if (!Unique(root) || !root.TryGetProperty("schema", out var schema) ||
                schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var value) || value != 1)
                return Fail(ProtocolFailure.UnsupportedSchema);
            if (!root.TryGetProperty("generated", out var date) || date.ValueKind != JsonValueKind.String ||
                !date.TryGetDateTimeOffset(out var generated) || generated > now.AddMinutes(5) || generated.Year < 2020 ||
                !root.TryGetProperty("tools", out var tools) || tools.ValueKind != JsonValueKind.Array || tools.GetArrayLength() > 32)
                return Fail(ProtocolFailure.InvalidResponse);
            var byId = new Dictionary<string, ToolRelease>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in tools.EnumerateArray())
            {
                if (!Unique(entry) || Text(entry, "id") is not { Length: > 0 and <= 80 } id || !seen.Add(id))
                    return Fail(ProtocolFailure.InvalidResponse);
                var rule = Rules.FirstOrDefault(r => r.Id == id);
                if (rule is null) continue;
                string? version = Text(entry, "version");
                bool validVersion = version is not null && ReadOnlyToolInventory.VersionText(version) == version;
                if (!validVersion)
                {
                    byId.Add(id, new(id, null, version is null ? ReleaseAvailability.Unavailable : ReleaseAvailability.Blocked, null));
                    continue;
                }
                if (!entry.TryGetProperty("download", out var dl) || dl.ValueKind == JsonValueKind.Null)
                {
                    byId.Add(id, new(id, version, ReleaseAvailability.Unavailable, null));
                    continue;
                }
                PackageArtifact? candidate = null;
                if (Unique(dl) && Text(dl, "url") is { Length: <= 1024 } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                    Text(dl, "file") is { } file && Text(dl, "sha256") is { } sha && Size(dl, out var bytes))
                {
                    var artifact = new PackageArtifact(id, version!, rule.Repo is null ? PackageKind.RoadProArchive : PackageKind.WindowsInstaller,
                        uri, file, sha.ToUpperInvariant(), bytes);
                    if (IsAllowed(artifact)) candidate = artifact;
                }
                byId.Add(id, new(id, version, candidate is null ? ReleaseAvailability.Blocked : ReleaseAvailability.Available, candidate));
            }
            if (byId.Count == 0) return Fail(ProtocolFailure.InvalidResponse);
            return new ProtocolResult<ReleaseCatalog>.Success(new(generated, Rules.Select(r =>
                byId.GetValueOrDefault(r.Id) ?? new ToolRelease(r.Id, null, ReleaseAvailability.NotOffered, null)).ToImmutableArray()));
        }
        catch (JsonException) { return Fail(ProtocolFailure.InvalidResponse); }
        catch (InvalidOperationException) { return Fail(ProtocolFailure.InvalidResponse); }
    }

    public static bool IsAllowed(PackageArtifact item)
    {
        var rule = Rules.FirstOrDefault(r => r.Id == item.ToolId);
        if (rule is null || item.Url is null || string.IsNullOrEmpty(item.Version) || ReadOnlyToolInventory.VersionText(item.Version) != item.Version || item.FileName != rule.File ||
            item.Sha256 is not { Length: 64 } || !item.Sha256.All(char.IsAsciiHexDigit) ||
            item.Bytes is <= 0 || item.Bytes > MaxBytes(item.Kind))
            return false;
        if (rule.Repo is null)
            return item.Kind == PackageKind.RoadProArchive &&
                IsExactSiteZip(item.Url);
        if (item.Kind != PackageKind.WindowsInstaller) return false;
        string baseUrl = $"https://github.com/Asjad-Mehmood/{rule.Repo}/releases/download/";
        return item.Url.IsAbsoluteUri && (item.Url.OriginalString == baseUrl + "v" + item.Version + "/" + rule.File ||
            item.Url.OriginalString == baseUrl + item.Version + "/" + rule.File);
    }

    private static bool IsExactSiteZip(Uri url) => url.IsAbsoluteUri && url.OriginalString is
        "https://www.surveyxdigital.com/roadpro/RoadPro.zip" or "https://surveyxdigital.com/roadpro/RoadPro.zip";

    /// <summary>One manually inspected redirect. GitHub's release CDN is constrained to
    /// exact HTTPS hosts and asset-shaped paths; signed query never logged or persisted.</summary>
    public static bool IsAllowedRedirect(PackageArtifact item, Uri target)
    {
        if (!IsAllowed(item) || !target.IsAbsoluteUri || target.Scheme != "https" ||
            !target.IsDefaultPort || target.UserInfo.Length != 0 || target.Fragment.Length != 0 ||
            target.OriginalString.Length > 8192 || target.OriginalString.Contains('\\')) return false;
        if (item.Kind == PackageKind.RoadProArchive) return IsExactSiteZip(target);
        if (target.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com")) return false;
        // Require canonical raw path, no encoded traversal or arbitrary storage path.
        string path = target.AbsolutePath;
        var segments = path.Split('/', StringSplitOptions.None);
        if (segments.Length != 4 || segments[0].Length != 0 ||
            segments[1] is not ("github-production-release-asset" or "github-production-release-asset-2e65be") ||
            segments[2].Length is < 1 or > 20 || !segments[2].All(char.IsAsciiDigit) ||
            !Guid.TryParseExact(segments[3], "D", out var id) || id == Guid.Empty) return false;
        // Original URI must agree with the parsed canonical authority and path.
        string expected = "https://" + target.Host + path + target.Query;
        return target.OriginalString == expected;
    }

    public static ReleaseComparison Compare(ToolInstallation? installed, ToolRelease? release)
    {
        if (installed is null || release?.Version is null) return ReleaseComparison.Unknown;
        if (installed.ScanIncomplete || installed.VersionMismatch || installed.State is ToolInstallState.Conflicting or ToolInstallState.RegisteredOnly)
            return ReleaseComparison.ReviewRequired;
        if (installed.State == ToolInstallState.NotFound) return ReleaseComparison.NotInstalled;
        if (installed.State is not (ToolInstallState.Detected or ToolInstallState.LegacyCopy)) return ReleaseComparison.Unknown;
        string? version = installed.ExecutableVersion ?? installed.RegisteredVersion;
        if (version is null || ReadOnlyToolInventory.VersionText(version) is null ||
            ReadOnlyToolInventory.VersionText(release.Version) is null) return ReleaseComparison.Unknown;
        int compare = CompareVersion(version, release.Version);
        return compare == 0 ? ReleaseComparison.UpToDate : compare < 0 ? ReleaseComparison.UpdateAvailable : ReleaseComparison.InstalledNewer;
    }
    private static int CompareVersion(string a, string b)
    {
        int[] Left(string v) => v.Split('.').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).Concat([0,0,0,0]).Take(4).ToArray();
        var l = Left(a); var r = Left(b);
        for (int i = 0; i < 4; i++) if (l[i] != r[i]) return l[i].CompareTo(r[i]);
        return 0;
    }

    private static bool Unique(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) return false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        return obj.EnumerateObject().All(p => names.Add(p.Name));
    }
    private static string? Text(JsonElement o, string field) =>
        o.TryGetProperty(field, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
    private static bool Size(JsonElement o, out long? bytes)
    {
        bytes = null;
        if (!o.TryGetProperty("size", out var e) || e.ValueKind == JsonValueKind.Null) return true;
        if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt64(out var n)) return false;
        bytes = n;
        return true;
    }
    private static ProtocolResult<ReleaseCatalog> Fail(ProtocolFailure code) => new ProtocolResult<ReleaseCatalog>.Failure(code);
}

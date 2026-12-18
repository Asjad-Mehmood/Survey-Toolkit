using System.Diagnostics.CodeAnalysis;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Fixed site origins and tool routes; no arbitrary host commands or bearer URLs.</summary>
public static class WebWorkspacePolicy
{
    private static readonly HashSet<string> Origins = new(StringComparer.OrdinalIgnoreCase)
    {
        "www.surveyxdigital.com", "surveyxdigital.com", "auth.surveyxdigital.com",
        "www.exceltokml.com", "exceltokml.com", "auth.exceltokml.com"
    };
    private static readonly HashSet<string> ExportExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".csv", ".tsv", ".txt", ".xlsx", ".xls", ".kml", ".kmz", ".gpx", ".geojson", ".json",
        ".dxf", ".dwg", ".pdf", ".zip", ".shp", ".dbf", ".shx", ".prj", ".xml", ".png", ".jpg", ".jpeg"
    };

    public static string? PathFor(string id) => id switch
    {
        "excel-to-kml" => "/app",
        "traverse" => "/traverse/app",
        "slope" => "/slope-calculation/app",
        _ => null
    };
    public static Uri EntryFor(string id) => new("https://www.surveyxdigital.com" +
        (PathFor(id) ?? throw new ArgumentException("Unknown web workspace.", nameof(id))));

    public static bool TryHttps(string? raw, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 16384 ||
            raw.Any(c => char.IsControl(c) || c == '\\') ||
            !Uri.TryCreate(raw, UriKind.Absolute, out var parsed) ||
            parsed.Scheme != Uri.UriSchemeHttps || !parsed.IsDefaultPort || parsed.UserInfo.Length != 0 ||
            parsed.HostNameType != UriHostNameType.Dns) return false;
        uri = parsed;
        return true;
    }

    public static bool IsTrustedOrigin(string? raw) =>
        TryHttps(raw, out var uri) && Origins.Contains(uri!.IdnHost);

    private static bool HandoffPath(Uri uri)
    {
        // Decode only to recognize and block alternate spellings of the credential endpoint.
        string path = Uri.UnescapeDataString(uri.AbsolutePath).Replace('\\', '/').TrimEnd('/');
        return path.Equals("/api/toolkit/handoff", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/toolkit/handoff/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool CanNavigate(string? raw) => TryHttps(raw, out var uri) &&
        Origins.Contains(uri!.IdnHost) && !HandoffPath(uri) &&
        !uri.AbsolutePath.Contains('%');

    /// <summary>Accept only the exact currently documented 64-character one-time code URL.</summary>
    public static bool IsOneUseHandoff(string? raw)
    {
        const string prefix = "https://www.surveyxdigital.com/api/toolkit/handoff?code=";
        return raw is not null && raw.StartsWith(prefix, StringComparison.Ordinal) &&
            raw.Length == prefix.Length + 64 &&
            raw[prefix.Length..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    public static bool CanOpenExternal(string? raw) => TryHttps(raw, out var uri) && !HandoffPath(uri!) &&
        (!Origins.Contains(uri!.IdnHost) || !uri.AbsolutePath.Contains('%'));

    public static bool IsExportSource(string? raw)
    {
        if (raw is null) return false;
        if (raw.StartsWith("blob:", StringComparison.Ordinal)) return IsTrustedOrigin(raw[5..]);
        return CanNavigate(raw);
    }

    public static string? ExportExtension(string filename)
    {
        // The web request cannot supply a destination; only a data-file extension and safe suggestion.
        string name = filename.Replace('\\', '/').Split('/').Last();
        if (name.Length is 0 or > 180 || name.Any(char.IsControl) || name.Contains(':') ||
            name.EndsWith('.') || name.EndsWith(' ')) return null;
        string ext = System.IO.Path.GetExtension(name);
        return ExportExtensions.Contains(ext) ? ext.ToLowerInvariant() : null;
    }
}

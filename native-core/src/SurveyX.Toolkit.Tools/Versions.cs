using System.Text.RegularExpressions;

namespace SurveyX.Toolkit.Tools;

/// <summary>Versions as the products write them: "4.4.0", "3.4", "6.2", "1.0.3" (lib/src/toolkit/version.dart).</summary>
public static partial class Versions
{
    /// <summary>Negative when <paramref name="a"/> is older than <paramref name="b"/>, 0 when the same (3.4 = 3.4.0), positive when newer.</summary>
    public static int Compare(string a, string b)
    {
        int[] x = Parts(a), y = Parts(b);
        int n = Math.Max(x.Length, y.Length);
        for (int i = 0; i < n; i++)
        {
            int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0;
            if (p != q) return p < q ? -1 : 1;
        }
        return 0;
    }

    public static bool IsNewer(string candidate, string current) => Compare(candidate, current) > 0;

    /// <summary>A version as the products write it, nothing else (anything read from a file or the registry).</summary>
    public static bool LooksLikeVersion(string? v) => v is not null && VersionPattern().IsMatch(v.Trim());

    private static int[] Parts(string v)
    {
        string t = v.Trim();
        if (t.StartsWith('v') || t.StartsWith('V')) t = t[1..];
        return [.. t.Split(['.', '+', '-']).Select(p => int.TryParse(p, out int n) ? n : 0)];
    }

    [GeneratedRegex(@"^[vV]?\d+(\.\d+){0,3}$")]
    private static partial Regex VersionPattern();
}

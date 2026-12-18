using Microsoft.Win32;
using System.Text.RegularExpressions;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

internal sealed record BundleReport(string Label, bool Present, string? Version, bool ExpectedManifest, bool Incomplete);
internal sealed record RoadProPcReport(CompanionScan Cad, CompanionScan Hub, IReadOnlyList<BundleReport> Bundles,
    int StartupReferences, bool StartupIncomplete, bool CadRunning)
{
    public bool PossibleDuplicate => Bundles.Count(b => b.Present) > 1 ||
        (Bundles.Any(b => b.Present && b.ExpectedManifest) && StartupReferences > 0) || StartupReferences > 1;
}

/// <summary>Bounded read-only inventory: known Autodesk series/product and Startup Suite keys,
/// fixed bundle locations. No registry/trust mutations, autoload, or scanning user drawings.</summary>
internal static class WindowsRoadProDiagnostics
{
    private const string CadKey = @"Software\Autodesk\AutoCAD";
    internal static CompanionScan FindCad()
    {
        var found = new Dictionary<string, CompanionCandidate>(StringComparer.OrdinalIgnoreCase);
        bool incomplete = false;
        foreach (var view in WindowsCompanionBridge.Views())
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(view.Hive, view.View);
                using var cad = root.OpenSubKey(CadKey);
                if (cad is null) continue;
                foreach (var series in BoundedNames(cad, 60, ref incomplete))
                {
                    if (!Regex.IsMatch(series, @"^R\d{1,2}\.\d{1,2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                    using var seriesKey = cad.OpenSubKey(series);
                    if (seriesKey is null) continue;
                    foreach (var product in BoundedNames(seriesKey, 100, ref incomplete))
                    {
                        if (!Regex.IsMatch(product, @"^ACAD-[A-Za-z0-9:-]{1,40}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                        using var key = seriesKey.OpenSubKey(product);
                        if (key is null) continue;
                        string? folder = ReadOnlyToolInventory.SafeFolder(WindowsCompanionBridge.Value(key, "AcadLocation"));
                        if (folder is null) continue;
                        string name = WindowsCompanionBridge.Value(key, "ProductName") ?? "Unidentified AutoCAD-based product";
                        string path = Path.Combine(folder, "acad.exe");
                        if (!WindowsCompanionBridge.TryReadPe(path, out var version, out bool x64)) continue;
                        string release = series.ToUpperInvariant();
                        var compat = RoadProIntegration.Compatibility(release, name);
                        if (!x64 && compat == CadCompatibility.SupportedSeries) compat = CadCompatibility.UnsupportedEdition;
                        if (name == "Unidentified AutoCAD-based product") compat = CadCompatibility.Unknown;
                        string label = name + " · " + release;
                        var item = new CompanionCandidate("autocad", label, folder, "acad.exe", version, Series: release, Compatibility: compat);
                        if (found.TryGetValue(path, out var prior) &&
                            (prior.Series != item.Series || prior.Compatibility != item.Compatibility))
                        { incomplete = true; continue; }
                        found.TryAdd(path, item);
                    }
                }
            }
            catch (Exception ex) when (WindowsCompanionBridge.AccessError(ex)) { incomplete = true; }
        }
        return new(found.Values.OrderByDescending(c => RoadProIntegration.Year(c.Series ?? "") ?? 0).ThenBy(c => c.Name).ToArray(), incomplete);
    }

    private static string[] BoundedNames(RegistryKey key, int maximum, ref bool incomplete)
    {
        if (key.SubKeyCount > maximum) { incomplete = true; return []; }
        return key.GetSubKeyNames();
    }

    internal static RoadProPcReport Scan()
    {
        var cad = FindCad();
        var hub = WindowsCompanionBridge.Find("roadpro-hub");
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var program = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var bundles = new List<BundleReport>();
        foreach (var (label, root) in new[] { ("Per-user AutoCAD bundle", roaming), ("Machine-wide AutoCAD bundle", common), ("Program Files AutoCAD bundle", program) })
        {
            if (!string.IsNullOrWhiteSpace(root))
                bundles.Add(InspectBundle(label, Path.Combine(root, "Autodesk", "ApplicationPlugins", "RoadPro.bundle")));
        }
        if (!string.IsNullOrWhiteSpace(roaming))
        {
            string plugin = Path.Combine(roaming, "RoadPro", "RoadPro.lsp");
            try
            {
                bool safe = WindowsCompanionBridge.SafeLocalPath(plugin);
                bool present = safe && File.Exists(plugin);
                bundles.Add(new("Legacy per-user LISP copy", present, present ? RoadProIntegration.ReadPluginVersion(plugin) : null, false, !safe));
            }
            catch (Exception ex) when (WindowsCompanionBridge.AccessError(ex) || ex is RegexMatchTimeoutException)
            { bundles.Add(new("Legacy per-user LISP copy", false, null, false, true)); }
        }
        var (references, incomplete) = StartupEvidence();
        return new(cad, hub, bundles, references, incomplete, WindowsCompanionBridge.IsRunning("acad.exe"));
    }

    private static BundleReport InspectBundle(string label, string bundle)
    {
        try
        {
            if (!WindowsCompanionBridge.SafeLocalPath(bundle)) return new(label, false, null, false, true);
            if (!Directory.Exists(bundle)) return new(label, false, null, false, false);
            string lsp = Path.Combine(bundle, "Contents", "RoadPro.lsp");
            string xml = Path.Combine(bundle, "PackageContents.xml");
            if (!WindowsCompanionBridge.SafeLocalPath(lsp) || !WindowsCompanionBridge.SafeLocalPath(xml))
                return new(label, true, null, false, true);
            string? version = File.Exists(lsp) ? RoadProIntegration.ReadPluginVersion(lsp) : null;
            bool manifest = false;
            if (File.Exists(xml))
            {
                using var stream = new FileStream(xml, FileMode.Open, FileAccess.Read, FileShare.Read);
                manifest = RoadProIntegration.IsExpectedManifest(stream, version);
            }
            bool files = new[] { "RP_PAVER.pat", "README.txt" }.All(file =>
            {
                string path = Path.Combine(bundle, "Contents", file);
                return WindowsCompanionBridge.SafeLocalPath(path) && File.Exists(path);
            });
            return new(label, true, version, manifest && files, version is null);
        }
        catch (Exception ex) when (WindowsCompanionBridge.AccessError(ex) || ex is RegexMatchTimeoutException)
        { return new(label, true, null, false, true); }
    }

    private static (int Count, bool Incomplete) StartupEvidence()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool incomplete = false;
        foreach (var view in WindowsCompanionBridge.Views().Where(v => v.Hive == RegistryHive.CurrentUser))
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(view.Hive, view.View);
                using var cad = root.OpenSubKey(CadKey);
                if (cad is null) continue;
                foreach (string series in BoundedNames(cad, 60, ref incomplete))
                {
                    if (!Regex.IsMatch(series, @"^R\d{1,2}\.\d{1,2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                    using var seriesKey = cad.OpenSubKey(series);
                    if (seriesKey is null) continue;
                    foreach (string product in BoundedNames(seriesKey, 100, ref incomplete))
                    {
                        if (!product.StartsWith("ACAD-", StringComparison.OrdinalIgnoreCase)) continue;
                        using var profiles = seriesKey.OpenSubKey(product + @"\Profiles");
                        if (profiles is null) continue;
                        foreach (string profile in BoundedNames(profiles, 40, ref incomplete))
                        {
                            using var startup = profiles.OpenSubKey(profile + @"\Dialogs\Appload\Startup");
                            if (startup is null) continue;
                            if (startup.ValueCount > 200) { incomplete = true; continue; }
                            foreach (string name in startup.GetValueNames())
                            {
                                string? value = WindowsCompanionBridge.Value(startup, name);
                                if (HasRoadPro(name) || HasRoadPro(value))
                                    seen.Add(series + "|" + product + "|" + profile + "|" + name);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) when (WindowsCompanionBridge.AccessError(ex)) { incomplete = true; }
        }
        return (seen.Count, incomplete);

        static bool HasRoadPro(string? value) => value is { Length: <= 1100 } &&
            (value.Contains("RoadPro.lsp", StringComparison.OrdinalIgnoreCase) || value.Contains("RoadPro.bundle", StringComparison.OrdinalIgnoreCase));
    }

    internal static (string Modern, string Legacy) FolderManagerSettings()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string modern = Path.Combine(roaming, "Excel to KML", "Project Folder Manager", "settings.json");
        string legacy = Path.Combine(local, "Survey Toolkit", "apps", "Project Folder Manager", "Project_Folder_Manager_config.txt");
        return (Status(modern), Status(legacy));
        static string Status(string path) => !WindowsCompanionBridge.SafeLocalPath(path) ? "could not verify safely" :
            File.Exists(path) ? "found (unchanged)" : "not found";
    }
}

using System.Collections.Immutable;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Audited fixed detection rules. Web feed entry fields cannot add registry keys, file paths or exe names.</summary>
public sealed class ReadOnlyToolInventory(IToolInventorySource source)
{
    public sealed record InstallerRule(string ToolId, string RegistryKey, ImmutableArray<string> ExeNames);
    public static ImmutableArray<InstallerRule> Installers { get; } =
    [
        new("excel-to-kml", "ExcelToKMLPro", ["ExcelToKML.exe", "ExcelToKMLPro.exe"]),
        new("traverse", "TraversePro", ["TraverseLevel.exe", "TraversePro.exe"]),
        new("slope", "SlopeCalculator", ["SlopeCalculator.exe"]),
        new("auto-draft", "AutoDraft", ["AutoDraft.exe"]),
        new("folder-manager", "ProjectFolderManager", ["ProjectFolderManager.exe"])
    ];

    public ImmutableArray<ToolInstallation> Scan(CancellationToken ct = default)
    {
        var results = ImmutableArray.CreateBuilder<ToolInstallation>(6);
        foreach (var rule in Installers)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(Inspect(rule));
        }
        ct.ThrowIfCancellationRequested();
        var road = source.ReadRoadPro();
        var cad = source.ReadAutoCadEvidence();
        results.Add(new("roadpro", road.Exists ? ToolInstallState.Detected :
            road.Incomplete ? ToolInstallState.Unknown : ToolInstallState.NotFound,
            null, VersionText(road.Version), false, road.Incomplete, cad));
        return results.MoveToImmutable();
    }

    private ToolInstallation Inspect(InstallerRule rule)
    {
        var registration = source.ReadRegistrations(rule.RegistryKey);
        bool incomplete = registration.Incomplete;
        var registrations = registration.Entries;
        // Deduplicate matching 32/64-bit views; distinct paths or version observations
        // must not be collapsed into a false "current" installation.
        var candidates = new Dictionary<string, (string? Registry, string? Exe, bool Mismatch)>(StringComparer.OrdinalIgnoreCase);
        var versions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in registrations)
        {
            string? reg = VersionText(entry.DisplayVersion);
            if (reg is not null) versions.Add(reg);
            string? folder = SafeFolder(entry.Folder);
            if (folder is null)
            {
                if (!string.IsNullOrWhiteSpace(entry.Folder)) incomplete = true;
                continue;
            }
            foreach (var exe in rule.ExeNames)
            {
                var evidence = source.ReadExecutable(folder, exe);
                incomplete |= evidence.Incomplete;
                if (!evidence.Exists) continue;
                string? version = VersionText(evidence.Version);
                string identity = folder.TrimEnd('\\') + "\\" + exe;
                if (candidates.TryGetValue(identity, out var prior))
                {
                    bool disagreement = prior.Registry is not null && reg is not null && !EqualVersion(prior.Registry, reg) ||
                        prior.Exe is not null && version is not null && !EqualVersion(prior.Exe, version);
                    candidates[identity] = (prior.Registry ?? reg, prior.Exe ?? version, prior.Mismatch || disagreement);
                }
                else candidates.Add(identity, (reg, version, false));
            }
        }
        if (candidates.Count > 1 || versions.Select(Normalize).Distinct().Count() > 1 ||
            candidates.Values.Any(c => c.Mismatch))
            return Result(ToolInstallState.Conflicting);
        if (candidates.Count == 1)
        {
            var item = candidates.Values.Single();
            string? registered = item.Registry ?? versions.FirstOrDefault();
            bool mismatch = registered is not null && item.Exe is not null && !EqualVersion(registered, item.Exe);
            return new(rule.ToolId, ToolInstallState.Detected, registered, item.Exe, mismatch, incomplete);
        }
        // Report a registered-only stale entry rather than claiming an executable exists.
        if (rule.ToolId == "folder-manager")
        {
            var legacy = source.ReadLegacyFolderManager();
            incomplete |= legacy.Incomplete;
            if (legacy.Exists)
                return new(rule.ToolId, ToolInstallState.LegacyCopy, versions.FirstOrDefault(), VersionText(legacy.Version), false, incomplete);
        }
        return Result(registrations.Length > 0 ? ToolInstallState.RegisteredOnly :
            incomplete ? ToolInstallState.Unknown : ToolInstallState.NotFound);

        ToolInstallation Result(ToolInstallState state) =>
            new(rule.ToolId, state, versions.Count == 1 ? versions.First() : null, null, false, incomplete);
    }

    public static string? VersionText(string? value)
    {
        if (value is null || value.Length is < 1 or > 48) return null;
        var parts = value.Split('.');
        if (parts.Length is < 1 or > 4 || parts.Any(p => p.Length is < 1 or > 9 ||
            p.Any(c => !char.IsAsciiDigit(c)) || !int.TryParse(p, out _))) return null;
        return string.Join(".", parts.Select(p => int.Parse(p, System.Globalization.CultureInfo.InvariantCulture)));
    }
    private static string Normalize(string value)
    {
        var parts = value.Split('.').ToList();
        while (parts.Count < 4) parts.Add("0");
        return string.Join(".", parts);
    }
    private static bool EqualVersion(string a, string b) => Normalize(a) == Normalize(b);

    public static string? SafeFolder(string? value)
    {
        if (value is null || value.Length > 1100) return null;
        string folder = value.Trim();
        if (folder.Length >= 2 && folder[0] == '"' && folder[^1] == '"')
            folder = folder[1..^1];
        return LocalPreferenceRules.FolderReference(folder) && folder.Length > 3 &&
            !folder.Contains('%') ? folder.TrimEnd('\\') : null;
    }
}

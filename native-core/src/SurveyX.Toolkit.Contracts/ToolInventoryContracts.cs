using System.Collections.Immutable;

namespace SurveyX.Toolkit.Contracts;

public enum ToolInstallState { NotFound, Unknown, RegisteredOnly, Detected, LegacyCopy, Conflicting }
public enum AutoCadEvidence { Unknown, NotFound, RegistryPresent }

/// <summary>Read-only detection evidence; not an authorization to run or install anything.</summary>
public sealed record ToolInstallation(string ToolId, ToolInstallState State, string? RegisteredVersion,
    string? ExecutableVersion, bool VersionMismatch, bool ScanIncomplete, AutoCadEvidence AutoCad = AutoCadEvidence.Unknown);

public sealed record ToolRegistration(string? DisplayVersion, string? Folder)
{
    public override string ToString() => nameof(ToolRegistration);
}
public sealed record RegistrationScan(ImmutableArray<ToolRegistration> Entries, bool Incomplete);
public sealed record FileScan(bool Exists, string? Version, bool Incomplete);
public sealed record LegacyToolScan(bool Exists, string? Version, bool Incomplete);

/// <summary>The adapter must read only the exact built-in keys and known executable names; no feed paths.</summary>
public interface IToolInventorySource
{
    RegistrationScan ReadRegistrations(string productKey);
    FileScan ReadExecutable(string safeFolder, string knownExeName);
    LegacyToolScan ReadLegacyFolderManager();
    LegacyToolScan ReadRoadPro();
    AutoCadEvidence ReadAutoCadEvidence();
}

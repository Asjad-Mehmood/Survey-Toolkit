using System.Collections.Immutable;

namespace SurveyX.Toolkit.Contracts;

public enum ReleaseAvailability { NotOffered, Unavailable, Blocked, Available }
public enum PackageKind { WindowsInstaller, RoadProArchive }
public enum PackageStageFailure { InvalidRelease, StaleRelease, Network, RedirectBlocked, TooLarge, SizeMismatch, HashMismatch, InvalidArchive, StorageUnavailable, Busy, Cancelled, TimedOut }
public sealed record PackageArtifact(string ToolId, string Version, PackageKind Kind, Uri Url, string FileName, string Sha256, long? Bytes);
public sealed record ToolRelease(string ToolId, string? Version, ReleaseAvailability Availability, PackageArtifact? Artifact);
public sealed record ReleaseCatalog(DateTimeOffset GeneratedAt, ImmutableArray<ToolRelease> Tools);
public sealed record ReleaseSnapshot(DateTimeOffset ReceivedAt, ReleaseCatalog Catalog, bool FromCache);
public enum ReleaseComparison { Unknown, NotInstalled, UpToDate, UpdateAvailable, InstalledNewer, ReviewRequired }
public enum PackageStageState { Downloading, Verifying, InspectingArchive, Staged }
public readonly record struct PackageStageProgress(PackageStageState State, long BytesReceived, long? TotalBytes);
/// <summary>Hash-checked staged bytes only. Never a signature or execution authorization.</summary>
public sealed record StagedPackage(string ToolId, string Version, PackageKind Kind, long Bytes, string Sha256, string StageId, bool ArchiveInspected)
{
    public override string ToString() => $"{ToolId} {Version} staged; publisher not authorized";
}
public abstract record PackageStageResult
{
    public sealed record Success(StagedPackage Package) : PackageStageResult;
    public sealed record Failure(PackageStageFailure Code) : PackageStageResult;
}

using System.Collections.Immutable;

namespace SurveyX.Toolkit.Contracts;

public enum LocalFailure { InvalidInput, Missing, Unavailable, Corrupt, UnsupportedSchema, Busy, Conflict, LimitReached }
public abstract record LocalResult<T>
{
    public sealed record Success(T Value) : LocalResult<T>;
    public sealed record Failure(LocalFailure Code) : LocalResult<T>;
}

public enum LocalUpdateMode { Ask, Automatic }
public enum ImportDisposition { Applied, AlreadyApplied }

/// <summary>Non-credential local preferences only. Folder/device references are private metadata;
/// they are never logged, opened as commands or sent to a server by this repository.</summary>
public sealed record LocalPreferences(ThemePreference Theme, bool CompactNavigation, string LastWorkspace,
    ImmutableDictionary<string, LocalUpdateMode> UpdateModes, string? FolderReference = null, string? LegacyDeviceId = null)
{
    public static LocalPreferences Default { get; } = new(ThemePreference.System, false, "home",
        ImmutableDictionary<string, LocalUpdateMode>.Empty);
    public override string ToString() => nameof(LocalPreferences);
}
public sealed record LocalPreferencesVersion(LocalPreferences Preferences, long Revision);

/// <summary>Validated allowlisted values, never the raw legacy document or its credentials.</summary>
public sealed record LegacyImportDraft(ThemePreference? Theme, bool? CompactNavigation, string? LastWorkspace,
    ImmutableDictionary<string, LocalUpdateMode> UpdateModes, string? FolderReference, string? LegacyDeviceId,
    int RejectedFields, int SkippedFields)
{
    public override string ToString() => nameof(LegacyImportDraft);
}
public sealed record ImportReceipt(ImportDisposition Disposition, long Revision);
public enum DurableJobKind { Calculation, DataImport }
public enum DurableJobState { Queued, Running, Completed, Failed, Cancelled, Interrupted }
public sealed record DurableJob(Guid Id, DurableJobKind Kind, DurableJobState State, int Progress,
    long Revision, long CreatedUnixMs, long UpdatedUnixMs);

public sealed record LocalBackupReceipt(string FileName, long Bytes);

/// <summary>Read-only review of a bounded, verified backup. Digest identifies the exact reviewed bytes.</summary>
public sealed record LocalRecoveryReview(string Digest, long Bytes, ThemePreference Theme, bool CompactNavigation,
    int JobCount, int UnfinishedJobCount, bool HasImportReceipt);

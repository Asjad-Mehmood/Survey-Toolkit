using System.Collections.Immutable;

namespace SurveyX.Toolkit.Contracts;

public enum ModuleCapability { WebWorkspace, CompanionApp, CadManagement, NativeEngine }
public enum Prerequisite { Internet, WebView2, CompanionInstallation, AutoCad }
public enum ModuleAvailability { Available, Offline, MissingPrerequisite, Unknown }

public sealed record ModuleDescriptor(
    string Id,
    Version Version,
    string DisplayName,
    ModuleCapability Capability,
    ImmutableArray<Prerequisite> Prerequisites,
    string EntryRoute,
    int SettingsSchemaVersion);

public interface IModuleReadiness
{
    ValueTask<ModuleAvailability> GetAvailabilityAsync(ModuleDescriptor module,
        CancellationToken cancellationToken);
}

/// <summary>Opaque user-selected input; consumers receive a readable stream, not path authority.</summary>
public interface IUserFileInput
{
    string DisplayName { get; }
    ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken);
}

public enum ThemePreference { System, Light, Dark }
public sealed record ToolkitSettings(ThemePreference Theme, bool CompactNavigation)
{
    public static ToolkitSettings Default { get; } = new(ThemePreference.System, false);
}

public interface ISettingsStore
{
    ValueTask<ToolkitSettings> ReadAsync(CancellationToken cancellationToken);
    ValueTask WriteAsync(ToolkitSettings settings, CancellationToken cancellationToken);
}

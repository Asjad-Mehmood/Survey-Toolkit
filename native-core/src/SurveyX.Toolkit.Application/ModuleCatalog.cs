using System.Collections.Immutable;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Application;

public static class ModuleCatalog
{
    // These are native navigation identifiers, not arbitrary URLs or executable launch commands.
    private static readonly Version DescriptorVersion = new(1, 0);
    private static readonly ImmutableArray<Prerequisite> Web = [Prerequisite.Internet, Prerequisite.WebView2];
    private static readonly ImmutableArray<Prerequisite> Companion = [Prerequisite.CompanionInstallation];

    public static ImmutableArray<ModuleDescriptor> BuiltIn { get; } =
    [
        Create("excel-to-kml", "Excel to KML", ModuleCapability.WebWorkspace, Web),
        Create("traverse", "Traverse & Level", ModuleCapability.WebWorkspace, Web),
        Create("slope", "Slope Calculator", ModuleCapability.WebWorkspace, Web),
        Create("auto-draft", "Auto Drafting", ModuleCapability.CompanionApp, Companion),
        Create("folder-manager", "Project Folder Manager", ModuleCapability.CompanionApp, Companion),
        Create("roadpro", "RoadPro", ModuleCapability.CadManagement, [Prerequisite.AutoCad])
    ];

    private static ModuleDescriptor Create(string id, string name, ModuleCapability capability,
        ImmutableArray<Prerequisite> prerequisites) =>
        new(id, DescriptorVersion, name, capability, prerequisites, "tools/" + id, 1);
}

public sealed record ModuleStatus(ModuleDescriptor Module, ModuleAvailability Availability);
public sealed record CatalogSnapshot(ImmutableArray<ModuleStatus> Modules, DateTimeOffset CheckedAt);

/// <summary>Constructor injection; no network, Windows UI, or process operations in the use case.</summary>
public sealed class ReadCatalog(IModuleReadiness readiness, TimeProvider clock, ILocalEventSink events)
{
    public async Task<CatalogSnapshot> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        events.Write(new(clock.GetUtcNow(), LocalEventCode.CatalogRequested));
        var builder = ImmutableArray.CreateBuilder<ModuleStatus>(ModuleCatalog.BuiltIn.Length);
        try
        {
            foreach (var descriptor in ModuleCatalog.BuiltIn)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var status = await readiness.GetAvailabilityAsync(descriptor, cancellationToken).ConfigureAwait(false);
                builder.Add(new(descriptor, status));
            }
            cancellationToken.ThrowIfCancellationRequested();
            var result = new CatalogSnapshot(builder.MoveToImmutable(), clock.GetUtcNow());
            events.Write(new(clock.GetUtcNow(), LocalEventCode.CatalogReady));
            return result;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            events.Write(new(clock.GetUtcNow(), LocalEventCode.CatalogUnavailable));
            throw;
        }
    }
}

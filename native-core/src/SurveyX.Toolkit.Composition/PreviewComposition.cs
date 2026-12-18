using Microsoft.Extensions.DependencyInjection;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using SurveyX.Toolkit.Presentation;

namespace SurveyX.Toolkit.Composition;

/// <summary>Explicit preview-only composition. Does not build an HTTP client, access disk, or
/// inspect installed products. Host owns the provider and all resolved scopes.</summary>
public static class PreviewComposition
{
    public static ServiceProvider Build(TextWriter diagnostics, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        return new ServiceCollection()
            .AddSingleton(clock ?? TimeProvider.System)
            .AddSingleton<ISettingsStore, PreviewSettingsStore>()
            .AddSingleton<IAccountStatus, PreviewAccountStatus>()
            .AddSingleton<IModuleReadiness, PreviewModuleReadiness>()
            .AddSingleton<ILocalEventSink>(new JsonLinesEventSink(diagnostics))
            .AddSingleton(new BoundedJobScheduler(maxWorkers: 2, maxOutstanding: 8))
            .AddTransient<ReadCatalog>()
            .AddTransient<HomeViewModel>()
            .BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });
    }
}

using System.Text.Json;
using SurveyX.Toolkit.Contracts;

namespace SurveyX.Toolkit.Infrastructure;

/// <summary>Memory only; never inspects the installed Toolkit or reads real account data.</summary>
public sealed class PreviewSettingsStore : ISettingsStore
{
    private ToolkitSettings _settings = ToolkitSettings.Default;
    public ValueTask<ToolkitSettings> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Volatile.Read(ref _settings));
    }

    public ValueTask WriteAsync(ToolkitSettings settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(settings);
        if (!Enum.IsDefined(settings.Theme)) throw new ArgumentOutOfRangeException(nameof(settings));
        Volatile.Write(ref _settings, settings);
        return ValueTask.CompletedTask;
    }
}

public sealed class PreviewAccountStatus : IAccountStatus
{
    public ValueTask<AccountSnapshot> GetStatusAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new AccountSnapshot(AccountAccess.Unknown));
    }
}

public sealed class PreviewModuleReadiness : IModuleReadiness
{
    public ValueTask<ModuleAvailability> GetAvailabilityAsync(ModuleDescriptor module,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ModuleAvailability.Unknown);
    }
}

/// <summary>Structured, token-free local event records. Caller owns the writer/lifetime.
/// No network or file paths are accepted here; durable/rotating logs will be later work.</summary>
public sealed class JsonLinesEventSink(TextWriter writer) : ILocalEventSink
{
    private readonly object _gate = new();

    public void Write(LocalEvent entry)
    {
        if (!Enum.IsDefined(entry.Code)) throw new ArgumentOutOfRangeException(nameof(entry));
        lock (_gate)
        {
            writer.WriteLine(JsonSerializer.Serialize(new
            {
                timestamp = entry.Timestamp.ToUniversalTime(),
                code = entry.Code.ToString()
            }));
        }
    }
}

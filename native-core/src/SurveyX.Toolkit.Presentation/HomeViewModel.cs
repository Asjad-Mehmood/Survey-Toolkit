using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using SurveyX.Toolkit.Application;

namespace SurveyX.Toolkit.Presentation;

/// <summary>Call from the UI thread; awaits return to the caller's synchronization context.
/// The real WinUI binding/command adapter is deferred until Phase 02 validation.</summary>
public sealed class HomeViewModel(ReadCatalog catalog) : INotifyPropertyChanged
{
    private ImmutableArray<ModuleStatus> _modules = [];
    private bool _loading;
    private string? _error;
    public ImmutableArray<ModuleStatus> Modules { get => _modules; private set => Set(ref _modules, value); }
    public bool IsLoading { get => _loading; private set => Set(ref _loading, value); }
    public string? Error { get => _error; private set => Set(ref _error, value); }
    public event PropertyChangedEventHandler? PropertyChanged;

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoading) throw new InvalidOperationException("A refresh is already running.");
        IsLoading = true;
        Error = null;
        try
        {
            var snapshot = await catalog.ExecuteAsync(cancellationToken);
            Modules = snapshot.Modules;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { Error = "Tool status is unavailable. Try again."; }
        finally { IsLoading = false; }
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

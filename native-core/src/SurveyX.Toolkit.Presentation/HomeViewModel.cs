using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SurveyX.Toolkit.Application;

namespace SurveyX.Toolkit.Presentation;

/// <summary>Call from the UI thread; awaits return to the caller's synchronization context.
/// The command adapter is platform-neutral; actual WinUI binding remains deferred.</summary>
public sealed class HomeViewModel : ObservableObject
{
    private readonly ReadCatalog _catalog;
    public IAsyncRelayCommand RefreshCommand { get; }

    public HomeViewModel(ReadCatalog catalog)
    {
        _catalog = catalog;
        RefreshCommand = new AsyncRelayCommand(RefreshForCommandAsync);
    }

    // UI cancellation is a normal outcome, not an unhandled async-void exception.
    private async Task RefreshForCommandAsync(CancellationToken token)
    {
        try { await RefreshAsync(token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private ImmutableArray<ModuleStatus> _modules = [];
    private bool _loading;
    private string? _error;
    public ImmutableArray<ModuleStatus> Modules { get => _modules; private set => SetProperty(ref _modules, value); }
    public bool IsLoading { get => _loading; private set => SetProperty(ref _loading, value); }
    public string? Error { get => _error; private set => SetProperty(ref _error, value); }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (IsLoading) throw new InvalidOperationException("A refresh is already running.");
        IsLoading = true;
        Error = null;
        try
        {
            var snapshot = await _catalog.ExecuteAsync(cancellationToken);
            Modules = snapshot.Modules;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { Error = "Tool status is unavailable. Try again."; }
        finally { IsLoading = false; }
    }

}

using Microsoft.UI.Xaml.Controls;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow
{
    private readonly PackageFeedCache _releaseCache = new(Path.Combine(PreviewPaths.Root, "Packages", "Cache"));
    private readonly Dictionary<string, List<WeakReference<TextBlock>>> _releaseLabels = new(StringComparer.Ordinal);
    private readonly List<WeakReference<TextBlock>> _packageStatusLabels = [];
    private readonly List<WeakReference<Button>> _releaseButtons = [];
    private readonly List<(string Id, WeakReference<Button> Button)> _stageButtons = [];
    private readonly List<WeakReference<Button>> _cancelPackageButtons = [];
    private ReleaseSnapshot? _releaseSnapshot;
    private bool _releaseBusy;
    private CancellationTokenSource? _packageCancellation;
    private string _packageMessage = "Release information not checked. Downloads are staged only; no installation.";

    private TextBlock ReleaseLabel(string id)
    {
        var label = Secondary(ReleaseMessage(id));
        if (!_releaseLabels.TryGetValue(id, out var labels)) _releaseLabels.Add(id, labels = []);
        labels.RemoveAll(x => !x.TryGetTarget(out _));
        labels.Add(new(label));
        return label;
    }

    private TextBlock PackageStatusLabel()
    {
        var label = Secondary(_packageMessage);
        _packageStatusLabels.RemoveAll(x => !x.TryGetTarget(out _));
        _packageStatusLabels.Add(new(label));
        return label;
    }

    private Button ReleaseCheckButton(bool cached = false)
    {
        var button = Action(cached ? "Show saved releases" : "Check latest releases", () => _ = RefreshReleasesAsync(cached));
        button.IsEnabled = !_releaseBusy && _packageCancellation is null;
        _releaseButtons.RemoveAll(x => !x.TryGetTarget(out _));
        _releaseButtons.Add(new(button));
        return button;
    }

    private Button StagePackageButton(string id)
    {
        var button = Action("Stage package download", () => _ = StagePackageAsync(id), true);
        button.IsEnabled = CanStage(id);
        _stageButtons.RemoveAll(x => !x.Button.TryGetTarget(out _));
        _stageButtons.Add((id, new(button)));
        return button;
    }

    private Button CancelPackageButton()
    {
        var button = Action("Cancel download", () => _packageCancellation?.Cancel());
        button.IsEnabled = _packageCancellation is not null;
        _cancelPackageButtons.RemoveAll(x => !x.TryGetTarget(out _));
        _cancelPackageButtons.Add(new(button));
        return button;
    }

    private bool CanStage(string id) => !PreviewBootDiagnostics.Enabled && !_releaseBusy && _packageCancellation is null &&
        _releaseSnapshot is { } snapshot && PackageReleasePolicy.IsFresh(snapshot, DateTimeOffset.UtcNow) &&
        snapshot.Catalog.Tools.Any(t => t.ToolId == id && t.Availability == ReleaseAvailability.Available);

    private string ReleaseMessage(string id)
    {
        var snapshot = _releaseSnapshot;
        var release = snapshot?.Catalog.Tools.FirstOrDefault(t => t.ToolId == id);
        if (snapshot is null || release is null) return "Latest release not checked.";
        bool fresh = PackageReleasePolicy.IsFresh(snapshot, DateTimeOffset.UtcNow);
        string text = release.Version is null ? "Release version unavailable" : "Latest listed · " + release.Version;
        if (!fresh) text += " · saved/stale, refresh required";
        text += release.Availability switch
        {
            ReleaseAvailability.Available => " · package metadata available",
            ReleaseAvailability.Blocked => " · unsafe or unsupported package metadata blocked",
            ReleaseAvailability.NotOffered => " · not offered",
            _ => " · download unavailable"
        };
        text += PackageReleasePolicy.Compare(_inventory.GetValueOrDefault(id), release) switch
        {
            ReleaseComparison.UpdateAvailable => " · newer version listed",
            ReleaseComparison.UpToDate => " · installed version matches",
            ReleaseComparison.InstalledNewer => " · installed version newer",
            ReleaseComparison.NotInstalled => " · not detected locally",
            ReleaseComparison.ReviewRequired => " · installation requires review",
            _ => ""
        };
        return text;
    }

    private void RefreshPackageLabels()
    {
        foreach (var (id, labels) in _releaseLabels)
        {
            labels.RemoveAll(x => !x.TryGetTarget(out _));
            foreach (var weak in labels)
                if (weak.TryGetTarget(out var label)) label.Text = ReleaseMessage(id);
        }
        _packageStatusLabels.RemoveAll(x => !x.TryGetTarget(out _));
        foreach (var weak in _packageStatusLabels)
            if (weak.TryGetTarget(out var label)) label.Text = _packageMessage;
        _releaseButtons.RemoveAll(x => !x.TryGetTarget(out _));
        foreach (var weak in _releaseButtons)
            if (weak.TryGetTarget(out var button)) button.IsEnabled = !_releaseBusy && _packageCancellation is null;
        _stageButtons.RemoveAll(x => !x.Button.TryGetTarget(out _));
        foreach (var (id, weak) in _stageButtons)
            if (weak.TryGetTarget(out var button)) button.IsEnabled = CanStage(id);
        _cancelPackageButtons.RemoveAll(x => !x.TryGetTarget(out _));
        foreach (var weak in _cancelPackageButtons)
            if (weak.TryGetTarget(out var button)) button.IsEnabled = _packageCancellation is not null;
    }

    private async Task RefreshReleasesAsync(bool cached)
    {
        if (_closed || _releaseBusy || _packageCancellation is not null || PreviewBootDiagnostics.Enabled) return;
        _releaseBusy = true;
        _packageMessage = cached ? "Reading saved release information…" : "Checking SurveyX release feed…";
        RefreshPackageLabels();
        try
        {
            var result = await Task.Run(async () =>
            {
                if (cached) return _releaseCache.Read();
                using var transport = WebsiteTransport.CreateProduction(PreviewBuild.Version);
                return await _releaseCache.RefreshAsync(transport, _lifetime.Token);
            }, _lifetime.Token);
            if (_closed) return;
            if (result is ProtocolResult<ReleaseSnapshot>.Success ok)
            {
                _releaseSnapshot = ok.Value;
                _packageMessage = PackageReleasePolicy.IsFresh(ok.Value, DateTimeOffset.UtcNow)
                    ? $"Release feed checked · {ok.Value.Catalog.GeneratedAt.ToLocalTime():g}. Staging requires a fresh release."
                    : $"Saved or stale release information · {ok.Value.Catalog.GeneratedAt.ToLocalTime():g}. Downloads disabled until refresh.";
            }
            else { _releaseSnapshot = null; _packageMessage = "Release information unavailable. No downloads enabled."; }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { _releaseSnapshot = null; _packageMessage = "Release check unavailable. No downloads enabled."; }
        finally
        {
            _releaseBusy = false;
            if (!_closed)
            {
                if (!cached) RecordReleaseCheck(_releaseSnapshot is { } checkedSnapshot && PackageReleasePolicy.IsFresh(checkedSnapshot, DateTimeOffset.UtcNow));
                RefreshPackageLabels();
            }
        }
    }

    private async Task StagePackageAsync(string id)
    {
        if (_closed || !CanStage(id) || _releaseSnapshot is not { } snapshot) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _packageCancellation = source;
        _packageMessage = "Preparing isolated package staging…";
        RefreshPackageLabels();
        var progress = new Progress<PackageStageProgress>(value =>
        {
            if (_closed || !ReferenceEquals(_packageCancellation, source)) return;
            _packageMessage = value.State switch
            {
                PackageStageState.Downloading => $"Downloading · {value.BytesReceived / 1048576d:F1} MiB" +
                    (value.TotalBytes is long total ? $" / {total / 1048576d:F1} MiB" : ""),
                PackageStageState.Verifying => "Verifying SHA-256…",
                PackageStageState.InspectingArchive => "Checking RoadPro archive structure…",
                _ => "Finalizing staged package…"
            };
            RefreshPackageLabels();
        });
        try
        {
            var result = await Task.Run(async () =>
            {
                using var stager = PackageStager.CreateProduction(Path.Combine(PreviewPaths.Root, "Packages", "Staging"));
                return await stager.StageAsync(snapshot, id, progress, source.Token);
            }, source.Token);
            if (_closed) return;
            _packageMessage = result is PackageStageResult.Success ok
                ? $"{ok.Package.ToolId} {ok.Package.Version}: SHA-256 matched; staged only. Publisher verification and installation are disabled."
                : $"Package not staged ({((PackageStageResult.Failure)result).Code}). No installation performed.";
        }
        catch (OperationCanceledException) { _packageMessage = "Download cancelled. No installation performed."; }
        catch (Exception) { _packageMessage = "Download unavailable. No installation performed."; }
        finally
        {
            _packageCancellation = null;
            if (!_closed) RefreshPackageLabels();
        }
    }
}

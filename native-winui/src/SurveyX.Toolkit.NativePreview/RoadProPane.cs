using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Windows.ApplicationModel.DataTransfer;

namespace SurveyX.Toolkit.NativePreview;

internal sealed class RoadProPane : UserControl, IDisposable
{
    private readonly CompanionLaunchPanel _cad, _hub;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBlock _diagnostics = ToolPaneUi.Text("Computer not scanned. RoadPro runs in AutoCAD, not inside the Toolkit window.");
    private readonly TextBlock _referenceStatus = ToolPaneUi.Text("Built-in command reference · plugin 3.7.1");
    private readonly StackPanel _commands = new() { Spacing = 8 };
    private readonly TextBox _search = new() { PlaceholderText = "Search commands by name or function", MaxLength = 120 };
    private readonly Button _scan, _refresh, _cached;
    private RoadProReference _reference = RoadProIntegration.BuiltIn;
    private bool _scanning, _loading, _closed;
    public bool IsCold => !_scanning && !_loading && _cad.IsCold && _hub.IsCold;

    public RoadProPane(Window owner, PreviewAccountHost account, UIElement packages)
    {
        _cad = new(owner, account, "autocad", ownScan: false);
        _hub = new(owner, account, "roadpro-hub", ownScan: false);
        _scan = ToolPaneUi.Button("Scan AutoCAD and RoadPro", () => _ = ScanAsync());
        _refresh = ToolPaneUi.Button("Refresh command reference", () => _ = LoadReferenceAsync(false));
        _cached = ToolPaneUi.Button("Show saved reference", () => _ = LoadReferenceAsync(true));
        _search.TextChanged += (_, _) => RenderCommands();
        AutomationProperties.SetLiveSetting(_diagnostics, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(_referenceStatus, AutomationLiveSetting.Polite);
        var stack = new StackPanel { Spacing = 14, Padding = new Thickness(22, 16, 22, 24), MaxWidth = 1440 };
        stack.Children.Add(ToolPaneUi.Header("RoadPro", "AutoCAD integration · command reference and installation diagnostics"));
        stack.Children.Add(ToolPaneUi.Card("Compatibility and bundle diagnostics", _scan, _diagnostics,
            ToolPaneUi.Text("The legacy Toolkit bundle targets full 64-bit AutoCAD, Civil 3D and Map 3D R19.1 (2014) or newer. Series detection does not prove successful loading. No AutoCAD security settings or Startup Suite entries are changed.")));
        stack.Children.Add(ToolPaneUi.Card("Open AutoCAD separately", _cad, ToolPaneUi.Text("Save existing drawings; if AutoCAD is running, use its existing window. Type RDP in AutoCAD after confirming RoadPro is loaded.")));
        stack.Children.Add(ToolPaneUi.Card("RoadPro Hub", _hub, ToolPaneUi.Text("Use the official existing Hub for installation, repair and update. Review its prompts and save work before an update.")));
        stack.Children.Add(ToolPaneUi.Card("Plugin release and safe staging", packages,
            ToolPaneUi.Text("Staging verifies ZIP bytes, plugin version and expected files, then generates an inert candidate bundle descriptor. No Autodesk directory receives files. Install, update and remove require signed package approval and actual CAD acceptance.")));
        stack.Children.Add(ToolPaneUi.Card("Command library", _referenceStatus, _refresh, _cached, _search, _commands));
        stack.Children.Add(ToolPaneUi.Card("Keyboard and documentation",
            ToolPaneUi.Text("U — undo · F2 — command history · Enter — finish or accept · Esc — cancel"),
            Link("RoadPro product page", RoadProIntegration.Page), Link("User guide (PDF)", RoadProIntegration.Guide),
            Link("Shortcut keys (Excel)", RoadProIntegration.Shortcuts), Link("What's new", RoadProIntegration.Page + "#new")));
        Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        RenderCommands();
        UpdateButtons();
    }

    private static HyperlinkButton Link(string title, string url) => new() { Content = title, NavigateUri = new Uri(url) };

    private async Task ScanAsync()
    {
        if (_closed || _scanning || PreviewBootDiagnostics.Enabled) return;
        _scanning = true; _diagnostics.Text = "Checking known Autodesk installation and plugin locations…"; UpdateButtons();
        try
        {
            var report = await Task.Run(WindowsRoadProDiagnostics.Scan, _lifetime.Token);
            if (_closed) return;
            _cad.SetCandidates(report.Cad); _hub.SetCandidates(report.Hub);
            var lines = new List<string> { $"{report.Cad.Candidates.Count} AutoCAD-based product(s) detected; " +
                $"{report.Cad.Candidates.Count(c => c.Compatibility == CadCompatibility.SupportedSeries)} match the historical bundle series/edition rules.",
                report.CadRunning ? "AutoCAD is running (or process status is unknown). No plugin changes allowed." : "AutoCAD process not detected." };
            foreach (var bundle in report.Bundles)
            {
                string state = bundle.Incomplete ? "incomplete evidence" : bundle.Present
                    ? "version " + (bundle.Version ?? "unknown") +
                        (bundle.ExpectedManifest ? " · expected Toolkit descriptor/files" : " · legacy or different/incomplete bundle")
                    : "not found";
                lines.Add(bundle.Label + ": " + state);
            }
            lines.Add($"RoadPro Startup Suite references: {report.StartupReferences}" + (report.StartupIncomplete ? " (scan incomplete)" : " (known registry locations only)"));
            if (report.PossibleDuplicate) lines.Add("Possible duplicate RoadPro loading evidence. Review in AutoCAD/Hub before changing anything. No copies removed.");
            if (report.Cad.Incomplete || report.Hub.Incomplete) lines.Add("Some installation evidence was incomplete.");
            lines.Add("No proof of plugin loading, publisher trust or exact compatibility is inferred from these checks.");
            _diagnostics.Text = string.Join("\n", lines);
        }
        catch (Exception) { if (!_closed) _diagnostics.Text = "Diagnostics unavailable. No local files or registry settings were changed."; }
        finally { _scanning = false; if (!_closed) UpdateButtons(); }
    }

    private async Task LoadReferenceAsync(bool cached)
    {
        if (_closed || _loading || PreviewBootDiagnostics.Enabled) return;
        _loading = true; _referenceStatus.Text = cached ? "Reading saved reference…" : "Checking SurveyX's public command reference…"; UpdateButtons();
        try
        {
            var result = await Task.Run(async () =>
            {
                if (cached) return (Reference: RoadProReferenceCache.Read(), Live: false);
                using var transport = WebsiteTransport.CreateProduction(PreviewBuild.Version);
                var response = await transport.SendAsync(WebsiteOperation.RoadProReference, cancellationToken: _lifetime.Token);
                if (response.StatusCode == 200 && response.Failure is null && RoadProIntegration.Parse(response.Json) is { } parsed)
                { RoadProReferenceCache.Save(parsed); return (Reference: (RoadProReference?)parsed, Live: true); }
                return (Reference: RoadProReferenceCache.Read(), Live: false);
            }, _lifetime.Token);
            if (_closed) return;
            _reference = result.Reference ?? RoadProIntegration.BuiltIn;
            _referenceStatus.Text = (result.Live ? "Live public reference" : result.Reference is null ? "Built-in offline reference (saved reference unavailable)" : "Saved offline reference") +
                " · plugin " + _reference.Version + " · installed version may differ.";
            RenderCommands();
        }
        catch (Exception) { if (!_closed) _referenceStatus.Text = "Reference unavailable; previous command list retained."; }
        finally { _loading = false; if (!_closed) UpdateButtons(); }
    }

    private void RenderCommands()
    {
        if (_closed) return;
        _commands.Children.Clear();
        string query = _search.Text.Trim();
        var matches = _reference.Commands.Where(c => (c.Shortcut + " " + c.FullName + " " + c.Description)
            .Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0) { _commands.Children.Add(ToolPaneUi.Text("No matching commands.")); return; }
        foreach (var command in matches)
        {
            var row = ToolPaneUi.Stack(ToolPaneUi.Title(command.Shortcut + (command.Shortcut == command.FullName ? "" : " · " + command.FullName), 15),
                ToolPaneUi.Text(command.Description));
            if (RoadProIntegration.IsMaintenance(command))
                row.Children.Add(ToolPaneUi.Text("Maintenance command · use the official Hub or guide; copying is disabled here."));
            else
                row.Children.Add(ToolPaneUi.Button("Copy " + command.Shortcut, () => Copy(command)));
            _commands.Children.Add(new Border { Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyRuleStyle"], BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 7, 0, 9), Child = row });
        }
    }

    private void Copy(RoadProCommand command)
    {
        if (_closed || PreviewBootDiagnostics.Enabled || RoadProIntegration.IsMaintenance(command)) return;
        try
        {
            var data = new DataPackage();
            data.SetText(command.Shortcut); // Only reviewed token; no newline or automatic CAD execution.
            Clipboard.SetContent(data);
            Clipboard.Flush();
            _referenceStatus.Text = command.Shortcut + " copied. Review and paste it yourself in AutoCAD.";
        }
        catch (Exception) { _referenceStatus.Text = "Clipboard unavailable."; }
    }

    private void UpdateButtons()
    {
        _scan.IsEnabled = !_scanning && !PreviewBootDiagnostics.Enabled;
        _refresh.IsEnabled = _cached.IsEnabled = !_loading && !PreviewBootDiagnostics.Enabled;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true; _lifetime.Cancel(); _lifetime.Dispose();
        _cad.Dispose(); _hub.Dispose();
    }
}

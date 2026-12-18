using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace SurveyX.Toolkit.NativePreview;

/// <summary>Lazy, platform-native WebView2 workspace. No native host objects, web messages,
/// generic JS execution, injected bearer cookies, script bridge or URI shell commands.</summary>
internal sealed class WebWorkspacePane : UserControl, IDisposable
{
    private readonly Window _owner;
    private readonly PreviewAccountHost _account;
    private readonly WebWorkspaceSession _session;
    private readonly string _id;
    private readonly Uri _entry;
    private readonly Grid _browserHost = new();
    private readonly StackPanel _intro = new() { Spacing = 12, Padding = new Thickness(22, 16, 22, 24), MaxWidth = 900, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _status = Text("Choose how to open this workspace.");
    private readonly ProgressRing _loading = new() { Width = 18, Height = 18, IsActive = false, Visibility = Visibility.Collapsed };
    private readonly Button _withAccount, _withoutAccount, _back, _forward, _reload, _stop, _openLink, _cancelDownload;
    private WebView2? _browser;
    private CoreWebView2? _core;
    private CancellationTokenSource? _operation;
    private CoreWebView2DownloadOperation? _download;
    private bool _pickingDownload, _closed, _navigating, _blocked;
    private string? _handoffOnce;
    private Uri? _external;
    private int _revision;
    public bool HasLiveWorkspace => _browser is not null || _operation is not null;
    public bool IsCold => !HasLiveWorkspace;

    public WebWorkspacePane(Window owner, PreviewAccountHost account, WebWorkspaceSession session,
        string id, string title, UIElement packages, Action openAccount)
    {
        _owner = owner; _account = account; _session = session; _id = id;
        _entry = WebWorkspacePolicy.EntryFor(id);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Padding = new Thickness(12, 8, 12, 8) };
        _back = Button("Back", () => _core?.GoBack());
        _forward = Button("Forward", () => _core?.GoForward());
        _reload = Button("Reload", () => _ = ReloadAsync());
        _stop = Button("Stop", StopNavigation);
        _openLink = Button("Open external link", () => _ = OpenExternalAsync());
        _cancelDownload = Button("Cancel export", CancelDownload);
        foreach (var control in new UIElement[] { _back, _forward, _reload, _stop, _loading,
            Button("Open in browser", () => _ = LaunchAsync(_entry)), _openLink, _cancelDownload })
            toolbar.Children.Add(control);
        root.Children.Add(new ScrollViewer { Content = toolbar, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Auto, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled });

        var statusPanel = new StackPanel { Spacing = 6, Padding = new Thickness(12, 0, 12, 8) };
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        statusPanel.Children.Add(_status);
        statusPanel.Children.Add(new Expander { Header = "Installed app and downloads", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new ScrollViewer { Content = packages, MaxHeight = 236, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        Grid.SetRow(statusPanel, 1); root.Children.Add(statusPanel);

        _intro.Children.Add(ToolPaneUi.Header(title, "Private web workspace · work in this tab or open in your browser."));
        _withAccount = Button("Open with Toolkit account", () => _ = StartAsync(true));
        _withoutAccount = Button("Open without account transfer", () => _ = StartAsync(false));
        _withoutAccount.Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyPrimaryButtonStyle"];
        _intro.Children.Add(ToolPaneUi.Card("Open workspace",
            ToolPaneUi.Secondary("Choose how to open the existing SurveyX web app. Keep this tab open to retain in-progress work."),
            _withoutAccount, _withAccount, Button("Manage SurveyX account", openAccount)));
        _intro.Children.Add(ToolPaneUi.Card("Privacy and browser requirements",
            ToolPaneUi.Secondary("Account transfer requires verified Toolkit access. Otherwise use the web app's own sign-in or your browser. Embedded workspaces use private sessions; export important work before closing."),
            new HyperlinkButton { Content = "Get WebView2 from Microsoft", NavigateUri = new Uri("https://developer.microsoft.com/microsoft-edge/webview2/") }));
        _browserHost.Children.Add(new ScrollViewer { Content = _intro, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Grid.SetRow(_browserHost, 2); root.Children.Add(_browserHost);
        Content = root;
        UpdateControls();
    }

    private static TextBlock Text(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap };
    private static Button Button(string caption, Action action)
    {
        var button = new Button { Content = caption, HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)global::Microsoft.UI.Xaml.Application.Current.Resources["SurveyButtonStyle"] };
        button.Click += (_, _) => action();
        return button;
    }

    private async Task StartAsync(bool transfer)
    {
        if (_closed || HasLiveWorkspace || PreviewBootDiagnostics.Enabled) return;
        var controller = _account.Controller;
        var identity = transfer ? controller?.View.Identity?.Id : null;
        if (transfer && (identity is null || controller?.View.TesterAuthorized != true))
        {
            _status.Text = "Sign in and refresh Toolkit tester access in Account, then try again.";
            return;
        }
        if (!_session.TryBind(identity))
        {
            _status.Text = "A different embedded session is open. Export work and clear web sessions in Account before switching.";
            return;
        }

        int revision = ++_revision;
        int generation = _session.Generation;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        _status.Text = "Initializing private WebView2 workspace…";
        SetLoading(true);
        UpdateControls();
        try
        {
            var options = await _session.GetOptionsAsync(generation);
            if (!Current(revision, generation)) return;
            var browser = new WebView2();
            _browser = browser;
            _intro.Visibility = Visibility.Collapsed;
            _browserHost.Children.Add(browser);
            await browser.EnsureCoreWebView2Async(options.Environment, options.Options);
            if (!Current(revision, generation) || !ReferenceEquals(_browser, browser)) return;
            var core = browser.CoreWebView2;
            _core = core;
            Configure(core);
            string address = _entry.AbsoluteUri;
            if (transfer)
            {
                _status.Text = "Requesting one-time SurveyX sign-in…";
                var result = await controller!.RequestHandoffAsync(WebWorkspacePolicy.PathFor(_id)!, operation.Token);
                if (!Current(revision, generation)) return;
                if (result is not ProtocolResult<WebHandoffLink>.Success ok ||
                    controller.View.Identity?.Id != identity || !controller.View.TesterAuthorized ||
                    !WebWorkspacePolicy.IsOneUseHandoff(ok.Value.Url.OriginalString))
                {
                    Reset("Account handoff unavailable. Refresh account access and retry, or clear web sessions to use guest mode.");
                    return;
                }
                _handoffOnce = ok.Value.Url.OriginalString;
                address = _handoffOnce;
            }
            _navigating = true;
            _status.Text = "Opening SurveyX workspace…";
            core.Navigate(address);
            _session.RememberTool(_id);
        }
        catch (OperationCanceledException)
        { if (Current(revision, generation)) Reset("Workspace opening cancelled."); }
        catch (Exception)
        { if (Current(revision, generation)) Reset("WebView2 or the workspace is unavailable. Retry or open the tool in your browser."); }
        finally
        {
            if (ReferenceEquals(_operation, operation)) _operation = null;
            if (!_closed && Current(revision, generation)) { SetLoading(_navigating); UpdateControls(); }
        }
    }

    private bool Current(int revision, int generation) => !_closed && revision == _revision && generation == _session.Generation;

    private void Configure(CoreWebView2 core)
    {
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsScriptEnabled = true;
        // Keep normal website script dialogs, native HTML file inputs and controls; do not inject a shim.
        core.NavigationStarting += NavigationStarting;
        core.FrameNavigationStarting += (_, args) =>
        {
            if (!WebWorkspacePolicy.CanNavigate(args.Uri) && args.Uri != "about:blank" && args.Uri != "about:srcdoc") args.Cancel = true;
        };
        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (!_closed && ReferenceEquals(_core, core) && args.IsUserInitiated) OfferExternal(args.Uri);
        };
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.NavigationCompleted += (_, args) =>
        {
            if (_closed || !ReferenceEquals(_core, core)) return;
            _navigating = false; _handoffOnce = null; SetLoading(false);
            if (!_blocked)
                _status.Text = args.IsSuccess ? "Workspace ready." : "Page could not load. Reload or open in your browser.";
            _blocked = false;
            UpdateControls();
        };
        core.HistoryChanged += (_, _) => UpdateControls();
        core.ProcessFailed += (_, _) =>
        {
            if (!_closed && ReferenceEquals(_core, core))
                _ = DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_closed && ReferenceEquals(_core, core))
                        Reset("The browser process stopped. Unsaved web work may be lost; reopen the workspace.");
                });
        };
        core.DownloadStarting += DownloadStarting;
    }

    private void NavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (_closed || !ReferenceEquals(_core, sender)) { args.Cancel = true; return; }
        if (_handoffOnce is not null && !args.IsRedirected && args.Uri == _handoffOnce)
        {
            _handoffOnce = null;
        }
        else if (!WebWorkspacePolicy.CanNavigate(args.Uri))
        {
            args.Cancel = true; _blocked = true;
            if (args.IsUserInitiated && !args.IsRedirected) OfferExternal(args.Uri);
            else _status.Text = "Navigation outside approved SurveyX origins was blocked.";
            return;
        }
        _external = null;
        _navigating = true; _blocked = false;
        _status.Text = "Loading workspace…";
        SetLoading(true); UpdateControls();
    }

    private void OfferExternal(string raw)
    {
        if (!WebWorkspacePolicy.CanOpenExternal(raw) || !WebWorkspacePolicy.TryHttps(raw, out var uri))
        { _status.Text = "This link type is not allowed."; return; }
        _external = uri;
        _status.Text = $"Link to {uri!.IdnHost} blocked inside this workspace. Choose Open external link to continue in your browser.";
        UpdateControls();
    }

    private async Task OpenExternalAsync()
    {
        var uri = _external;
        _external = null; UpdateControls();
        if (uri is not null) await LaunchAsync(uri);
    }

    private async Task LaunchAsync(Uri uri)
    {
        if (_closed || PreviewBootDiagnostics.Enabled || !WebWorkspacePolicy.CanOpenExternal(uri.OriginalString)) return;
        try
        {
            bool opened = await Launcher.LaunchUriAsync(uri);
            if (!_closed) _status.Text = opened ? "Opened in your default browser. No Toolkit bearer was transferred." : "Could not open the browser.";
        }
        catch (Exception) { if (!_closed) _status.Text = "Could not open the browser."; }
    }

    private async Task ReloadAsync()
    {
        if (_core is not { } core || _operation is not null || _navigating) return;
        if (!await ConfirmAsync("Reload workspace?", "Unsaved changes on this web page may be lost.", "Reload")) return;
        if (!_closed && ReferenceEquals(_core, core) && WebWorkspacePolicy.CanNavigate(core.Source)) core.Reload();
    }

    public async Task<bool> ConfirmCloseAsync() => !HasLiveWorkspace ||
        await ConfirmAsync("Close web workspace?", "Export or save your work first. Unsaved changes and unfinished exports may be lost.", "Close workspace");

    private async Task<bool> ConfirmAsync(string title, string message, string action)
    {
        if (_closed || XamlRoot is null) return false;
        try
        {
            var dialog = new ContentDialog { Title = title, Content = message, PrimaryButtonText = action,
                CloseButtonText = "Keep working", DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception) { return false; }
    }

    private void StopNavigation()
    {
        if (_operation is not null)
        {
            Reset("Workspace opening cancelled.");
            return;
        }
        _handoffOnce = null;
        _core?.Stop();
        _navigating = false; SetLoading(false); UpdateControls();
    }

    private async void DownloadStarting(CoreWebView2 sender, CoreWebView2DownloadStartingEventArgs args)
    {
        args.Handled = true;
        args.Cancel = true;
        if (_closed || !ReferenceEquals(_core, sender) || _pickingDownload || _download is not null ||
            !WebWorkspacePolicy.CanNavigate(sender.Source) || !WebWorkspacePolicy.IsExportSource(args.DownloadOperation.Uri) ||
            WebWorkspacePolicy.ExportExtension(args.ResultFilePath) is not { } extension)
        {
            if (!_closed && ReferenceEquals(_core, sender)) _status.Text = "Download blocked. Only SurveyX data exports are supported here.";
            return;
        }
        var deferral = args.GetDeferral();
        _pickingDownload = true;
        int revision = _revision; int generation = _session.Generation;
        try
        {
            var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = "SurveyX-export" };
            picker.FileTypeChoices.Add(extension[1..].ToUpperInvariant() + " file", new List<string> { extension });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(_owner));
            var file = await picker.PickSaveFileAsync();
            if (!Current(revision, generation)) return;
            if (file is null) { _status.Text = "Export cancelled."; return; }
            if (!Path.IsPathFullyQualified(file.Path) ||
                !string.Equals(WebWorkspacePolicy.ExportExtension(file.Path), extension, StringComparison.Ordinal) ||
                !PreviewUiPreferences.SafePath(file.Path))
            { _status.Text = "Choose a regular file with the offered data extension."; return; }
            args.ResultFilePath = file.Path;
            _download = args.DownloadOperation;
            _download.StateChanged += DownloadChanged;
            args.Cancel = false;
            _status.Text = "Saving survey export…";
        }
        catch (Exception) { if (Current(revision, generation)) _status.Text = "Export could not be saved."; }
        finally
        {
            _pickingDownload = false;
            try { deferral.Complete(); } catch (Exception) { }
            if (Current(revision, generation)) UpdateControls();
        }
    }

    private void DownloadChanged(CoreWebView2DownloadOperation sender, object args)
    {
        if (!ReferenceEquals(_download, sender)) return;
        if (sender.State == CoreWebView2DownloadState.InProgress) return;
        sender.StateChanged -= DownloadChanged;
        _download = null;
        if (!_closed)
        {
            _status.Text = sender.State == CoreWebView2DownloadState.Completed ? "Export saved to the selected file." : "Export interrupted or cancelled.";
            UpdateControls();
        }
    }

    private void CancelDownload()
    {
        try { _download?.Cancel(); }
        catch (Exception) { if (!_closed) _status.Text = "Could not cancel the export."; }
    }

    private void SetLoading(bool value)
    {
        _loading.IsActive = value;
        _loading.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateControls()
    {
        if (_closed) return;
        var core = _core;
        bool live = !PreviewBootDiagnostics.Enabled;
        _withAccount.IsEnabled = live && !HasLiveWorkspace;
        _withoutAccount.IsEnabled = live && !HasLiveWorkspace;
        _back.IsEnabled = core?.CanGoBack == true && !_navigating;
        _forward.IsEnabled = core?.CanGoForward == true && !_navigating;
        _reload.IsEnabled = core is not null && !_navigating && WebWorkspacePolicy.CanNavigate(core.Source);
        _stop.IsEnabled = _operation is not null || _navigating;
        _openLink.IsEnabled = _external is not null;
        _cancelDownload.IsEnabled = _download is not null;
    }

    public void Reset(string message)
    {
        _revision++;
        _operation?.Cancel(); _operation = null;
        _handoffOnce = null; _external = null;
        _core = null;
        if (_download is { } download)
        {
            download.StateChanged -= DownloadChanged;
            CancelDownload(); _download = null;
        }
        if (_browser is { } browser)
        {
            _browser = null;
            _browserHost.Children.Remove(browser);
            try { browser.Close(); } catch (Exception) { }
        }
        _navigating = false; _blocked = false;
        _intro.Visibility = Visibility.Visible;
        SetLoading(false);
        if (!_closed) { _status.Text = message; UpdateControls(); }
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        Reset("");
    }
}

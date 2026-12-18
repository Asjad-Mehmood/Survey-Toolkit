using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Composition;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Presentation;

namespace SurveyX.Toolkit.NativePreview;

public sealed partial class MainWindow : Window
{
    private readonly Grid ShellRoot = new();
    private readonly WorkspaceNavigation _navigation = new();
    private readonly PreviewAccountHost _accountHost = new();
    private readonly WebWorkspaceSession _webSession;
    private bool _closingTab;
    private bool _confirmingWindowClose, _allowWindowClose;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ServiceProvider _services;
    private readonly HomeViewModel _home;
    private readonly Dictionary<string, TabViewItem> _tabs = new(StringComparer.Ordinal);
    private ToolkitSettings _settings = ToolkitSettings.Default;
    private bool _syncing;
    private bool _closed;
    private bool _refreshing;
    private TextBlock? _catalogStatus;

    public MainWindow()
    {
        PreviewBootDiagnostics.Mark("MainWindow.Root:start");
        Title = "SurveyX Toolkit";
        _webSession = new(_accountHost);
        _webSession.Invalidated += ResetWebSessions;
        _accountHost.WebSessionsEnding += ResetWebSessions;
        Content = ShellRoot;
        PreviewBootDiagnostics.Mark("MainWindow.Root:done");
        InitializeShell();
        PreviewBootDiagnostics.Mark("MainWindow.InitializeShell:done");
        _services = PreviewComposition.Build(TextWriter.Null);
        PreviewBootDiagnostics.Mark("MainWindow.Services:done");
        _home = _services.GetRequiredService<HomeViewModel>();
        _settings = PreviewUiPreferences.Load();
        ApplySettings();
        PreviewBootDiagnostics.Mark("MainWindow.Settings:done");
        Closed += WindowClosed;
        AppWindow.Closing += WindowClosing;
        ShellRoot.SizeChanged += (_, args) =>
            BrandText.Visibility = args.NewSize.Width < 640 ? Visibility.Collapsed : Visibility.Visible;
        PreviewBootDiagnostics.Mark("MainWindow.SyncTabs:start");
        SyncTabs();
        PreviewBootDiagnostics.Mark("MainWindow.SyncTabs:done");
        if (PreviewBootDiagnostics.Enabled)
        {
            if (!_navigation.Open(WorkspaceRoutes.Account)) throw new InvalidOperationException("Account route unavailable.");
            SyncTabs();
            if (_tabs[WorkspaceRoutes.Account].Content is not AccountPane || _accountHost.Controller is not null)
                throw new InvalidOperationException("Offline account screen probe failed.");
            _navigation.Close(WorkspaceRoutes.Account);
            SyncTabs();
            PreviewBootDiagnostics.Mark("CI.AccountPane:constructed-offline");
            if (!_navigation.Open(WorkspaceRoutes.Settings)) throw new InvalidOperationException("Settings route unavailable.");
            SyncTabs();
            _navigation.Close(WorkspaceRoutes.Settings);
            SyncTabs();
            PreviewBootDiagnostics.Mark("CI.LocalSettingsPane:constructed-offline");
            if (!_navigation.Open(WorkspaceRoutes.Jobs)) throw new InvalidOperationException("Jobs route unavailable.");
            SyncTabs();
            _navigation.Close(WorkspaceRoutes.Jobs);
            SyncTabs();
            PreviewBootDiagnostics.Mark("CI.LocalJobsPane:constructed-offline");
            if (!_navigation.Open(WorkspaceRoutes.Tools)) throw new InvalidOperationException("Tools route unavailable.");
            SyncTabs();
            if (_inventoryScanning || _inventory.Count != 0 || _releaseSnapshot is not null || _releaseBusy || _packageCancellation is not null) throw new InvalidOperationException("Inventory and releases must be explicit.");
            _navigation.Close(WorkspaceRoutes.Tools);
            SyncTabs();
            PreviewBootDiagnostics.Mark("CI.ToolInventoryPane:constructed-offline");
            foreach (string id in new[] { "excel-to-kml", "traverse", "slope" })
            {
                string route = "tools/" + id;
                if (!_navigation.Open(route)) throw new InvalidOperationException("Web workspace route unavailable.");
                SyncTabs();
                if (_tabs[route].Content is not WebWorkspacePane { IsCold: true })
                    throw new InvalidOperationException("Web workspace must be constructed without network or browser allocation.");
                _navigation.Close(route);
                SyncTabs();
            }
            PreviewBootDiagnostics.Mark("CI.WebWorkspaces:constructed-offline");
            foreach (string id in new[] { "auto-draft", "folder-manager", "roadpro" })
            {
                string route = "tools/" + id;
                if (!_navigation.Open(route)) throw new InvalidOperationException("Companion route unavailable.");
                SyncTabs();
                if (_tabs[route].Content is not (CompanionToolPane { IsCold: true } or RoadProPane { IsCold: true }))
                    throw new InvalidOperationException("Companion pane must remain cold during CI.");
                _navigation.Close(route);
                SyncTabs();
            }
            PreviewBootDiagnostics.Mark("CI.Companions:constructed-offline");
            if (!_navigation.Open(WorkspaceRoutes.Engineering)) throw new InvalidOperationException("Engineering route unavailable.");
            SyncTabs();
            if (_tabs[WorkspaceRoutes.Engineering].Content is not EngineeringPane { HasUnsavedWork: false, IsBusy: false })
                throw new InvalidOperationException("Offline engineering pane construction failed.");
            _navigation.Close(WorkspaceRoutes.Engineering);
            SyncTabs();
            PreviewBootDiagnostics.Mark("CI.Engineering:constructed-offline");
            // CI screenshot route selection is intentionally limited to known offline views.
            string? capture = Environment.GetEnvironmentVariable("SURVEYX_PREVIEW_CAPTURE_ROUTE");
            if (capture is WorkspaceRoutes.Home or WorkspaceRoutes.Workspace or WorkspaceRoutes.Engineering or WorkspaceRoutes.Tools or
                WorkspaceRoutes.Jobs or WorkspaceRoutes.Settings or WorkspaceRoutes.Account or
                WorkspaceRoutes.Help or WorkspaceRoutes.Diagnostics or "tools/excel-to-kml" or
                "tools/traverse" or "tools/slope" or "tools/auto-draft" or "tools/folder-manager" or "tools/roadpro")
                OpenRoute(capture);
        }
        _ = RefreshCatalogAsync();
        if (!PreviewBootDiagnostics.Enabled) { InitializeWindowsIntegration(); _ = InitializeLocalDataAsync(); }
    }

    private void OpenRoute(string id)
    {
        if (_closed) return;
        if (!_navigation.Open(id))
        {
            StatusText.Text = "Open-tab limit reached (8). Close another tab first.";
            return;
        }
        StatusText.Text = "Native preview • account connection is opt-in";
        SyncTabs();
    }

    private void SyncTabs()
    {
        _syncing = true;
        try
        {
            var open = _navigation.OpenTabs;
            foreach (var id in _tabs.Keys.Where(id => !open.Contains(id)).ToArray())
            {
                var old = _tabs[id];
                if (old.Content is IDisposable disposable) disposable.Dispose();
                old.Content = null;
                WorkspaceTabs.TabItems.Remove(old);
                _tabs.Remove(id);
                if (id == WorkspaceRoutes.Jobs) DetachJobControls();
                if (id == WorkspaceRoutes.Settings) { DetachLocalControls(); DetachWindowsControls(); }
            }
            foreach (var id in open)
            {
                if (_tabs.ContainsKey(id)) continue;
                var route = WorkspaceRoutes.Find(id)!;
                var tab = new TabViewItem
                {
                    Tag = route.Id,
                    Header = id == WorkspaceRoutes.Home ? "Overview" : id == WorkspaceRoutes.Jobs ? "Activity" : route.Title,
                    IsClosable = id != WorkspaceRoutes.Home,
                    Content = CreateView(route)
                };
                _tabs.Add(id, tab);
                WorkspaceTabs.TabItems.Add(tab);
            }
            WorkspaceTabs.SelectedItem = _tabs[_navigation.Active];
            var selectedNavigation = _navigation.Active.StartsWith("tools/", StringComparison.Ordinal)
                ? WorkspaceRoutes.Tools : _navigation.Active;
            Navigation.SelectedItem = Navigation.MenuItems.Concat(Navigation.FooterMenuItems)
                .OfType<NavigationViewItem>().FirstOrDefault(item => item.Tag as string == selectedNavigation);
            Breadcrumb.Text = _navigation.Active == WorkspaceRoutes.Home ? "Overview" : _navigation.Active == WorkspaceRoutes.Jobs ? "Activity" : WorkspaceRoutes.Find(_navigation.Active)!.Title;
            BackButton.IsEnabled = _navigation.CanGoBack;
            ForwardButton.IsEnabled = _navigation.CanGoForward;
        }
        finally { _syncing = false; }
    }

    private void Navigation_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (!_syncing && args.InvokedItemContainer?.Tag is string id) OpenRoute(id);
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_syncing && WorkspaceTabs.SelectedItem is TabViewItem item && item.Tag is string id)
            OpenRoute(id);
    }

    private void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab.Tag is string id) _ = CloseRouteAsync(id);
    }

    private async Task CloseRouteAsync(string id)
    {
        if (_closed || _closingTab || !_tabs.TryGetValue(id, out var tab)) return;
        _closingTab = true;
        try
        {
            if (tab.Content is WebWorkspacePane web && web.HasLiveWorkspace)
            {
                // Select it so the dialog has a valid XamlRoot even for an inactive tab.
                OpenRoute(id);
                if (!await web.ConfirmCloseAsync()) return;
            }
            if (tab.Content is EngineeringPane engineering && (engineering.HasUnsavedWork || engineering.IsBusy))
            {
                OpenRoute(id);
                if (!await engineering.ConfirmCloseAsync()) return;
            }
            if (!_closed && _tabs.TryGetValue(id, out var current) && ReferenceEquals(tab, current) && _navigation.Close(id)) SyncTabs();
        }
        finally { _closingTab = false; }
    }

    private void ResetWebSessions()
    {
        if (_closed) return;
        _webSession.Reset();
        foreach (var tab in _tabs.Values)
            if (tab.Content is WebWorkspacePane pane)
                pane.Reset("Embedded session cleared. Open the tool again when ready; unsaved browser work is not restored.");
    }

    private void Back_Click(object sender, RoutedEventArgs e) { if (_navigation.Back()) SyncTabs(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (_navigation.Forward()) SyncTabs(); }
    private void OpenJobs_Click(object sender, RoutedEventArgs e) => OpenRoute(WorkspaceRoutes.Jobs);

    private void GlobalSearch_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            sender.ItemsSource = WorkspaceRoutes.Search(sender.Text).Select(r => r.Title).Take(8).ToArray();
    }

    private void GlobalSearch_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var route = args.ChosenSuggestion is string title
            ? WorkspaceRoutes.All.FirstOrDefault(r => r.Title == title)
            : WorkspaceRoutes.Search(args.QueryText).FirstOrDefault();
        if (route is null)
        {
            StatusText.Text = "No matching tool or command.";
            return;
        }
        OpenRoute(route.Id);
        sender.Text = "";
        sender.ItemsSource = Array.Empty<string>();
    }

    private void SearchShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { GlobalSearch.Focus(FocusState.Keyboard); args.Handled = true; }

    private void CloseTabShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { _ = CloseRouteAsync(_navigation.Active); args.Handled = true; }

    private void JobsShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { OpenRoute(WorkspaceRoutes.Jobs); args.Handled = true; }

    private void BackShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { if (_navigation.Back()) SyncTabs(); args.Handled = true; }

    private void ForwardShortcut_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { if (_navigation.Forward()) SyncTabs(); args.Handled = true; }

    private async Task RefreshCatalogAsync()
    {
        if (_refreshing || _closed) return;
        _refreshing = true;
        if (_catalogStatus is not null) _catalogStatus.Text = "Checking preview catalog…";
        try
        {
            await _home.RefreshAsync(_lifetime.Token);
            if (!_closed && _catalogStatus is not null)
                _catalogStatus.Text = _home.Error ?? $"{_home.Modules.Length} tools · availability not checked";
        }
        catch (OperationCanceledException) { }
        finally { _refreshing = false; }
    }

    private void ApplySettings()
    {
        ShellRoot.RequestedTheme = _settings.Theme switch
        {
            ThemePreference.Light => ElementTheme.Light,
            ThemePreference.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        Navigation.PaneDisplayMode = _settings.CompactNavigation
            ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Auto;
        if (_settings.CompactNavigation) Navigation.IsPaneOpen = false;
    }

    private void UpdateSettings(ToolkitSettings settings)
    {
        _ = SaveLocalSettingsAsync(settings);
    }

    private async void WindowClosing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (_allowWindowClose || !_tabs.TryGetValue(WorkspaceRoutes.Engineering, out var tab) ||
            tab.Content is not EngineeringPane pane || (!pane.HasUnsavedWork && !pane.IsBusy)) return;
        args.Cancel = true;
        if (_confirmingWindowClose) return;
        _confirmingWindowClose = true;
        try
        {
            OpenRoute(WorkspaceRoutes.Engineering);
            if (await pane.ConfirmCloseAsync())
            {
                _allowWindowClose = true;
                Close();
            }
        }
        catch (Exception) { StatusText.Text = "Save or close the engineering workspace before exiting."; }
        finally { _confirmingWindowClose = false; }
    }

    private void WindowClosed(object sender, WindowEventArgs args)
    {
        if (_closed) return;
        _closed = true;
        StopWindowsIntegration();
        _lifetime.Cancel();
        foreach (var item in _tabs.Values)
            if (item.Content is IDisposable disposable) disposable.Dispose();
        _webSession.Invalidated -= ResetWebSessions;
        _accountHost.WebSessionsEnding -= ResetWebSessions;
        _webSession.Dispose();
        _accountHost.Dispose();
        _services.Dispose();
        _lifetime.Dispose();
    }
}

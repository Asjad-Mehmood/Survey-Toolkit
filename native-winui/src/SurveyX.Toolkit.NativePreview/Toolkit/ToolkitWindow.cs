using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Infrastructure;
using SurveyX.Toolkit.Tools;
using Windows.UI;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The Survey Toolkit's window, laid out as the Flutter Toolkit is (lib/src/workspace/workspace_shell.dart
/// and lib/src/screens/tools_screen.dart): a sidebar with Home and the six apps, a top bar with search and
/// "Check for updates", and Home with the welcome banner, Your tools, the updates card and Recent activity.
/// The screens are built in code and rebuilt from the tools model whenever it changes.</summary>
internal sealed partial class ToolkitWindow : Window
{
    /// <summary>The apps in the sidebar: the Flutter Toolkit's workspaceApps.</summary>
    internal static readonly (string Id, string Name)[] Apps =
    [
        ("excel-to-kml", "Excel to KML"), ("traverse", "Traverse & Level"), ("slope", "Slope Calculator"),
        ("auto-draft", "Auto Drafting"), ("folder-manager", "Project Folder Manager"), ("roadpro", "RoadPro"),
    ];

    private const string ThemeKey = "theme", SidebarKey = "sidebar";
    private readonly CancellationTokenSource _life = new();
    private AutoUpdater? _auto;
    /// <summary>The sign-in carried over from the current Toolkit, used once and then forgotten.</summary>
    private string? _oldSignIn;
    private readonly PreviewTray _notices = new(7);
    /// <summary>How often automatic updates look for something new.</summary>
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(4), RetryAfter = TimeSpan.FromMinutes(15);
    private readonly ToolkitModel _model;
    private readonly ToolkitStore _store;
    private readonly PreviewAccountHost _account = new();
    private readonly WebsiteTransport? _transport;
    private readonly bool _sample = PreviewBootDiagnostics.Enabled;
    private readonly Grid _root = new();
    private readonly Dictionary<string, FrameworkElement> _keptPages = new(StringComparer.Ordinal);
    private ToolkitTheme _t;
    private string _route = "home";
    private string _filter = "all";
    private string _search = "";
    private double _width = 1280;
    private bool _renderQueued;
    private ScrollViewer? _pageScroll;
    private string _scrollRoute = "";
    private double _scrollOffset;
    private bool _updatingAll;
    private Grid? _main;
    private bool _dirty;

    public ToolkitWindow()
    {
        Title = "Survey Toolkit";
        _store = _sample ? ToolkitStore.Memory() : new ToolkitStore(Path.Combine(PreviewPaths.Root, "Data", "toolkit.json"));
        if (!_sample)
        {
            // the first time: bring over what the current Survey Toolkit remembers on this PC
            try { _oldSignIn = OldToolkit.ImportOnce(_store, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)).SignInToken; }
            catch (Exception) { }
        }
        _t = new ToolkitTheme(_store.Read(ThemeKey) == "dark");
        var places = Places.FromEnvironment();
        var host = new WindowsToolHost();
        IToolkitApi api;
        IDetector detector;
        ToolInstaller? installer = null;
        if (_sample)
        {
            var sample = new SampleToolkit();
            api = sample;
            detector = sample;
        }
        else
        {
            _transport = WebsiteTransport.CreateProduction(PreviewBuild.Version);
            _account.Enable();
            api = new ToolkitWebsiteApi(_transport, () => _account.Controller);
            detector = new Detector(places, host, () => _store.Read(ToolkitModel.FolderKey));
            installer = new ToolInstaller(places, detector, host);
        }
        _model = new ToolkitModel(api, _store, detector, installer, WindowsToolHost.StartDetached, PreviewBuild.Version);
        _model.Changed += QueueRender;
        if (!_sample && installer is not null) _auto = new AutoUpdater(_model, Notify);
        Content = _root;
        SizeToScreen();
        _root.SizeChanged += (_, e) =>
        {
            bool crossed = Breakpoint(e.NewSize.Width) != Breakpoint(_width);
            _width = e.NewSize.Width;
            if (crossed) QueueRender();
        };
        string? capture = Environment.GetEnvironmentVariable("SURVEYX_PREVIEW_CAPTURE_ROUTE");
        if (_sample && capture is not null) ApplyCaptureRoute(capture);
        Render();
        Closed += (_, _) => { _life.Cancel(); _notices.Dispose(); _account.Dispose(); _transport?.Dispose(); foreach (var p in _keptPages.Values) (p as IDisposable)?.Dispose(); };
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        if (!_sample && _account.Controller is { } c)
        {
            try
            {
                await c.RestoreSavedSessionAsync(_life.Token);
                if (_oldSignIn is { } old && c.View.State != SessionState.SignedIn)
                {
                    // signed in to the current Toolkit: stay signed in, checked with the website first
                    await c.RestoreAsync(old, _life.Token);
                    if (c.View.State == SessionState.SignedIn) await c.SaveCurrentSessionAsync(_life.Token);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { }
            finally { _oldSignIn = null; }
            QueueRender();
        }
        if (_auto is null)
        {
            try { await _model.RefreshAsync(_life.Token); }
            catch (OperationCanceledException) { }
            return;
        }
        // automatic updates: now, then every four hours; a program that was open is tried again sooner
        while (!_life.IsCancellationRequested)
        {
            try { await _auto.CheckAsync(_life.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception) { } // one bad check never stops the next one
            try { await Task.Delay(_auto.RetrySoon ? RetryAfter : CheckEvery, _life.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>A Windows notification from the Toolkit (an automatic update, or one that keeps failing).</summary>
    private void Notify(string title, string text) => DispatcherQueue.TryEnqueue(() =>
    {
        try { _notices.Show(WinRT.Interop.WindowNative.GetWindowHandle(this), title, text); }
        catch (Exception) { }
    });

    private void ApplyCaptureRoute(string capture)
    {
        switch (capture)
        {
            case "home-dark": _t = new ToolkitTheme(true); break;
            case "updates": _filter = "updates"; break;
            case "home": case "settings": case "help": case "account": _route = capture; break;
            default:
                if (capture.StartsWith("tools/", StringComparison.Ordinal)) _route = capture["tools/".Length..];
                break;
        }
    }

    /// <summary>Opens at 1400 × 900, or smaller on a smaller screen, centred.</summary>
    private void SizeToScreen()
    {
        try
        {
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
            int w = Math.Min(1400, area.Width - 40), h = Math.Min(900, area.Height - 40);
            if (w < 640 || h < 480) return;
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        }
        catch (Exception) { }
    }

    private static int Breakpoint(double w) => w < 900 ? 0 : w < 1240 ? 1 : 2;

    /// <summary>Model changes come from any thread and in bursts (download progress): one redraw on the UI thread.</summary>
    private void QueueRender()
    {
        // an open web app is left alone (a redraw would move its browser); the rest is redrawn on leaving it
        if (WebWorkspacePolicy.PathFor(_route) is not null) { _dirty = true; return; }
        if (_renderQueued) return;
        _renderQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _renderQueued = false;
            Render();
        });
    }

    private void Navigate(string route)
    {
        if (_route == route) return;
        _route = route;
        _dirty = false;
        Render();
    }

    // ------------------------------------------------------------------ the shell

    private void Render()
    {
        if (_pageScroll is not null && _scrollRoute == _route) _scrollOffset = _pageScroll.VerticalOffset;
        else _scrollOffset = 0;
        _root.Children.Clear();
        _root.ColumnDefinitions.Clear();
        _root.RequestedTheme = _t.ElementTheme;
        _root.Background = B(_t.Background);
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sidebar = Sidebar();
        _root.Children.Add(sidebar);
        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(main, 1);
        _root.Children.Add(main);
        _main = main;
        bool app = Apps.Any(a => a.Id == _route);
        if (!app)
        {
            main.Children.Add(TopBar());
        }
        main.Children.Add(PageElement(app));
    }

    /// <summary>The page under the top bar; typing in search redraws only this, so the search box keeps its cursor.</summary>
    private FrameworkElement PageElement(bool app)
    {
        FrameworkElement page = _route switch
        {
            "home" => Scroll(Home()),
            "settings" => Scroll(SettingsPage()),
            "help" => Scroll(HelpPage()),
            "account" => Scroll(AccountPage()),
            _ when app => AppPage(_route),
            _ => Scroll(Home()),
        };
        Grid.SetRow(page, app ? 0 : 1);
        if (app) Grid.SetRowSpan(page, 2);
        page.Tag = "page";
        return page;
    }

    private void RenderPage()
    {
        if (_main is null) { Render(); return; }
        foreach (var old in _main.Children.OfType<FrameworkElement>().Where(e => Equals(e.Tag, "page")).ToList()) _main.Children.Remove(old);
        _scrollOffset = 0;
        _main.Children.Add(PageElement(false));
    }

    private FrameworkElement Kept(string key, Func<FrameworkElement> make)
    {
        if (!_keptPages.TryGetValue(key, out var page)) _keptPages[key] = page = make();
        if (page.Parent is Panel p) p.Children.Remove(page);
        return page;
    }

    private ScrollViewer Scroll(UIElement content)
    {
        var s = new ScrollViewer
        {
            Content = new Border { Padding = new Thickness(_width < 900 ? 16 : 28, 4, _width < 900 ? 16 : 28, 28), Child = content },
            HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        double offset = _scrollOffset;
        if (offset > 0) s.Loaded += (_, _) => s.ChangeView(null, offset, null, disableAnimation: true);
        _pageScroll = s;
        _scrollRoute = _route;
        return s;
    }

    private bool SidebarOpen => _store.Read(SidebarKey) != "small" || _width < 0;

    private UIElement Sidebar()
    {
        bool wide = _width >= 900 && SidebarOpen;
        var stack = new StackPanel { Spacing = 2 };
        // the logo and name
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(wide ? 16 : 0, 16, 0, 18), HorizontalAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center };
        brand.Children.Add(new Image { Source = Logo(), Width = 28, Height = 28 });
        if (wide) brand.Children.Add(Ui.Text("Survey Toolkit", 15, _t.Ink, FontWeights.Bold));
        stack.Children.Add(brand);
        stack.Children.Add(NavItem("home", "Home", null, "\uE80F", wide));
        if (wide) stack.Children.Add(new Border { Padding = new Thickness(20, 14, 0, 6), Child = Ui.Text("Apps", 12, _t.Muted, FontWeights.SemiBold) });
        else stack.Children.Add(new Border { Height = 10 });
        foreach (var (id, name) in Apps) stack.Children.Add(NavItem(id, name, id, null, wide));

        var bottom = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 10) };
        bottom.Children.Add(new Border { Height = 1, Background = B(_t.Line), Margin = new Thickness(0, 0, 0, 8) });
        bottom.Children.Add(NavItem("settings", "Settings", null, "\uE713", wide));
        bottom.Children.Add(NavItem("help", "Help", null, "\uE897", wide));
        bottom.Children.Add(AccountTile(wide));

        var g = new Grid { Width = wide ? 240 : 72, Background = B(_t.Card), BorderBrush = B(_t.Line), BorderThickness = new Thickness(0, 0, 1, 0) };
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        g.Children.Add(scroll);
        Grid.SetRow(bottom, 1);
        g.Children.Add(bottom);
        return g;
    }

    private Button NavItem(string route, string name, string? toolId, string? glyph, bool wide)
    {
        bool on = _route == route;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        if (toolId is not null) row.Children.Add(Ui.IconTile(_t, toolId, 26));
        else row.Children.Add(new Border { Width = 26, Height = 26, Child = new FontIcon { Glyph = glyph!, FontFamily = ToolkitTheme.Icons, FontSize = 16, Foreground = B(on ? _t.Highlight : _t.Ink) } });
        if (wide) row.Children.Add(Ui.Text(name, 13.5, on ? _t.Highlight : _t.Ink, on ? FontWeights.SemiBold : FontWeights.Normal));
        var content = new Grid();
        content.Children.Add(row);
        if (on) content.Children.Add(new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(2), Background = B(_t.Highlight), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-10, 0, 0, 0) });
        var b = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Background = B(on ? _t.Selected : Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(wide ? 12 : 0, 8, 8, 8),
            Margin = new Thickness(8, 0, 8, 0),
            MinHeight = 40,
        };
        b.Resources["ButtonBackgroundPointerOver"] = B(on ? _t.Selected : _t.CardSoft);
        b.Resources["ButtonBackgroundPressed"] = B(_t.Selected);
        ToolTipService.SetToolTip(b, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => Navigate(route);
        return b;
    }

    private UIElement AccountTile(bool wide)
    {
        var view = _account.Controller?.View;
        bool signedIn = view is { State: SessionState.SignedIn, Identity: not null };
        string name = signedIn ? view!.Identity!.Name : "Sign in";
        string sub = signedIn ? view!.Identity!.Email : "Your SurveyX Digital account";
        string initial = signedIn && name.Length > 0 ? name[..1].ToUpperInvariant() : "?";
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = B(_t.CardSoft),
            Child = signedIn
                ? new TextBlock { Text = initial, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = B(_t.Ink), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : Ui.Glyph("\uE77B", 14, _t.Muted),
        });
        if (wide)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(name, 13, _t.Ink, FontWeights.SemiBold));
            text.Children.Add(Ui.Text(sub, 11.5, _t.Muted));
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
        }
        var b = new Button
        {
            Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = wide ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
            Background = B(_route == "account" ? _t.Selected : Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(8, 4, 8, 0),
        };
        b.Resources["ButtonBackgroundPointerOver"] = B(_t.CardSoft);
        ToolTipService.SetToolTip(b, "Account");
        b.Click += (_, _) => Navigate("account");
        return b;
    }

    private static BitmapImage Logo() => new(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "toolkit-logo.png")));

    private UIElement TopBar()
    {
        var g = new Grid { Padding = new Thickness(_width < 900 ? 16 : 28, 16, _width < 900 ? 16 : 28, 16), ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var search = new TextBox
        {
            PlaceholderText = _width < 900 ? "Search tools…" : "Search tools… (e.g. Excel to KML)",
            Text = _search,
            Height = 40,
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(40, 9, 16, 8),
            Background = B(_t.Card),
            BorderBrush = B(_t.Line),
            VerticalContentAlignment = VerticalAlignment.Center,
            MaxWidth = 860,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(search, "Search tools");
        search.TextChanged += (_, _) =>
        {
            _search = search.Text;
            if (_route != "home") { _route = "home"; Render(); FindSearch()?.Focus(FocusState.Programmatic); }
            else RenderPage();
        };
        var searchHost = new Grid();
        searchHost.Children.Add(search);
        searchHost.Children.Add(new FontIcon { Glyph = "\uE721", FontFamily = ToolkitTheme.Icons, FontSize = 14, Foreground = B(_t.Muted), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(15, 0, 0, 0), IsHitTestVisible = false });
        searchHost.Tag = "search";
        g.Children.Add(searchHost);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (_width >= 900)
            actions.Children.Add(Ui.Outlined(_t, _model.Busy ? "Checking…" : "Check for updates", "\uE72C", (_, _) => _ = _model.RefreshAsync(_life.Token), enabled: !_model.Busy));
        else
            actions.Children.Add(Ui.IconButton(_t, "\uE72C", "Check for updates", (_, _) => _ = _model.RefreshAsync(_life.Token)));
        actions.Children.Add(Bell());
        actions.Children.Add(Ui.IconButton(_t, _t.Dark ? "\uE706" : "\uE708", _t.Dark ? "Light mode" : "Dark mode", (_, _) =>
        {
            _t = new ToolkitTheme(!_t.Dark);
            _store.Write(ThemeKey, _t.Dark ? "dark" : "light");
            Render();
        }));
        Grid.SetColumn(actions, 1);
        g.Children.Add(actions);
        return g;
    }

    private TextBox? FindSearch()
    {
        if (_main is null) return null;
        foreach (var row in _main.Children)
            if (row is Grid bar)
                foreach (var item in bar.Children)
                    if (item is Grid { Tag: "search" } host)
                    {
                        var box = host.Children.OfType<TextBox>().FirstOrDefault();
                        if (box is not null) box.SelectionStart = box.Text.Length;
                        return box;
                    }
        return null;
    }

    /// <summary>The bell: what is new (updates waiting), or "Nothing new."</summary>
    private UIElement Bell()
    {
        var updates = _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable).ToList();
        var bell = Ui.IconButton(_t, "\uEA8F", "Notifications", (_, _) => { });
        var flyout = new MenuFlyout();
        if (updates.Count == 0) flyout.Items.Add(new MenuFlyoutItem { Text = "Nothing new.", IsEnabled = false });
        foreach (var t in updates)
        {
            var item = new MenuFlyoutItem { Text = $"{t.Name}: update to {t.Version}" };
            item.Click += (_, _) => { _filter = "updates"; Navigate("home"); Render(); };
            flyout.Items.Add(item);
        }
        FlyoutBase.SetAttachedFlyout(bell, flyout);
        bell.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(bell);
        if (updates.Count == 0) return bell;
        var g = new Grid();
        g.Children.Add(bell);
        g.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = B(Hex(0xDC2626)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 7, 0), IsHitTestVisible = false });
        return g;
    }

    internal static string Ago(DateTimeOffset? at)
    {
        if (at is null) return "not checked yet";
        var d = DateTimeOffset.Now - at.Value;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} min ago";
        if (d < TimeSpan.FromDays(1)) return $"{(int)d.TotalHours} h ago";
        return at.Value.ToLocalTime().ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
    }

    private Color PillFore(ToolState s) => s switch
    {
        ToolState.UpdateAvailable => _t.Dark ? _t.Accent : Hex(0x8A5A00),
        ToolState.UpToDate => _t.Rise,
        _ => _t.Muted,
    };

    private Color PillBack(ToolState s) => s switch
    {
        ToolState.UpdateAvailable => WithAlpha(_t.Accent, _t.Dark ? 0.18 : 0.16),
        ToolState.UpToDate => WithAlpha(_t.Rise, _t.Dark ? 0.18 : 0.10),
        _ => _t.CardSoft,
    };
}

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
        _t = new ToolkitTheme(DarkFor(_store.Read(ThemeKey) ?? "system"));
        // Inter for every control's text too (text boxes, menus, dialogs), as in the Flutter Toolkit
        try
        {
            Microsoft.UI.Xaml.Application.Current.Resources["ContentControlThemeFontFamily"] = ToolkitTheme.Text;
            Microsoft.UI.Xaml.Application.Current.Resources["SymbolThemeFontFamily"] = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        }
        catch (Exception) { }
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
        LoadKeptFeeds();
        if (!_sample && installer is not null) _auto = new AutoUpdater(_model, Notify);
        Content = _root;
        SetUpWindowChrome();
        SizeToScreen();
        Shortcuts();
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
            finally { _oldSignIn = null; _restored = true; }
            QueueRender();
            _ = CommunityIntroAsync();
            _ = LoadFeedsAsync();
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
            case "updates": _route = "updates"; break;
            case "palette": _root.Loaded += (_, _) => _ = ShowPaletteAsync(); break;
            case "home": case "settings": case "account": _route = capture; break;
            case "help": _root.Loaded += (_, _) => _ = ShowHelpAsync(); break;
            case "community": _root.Loaded += (_, _) => _ = ShowCommunityAsync(intro: true); break;
            default:
                if (capture.StartsWith("tools/", StringComparison.Ordinal)) _route = capture["tools/".Length..];
                else if (capture.StartsWith("details/", StringComparison.Ordinal)) _route = "tool/" + capture["details/".Length..];
                break;
        }
    }

    private bool _mica;

    /// <summary>A Windows 11 window: the sidebar and title on Mica (the frosted desktop colour), the page on its own
    /// raised layer; the title bar is part of the window. Windows 10 (no Mica) gets plain colours instead.</summary>
    private void SetUpWindowChrome()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            AppWindow.TitleBar.PreferredHeightOption = Microsoft.UI.Windowing.TitleBarHeightOption.Tall;
        }
        catch (Exception) { }
        try
        {
            // the CI screenshots can't capture Mica: they show the plain colours
            if (!_sample && Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
            {
                SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
                _mica = true;
            }
        }
        catch (Exception) { _mica = false; }
    }

    /// <summary>The title bar's buttons (minimise, maximise, close) in the theme's colours.</summary>
    private void CaptionColours()
    {
        try
        {
            var bar = AppWindow.TitleBar;
            bar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            bar.ButtonForegroundColor = _t.Ink;
            bar.ButtonInactiveForegroundColor = _t.Muted;
            bar.ButtonHoverBackgroundColor = WithAlpha(_t.Ink, 0.07);
            bar.ButtonHoverForegroundColor = _t.Ink;
            bar.ButtonPressedBackgroundColor = WithAlpha(_t.Ink, 0.12);
            bar.ButtonPressedForegroundColor = _t.Ink;
        }
        catch (Exception) { }
    }

    /// <summary>The colour behind the sidebar and title: Mica shows through, or a soft tint of the page.</summary>
    private Brush ShellBrush => _mica ? B(Microsoft.UI.Colors.Transparent) : B(_t.Dark ? Hex(0x0C1019) : Hex(0xE8ECF6));

    /// <summary>The title bar: the logo and name; dragging it moves the window.</summary>
    private Grid TitleBar()
    {
        var g = new Grid { Height = 48, Background = B(Microsoft.UI.Colors.Transparent) };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
        row.Children.Add(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Child = new Image { Source = Logo(), Width = 20, Height = 20 } });
        row.Children.Add(Ui.Text("Survey Toolkit", 13, _t.Ink, FontWeights.SemiBold));
        var tag = Ui.Text("by SurveyX Digital", 12, _t.Muted);
        tag.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(tag);
        g.Children.Add(row);
        return g;
    }

    /// <summary>The keys of the Flutter Toolkit: Ctrl+1 Home, Ctrl+2 to Ctrl+7 the apps, Ctrl+, Settings, F1 Help.</summary>
    private void Shortcuts()
    {
        void Key(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers mods, Action act)
        {
            var k = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = mods };
            k.Invoked += (_, e) => { e.Handled = true; if (!NeedsSignIn) act(); };
            _root.KeyboardAccelerators.Add(k);
        }
        var ctrl = Windows.System.VirtualKeyModifiers.Control;
        Key(Windows.System.VirtualKey.Number1, ctrl, () => Navigate("home"));
        for (int i = 0; i < Apps.Length; i++)
        {
            string id = Apps[i].Id;
            Key(Windows.System.VirtualKey.Number2 + i, ctrl, () => Navigate(id));
        }
        Key((Windows.System.VirtualKey)188, ctrl, () => Navigate("settings"));
        Key(Windows.System.VirtualKey.F1, Windows.System.VirtualKeyModifiers.None, () => _ = ShowHelpAsync());
        Key(Windows.System.VirtualKey.K, ctrl, () => _ = ShowPaletteAsync());
        _root.KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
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

    /// <summary>The window widths where the layout changes (the top bar, the sidebar, the banner's scene, the
    /// side column, the number of card columns): a redraw is needed only when one is crossed.</summary>
    private static readonly double[] Breaks = [696, 760, 900, 904, 1124, 1240, 1256, 1324, 1696];
    private static int Breakpoint(double w) => Breaks.Count(b => w >= b);

    /// <summary>"As Windows" follows Windows' own light or dark choice.</summary>
    private static bool DarkFor(string mode) => mode switch
    {
        "dark" => true,
        "light" => false,
        _ => SystemDark(),
    };

    private static bool SystemDark()
    {
        try
        {
            var bg = new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background);
            return bg.R + bg.G + bg.B < 384;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Who is signed in (the CI preview pretends a tester, to show the signed-in look).</summary>
    private (string Name, string Email)? Who =>
        _sample ? ("Test Surveyor", "tester@example.com")
        : _account.Controller?.View is { State: SessionState.SignedIn or SessionState.Offline, Identity: { } id } ? (id.Name, id.Email) : null;

    /// <summary>As in the Flutter Toolkit, the window needs a signed-in account: until then it shows only the sign-in.</summary>
    private bool NeedsSignIn => !_sample && _restored && _account.Controller is { } c && c.View.State is not (SessionState.SignedIn or SessionState.Offline);
    private bool _restored;

    private bool InApp => Apps.Any(a => a.Id == _route);

    private async Task SignOutAsync()
    {
        if (_account.Controller is not { } c) return;
        try { await c.LogoutAsync(_life.Token); }
        catch (OperationCanceledException) { return; }
        ClearWebApps();
        _route = "home";
        Render();
    }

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
        _root.RowDefinitions.Clear();
        _root.RequestedTheme = _t.ElementTheme;
        _root.Background = ShellBrush;
        CaptionColours();
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var title = TitleBar();
        Grid.SetColumnSpan(title, 2);
        _root.Children.Add(title);
        try { SetTitleBar(title); } catch (Exception) { }
        if (NeedsSignIn || (_route == "account" && _sample) || (!_sample && !_restored && _account.Controller is not null))
        {
            _main = null;
            var signin = Safe(() => SignInScreen(checking: !_sample && !_restored), "sign-in");
            Grid.SetRow(signin, 1);
            _root.Children.Add(signin);
            return;
        }
        if (_route == "account") _route = "home";
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sidebar = Sidebar();
        Grid.SetRow((FrameworkElement)sidebar, 1);
        _root.Children.Add(sidebar);
        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        // the page sits on its own layer, its top-left corner rounded, as in Windows 11's own apps
        var layer = new Border
        {
            Background = B(_t.Background), BorderBrush = B(_t.Line), BorderThickness = new Thickness(1, 1, 0, 0),
            CornerRadius = new CornerRadius(10, 0, 0, 0), Child = main,
        };
        Grid.SetColumn(layer, 1);
        Grid.SetRow(layer, 1);
        _root.Children.Add(layer);
        _main = main;
        bool app = Apps.Any(a => a.Id == _route);
        if (_route == "home") main.Children.Add(TopBar());
        main.Children.Add(Safe(() => PageElement(app), _route));
        if (ProgressCard() is { } progress)
        {
            Grid.SetColumnSpan(progress, 2);
            Grid.SetRow(progress, 1);
            _root.Children.Add(progress);
        }
    }

    /// <summary>Draws a page; if drawing it fails, says so on the page instead of closing the Toolkit.</summary>
    private FrameworkElement Safe(Func<UIElement> make, string what)
    {
        try { return (FrameworkElement)make(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            PreviewBootDiagnostics.Mark("Render " + what, e);
            var box = Ui.Notice(_t, "This page could not be shown. Report a problem from Help, and the Toolkit's version will be sent with it.", warn: true);
            box.Margin = new Thickness(28);
            box.VerticalAlignment = VerticalAlignment.Top;
            box.Tag = "page";
            Grid.SetRow(box, 1);
            return box;
        }
    }

    /// <summary>The page under the top bar; typing in search redraws only this, so the search box keeps its cursor.</summary>
    private FrameworkElement PageElement(bool app)
    {
        FrameworkElement page = _route switch
        {
            "home" => Scroll(Home()),
            "settings" => SettingsScreen(),
            "updates" => UpdatesPage(),
            _ when _route.StartsWith("tool/", StringComparison.Ordinal) && _model.Tools.Concat(BuiltInTools.All).Any(t => "tool/" + t.Id == _route) => ToolPage(_route["tool/".Length..]),
            _ when app => AppPage(_route),
            _ => Scroll(Home()),
        };
        bool full = _route != "home";
        Grid.SetRow(page, full ? 0 : 1);
        if (full) Grid.SetRowSpan(page, 2);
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

    private ScrollViewer Scroll(UIElement content, Thickness? padding = null)
    {
        // a page with a greatest width fills the window up to it, then stays centred
        if (content is FrameworkElement f) f.HorizontalAlignment = HorizontalAlignment.Stretch;
        var s = new ScrollViewer
        {
            Content = new Border { Padding = padding ?? new Thickness(_width < 900 ? 16 : 28, 4, _width < 900 ? 16 : 28, 32), Child = content },
            HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        double offset = _scrollOffset;
        if (offset > 0) s.Loaded += (_, _) => s.ChangeView(null, offset, null, disableAnimation: true);
        _pageScroll = s;
        _scrollRoute = _route;
        return s;
    }

    private bool SidebarOpen => _store.Read(SidebarKey) != "small";

    /// <summary>The sidebar's width: 248 with names, 64 with icons only (a narrow window, or chosen in Settings).</summary>
    private bool SidebarWide => _width >= 900 && SidebarOpen && !InApp;
    private double SidebarWidth => SidebarWide ? 248 : 64;

    /// <summary>The sidebar, as in the Flutter Toolkit (workspace_shell.dart): the logo and name in a 48 px header,
    /// Home, the apps, then Help, Settings and the account at the foot.</summary>
    private UIElement Sidebar()
    {
        bool wide = SidebarWide;
        var head = new Border { Height = 0 };
        var list = new StackPanel { Padding = new Thickness(0, 2, 0, 8) };
        list.Children.Add(NavItem("home", "Home", null, "\uE80F", wide));
        list.Children.Add(NavItem("updates", "Updates", null, ToolkitTheme.SystemUpdate, wide, _model.CountIn(ToolState.UpdateAvailable)));
        if (wide) list.Children.Add(new Border { Padding = new Thickness(20, 14, 16, 6), Child = Ui.Text("Apps", 11.5, _t.Muted, FontWeights.SemiBold) });
        else list.Children.Add(new Border { Height = 8 });
        foreach (var (id, name) in Apps) list.Children.Add(NavItem(id, name, id, null, wide));

        var bottom = new StackPanel { Padding = new Thickness(0, 6, 0, 8) };
        bottom.Children.Add(NavItem("help", "Help", null, "\uE897", wide));
        bottom.Children.Add(NavItem("settings", "Settings", null, "\uE713", wide));
        bottom.Children.Add(AccountTile(wide));

        var g = new Grid { Width = wide ? 248 : 64, Background = B(Microsoft.UI.Colors.Transparent) };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.Children.Add(head);
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        g.Children.Add(scroll);
        Grid.SetRow(bottom, 2);
        g.Children.Add(bottom);
        return g;
    }

    /// <summary>One line of the sidebar: a quiet hover, and a bar and tint on the page that is showing.</summary>
    private Button NavItem(string route, string name, string? toolId, string? glyph, bool wide, int count = 0)
    {
        bool on = _route == route || (route != "home" && _route == "tool/" + route);
        // an app with an update waiting gets a gold dot
        bool dot = toolId is not null && _model.Tools.FirstOrDefault(t => t.Id == toolId) is { } tool && _model.StateOfTool(tool) == ToolState.UpdateAvailable;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        // the bar on the left of the page that is showing, as in Windows 11
        if (wide) row.Children.Add(new Border { Width = 3, Height = on ? 16 : 0, CornerRadius = new CornerRadius(2), Background = B(_t.Highlight), Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
        if (toolId is not null) row.Children.Add(Ui.IconTile(_t, toolId, 26));
        else row.Children.Add(new Border { Width = 26, Height = 26, Child = Ui.Glyph(glyph!, 20, on ? _t.Highlight : _t.Muted) });
        if (wide)
        {
            var text = Ui.Text(name, 13.5, on ? _t.Highlight : _t.Ink, on ? FontWeights.SemiBold : FontWeights.Medium);
            text.Margin = new Thickness(10, 0, 0, 0);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
        }
        var content = new Grid();
        content.Children.Add(row);
        if (count > 0)
        {
            // how many updates are waiting
            var badge = new Border
            {
                MinWidth = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = B(_t.Accent), Padding = new Thickness(6, 0, 6, 0),
                HorizontalAlignment = wide ? HorizontalAlignment.Right : HorizontalAlignment.Right, VerticalAlignment = wide ? VerticalAlignment.Center : VerticalAlignment.Top,
                Margin = wide ? new Thickness(0, 0, 10, 0) : new Thickness(0, -4, -6, 0),
                Child = new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 11, FontWeight = FontWeights.Bold, FontFamily = Font(FontWeights.Bold), Foreground = B(_t.OnAccent), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            content.Children.Add(badge);
        }
        else if (dot)
            content.Children.Add(new Border
            {
                Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = B(_t.Accent), BorderBrush = B(_t.Card), BorderThickness = new Thickness(1.5),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = wide ? VerticalAlignment.Center : VerticalAlignment.Top,
                Margin = wide ? new Thickness(0, 0, 14, 0) : new Thickness(0, 2, 2, 0),
            });
        ToolTipService.SetToolTip(content, count > 0 ? $"{name}: {count} waiting" : name);
        var b = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Background = B(on ? _t.Selected : Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(0),
            Margin = new Thickness(8, 1, 8, 1),
            MinHeight = 42,
        };
        b.Resources["ButtonBackground"] = B(on ? _t.Selected : Microsoft.UI.Colors.Transparent);
        b.Resources["ButtonBackgroundPointerOver"] = B(on ? _t.Selected : WithAlpha(_t.Ink, 0.05));
        b.Resources["ButtonBackgroundPressed"] = B(WithAlpha(_t.Ink, 0.08));
        if (wide) b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, name);
        b.Click += (_, _) => { if (route == "help") _ = ShowHelpAsync(); else Navigate(route); };
        return b;
    }

    /// <summary>Who is signed in, at the foot of the sidebar; pressing it offers Sign out (workspace_shell.dart _AccountTile).</summary>
    private UIElement AccountTile(bool wide)
    {
        var who = Who;
        string name = who?.Name is { Length: > 0 } n ? n : who?.Email ?? "Sign in";
        string sub = who?.Email ?? "Your SurveyX Digital account";
        string initial = who is null ? "?" : name[..1].ToUpperInvariant();
        var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(wide ? 10 : 0, 4, wide ? 6 : 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new Border
        {
            Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = B(WithAlpha(_t.Action, 0.14)), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = initial, FontSize = 11.5, FontWeight = FontWeights.SemiBold, FontFamily = Font(FontWeights.SemiBold), Foreground = B(_t.Action), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        if (wide)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(name, 12.5, _t.Ink, FontWeights.SemiBold));
            text.Children.Add(Ui.Text(sub, 11.5, _t.Muted));
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var unfold = Ui.Glyph(ToolkitTheme.UnfoldMore, 16, _t.Muted);
            Grid.SetColumn(unfold, 2);
            row.Children.Add(unfold);
        }
        var b = new Button
        {
            Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = wide ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
            Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(0), Margin = new Thickness(8, 1, 8, 1), MinHeight = 42,
        };
        b.Resources["ButtonBackgroundPointerOver"] = B(Blend(_t.Card, _t.Ink, 0.05));
        b.Resources["ButtonBackgroundPressed"] = B(Blend(_t.Card, _t.Ink, 0.08));
        ToolTipService.SetToolTip(b, "Account");
        if (who is { } w)
        {
            var menu = new MenuFlyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft };
            menu.Items.Add(new MenuFlyoutItem { Text = w.Email, IsEnabled = false, FontSize = 12, FontFamily = ToolkitTheme.Text });
            menu.Items.Add(MenuItem("My dashboard", "\uE8A7", () => WindowsToolHost.OpenInBrowser("https://www.surveyxdigital.com/dashboard")));
            menu.Items.Add(MenuItem("Sign out", "\uF3B1", () => _ = SignOutAsync()));
            FlyoutBase.SetAttachedFlyout(b, menu);
            b.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(b);
        }
        else b.Click += (_, _) => Navigate("account");
        return b;
    }

    private static MenuFlyoutItem MenuItem(string text, string glyph, Action act)
    {
        var item = new MenuFlyoutItem
        {
            Text = text, FontSize = 13, FontFamily = ToolkitTheme.Text,
            Icon = new FontIcon { Glyph = MapIcon(glyph), FontFamily = ToolkitTheme.Icons, FontSize = 16 },
        };
        item.Click += (_, _) => act();
        return item;
    }

    private static BitmapImage Logo() => new(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "toolkit-logo.png")));

    /// <summary>Home's top bar (tools_screen.dart _TopBar): search, Check for updates, the bell, light or dark.</summary>
    private UIElement TopBar()
    {
        bool narrow = _width < 760;
        var g = new Grid { Padding = new Thickness(_width < 900 ? 16 : 28, 16, 20, 16), ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var search = new TextBox
        {
            PlaceholderText = narrow ? "Filter your tools…" : "Filter your tools… (Ctrl+K to go anywhere)",
            Text = _search,
            FontSize = 13,
            FontFamily = ToolkitTheme.Text,
            Height = 32, MinHeight = 32,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(47, 6, 16, 5),
            Background = B(_t.Card),
            BorderBrush = B(_t.Line),
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        search.Resources["TextControlBorderBrushPointerOver"] = B(_t.Line);
        search.Resources["TextControlBorderBrushFocused"] = B(_t.Highlight);
        search.Resources["TextControlBackgroundPointerOver"] = B(_t.Card);
        search.Resources["TextControlBackgroundFocused"] = B(_t.Card);
        search.Resources["TextControlPlaceholderForeground"] = B(_t.Muted);
        search.Resources["TextControlPlaceholderForegroundPointerOver"] = B(_t.Muted);
        search.Resources["TextControlPlaceholderForegroundFocused"] = B(_t.Muted);
        search.Resources["TextControlForeground"] = B(_t.Ink);
        search.Resources["TextControlForegroundFocused"] = B(_t.Ink);
        search.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(1.5);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(search, "Search tools");
        search.TextChanged += (_, _) =>
        {
            _search = search.Text;
            if (_route != "home") { _route = "home"; Render(); FindSearch()?.Focus(FocusState.Programmatic); }
            else RenderPage();
        };
        var searchHost = new Grid { MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Stretch };
        searchHost.Children.Add(search);
        var icon = Ui.Glyph("\uE721", 18, _t.Muted);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(15, 0, 0, 0);
        icon.IsHitTestVisible = false;
        searchHost.Children.Add(icon);
        searchHost.Tag = "search";
        var left = new Grid();
        left.Children.Add(searchHost);
        searchHost.HorizontalAlignment = HorizontalAlignment.Left;
        searchHost.Width = double.NaN;
        left.SizeChanged += (_, e) => searchHost.Width = Math.Min(520, e.NewSize.Width);
        g.Children.Add(left);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        if (_model.Busy)
            actions.Children.Add(new Border { Padding = new Thickness(12, 0, 12, 0), Child = new ProgressRing { IsActive = true, Width = 16, Height = 16, Foreground = B(_t.Action) } });
        var bell = Bell();
        ((FrameworkElement)bell).Margin = new Thickness(6, 0, 0, 0);
        actions.Children.Add(bell);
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
                    if (item is Grid left)
                        foreach (var inner in left.Children)
                            if (inner is Grid { Tag: "search" } host)
                            {
                                var box = host.Children.OfType<TextBox>().FirstOrDefault();
                                if (box is not null) box.SelectionStart = box.Text.Length;
                                return box;
                            }
        return null;
    }

    /// <summary>The bell: what happened lately, with a red dot when updates are waiting.</summary>
    private UIElement Bell()
    {
        int updates = _model.CountIn(ToolState.UpdateAvailable);
        var bell = Ui.IconButton(_t, "\uEA8F", "Notifications", (_, _) => { }, size: 20);
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var panel = new StackPanel { Spacing = 12, Width = 280, Padding = new Thickness(4) };
        var items = ActivityItems().Take(6).ToList();
        if (items.Count == 0) panel.Children.Add(Ui.Text("Nothing new.", 13, _t.Muted));
        foreach (var (name, text, glyph, colour, at) in items) panel.Children.Add(ActivityLine(name, text, glyph, colour, at, compact: true));
        flyout.Content = panel;
        FlyoutBase.SetAttachedFlyout(bell, flyout);
        bell.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(bell);
        if (updates == 0) return bell;
        var g = new Grid();
        g.Children.Add(bell);
        g.Children.Add(new Border
        {
            Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = B(_t.Fall), BorderBrush = B(_t.Background), BorderThickness = new Thickness(1.5),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0), IsHitTestVisible = false,
        });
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
}

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using SurveyX.Toolkit.Application;
using SurveyX.Toolkit.Contracts;
using SurveyX.Toolkit.Infrastructure;
using SurveyX.Toolkit.Tools;
using Windows.ApplicationModel.DataTransfer;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The apps in the sidebar (lib/src/workspace/app_view.dart, roadpro_panel.dart): the web apps open inside
/// the window, signed in to the Toolkit's account; Auto Drafting and Project Folder Manager open their own
/// programs; RoadPro has its page with AutoCAD, help and every command. Settings and Help are here too.</summary>
internal sealed partial class ToolkitWindow
{
    private static Task<CoreWebView2Environment>? s_browser;
    private string _roadproQuery = "";

    private FrameworkElement AppPage(string id)
    {
        var tool = _model.Tools.FirstOrDefault(t => t.Id == id) ?? BuiltInTools.All.First(t => t.Id == id);
        if (WebWorkspacePolicy.PathFor(id) is not null) return Kept("web:" + id, () => new WebAppView(this, id, tool.Name));
        return ProgramPage(tool);
    }

    // ------------------------------------------------------------------ a web app inside the window

    /// <summary>A web app in a WebView2 that only goes to the website: opened at once, signed in with a one-use code
    /// when the Toolkit has an account, links elsewhere open in the browser.</summary>
    private sealed class WebAppView : Grid, IDisposable
    {
        private readonly ToolkitWindow _w;
        private readonly string _id;
        private readonly string _name;
        private readonly WebView2? _web;
        private readonly TextBlock _status;
        private string? _handoff;
        private bool _started;

        public WebAppView(ToolkitWindow w, string id, string name)
        {
            _w = w;
            _id = id;
            _name = name;
            var t = w._t;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Background = B(t.Background);
            _status = Ui.Text("", 12, t.Muted);
            var actions = new List<UIElement>
            {
                Ui.IconButton(t, "\uE72B", "Back", (_, _) => { if (_web?.CoreWebView2?.CanGoBack == true) _web.CoreWebView2.GoBack(); }),
                Ui.IconButton(t, "\uE72C", "Reload", (_, _) => _web?.CoreWebView2?.Reload()),
                Ui.IconButton(t, "\uE8A7", "Open in your browser", (_, _) => WindowsToolHost.OpenInBrowser(_web?.Source?.AbsoluteUri is { } u && WebWorkspacePolicy.CanNavigate(u) ? u : WebWorkspacePolicy.EntryFor(id).AbsoluteUri)),
            };
            var bar = Ui.PageHeader(t, name, ToolGlyph(id), actions, _status);
            Children.Add(bar);

            if (PreviewBootDiagnostics.Enabled)
            {
                // the CI screenshot: no browser, no network
                var note = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 480 };
                note.Children.Add(Ui.Notice(t, $"{name} opens here from surveyxdigital.com, signed in to your Toolkit account."));
                var or = Ui.Text("Or use the app in your browser, or as a Windows program from Home.", 12.5, t.Muted, wrap: true);
                or.TextAlignment = TextAlignment.Center;
                note.Children.Add(or);
                Grid.SetRow(note, 1);
                Children.Add(note);
                return;
            }
            _web = new WebView2 { DefaultBackgroundColor = t.Background };
            Grid.SetRow(_web, 1);
            Children.Add(_web);
            Loaded += (_, _) => { if (!_started) { _started = true; _ = StartAsync(); } };
        }

        private async Task StartAsync()
        {
            try
            {
                _status.Text = "Opening…";
                s_browser ??= CoreWebView2Environment.CreateWithOptionsAsync(null, PreviewPaths.BrowserProfile, new CoreWebView2EnvironmentOptions()).AsTask();
                var env = await s_browser;
                await _web!.EnsureCoreWebView2Async(env);
                var core = _web.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.NavigationStarting += (_, a) =>
                {
                    if (_handoff is not null && a.Uri == _handoff) { _handoff = null; return; }
                    if (WebWorkspacePolicy.CanNavigate(a.Uri)) return;
                    a.Cancel = true;
                    if (a.IsUserInitiated && WebWorkspacePolicy.CanOpenExternal(a.Uri)) OpenExternal(a.Uri);
                };
                core.NewWindowRequested += (_, a) =>
                {
                    a.Handled = true;
                    if (WebWorkspacePolicy.CanNavigate(a.Uri)) core.Navigate(a.Uri);
                    else if (a.IsUserInitiated && WebWorkspacePolicy.CanOpenExternal(a.Uri)) OpenExternal(a.Uri);
                };
                core.LaunchingExternalUriScheme += (_, a) => a.Cancel = true;
                core.NavigationCompleted += (_, a) => _status.Text = a.IsSuccess ? "" : "The page could not load. Check the connection, then press Reload.";
                string address = WebWorkspacePolicy.EntryFor(_id).AbsoluteUri;
                if (_w._account.Controller is { View.State: SessionState.SignedIn } c)
                {
                    _status.Text = "Signing in…";
                    if (await c.RequestHandoffAsync(WebWorkspacePolicy.PathFor(_id)!) is ProtocolResult<WebHandoffLink>.Success ok && WebWorkspacePolicy.IsOneUseHandoff(ok.Value.Url.OriginalString))
                        address = _handoff = ok.Value.Url.OriginalString;
                }
                _status.Text = "";
                core.Navigate(address);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                _status.Text = $"{_name} can't open inside the Toolkit (WebView2 is missing or blocked). Use \"Open in your browser\".";
            }
        }

        private static void OpenExternal(string url) =>
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

        /// <summary>Signing out: the website forgets this account in the Toolkit's browser too.</summary>
        public void SignOut() => _web?.CoreWebView2?.CookieManager.DeleteAllCookies();

        public void Dispose() => _web?.Close();
    }

    // ------------------------------------------------------------------ Auto Drafting, Project Folder Manager, RoadPro

    /// <summary>A program in the sidebar that is not a web app: its page with the header, its card and help.
    /// RoadPro's is roadpro_panel.dart: the card, Start AutoCAD and Help on the left, every command on the right.</summary>
    private FrameworkElement ProgramPage(FeedTool t)
    {
        var installed = _model.InstalledOf(t.Id);
        var left = new StackPanel { Spacing = 14 };
        left.Children.Add(ToolCard(t));
        double width = Math.Max(320, _width - SidebarWidth - 32);
        bool wide = Math.Min(1100, width) >= 860;
        UIElement content;
        if (t.Id == "roadpro")
        {
            left.Children.Add(RoadProStart(installed));
            left.Children.Add(Ui.Section(_t, "Help", Wrap(
                Ui.Outlined(_t, "User guide", "\uE736", (_, _) => WindowsToolHost.OpenInBrowser(RoadProIntegration.Guide)),
                Ui.Outlined(_t, "Shortcut keys", "\uE765", (_, _) => WindowsToolHost.OpenInBrowser(RoadProIntegration.Shortcuts)),
                Ui.Outlined(_t, "RoadPro page", "\uE774", (_, _) => WindowsToolHost.OpenInBrowser(RoadProIntegration.Page)))));
            var commands = RoadProCommands();
            if (wide)
            {
                var g = new Grid { ColumnSpacing = 14 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6, GridUnitType.Star) });
                g.Children.Add(left);
                Grid.SetColumn((FrameworkElement)commands, 1);
                g.Children.Add(commands);
                content = g;
            }
            else
            {
                left.Children.Add(commands);
                content = left;
            }
        }
        else
        {
            left.Children.Add(ProgramOpen(t, installed));
            left.Children.Add(Ui.Section(_t, "Help", Wrap(
                Ui.Outlined(_t, "User guide", "\uE736", (_, _) => WindowsToolHost.OpenInBrowser(t.Page)),
                t.Notes is { } notes ? Ui.Outlined(_t, "What's new", "\uE789", (_, _) => WindowsToolHost.OpenInBrowser(notes)) : null)));
            content = left;
        }
        var app = Apps.First(a => a.Id == t.Id);
        var page = new Grid();
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        page.Children.Add(Ui.PageHeader(_t, app.Name, ToolGlyph(t.Id)));
        var wrap = new Border { MaxWidth = t.Id == "roadpro" ? 1100 : 760, Child = content, HorizontalAlignment = HorizontalAlignment.Stretch };
        var scroll = Scroll(wrap, new Thickness(16, 18, 16, 28));
        Grid.SetRow(scroll, 1);
        page.Children.Add(scroll);
        return page;
    }

    /// <summary>Buttons in a row that wraps onto the next line when the card is narrow (nulls left out).</summary>
    private static UIElement Wrap(params UIElement?[] items)
    {
        var panel = new WrapPanel { Gap = 10 };
        foreach (var i in items) if (i is not null) panel.Children.Add(i);
        return panel;
    }

    /// <summary>Auto Drafting and Project Folder Manager run as their own programs: how to open them.</summary>
    private UIElement ProgramOpen(FeedTool t, Installed? installed)
    {
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(Ui.Text(t.Id switch
        {
            "auto-draft" => "Coded survey points into a finished drawing: lines, symbols, levels, contours and sections, saved as DXF, PDF or LandXML.",
            "folder-manager" => "Every job filed the same way: project folders made to your structure in one click, and up to four panes to move files between jobs.",
            _ => t.Platform,
        }, 13, _t.Ink, wrap: true));
        if (installed?.Program is not null)
        {
            body.Children.Add(Ui.Text(t.Id == "auto-draft" ? "It opens in its own window, signed in to your Toolkit account." : "It opens in its own window.", 12.5, _t.Muted, wrap: true));
            var open = Ui.Filled(_t, "Open " + Apps.First(a => a.Id == t.Id).Name, "\uE8A7", (_, _) => _ = OpenProgramAsync(t));
            open.HorizontalAlignment = HorizontalAlignment.Left;
            body.Children.Add(open);
        }
        else body.Children.Add(Ui.Notice(_t, "Install it first (above): then it opens from here and from Home."));
        return Ui.Section(_t, "Open it", body);
    }

    private UIElement RoadProStart(Installed? installed)
    {
        var body = new StackPanel { Spacing = 10 };
        if (!_model.HasAutocad)
            body.Children.Add(Ui.Notice(_t, "AutoCAD was not found on this PC. RoadPro needs full AutoCAD, Civil 3D or Map 3D 2014 or newer (not AutoCAD LT).", warn: true));
        else
        {
            if (installed is not { Found: true }) body.Children.Add(Ui.Notice(_t, "Install RoadPro first (above): AutoCAD then loads it by itself."));
            body.Children.Add(Ui.Text("In AutoCAD, type RDP to build a road. RDHELP lists every command.", 13, _t.Muted, wrap: true));
        }
        return Ui.Section(_t, "Start AutoCAD", body);
    }

    /// <summary>Every RoadPro command, searchable; pressing one copies it.</summary>
    private UIElement RoadProCommands()
    {
        var reference = RoadProReferenceCache.Read() ?? RoadProIntegration.BuiltIn;
        var body = new StackPanel();
        var search = new TextBox
        {
            PlaceholderText = $"Search {reference.Commands.Length} commands: junction, taper, report…", Text = _roadproQuery,
            FontSize = 13, FontFamily = ToolkitTheme.Text, Height = 32, MinHeight = 32, CornerRadius = new CornerRadius(8), Padding = new Thickness(38, 6, 10, 5),
            Background = B(_t.Card), BorderBrush = B(_t.Line), VerticalContentAlignment = VerticalAlignment.Center,
        };
        search.Resources["TextControlBorderBrushPointerOver"] = B(_t.Line);
        search.Resources["TextControlBorderBrushFocused"] = B(_t.Action);
        search.Resources["TextControlBackgroundFocused"] = B(_t.Card);
        search.Resources["TextControlBackgroundPointerOver"] = B(_t.Card);
        var host = new Grid();
        host.Children.Add(search);
        var icon = Ui.Glyph("\uE721", 18, _t.Muted);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(11, 0, 0, 0);
        icon.IsHitTestVisible = false;
        host.Children.Add(icon);
        body.Children.Add(host);
        var hint = Ui.Text("Press a command to copy it.", 12.5, _t.Muted);
        hint.Margin = new Thickness(0, 6, 0, 6);
        body.Children.Add(hint);
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            var found = reference.Commands.Where(c => _roadproQuery.Length == 0 || c.Shortcut.Contains(_roadproQuery, StringComparison.OrdinalIgnoreCase) ||
                c.FullName.Contains(_roadproQuery, StringComparison.OrdinalIgnoreCase) || c.Description.Contains(_roadproQuery, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0)
            {
                var none = Ui.Text($"No command matches \"{_roadproQuery}\".", 13, _t.Muted);
                none.Margin = new Thickness(0, 12, 0, 12);
                list.Children.Add(none);
            }
            foreach (var c in found)
            {
                var g = new Grid { ColumnSpacing = 12 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var chip = new Border
                {
                    MinWidth = 84, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(7), Background = B(_t.CardSoft),
                    BorderBrush = B(_t.Line), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = c.Shortcut, FontSize = 13, FontFamily = MonoFont(FontWeights.Bold), FontWeight = FontWeights.Bold, Foreground = B(_t.Ink), HorizontalAlignment = HorizontalAlignment.Center },
                };
                g.Children.Add(chip);
                var text = new StackPanel { Spacing = 2 };
                text.Children.Add(Ui.Text(c.FullName, 12, _t.Muted, FontWeights.SemiBold));
                text.Children.Add(Ui.Text(c.Description, 13, _t.Ink, wrap: true));
                Grid.SetColumn(text, 1);
                g.Children.Add(text);
                var b = new Button { Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(6, 9, 6, 9), CornerRadius = new CornerRadius(10) };
                b.Resources["ButtonBackgroundPointerOver"] = B(Blend(_t.Card, _t.Ink, 0.05));
                b.Resources["ButtonBackgroundPressed"] = B(Blend(_t.Card, _t.Ink, 0.08));
                ToolTipService.SetToolTip(b, "Copy " + c.Shortcut);
                b.Click += (_, _) =>
                {
                    var data = new DataPackage();
                    data.SetText(c.Shortcut);
                    Clipboard.SetContent(data);
                };
                list.Children.Add(b);
            }
        }
        search.TextChanged += (_, _) => { _roadproQuery = search.Text.Trim(); Fill(); };
        Fill();
        body.Children.Add(list);
        return Ui.Section(_t, "Commands", body);
    }

    // ------------------------------------------------------------------ Settings (settings_screen.dart)

    private FrameworkElement SettingsScreen()
    {
        var page = new StackPanel { Spacing = 22, MaxWidth = 760 };
        string mode = _store.Read(ThemeKey) ?? "system";
        page.Children.Add(Ui.Panel(_t, "Appearance", [
            Ui.Row(_t, "Theme", Ui.Segments(_t, [("system", "As Windows"), ("light", "Light"), ("dark", "Dark")], mode, m => { _store.Write(ThemeKey, m); _t = new ToolkitTheme(DarkFor(m)); Render(); })),
        ]));

        // updates: when the Toolkit checks, start with Windows, and how each installed tool is updated
        var rows = new List<UIElement>();
        var startState = PreviewStartup.Read();
        bool startKnown = PreviewStartup.IsInstalled && startState is PreviewStartup.State.Enabled or PreviewStartup.State.Disabled;
        var startToggle = Toggle(startState == PreviewStartup.State.Enabled, on => { PreviewStartup.Set(on); Render(); }, startKnown);
        rows.Add(Ui.Row(_t, "Start with Windows and keep running in the tray", startToggle,
            !PreviewStartup.IsInstalled ? "Available once the Toolkit is installed (not for a copy run from a download folder)."
            : startState == PreviewStartup.State.Conflict ? "Another start-up entry with this name exists, so the Toolkit leaves it alone."
            : startState == PreviewStartup.State.Enabled ? "The Toolkit opens when you sign in to Windows, so updates go on." : "Off: updates happen only while the Toolkit is open."));
        var installedTools = _model.Tools.Where(t => _model.InstalledOf(t.Id) is { Found: true }).ToList();
        foreach (var t in installedTools)
        {
            var m = _model.ModeOf(t.Id);
            rows.Add(Ui.Row(_t, t.Name, Ui.Segments(_t, [("automatic", UpdateMode.Automatic.Label()), ("ask", UpdateMode.Ask.Label())], m == UpdateMode.Automatic ? "automatic" : "ask",
                id => _model.SetMode(t.Id, id == "automatic" ? UpdateMode.Automatic : UpdateMode.Ask)),
                t.Install.OpensAfterSilentInstall && m == UpdateMode.Automatic ? "When you open it from the Toolkit" : null));
        }
        if (installedTools.Count == 0)
        {
            var none = Ui.Text("Once a tool is installed, choose here how it is updated.", 12.5, _t.Muted, wrap: true);
            none.Margin = new Thickness(14);
            rows.Add(none);
        }
        if (_auto?.LastCheck is { } last)
        {
            var when = Ui.Text($"Last checked {Ago(last)}." + (_auto.GaveUp.Count > 0 ? $" Stopped trying: {string.Join(", ", _auto.GaveUp.Keys.Select(id => _model.Tools.FirstOrDefault(t => t.Id == id)?.Name ?? id))}." : ""), 12, _t.Muted, wrap: true);
            when.Margin = new Thickness(14, 10, 14, 10);
            rows.Add(when);
        }
        page.Children.Add(Ui.Panel(_t, "Updates", rows,
            "The Toolkit checks when it opens and every 4 hours while it runs. A tool set to Automatic is updated as soon as it is closed, and a Windows notification says so.",
            _auto?.Updating == true ? new ProgressRing { IsActive = true, Width = 14, Height = 14 } : null));

        if (Who is { } who)
            page.Children.Add(Ui.Panel(_t, "Account", [
                Ui.Row(_t, who.Name, Ui.Outlined(_t, "Sign out", "\uF3B1", (_, _) => _ = SignOutAsync()), who.Email),
            ]));

        var places = Places.FromEnvironment();
        page.Children.Add(Ui.Panel(_t, "About", [
            Ui.Row(_t, "Survey Toolkit", Ui.Quiet(_t, "surveyxdigital.com/toolkit", null, (_, _) => WindowsToolHost.OpenInBrowser("https://www.surveyxdigital.com/toolkit")), $"Version {PreviewBuild.Version} · SurveyX Digital"),
            Ui.Row(_t, "Help and support", Ui.Outlined(_t, "Help", "\uE897", (_, _) => _ = ShowHelpAsync()), "What's new, the guide, Report a problem, the support log and the open-source licences"),
            Ui.Row(_t, "Files on this PC", Ui.Outlined(_t, "Downloads folder", "\uE838", (_, _) => { Directory.CreateDirectory(places.Downloads); OpenFolder(places.Downloads); }), "Installers are checked and then deleted after use"),
        ]));

        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(Ui.PageHeader(_t, "Settings"));
        var scroll = Scroll(page, new Thickness(24, 22, 24, 28));
        Grid.SetRow(scroll, 1);
        g.Children.Add(scroll);
        return g;
    }

    /// <summary>A switch drawn as the Flutter Toolkit's (a 52 × 32 track, a small grey thumb off, a white one on).</summary>
    private Button Toggle(bool on, Action<bool> changed, bool enabled = true)
    {
        var track = new Border
        {
            Width = 52, Height = 32, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2),
            Background = B(on ? _t.Action : _t.CardSoft), BorderBrush = B(on ? _t.Action : _t.Line),
            Child = new Border
            {
                Width = on ? 24 : 16, Height = on ? 24 : 16, CornerRadius = new CornerRadius(12),
                Background = B(on ? (_t.Dark ? Hex(0x0A1A36) : Microsoft.UI.Colors.White) : _t.Muted),
                HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(on ? 0 : 6, 0, on ? 2 : 0, 0),
            },
            Opacity = enabled ? 1 : 0.5,
        };
        var b = new Button { Content = track, Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = B(Microsoft.UI.Colors.Transparent), IsEnabled = enabled, CornerRadius = new CornerRadius(16) };
        b.Resources["ButtonBackgroundPointerOver"] = B(Microsoft.UI.Colors.Transparent);
        b.Resources["ButtonBackgroundPressed"] = B(Microsoft.UI.Colors.Transparent);
        b.Resources["ButtonBackgroundDisabled"] = B(Microsoft.UI.Colors.Transparent);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, on ? "On" : "Off");
        b.Click += (_, _) => changed(!on);
        return b;
    }

    // ------------------------------------------------------------------ Help (support/help.dart)

    /// <summary>The Help box: what's new, the community, the guide, reporting a problem, the log and the licences.</summary>
    private async Task ShowHelpAsync()
    {
        if (_root.XamlRoot is null || _dialogOpen) return;
        var places = Places.FromEnvironment();
        ContentDialog? dialog = null;
        var list = new StackPanel { Spacing = 0 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(8, 0, 8, 12) };
        head.Children.Add(new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Child = new Image { Source = Logo(), Width = 44, Height = 44 } });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text("Survey Toolkit", 17, _t.Ink, FontWeights.Bold));
        names.Children.Add(Ui.Text($"Version {PreviewBuild.Version} · SurveyX Digital", 12, _t.Muted));
        head.Children.Add(names);
        list.Children.Add(head);
        void Item(string glyph, string label, string sub, Action act)
        {
            var g = new Grid { ColumnSpacing = 16 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = Ui.Glyph(glyph, 20, _t.Muted);
            icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
            var text = new StackPanel();
            text.Children.Add(Ui.Text(label, 13, _t.Ink, FontWeights.SemiBold));
            text.Children.Add(Ui.Text(sub, 12, _t.Muted, wrap: true));
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            var b = new Button { Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(8, 8, 8, 8), CornerRadius = new CornerRadius(10) };
            b.Resources["ButtonBackgroundPointerOver"] = B(Blend(_t.Card, _t.Ink, 0.05));
            b.Resources["ButtonBackgroundPressed"] = B(Blend(_t.Card, _t.Ink, 0.08));
            b.Click += (_, _) => { dialog?.Hide(); act(); };
            list.Children.Add(b);
        }
        Item(ToolkitTheme.NewReleases, "What's new", "The changes in each version", () => WindowsToolHost.OpenInBrowser("https://www.surveyxdigital.com/whats-new/survey-toolkit"));
        Item(ToolkitTheme.Groups, "Community", "Ask surveyors, and see answers from people who use Survey Toolkit", () => _ = ShowCommunityAsync(intro: false));
        Item("\uE736", "User guide", "How to use Survey Toolkit", () => WindowsToolHost.OpenInBrowser("https://www.surveyxdigital.com/toolkit"));
        Item("\uE765", "Keyboard shortcuts", "Ctrl+1 Home, Ctrl+2 to Ctrl+7 the apps, Ctrl+, Settings, F1 Help", () => { });
        Item(ToolkitTheme.BugReport, "Report a problem", "Tell us what went wrong; the version is sent with it",
            () => WindowsToolHost.OpenInBrowser($"https://www.surveyxdigital.com/contact?topic=problem&app={Uri.EscapeDataString("Survey Toolkit")}&version={Uri.EscapeDataString(PreviewBuild.Version)}&platform=Windows"));
        Item("\uE838", "Support log", "The file to attach when you report a problem", () => { if (Directory.Exists(places.Toolkit)) OpenFolder(places.Toolkit); });
        Item(ToolkitTheme.Gavel, "Open-source licences", "The free software Survey Toolkit is built with", () => _ = LicencesAsync());
        var close = Ui.Quiet(_t, "Close", null, (_, _) => dialog?.Hide());
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Margin = new Thickness(0, 4, 0, 0);
        list.Children.Add(close);
        dialog = Box(new ScrollViewer { Content = list }, 440, new Thickness(16, 20, 16, 12));
        // the box closes first; what comes next opens from the window behind it
        await ShowBoxAsync(dialog);
    }

    /// <summary>The open-source licences: the fonts and icons inside, and what the Toolkit is built on.</summary>
    private async Task LicencesAsync()
    {
        string fonts = "";
        try { fonts = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "FONTS-NOTICE.txt")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        string text = fonts.Trim() + "\n\n.NET, the Windows App SDK (WinUI 3) and the WebView2 control\n  Copyright Microsoft Corporation. MIT License.";
        var body = Ui.Text(text, 12.5, _t.Ink, wrap: true);
        body.IsTextSelectionEnabled = true;
        var box = new StackPanel { Spacing = 12 };
        box.Children.Add(Ui.Text("Open-source licences", 16, _t.Ink, FontWeights.SemiBold));
        box.Children.Add(new ScrollViewer { Content = body, MaxHeight = 420 });
        ContentDialog? dialog = null;
        var close = Ui.Quiet(_t, "Close", null, (_, _) => dialog?.Hide());
        close.HorizontalAlignment = HorizontalAlignment.Right;
        box.Children.Add(close);
        dialog = Box(box, 520, new Thickness(20, 20, 20, 12));
        await ShowBoxAsync(dialog);
    }
}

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
        return Scroll(ProgramPanel(tool));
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
            var bar = new Grid { Padding = new Thickness(16, 10, 16, 10), ColumnSpacing = 8, Background = B(t.Card), BorderBrush = B(t.Line), BorderThickness = new Thickness(0, 0, 0, 1) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(Ui.IconTile(t, id, 30));
            title.Children.Add(Ui.Text(name, 16, t.Ink, FontWeights.SemiBold));
            bar.Children.Add(title);
            _status = Ui.Text("", 12, t.Muted);
            _status.VerticalAlignment = VerticalAlignment.Center;
            _status.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(_status, 1);
            bar.Children.Add(_status);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            actions.Children.Add(Ui.IconButton(t, "\uE72B", "Back", (_, _) => { if (_web?.CoreWebView2?.CanGoBack == true) _web.CoreWebView2.GoBack(); }));
            actions.Children.Add(Ui.IconButton(t, "\uE72C", "Reload", (_, _) => _web?.CoreWebView2?.Reload()));
            actions.Children.Add(Ui.IconButton(t, "\uE8A7", "Open in your browser", (_, _) => WindowsToolHost.OpenInBrowser(_web?.Source?.AbsoluteUri is { } u && WebWorkspacePolicy.CanNavigate(u) ? u : WebWorkspacePolicy.EntryFor(id).AbsoluteUri)));
            var tool = w._model.Tools.FirstOrDefault(x => x.Id == id);
            if (tool is not null && w._model.InstalledOf(id)?.Program is not null)
                actions.Children.Add(Ui.Outlined(t, "Windows app", "\uE7F4", (_, _) => _ = w.OpenProgramAsync(tool)));
            Grid.SetColumn(actions, 2);
            bar.Children.Add(actions);
            Children.Add(bar);

            if (PreviewBootDiagnostics.Enabled)
            {
                // the CI screenshot: no browser, no network
                var note = Ui.Card(t, Ui.Text($"{name} opens here from surveyxdigital.com, signed in to your Toolkit account.", 14, t.Muted, wrap: true));
                note.Margin = new Thickness(28);
                note.VerticalAlignment = VerticalAlignment.Top;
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

    private UIElement ProgramPanel(FeedTool t)
    {
        var s = _model.StateOfTool(t);
        var installed = _model.InstalledOf(t.Id);
        var page = new StackPanel { Spacing = 18, MaxWidth = 1100, Margin = new Thickness(0, 24, 0, 0) };

        var head = new Grid { ColumnSpacing = 18 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(Ui.IconTile(_t, t.Id, 64));
        var names = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        nameRow.Children.Add(Ui.Text(Apps.First(a => a.Id == t.Id).Name, 26, _t.Ink, FontWeights.Bold, family: Display));
        nameRow.Children.Add(Ui.Pill(s.Label(), PillFore(s), PillBack(s), dot: s is ToolState.UpdateAvailable or ToolState.UpToDate));
        names.Children.Add(nameRow);
        names.Children.Add(Ui.Text($"{t.Platform} · {VersionLine(t, s)}", 13.5, _t.Muted));
        Grid.SetColumn(names, 1);
        head.Children.Add(names);
        page.Children.Add(head);

        // what to do now
        var act = new StackPanel { Spacing = 12 };
        act.Children.Add(Ui.Text(t.Id switch
        {
            "auto-draft" => "Coded survey points into a finished drawing: lines, symbols, levels, contours and sections, saved as DXF, PDF or LandXML.",
            "folder-manager" => "Every job filed the same way: project folders made to your structure in one click, and up to four panes to move files between jobs.",
            "roadpro" => "Road centrelines, profiles, superelevation, transitions and quantities inside AutoCAD, with a Civil 3D link.",
            _ => t.Platform,
        }, 14, _t.Ink, wrap: true));
        if (_model.JobTool == t.Id) act.Children.Add(JobBar());
        else if (_model.Results.TryGetValue(t.Id, out var r)) act.Children.Add(ResultBox(r));
        if (installed?.Note is { } note) act.Children.Add(Ui.Text(note, 12.5, _t.Muted, wrap: true));
        act.Children.Add(CardButtons(t, s, installed));
        if (t.Id is "auto-draft" && installed?.Program is not null)
            act.Children.Add(Ui.Text("It opens signed in to your Toolkit account, in its own window.", 12, _t.Muted));
        page.Children.Add(Ui.Card(_t, act, padding: new Thickness(24)));

        if (t.Id == "roadpro") RoadProSections(page, installed);
        page.Children.Add(DetailsCard(t, installed));
        return page;
    }

    private UIElement DetailsCard(FeedTool t, Installed? installed)
    {
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        void Line(string label, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            Ui.Place(grid, Ui.Text(label, 13, _t.Muted), row, 0);
            var v = Ui.Text(value, 13, _t.Ink, wrap: true);
            v.IsTextSelectionEnabled = true;
            Ui.Place(grid, v, row++, 1);
        }
        Line("Installed", installed?.Version);
        Line("Latest", t.Version);
        Line("Released", t.Released is { } r && DateTimeOffset.TryParse(r, out var d) ? d.ToLocalTime().ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : null);
        Line("Folder", installed?.Folder);
        Line("Updates", installed is { Found: true } ? _model.ModeOf(t.Id).Label() : null);
        Line("Download", t.Download is { } dl ? $"{dl.File}{(dl.Size is long n ? $" · {n / 1048576.0:0.0} MB" : "")} · SHA-256 checked" : null);
        Line("Needs", t.Install.Needs);
        var body = new StackPanel { Spacing = 14 };
        body.Children.Add(Ui.Text("Details", 15, _t.Ink, FontWeights.SemiBold));
        body.Children.Add(grid);
        return Ui.Card(_t, body);
    }

    private void RoadProSections(StackPanel page, Installed? installed)
    {
        // AutoCAD
        var cad = new StackPanel { Spacing = 10 };
        cad.Children.Add(Ui.Text("Use it in AutoCAD", 15, _t.Ink, FontWeights.SemiBold));
        cad.Children.Add(Ui.Text(!_model.HasAutocad
            ? "AutoCAD was not found on this PC. RoadPro needs full AutoCAD, Civil 3D or Map 3D 2014 or newer (not AutoCAD LT)."
            : installed is { Found: true }
                ? "Start AutoCAD: RoadPro loads by itself. In AutoCAD, type RDP to build a road. RDHELP lists every command."
                : "Install RoadPro first (above): AutoCAD then loads it by itself.", 13.5, _t.Ink, wrap: true));
        var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        links.Children.Add(Ui.Outlined(_t, "User guide", "\uE736", (_, _) => WindowsToolHost.OpenInBrowser(RoadProIntegration.Guide)));
        links.Children.Add(Ui.Outlined(_t, "Shortcut keys", "\uE765", (_, _) => WindowsToolHost.OpenInBrowser(RoadProIntegration.Shortcuts)));
        links.Children.Add(Ui.Outlined(_t, "RoadPro page", "\uE71B", (_, _) => WindowsToolHost.OpenInBrowser(RoadProIntegration.Page)));
        cad.Children.Add(links);
        page.Children.Add(Ui.Card(_t, cad));

        // every command, searchable; pressing one copies it
        var reference = RoadProReferenceCache.Read() ?? RoadProIntegration.BuiltIn;
        var commands = new StackPanel { Spacing = 10 };
        commands.Children.Add(Ui.Text($"Commands ({reference.Commands.Length})", 15, _t.Ink, FontWeights.SemiBold));
        var search = new TextBox { PlaceholderText = $"Search {reference.Commands.Length} commands: junction, taper, report…", Text = _roadproQuery, CornerRadius = new CornerRadius(10) };
        var list = new StackPanel { Spacing = 2 };
        void Fill()
        {
            list.Children.Clear();
            var found = reference.Commands.Where(c => _roadproQuery.Length == 0 || c.Shortcut.Contains(_roadproQuery, StringComparison.OrdinalIgnoreCase) ||
                c.FullName.Contains(_roadproQuery, StringComparison.OrdinalIgnoreCase) || c.Description.Contains(_roadproQuery, StringComparison.OrdinalIgnoreCase)).Take(60).ToList();
            if (found.Count == 0) list.Children.Add(Ui.Text($"No command matches \"{_roadproQuery}\".", 13, _t.Muted));
            foreach (var c in found)
            {
                var g = new Grid { ColumnSpacing = 14 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.Children.Add(Ui.Text(c.Shortcut, 13, _t.Ink, FontWeights.Bold, family: Mono));
                var text = new StackPanel();
                text.Children.Add(Ui.Text(c.FullName, 13, _t.Ink, FontWeights.SemiBold));
                text.Children.Add(Ui.Text(c.Description, 12.5, _t.Muted, wrap: true));
                Grid.SetColumn(text, 1);
                g.Children.Add(text);
                var b = new Button { Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0), Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(8) };
                b.Resources["ButtonBackgroundPointerOver"] = B(_t.CardSoft);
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
        commands.Children.Add(search);
        commands.Children.Add(Ui.Text("Press a command to copy it.", 12.5, _t.Muted));
        commands.Children.Add(list);
        page.Children.Add(Ui.Card(_t, commands));
    }

    // ------------------------------------------------------------------ Settings

    private UIElement SettingsPage()
    {
        var page = new StackPanel { Spacing = 18, MaxWidth = 900 };
        page.Children.Add(Ui.Text("Settings", 26, _t.Ink, FontWeights.Bold, family: Display));

        var look = new StackPanel { Spacing = 12 };
        look.Children.Add(Ui.Text("Appearance", 15, _t.Ink, FontWeights.SemiBold));
        var themeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var (dark, label) in new[] { (false, "Light"), (true, "Dark") })
            themeRow.Children.Add(_t.Dark == dark
                ? Ui.Filled(_t, label, dark ? "\uE708" : "\uE706", null)
                : Ui.Outlined(_t, label, dark ? "\uE708" : "\uE706", (_, _) => { _t = new ToolkitTheme(dark); _store.Write(ThemeKey, dark ? "dark" : "light"); Render(); }));
        look.Children.Add(themeRow);
        var compact = new ToggleSwitch { Header = "Small sidebar (icons only)", IsOn = _store.Read(SidebarKey) == "small" };
        compact.Toggled += (_, _) => { _store.Write(SidebarKey, compact.IsOn ? "small" : "full"); Render(); };
        look.Children.Add(compact);
        page.Children.Add(Ui.Card(_t, look));

        var start = new StackPanel { Spacing = 8 };
        start.Children.Add(Ui.Text("Start with Windows", 15, _t.Ink, FontWeights.SemiBold));
        var startState = PreviewStartup.Read();
        var startSwitch = new ToggleSwitch
        {
            Header = "Open the Toolkit when I sign in to Windows, so updates are checked in the background",
            IsOn = startState == PreviewStartup.State.Enabled,
            IsEnabled = PreviewStartup.IsInstalled && startState is PreviewStartup.State.Enabled or PreviewStartup.State.Disabled,
        };
        startSwitch.Toggled += (_, _) => { if (!PreviewStartup.Set(startSwitch.IsOn)) startSwitch.IsOn = PreviewStartup.Read() == PreviewStartup.State.Enabled; };
        start.Children.Add(startSwitch);
        if (!PreviewStartup.IsInstalled)
            start.Children.Add(Ui.Text("Available once the Toolkit is installed (not for a copy run from a download folder).", 12, _t.Muted, wrap: true));
        else if (startState == PreviewStartup.State.Conflict)
            start.Children.Add(Ui.Text("Another start-up entry with this name exists, so the Toolkit leaves it alone.", 12, _t.Muted, wrap: true));
        page.Children.Add(Ui.Card(_t, start));

        var updates = new StackPanel { Spacing = 12 };
        updates.Children.Add(Ui.Text("Updates", 15, _t.Ink, FontWeights.SemiBold));
        updates.Children.Add(Ui.Text("The Toolkit checks when it opens and every four hours while it is open. A tool set to Automatic is updated as soon as it is closed; Ask me shows Update on its card and waits for you.", 13, _t.Muted, wrap: true));
        if (_auto?.LastCheck is { } last)
            updates.Children.Add(Ui.Text($"Last checked {Ago(last)}." + (_auto.GaveUp.Count > 0 ? $" Stopped trying: {string.Join(", ", _auto.GaveUp.Keys.Select(id => _model.Tools.FirstOrDefault(t => t.Id == id)?.Name ?? id))}." : ""), 12, _t.Muted, wrap: true));
        var installedTools = _model.Tools.Where(t => _model.InstalledOf(t.Id) is { Found: true }).ToList();
        if (installedTools.Count == 0) updates.Children.Add(Ui.Text("Once a tool is installed, choose here how it is updated.", 13, _t.Muted));
        foreach (var t in installedTools)
        {
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(Ui.IconTile(_t, t.Id, 30));
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(Ui.Text(t.Name, 13.5, _t.Ink, FontWeights.SemiBold));
            if (t.Install.OpensAfterSilentInstall) names.Children.Add(Ui.Text("When you open it from the Toolkit", 12, _t.Muted));
            Grid.SetColumn(names, 1);
            g.Children.Add(names);
            var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var m in new[] { UpdateMode.Automatic, UpdateMode.Ask })
                modes.Children.Add(_model.ModeOf(t.Id) == m ? Ui.Filled(_t, m.Label()) : Ui.Outlined(_t, m.Label(), null, (_, _) => _model.SetMode(t.Id, m)));
            Grid.SetColumn(modes, 2);
            g.Children.Add(modes);
            updates.Children.Add(g);
        }
        page.Children.Add(Ui.Card(_t, updates));

        var files = new StackPanel { Spacing = 12 };
        files.Children.Add(Ui.Text("Files on this PC", 15, _t.Ink, FontWeights.SemiBold));
        var places = Places.FromEnvironment();
        var fileRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        fileRow.Children.Add(Ui.Outlined(_t, "Downloads folder", "\uE838", (_, _) => { Directory.CreateDirectory(places.Downloads); OpenFolder(places.Downloads); }));
        fileRow.Children.Add(Ui.Outlined(_t, "Support log", "\uE7C3", (_, _) => { if (File.Exists(places.Log)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(places.Log) { UseShellExecute = true })?.Dispose(); }));
        files.Children.Add(fileRow);
        files.Children.Add(Ui.Text("Installers are checked and then deleted after use. The log lists every install, update and removal, for support.", 12.5, _t.Muted, wrap: true));
        page.Children.Add(Ui.Card(_t, files));

        var about = new StackPanel { Spacing = 6 };
        about.Children.Add(Ui.Text("About", 15, _t.Ink, FontWeights.SemiBold));
        about.Children.Add(Ui.Text($"Survey Toolkit {PreviewBuild.Version} · C# and WinUI 3 · {PreviewBuild.Channel}", 13, _t.Ink));
        about.Children.Add(Ui.Text("© SurveyX Digital · surveyxdigital.com", 12.5, _t.Muted));
        page.Children.Add(Ui.Card(_t, about));
        return page;
    }

    // ------------------------------------------------------------------ Help

    private UIElement HelpPage()
    {
        var page = new StackPanel { Spacing = 18, MaxWidth = 900 };
        page.Children.Add(Ui.Text("Help", 26, _t.Ink, FontWeights.Bold, family: Display));
        var grid = Ui.Columns(_width >= 900 ? 2 : 1, 14);
        var items = new (string Title, string Text, string Glyph, string Url)[]
        {
            ("Help centre", "Answers to common questions, and ask the SurveyX team.", "\uE897", "https://www.surveyxdigital.com/support"),
            ("Guides", "Step-by-step survey how-tos: coordinates, traverses, LISP and more.", "\uE736", "https://www.surveyxdigital.com/guides"),
            ("What's new", "Every program's release notes.", "\uE789", "https://www.surveyxdigital.com/whats-new"),
            ("Community", "Ask, answer and share with working surveyors.", "\uE716", "https://www.surveyxdigital.com/surveying-community/join"),
            ("Free tools", "16 survey calculators in your browser.", "\uE8EF", "https://www.surveyxdigital.com/tools"),
            ("Contact us", "Write to the SurveyX team.", "\uE715", "https://www.surveyxdigital.com/contact"),
        };
        for (int i = 0; i < items.Length; i++)
        {
            var (title, text, glyph, url) = items[i];
            var row = new Grid { ColumnSpacing = 14 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Background = B(WithAlpha(_t.Highlight, 0.1)), Child = Ui.Glyph(glyph, 17, _t.Highlight) });
            var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tx.Children.Add(Ui.Text(title, 14, _t.Ink, FontWeights.SemiBold));
            tx.Children.Add(Ui.Text(text, 12.5, _t.Muted, wrap: true));
            Grid.SetColumn(tx, 1);
            row.Children.Add(tx);
            var b = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = B(_t.Card), BorderBrush = B(_t.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(18, 14, 18, 14) };
            b.Resources["ButtonBackgroundPointerOver"] = B(_t.CardSoft);
            b.Click += (_, _) => WindowsToolHost.OpenInBrowser(url);
            Ui.Place(grid, b, i / (_width >= 900 ? 2 : 1), i % (_width >= 900 ? 2 : 1));
        }
        page.Children.Add(grid);

        var keys = new StackPanel { Spacing = 8 };
        keys.Children.Add(Ui.Text("Good to know", 15, _t.Ink, FontWeights.SemiBold));
        foreach (string line in new[]
        {
            "Search at the top finds a tool by name or by what it runs on.",
            "A tool that is open is never updated: close it, and it is updated (or press Update again).",
            "Excel to KML, Traverse and Slope open inside the Toolkit, signed in to your account. \"Open in your browser\" opens the same page outside.",
            "Every install is checked against the SHA-256 the website publishes before it runs.",
        })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(Ui.Glyph("\uE73E", 12, _t.Rise));
            var tb = Ui.Text(line, 13, _t.Ink, wrap: true);
            tb.MaxWidth = 780;
            row.Children.Add(tb);
            keys.Children.Add(row);
        }
        page.Children.Add(Ui.Card(_t, keys));
        return page;
    }
}

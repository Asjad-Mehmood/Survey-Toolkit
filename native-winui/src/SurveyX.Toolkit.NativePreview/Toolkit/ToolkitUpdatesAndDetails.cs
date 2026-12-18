using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SurveyX.Toolkit.Tools;
using Windows.UI;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The Updates page (what is waiting, how each tool is updated, what the Toolkit did), a page for each tool
/// with everything about it, and Ctrl+K: type to go anywhere or do anything.</summary>
internal sealed partial class ToolkitWindow
{
    private FrameworkElement Headed(string title, string? glyph, UIElement content, IEnumerable<UIElement>? actions = null, double maxWidth = 960)
    {
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(Ui.PageHeader(_t, title, glyph, actions));
        if (content is FrameworkElement f) f.MaxWidth = maxWidth;
        var scroll = Scroll(content, new Thickness(24, 22, 24, 32));
        Grid.SetRow(scroll, 1);
        g.Children.Add(scroll);
        return g;
    }

    // ------------------------------------------------------------------ Updates

    private FrameworkElement UpdatesPage()
    {
        var page = new StackPanel { Spacing = 22 };
        Entrance(page);
        var waiting = _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable).ToList();
        var installedTools = _model.Tools.Where(t => _model.InstalledOf(t.Id) is { Found: true }).ToList();

        // the summary
        var head = new Grid { ColumnSpacing = 16 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(GradientTile("toolkit", 52));
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        words.Children.Add(Ui.Text(waiting.Count == 0 ? "Everything is up to date" : waiting.Count == 1 ? "1 update is ready" : $"{waiting.Count} updates are ready", 20, _t.Ink, FontWeights.Bold));
        words.Children.Add(Ui.Text($"{installedTools.Count} of {_model.Tools.Length} tools on this PC" + (_model.CheckedAt is { } at ? $" · checked {Ago(at)}" : "") +
            (_auto?.LastCheck is not null ? " · the Toolkit looks again every 4 hours" : ""), 13, _t.Muted, wrap: true));
        Grid.SetColumn(words, 1);
        head.Children.Add(words);
        var act = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (waiting.Any(_model.CanInstall))
            act.Children.Add(Ui.Filled(_t, _updatingAll ? "Updating…" : "Update all", ToolkitTheme.SystemUpdate, (_, _) => _ = UpdateAllAsync(waiting.Where(_model.CanInstall).ToList()), !_model.JobRunning && !_updatingAll));
        act.Children.Add(Ui.Outlined(_t, _model.Busy ? "Checking…" : "Check now", "\uE72C", (_, _) => _ = _model.RefreshAsync(_life.Token), !_model.Busy));
        Grid.SetColumn(act, 2);
        head.Children.Add(act);
        page.Children.Add(Ui.Card(_t, head, padding: new Thickness(20)));

        // waiting
        if (waiting.Count > 0)
        {
            var rows = new List<UIElement>();
            foreach (var t in waiting)
            {
                var g = new Grid { Padding = new Thickness(14, 12, 14, 12), ColumnSpacing = 14 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.Children.Add(GradientTile(t.Id, 36));
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(Ui.Text(t.Name, 13.5, _t.Ink, FontWeights.SemiBold));
                string when = t.Released is { } r && DateTimeOffset.TryParse(r, out var d) ? $" · released {Since(d)}" : "";
                text.Children.Add(Ui.Text($"{_model.InstalledOf(t.Id)?.Version} → {t.Version}{when}", 12, _t.Muted));
                if (_model.JobTool == t.Id) text.Children.Add(JobBar());
                else if (_model.Results.TryGetValue(t.Id, out var res)) text.Children.Add(ResultBox(res));
                Grid.SetColumn(text, 1);
                g.Children.Add(text);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
                if (t.Notes is { } notes) buttons.Children.Add(Ui.Quiet(_t, "What's new", null, (_, _) => WindowsToolHost.OpenInBrowser(notes)));
                buttons.Children.Add(_model.Installer is not null && t.Download is not null
                    ? Ui.Filled(_t, "Update", null, (_, _) => _ = RunJobAsync(() => _model.InstallAsync(t, token: _life.Token)), _model.CanInstall(t))
                    : Ui.Filled(_t, "Get the update", null, (_, _) => WindowsToolHost.OpenInBrowser(t.Page)));
                Grid.SetColumn(buttons, 2);
                g.Children.Add(buttons);
                rows.Add(g);
            }
            page.Children.Add(Ui.Panel(_t, "Ready to install", rows));
        }

        // how each installed tool is updated
        var modes = new List<UIElement>();
        foreach (var t in installedTools)
        {
            var m = _model.ModeOf(t.Id);
            modes.Add(Ui.Row(_t, t.Name, Ui.Segments(_t, [("automatic", UpdateMode.Automatic.Label()), ("ask", UpdateMode.Ask.Label())], m == UpdateMode.Automatic ? "automatic" : "ask",
                id => _model.SetMode(t.Id, id == "automatic" ? UpdateMode.Automatic : UpdateMode.Ask)),
                m == UpdateMode.Automatic ? (t.Install.OpensAfterSilentInstall ? "Updated the next time you open it from the Toolkit" : "Updated as soon as it is closed") : "The Toolkit asks first"));
        }
        if (modes.Count == 0)
        {
            var none = Ui.Text("Once a tool is installed, choose here how it is updated.", 12.5, _t.Muted, wrap: true);
            none.Margin = new Thickness(14);
            modes.Add(none);
        }
        page.Children.Add(Ui.Panel(_t, "How each tool is updated", modes));

        // history
        var history = new StackPanel { Spacing = 12, Padding = new Thickness(16, 14, 16, 14) };
        var items = ActivityItems();
        if (items.Count == 0) history.Children.Add(Ui.Text("Installs and updates made by the Toolkit show here.", 12.5, _t.Muted));
        foreach (var (name, text, glyph, colour, when) in items.Take(30)) history.Children.Add(ActivityLine(name, text, glyph, colour, when));
        var historyPanel = Ui.Panel(_t, "History", []);
        ((Border)historyPanel.Children[1]).Child = history;
        page.Children.Add(historyPanel);
        return Headed("Updates", ToolkitTheme.SystemUpdate, page);
    }

    // ------------------------------------------------------------------ one tool

    private static string Describe(string id) => id switch
    {
        "excel-to-kml" => "Turns survey coordinates in Excel or CSV into KML for Google Earth: points, lines and polygons, with labels and styles, in any coordinate system.",
        "traverse" => "Traverse and levelling computations: Bowditch and transit adjustments, closures, rise and fall or height of collimation, with printable reports.",
        "slope" => "Slopes, crossfalls and gradients from chainages and levels, digital level runs and saved calculations, on the web or on Windows.",
        "auto-draft" => "Coded survey points into a finished drawing: lines, symbols, levels, contours and sections, saved as DXF, PDF or LandXML.",
        "folder-manager" => "Every job filed the same way: project folders made to your structure in one click, and up to four panes to move files between jobs.",
        "roadpro" => "Road centrelines, profiles, superelevation, transitions and quantities inside AutoCAD, with a Civil 3D link.",
        _ => "",
    };

    private FrameworkElement ToolPage(string id)
    {
        var t = _model.Tools.FirstOrDefault(x => x.Id == id) ?? BuiltInTools.All.First(x => x.Id == id);
        var s = _model.StateOfTool(t);
        var installed = _model.InstalledOf(t.Id);
        var page = new StackPanel { Spacing = 18 };
        Entrance(page);

        // the head: big icon, name, state, versions and the buttons, on a tint of the tool's colour
        var head = new Grid { ColumnSpacing = 20 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = GradientTile(t.Id, 76);
        icon.VerticalAlignment = VerticalAlignment.Top;
        head.Children.Add(icon);
        var info = new StackPanel { Spacing = 6 };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        nameRow.Children.Add(Ui.Text(t.Name, 26, _t.Ink, FontWeights.Bold));
        var tag = Ui.Tag(_t, s.Label(), Dot(s));
        tag.VerticalAlignment = VerticalAlignment.Center;
        nameRow.Children.Add(tag);
        info.Children.Add(nameRow);
        info.Children.Add(Ui.Text($"{t.Platform} · {VersionLine(t, s)}", 13.5, _t.Muted, wrap: true));
        info.Children.Add(Ui.Text(Describe(t.Id), 13.5, _t.Ink, wrap: true));
        if (_model.JobTool == t.Id) info.Children.Add(JobBar());
        else if (_model.Results.TryGetValue(t.Id, out var r)) info.Children.Add(ResultBox(r));
        var buttons = CardButtons(t, s, installed);
        ((FrameworkElement)buttons).Margin = new Thickness(0, 8, 0, 0);
        info.Children.Add(buttons);
        Grid.SetColumn(info, 1);
        head.Children.Add(info);
        var headCard = Ui.Card(_t, head, padding: new Thickness(24));
        var tint = new Microsoft.UI.Xaml.Media.LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        tint.GradientStops.Add(new Microsoft.UI.Xaml.Media.GradientStop { Color = Blend(_t.Card, ToolColour(t.Id), _t.Dark ? 0.16 : 0.08), Offset = 0 });
        tint.GradientStops.Add(new Microsoft.UI.Xaml.Media.GradientStop { Color = _t.Card, Offset = 0.7 });
        headCard.Background = tint;
        page.Children.Add(headCard);

        // the facts
        var rows = new List<UIElement>();
        void Fact(string label, string? value, bool mono = false)
        {
            if (string.IsNullOrEmpty(value)) return;
            var v = Ui.Text(value, 13, _t.Ink, mono ? FontWeights.Medium : FontWeights.Normal, wrap: true, family: mono ? Mono : null);
            v.IsTextSelectionEnabled = true;
            v.HorizontalAlignment = HorizontalAlignment.Right;
            v.TextAlignment = TextAlignment.Right;
            v.MaxWidth = 420;
            rows.Add(Ui.Row(_t, label, v));
        }
        Fact("Installed", installed is { Found: true } ? installed.Version ?? "yes" : "Not on this PC", mono: true);
        Fact("Latest", t.Version, mono: true);
        Fact("Released", t.Released is { } rel && DateTimeOffset.TryParse(rel, out var d) ? $"{d.ToLocalTime():d MMMM yyyy} ({Since(d)})" : null);
        Fact("Download", t.Download is { } dl ? $"{dl.File}{(dl.Size is long n ? $" · {n / 1048576.0:0.0} MB" : "")}" : null);
        Fact("Checked by", t.Download is { } dl2 ? $"SHA-256 {dl2.Sha256[..Math.Min(16, dl2.Sha256.Length)]}…" : null, mono: true);
        Fact("Folder", installed?.Folder);
        Fact("Needs", t.Install.Needs);
        var facts = Ui.Panel(_t, "Details", rows);

        var side = new StackPanel { Spacing = 18 };
        if (installed is { Found: true } && _model.Installer is not null)
        {
            var m = _model.ModeOf(t.Id);
            side.Children.Add(Ui.Panel(_t, "Updates", [Ui.Row(_t, "How it is updated", Ui.Segments(_t, [("automatic", UpdateMode.Automatic.Label()), ("ask", UpdateMode.Ask.Label())], m == UpdateMode.Automatic ? "automatic" : "ask",
                v => { _model.SetMode(t.Id, v == "automatic" ? UpdateMode.Automatic : UpdateMode.Ask); Render(); }),
                m == UpdateMode.Automatic ? (t.Install.OpensAfterSilentInstall ? "The next time you open it from the Toolkit" : "As soon as it is closed") : "The Toolkit asks first")]));
        }
        var links = new List<UIElement>
        {
            LinkRow("\uE774", "Product page", "Features, screenshots and downloads", t.Page),
        };
        if (t.Notes is { } notes) links.Add(LinkRow(ToolkitTheme.NewReleases, "What's new", "The changes in each version", notes));
        if (t.WebApp is { } web) links.Add(LinkRow("\uE8A7", "Web app in your browser", "The same app, signed in on surveyxdigital.com", web));
        links.Add(LinkRow(ToolkitTheme.Groups, "Ask the community", $"Questions and answers about {t.Name}", CommunityUrl));
        side.Children.Add(Ui.Panel(_t, "Links", links));

        if (ContentWidth >= 820)
        {
            var two = new Grid { ColumnSpacing = 18 };
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            two.Children.Add(facts);
            Grid.SetColumn(side, 1);
            two.Children.Add(side);
            page.Children.Add(two);
        }
        else
        {
            page.Children.Add(facts);
            page.Children.Add(side);
        }
        var back = Ui.IconButton(_t, "\uE72B", "Back to Home", (_, _) => Navigate("home"));
        return Headed(t.Name, ToolGlyph(t.Id), page, [back], 1040);
    }

    private UIElement LinkRow(string glyph, string title, string detail, string url)
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Glyph(glyph, 18, _t.Highlight);
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icon);
        var text = new StackPanel();
        text.Children.Add(Ui.Text(title, 13, _t.Ink, FontWeights.Medium));
        text.Children.Add(Ui.Text(detail, 12, _t.Muted, wrap: true));
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        var arrow = Ui.Glyph("\uE76C", 18, _t.Muted);
        arrow.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(arrow, 2);
        g.Children.Add(arrow);
        var b = new Button
        {
            Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(14, 10, 12, 10), CornerRadius = new CornerRadius(0), Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        b.Resources["ButtonBackgroundPointerOver"] = B(WithAlpha(_t.Ink, 0.04));
        b.Resources["ButtonBackgroundPressed"] = B(WithAlpha(_t.Ink, 0.07));
        b.Click += (_, _) => WindowsToolHost.OpenInBrowser(url);
        return b;
    }

    // ------------------------------------------------------------------ Ctrl+K

    private sealed record Command(string Glyph, string Title, string Hint, Action Run, string Keys = "");

    private List<Command> Commands()
    {
        var list = new List<Command>
        {
            new("\uE80F", "Home", "Your tools", () => Navigate("home"), "Ctrl+1"),
            new(ToolkitTheme.SystemUpdate, "Updates", "What is ready, how each tool is updated, the history", () => Navigate("updates")),
        };
        foreach (var (id, name) in Apps) list.Add(new(ToolGlyph(id), "Open " + name, "In the Toolkit", () => Navigate(id), $"Ctrl+{Array.FindIndex(Apps, a => a.Id == id) + 2}"));
        foreach (var t in _model.Tools) list.Add(new(ToolGlyph(t.Id), t.Name + " details", "Versions, download, folder, updates, links", () => Navigate("tool/" + t.Id)));
        list.Add(new("\uE72C", "Check for updates", "Ask surveyxdigital.com what is new", () => _ = _model.RefreshAsync(_life.Token)));
        var ready = _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable && _model.CanInstall(t)).ToList();
        if (ready.Count > 0) list.Add(new(ToolkitTheme.SystemUpdate, "Update all", $"{ready.Count} ready", () => _ = UpdateAllAsync(ready)));
        list.Add(new(_t.Dark ? "\uE706" : "\uE708", _t.Dark ? "Light mode" : "Dark mode", "Change how the Toolkit looks", () => { _t = new ToolkitTheme(!_t.Dark); _store.Write(ThemeKey, _t.Dark ? "dark" : "light"); Render(); }));
        list.Add(new("\uE713", "Settings", "Theme, start with Windows, account", () => Navigate("settings"), "Ctrl+,"));
        list.Add(new("\uE897", "Help", "Guide, shortcuts, report a problem", () => _ = ShowHelpAsync(), "F1"));
        list.Add(new(ToolkitTheme.Groups, "Community", "Ask and answer with working surveyors", () => _ = ShowCommunityAsync(intro: false)));
        list.Add(new("\uE789", "SurveyX blog", "Articles and how-tos for surveyors", () => WindowsToolHost.OpenInBrowser("https://blog.surveyxdigital.com/")));
        list.Add(new(ToolkitTheme.BugReport, "Report a problem", "The version is sent with it", () => WindowsToolHost.OpenInBrowser($"https://www.surveyxdigital.com/contact?topic=problem&app=Survey%20Toolkit&version={Uri.EscapeDataString(PreviewBuild.Version)}&platform=Windows")));
        if (Who is not null && !_sample) list.Add(new("\uF3B1", "Sign out", "Of this PC's Toolkit", () => _ = SignOutAsync()));
        return list;
    }

    /// <summary>Ctrl+K: type part of a name; Enter runs the first one, arrows choose another.</summary>
    private async Task ShowPaletteAsync(string start = "")
    {
        if (_dialogOpen || _root.XamlRoot is null) return;
        var all = Commands();
        ContentDialog? dialog = null;
        var box = new TextBox
        {
            PlaceholderText = "Type a tool, page or action…", Text = start, FontSize = 15, FontFamily = ToolkitTheme.Text, Height = 44,
            Padding = new Thickness(44, 10, 12, 8), CornerRadius = new CornerRadius(10), Background = B(_t.Card), BorderBrush = B(_t.Line),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        box.Resources["TextControlBorderBrushFocused"] = B(_t.Action);
        box.Resources["TextControlBackgroundFocused"] = B(_t.Card);
        box.Resources["TextControlBackgroundPointerOver"] = B(_t.Card);
        var host = new Grid();
        host.Children.Add(box);
        var icon = Ui.Glyph("\uE721", 20, _t.Muted);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(14, 0, 0, 0);
        icon.IsHitTestVisible = false;
        host.Children.Add(icon);
        var list = new StackPanel { Spacing = 2 };
        var shown = new List<Command>();
        int chosen = 0;
        void Run(Command c) { dialog?.Hide(); c.Run(); }
        void Fill()
        {
            list.Children.Clear();
            string q = box.Text.Trim();
            shown = [.. all.Where(c => q.Length == 0 || c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Hint.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(9)];
            chosen = Math.Clamp(chosen, 0, Math.Max(0, shown.Count - 1));
            if (shown.Count == 0) { var none = Ui.Text($"Nothing matches \"{q}\".", 13, _t.Muted); none.Margin = new Thickness(12); list.Children.Add(none); }
            for (int i = 0; i < shown.Count; i++)
            {
                var c = shown[i];
                var g = new Grid { ColumnSpacing = 14 };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var gi = Ui.Glyph(c.Glyph, 18, i == chosen ? _t.Highlight : _t.Muted);
                gi.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(gi);
                var tx = new StackPanel();
                tx.Children.Add(Ui.Text(c.Title, 13.5, _t.Ink, FontWeights.SemiBold));
                tx.Children.Add(Ui.Text(c.Hint, 12, _t.Muted));
                Grid.SetColumn(tx, 1);
                g.Children.Add(tx);
                if (c.Keys.Length > 0)
                {
                    var k = new Border { Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(5), Background = B(_t.CardSoft), BorderBrush = B(_t.Line), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Text(c.Keys, 11, _t.Muted, FontWeights.Medium) };
                    Grid.SetColumn(k, 2);
                    g.Children.Add(k);
                }
                var b = new Button
                {
                    Content = g, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 8),
                    CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0), Background = B(i == chosen ? _t.Selected : Microsoft.UI.Colors.Transparent),
                };
                b.Resources["ButtonBackgroundPointerOver"] = B(i == chosen ? _t.Selected : WithAlpha(_t.Ink, 0.04));
                b.Click += (_, _) => Run(c);
                list.Children.Add(b);
            }
        }
        box.TextChanged += (_, _) => { chosen = 0; Fill(); };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Down) { chosen = Math.Min(chosen + 1, shown.Count - 1); Fill(); e.Handled = true; }
            else if (e.Key == Windows.System.VirtualKey.Up) { chosen = Math.Max(chosen - 1, 0); Fill(); e.Handled = true; }
            else if (e.Key == Windows.System.VirtualKey.Enter && shown.Count > 0) { Run(shown[chosen]); e.Handled = true; }
        };
        Fill();
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(host);
        body.Children.Add(new ScrollViewer { Content = list, MaxHeight = 460 });
        var foot = Ui.Text("↑ ↓ to choose · Enter to open · Esc to close", 11.5, _t.Muted);
        foot.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(foot);
        dialog = Box(body, 600, new Thickness(14));
        dialog.Opened += (_, _) => { box.Focus(FocusState.Programmatic); box.SelectionStart = box.Text.Length; };
        await ShowBoxAsync(dialog);
    }
}

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SurveyX.Toolkit.Tools;
using Windows.UI;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>Home: the welcome banner with the counts, Your tools (All / Installed / Updates, searchable) with a card
/// for each tool, the updates card with Update all, and Recent activity (lib/src/screens/tools_screen.dart).</summary>
internal sealed partial class ToolkitWindow
{
    private UIElement Home()
    {
        var page = new StackPanel { Spacing = 20, MaxWidth = 1500 };
        if (_model.Problem is { } problem) page.Children.Add(Notice(problem, warn: true));
        page.Children.Add(Hero());

        var tools = VisibleTools();
        var left = new StackPanel { Spacing = 14 };
        left.Children.Add(ToolsHeader());
        if (tools.Count == 0)
        {
            string empty = _search.Length > 0 ? $"No tool matches \"{_search}\"." : _filter == "updates" ? "Everything is up to date." : "Nothing installed yet.";
            left.Children.Add(Ui.Card(_t, Ui.Text(empty, 14, _t.Muted), padding: new Thickness(24)));
        }
        else
        {
            int cols = _width >= 1240 ? 2 : _width >= 900 ? 2 : 1;
            if (Breakpoint(_width) == 1) cols = 1;
            var grid = Ui.Columns(cols, 16);
            for (int i = 0; i < tools.Count; i++) Ui.Place(grid, ToolCard(tools[i]), i / cols, i % cols);
            left.Children.Add(grid);
        }
        left.Children.Add(TrustNote());

        var right = new StackPanel { Spacing = 16 };
        right.Children.Add(UpdatesCard());
        right.Children.Add(QuickOpenCard());
        right.Children.Add(ActivityCard());

        if (Breakpoint(_width) == 2)
        {
            var two = new Grid { ColumnSpacing = 20 };
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            two.Children.Add(left);
            Grid.SetColumn(right, 1);
            two.Children.Add(right);
            page.Children.Add(two);
        }
        else
        {
            // smaller windows: the tools come first, the side cards after them
            page.Children.Add(left);
            page.Children.Add(right);
        }
        return page;
    }

    private List<FeedTool> VisibleTools()
    {
        IEnumerable<FeedTool> list = _model.Tools;
        if (_search.Trim() is { Length: > 0 } q)
            list = list.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Platform.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Id.Contains(q, StringComparison.OrdinalIgnoreCase));
        list = _filter switch
        {
            "installed" => list.Where(t => _model.InstalledOf(t.Id) is { Found: true }),
            "updates" => list.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable),
            _ => list,
        };
        // the same order as the sidebar
        return [.. list.OrderBy(t => Array.FindIndex(Apps, a => a.Id == t.Id) is var i && i >= 0 ? i : 99)];
    }

    private Border Notice(string text, bool warn)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(Ui.Glyph(warn ? "\uE7BA" : "\uE946", 15, warn ? Hex(0xB45309) : _t.Highlight));
        var tb = Ui.Text(text, 13, _t.Ink, wrap: true);
        tb.MaxWidth = 1100;
        row.Children.Add(tb);
        return new Border
        {
            Background = B(warn ? WithAlpha(Hex(0xF59E0B), _t.Dark ? 0.16 : 0.10) : WithAlpha(_t.Highlight, 0.08)),
            BorderBrush = B(warn ? WithAlpha(Hex(0xF59E0B), 0.4) : WithAlpha(_t.Highlight, 0.25)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Child = row,
        };
    }

    // ------------------------------------------------------------------ the welcome banner

    private UIElement Hero()
    {
        var view = _account.Controller?.View;
        string first = view?.Identity?.Name is { Length: > 0 } n ? n.Split(' ')[0] : "";
        int updates = _model.CountIn(ToolState.UpdateAvailable), upToDate = _model.CountIn(ToolState.UpToDate);
        int installed = _model.Tools.Count(t => _model.InstalledOf(t.Id) is { Found: true });

        var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(28, 26, 16, 26) };
        text.Children.Add(Ui.Text(first.Length == 0 ? "Welcome back" : $"Welcome back, {first}", 13.5, _t.Muted));
        var title = Ui.Text("Survey Toolkit", 30, _t.Ink, FontWeights.Bold, family: Display);
        text.Children.Add(title);
        text.Children.Add(Ui.Text("Every survey tool in one place, always up to date.", 14, _t.Muted));
        var stats = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0, 18, 0, 0) };
        stats.Children.Add(Stat("Total tools", _model.Tools.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), "\uE71D", "traverse", () => { _filter = "all"; Render(); }));
        stats.Children.Add(Stat("Installed", installed.ToString(System.Globalization.CultureInfo.InvariantCulture), "\uE73E", "slope", () => { _filter = "installed"; Render(); }));
        stats.Children.Add(Stat("Updates", updates.ToString(System.Globalization.CultureInfo.InvariantCulture), "\uE896", "folder-manager", () => { _filter = "updates"; Render(); }));
        if (_width >= 1100) stats.Children.Add(Stat("Up to date", upToDate.ToString(System.Globalization.CultureInfo.InvariantCulture), "\uE8FB", "excel-to-kml", () => { _filter = "installed"; Render(); }));
        text.Children.Add(stats);

        var g = new Grid { MinHeight = 220 };
        g.Children.Add(new SurveyScene(_t.Dark) { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(_width >= 1100 ? 420 : 300, 0, 0, 0) });
        g.Children.Add(text);
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        brush.GradientStops.Add(new GradientStop { Color = _t.Dark ? Hex(0x1A2238) : Hex(0xF7F9FF), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = _t.Dark ? Hex(0x1C2A4A) : Hex(0xE9EFFC), Offset = 1 });
        return new Border { Background = brush, BorderBrush = B(_t.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Child = g };
    }

    private Button Stat(string label, string value, string glyph, string colourOf, Action click)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        var tile = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = B(WithAlpha(ToolColour(colourOf), _t.Dark ? 0.2 : 0.1)),
            Child = new FontIcon { Glyph = glyph, FontFamily = ToolkitTheme.Icons, FontSize = 15, Foreground = B(ToolColour(colourOf)) },
        };
        row.Children.Add(tile);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text(value, 19, _t.Ink, FontWeights.Bold));
        text.Children.Add(Ui.Text(label, 12, _t.Muted));
        row.Children.Add(text);
        var b = new Button
        {
            Content = row, Background = B(_t.Card), BorderBrush = B(_t.Line), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 10, 22, 10), MinWidth = 126,
        };
        b.Resources["ButtonBackgroundPointerOver"] = B(_t.CardSoft);
        ToolTipService.SetToolTip(b, $"Show {label.ToLowerInvariant()}");
        b.Click += (_, _) => click();
        return b;
    }

    // ------------------------------------------------------------------ Your tools

    private UIElement ToolsHeader()
    {
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Ui.Glyph("\uF0E2", 17, _t.Highlight));
        title.Children.Add(Ui.Text("Your tools", 18, _t.Ink, FontWeights.SemiBold));
        g.Children.Add(title);
        int updates = _model.CountIn(ToolState.UpdateAvailable);
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in new[] { ("all", "All"), ("installed", "Installed"), ("updates", updates > 0 ? $"Updates ({updates})" : "Updates") })
        {
            bool on = _filter == id;
            var b = new Button
            {
                Content = Ui.Text(label, 13, on ? _t.OnAction : _t.Ink, on ? FontWeights.SemiBold : FontWeights.Normal),
                Background = B(on ? _t.Action : _t.Card), BorderBrush = B(on ? _t.Action : _t.Line), BorderThickness = new Thickness(1),
                Padding = new Thickness(18, 6, 18, 7), MinWidth = 92,
                CornerRadius = id == "all" ? new CornerRadius(999, 0, 0, 999) : id == "updates" ? new CornerRadius(0, 999, 999, 0) : new CornerRadius(0),
                Margin = new Thickness(id == "all" ? 0 : -1, 0, 0, 0),
            };
            b.Resources["ButtonBackgroundPointerOver"] = B(on ? _t.Action : _t.CardSoft);
            b.Click += (_, _) => { _filter = id; Render(); };
            seg.Children.Add(b);
        }
        Grid.SetColumn(seg, 1);
        g.Children.Add(seg);
        return g;
    }

    private string VersionLine(FeedTool t, ToolState s)
    {
        var i = _model.InstalledOf(t.Id);
        return s switch
        {
            ToolState.Checking => "Looking on this PC…",
            ToolState.UpdateAvailable => $"Installed {i!.Version} → latest {t.Version}",
            ToolState.UpToDate => $"Installed {i!.Version}, the latest",
            ToolState.Unknown => $"Installed {i!.Version}",
            _ => t.Version is null ? "Not on this PC" : $"Latest {t.Version}",
        };
    }

    /// <summary>Under an update set to Automatic: when it will happen.</summary>
    private string? WaitText(FeedTool t, ToolState s)
    {
        if (_model.Installer is null || s != ToolState.UpdateAvailable || _model.JobTool == t.Id) return null;
        if (_model.ModeOf(t.Id) != UpdateMode.Automatic || t.Download is null) return null;
        return t.Install.OpensAfterSilentInstall ? "Updates by itself the next time you open it from the Toolkit." : "Updates by itself when it isn't open.";
    }

    private UIElement ToolCard(FeedTool t)
    {
        var s = _model.StateOfTool(t);
        var installed = _model.InstalledOf(t.Id);
        var body = new StackPanel { Spacing = 10 };

        var head = new Grid { ColumnSpacing = 14 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Ui.IconTile(_t, t.Id, 48));
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text(t.Name, 15.5, _t.Ink, FontWeights.SemiBold));
        names.Children.Add(Ui.Text(t.Platform, 12.5, _t.Muted));
        Grid.SetColumn(names, 1);
        head.Children.Add(names);
        var pill = Ui.Pill(s.Label(), PillFore(s), PillBack(s), dot: s is ToolState.UpdateAvailable or ToolState.UpToDate);
        Grid.SetColumn(pill, 2);
        head.Children.Add(pill);
        body.Children.Add(head);

        body.Children.Add(Ui.Text(VersionLine(t, s), 13, _t.Ink, family: s is ToolState.UpdateAvailable or ToolState.UpToDate or ToolState.Unknown ? ToolkitTheme.Text : null));
        if (t.Released is { } rel && DateTimeOffset.TryParse(rel, out var released) && s != ToolState.UpToDate)
            body.Children.Add(Ui.Text($"Released {released.ToLocalTime():d MMM yyyy}", 12, _t.Muted));
        if (WaitText(t, s) is { } wait) body.Children.Add(Ui.Text(wait, 12, _t.Muted, wrap: true));
        if (installed?.Note is { } note) body.Children.Add(Ui.Text(note, 12, _t.Muted, wrap: true));
        if (!(installed?.Found ?? false) && t.Install.Needs is { } needs) body.Children.Add(Ui.Text(needs, 12, _t.Muted, wrap: true));
        foreach (string problem in t.Problems) body.Children.Add(Ui.Text(problem, 12, _t.Fall, wrap: true));

        if (_model.JobTool == t.Id) body.Children.Add(JobBar());
        else if (_model.Results.TryGetValue(t.Id, out var result)) body.Children.Add(ResultBox(result));

        body.Children.Add(CardButtons(t, s, installed));
        return Ui.Card(_t, body, padding: new Thickness(18, 16, 18, 14));
    }

    private UIElement JobBar()
    {
        var p = _model.JobProgress;
        string step = p?.Step ?? "Starting";
        var box = new StackPanel { Spacing = 6 };
        box.Children.Add(Ui.Text(p?.Fraction is double f ? $"{step} {Math.Round(f * 100)} %" : step + "…", 12.5, _t.Ink, FontWeights.Medium));
        box.Children.Add(new ProgressBar
        {
            IsIndeterminate = p?.Fraction is null, Value = (p?.Fraction ?? 0) * 100, Maximum = 100, Height = 4,
            Foreground = B(_t.Action), Background = B(_t.CardSoft), CornerRadius = new CornerRadius(2),
        });
        return box;
    }

    private UIElement ResultBox(JobResult r)
    {
        Color c = r.Ok ? _t.Rise : r.Blocked ? Hex(0xB45309) : _t.Fall;
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(Ui.Glyph(r.Ok ? "\uE73E" : r.Blocked ? "\uE7BA" : "\uE783", 14, c));
        var text = Ui.Text(r.Message, 12.5, _t.Ink, wrap: true);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return new Border { Background = B(WithAlpha(c, _t.Dark ? 0.16 : 0.08)), BorderBrush = B(WithAlpha(c, 0.35)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Child = row };
    }

    private UIElement CardButtons(FeedTool t, ToolState s, Installed? installed)
    {
        bool job = _model.JobRunning;
        var row = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        bool insideApp = Apps.Any(a => a.Id == t.Id) && (t.WebApp is not null || t.Id is "roadpro");
        if (installed?.Program is not null)
            left.Children.Add(Ui.Outlined(_t, _model.UpdatesOnOpen(t) ? "Update and open" : "Open", "\uE8A7", (_, _) => _ = OpenProgramAsync(t), enabled: !job));
        else if (insideApp && t.WebApp is not null)
            left.Children.Add(Ui.Outlined(_t, "Open web app", "\uE774", (_, _) => Navigate(t.Id)));
        if (s == ToolState.UpdateAvailable)
            left.Children.Add(_model.CanInstall(t)
                ? Ui.Filled(_t, "Update", "\uE896", (_, _) => _ = RunJobAsync(() => _model.InstallAsync(t, token: _life.Token)), enabled: !job)
                : Ui.Filled(_t, "Get the update", null, (_, _) => WindowsToolHost.OpenInBrowser(t.Page)));
        else if (s is ToolState.NotInstalled)
            left.Children.Add(_model.CanInstall(t)
                ? Ui.Outlined(_t, "Install", "\uE896", (_, _) => _ = RunJobAsync(() => _model.InstallAsync(t, token: _life.Token)), enabled: !job)
                : Ui.Outlined(_t, "Download", "\uE896", (_, _) => WindowsToolHost.OpenInBrowser(t.Page)));
        row.Children.Add(left);

        var more = Ui.IconButton(_t, "\uE712", "More", (_, _) => { });
        var flyout = new MenuFlyout();
        void Add(string text, string glyph, Action act, bool danger = false)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph, FontFamily = ToolkitTheme.Icons } };
            if (danger) item.Foreground = B(_t.Fall);
            item.Click += (_, _) => act();
            flyout.Items.Add(item);
        }
        if (t.WebApp is not null) Add("Open the web app here", "\uE774", () => Navigate(t.Id));
        if (t.WebApp is not null) Add("Open the web app in your browser", "\uE8A7", () => WindowsToolHost.OpenInBrowser(t.WebApp));
        Add("Product page", "\uE71B", () => WindowsToolHost.OpenInBrowser(t.Page));
        if (t.Notes is not null) Add("What's new", "\uE789", () => WindowsToolHost.OpenInBrowser(t.Notes));
        if (installed?.Folder is { } folder && Directory.Exists(folder)) Add("Show its folder", "\uE838", () => OpenFolder(folder));
        if (installed is { Found: true })
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            var mode = _model.ModeOf(t.Id);
            var automatic = new ToggleMenuFlyoutItem { Text = "Update automatically", IsChecked = mode == UpdateMode.Automatic };
            automatic.Click += (_, _) => _model.SetMode(t.Id, mode == UpdateMode.Automatic ? UpdateMode.Ask : UpdateMode.Automatic);
            flyout.Items.Add(automatic);
        }
        if (t.Id == "folder-manager") Add("Already have it? Choose its folder", "\uE8DA", () => _ = ChooseFolderManagerAsync());
        if (_model.CannotUninstall(t) is null)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            Add("Uninstall", "\uE74D", () => _ = ConfirmUninstallAsync(t), danger: true);
        }
        FlyoutBase.SetAttachedFlyout(more, flyout);
        more.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(more);
        Grid.SetColumn(more, 1);
        row.Children.Add(more);
        return row;
    }

    private async Task OpenProgramAsync(FeedTool t)
    {
        if (!await _model.OpenAsync(t, _life.Token))
            await Message($"{t.Name} could not be opened.", "It may have been moved or removed. Press Check for updates to look again.");
    }

    private async Task RunJobAsync(Func<Task<JobResult>> job)
    {
        try { await job(); }
        catch (OperationCanceledException) { }
    }

    private async Task ConfirmUninstallAsync(FeedTool t)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = _root.XamlRoot,
            Title = $"Uninstall {t.Name}?",
            Content = t.Install.Kind switch
            {
                "zip" => "The program files are removed. Your settings file is kept, so a new install remembers them.",
                "autocad-bundle" => "RoadPro is removed from AutoCAD. Roads already drawn stay in your drawings.",
                _ => $"{t.Name}'s own uninstaller runs. Your files and projects are not touched.",
            },
            PrimaryButtonText = "Uninstall",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = _t.ElementTheme,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await RunJobAsync(() => _model.UninstallAsync(t, _life.Token));
    }

    private async Task ChooseFolderManagerAsync()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add("*");
        if (await picker.PickSingleFolderAsync() is { } folder) await _model.SetFolderManagerFolderAsync(folder.Path);
    }

    private static void OpenFolder(string folder)
    {
        if (!Directory.Exists(folder)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false })?.Dispose();
    }

    private async Task Message(string title, string text)
    {
        var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = title, Content = text, CloseButtonText = "OK", RequestedTheme = _t.ElementTheme };
        await dialog.ShowAsync();
    }

    private UIElement TrustNote() => Notice(_model.Installer is null
        ? "Look only: the Toolkit shows what is on this PC and what is new. \"Download\" opens the program's page."
        : "Each tool is installed with its own official installer, checked by its SHA-256 first. A tool that is open is never updated: it is updated once it is closed.", warn: false);

    // ------------------------------------------------------------------ the side column

    private UIElement UpdatesCard()
    {
        var updates = _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable).ToList();
        int installed = _model.Tools.Count(t => _model.InstalledOf(t.Id) is { Found: true });
        string title = _model.Busy && _model.CheckedAt is null ? "Checking your tools…"
            : _model.NoFeed ? "Can't reach surveyxdigital.com yet"
            : updates.Count == 1 ? "1 update available"
            : updates.Count > 1 ? $"{updates.Count} updates available"
            : installed == 0 ? "None of the tools is installed yet" : "Everything installed is up to date";
        var body = new StackPanel { Spacing = 12 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        head.Children.Add(new Border
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(12), Background = B(WithAlpha(updates.Count > 0 ? _t.Accent : _t.Highlight, 0.14)),
            Child = new FontIcon { Glyph = updates.Count > 0 ? "\uE896" : "\uE73E", FontFamily = ToolkitTheme.Icons, FontSize = 18, Foreground = B(updates.Count > 0 ? Hex(0xB7791F) : _t.Highlight) },
        });
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 240 };
        titles.Children.Add(Ui.Text(title, 15, _t.Ink, FontWeights.SemiBold, wrap: true));
        titles.Children.Add(Ui.Text($"{installed} of {_model.Tools.Length} installed · checked {Ago(_model.CheckedAt)}{(_model.FromKept ? " (kept)" : "")}", 12, _t.Muted, wrap: true));
        head.Children.Add(titles);
        body.Children.Add(head);
        foreach (var t in updates)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            line.Children.Add(Ui.IconTile(_t, t.Id, 22));
            line.Children.Add(Ui.Text(t.Name, 13, _t.Ink));
            line.Children.Add(Ui.Text($"{_model.InstalledOf(t.Id)?.Version} → {t.Version}", 13, _t.Muted));
            body.Children.Add(line);
        }
        var updatable = updates.Where(_model.CanInstall).ToList();
        if (updatable.Count > 0)
            body.Children.Add(Ui.Filled(_t, _updatingAll ? "Updating…" : updatable.Count > 1 ? $"Update all ({updatable.Count})" : "Update", "\uE896", (_, _) => _ = UpdateAllAsync(updatable), enabled: !_model.JobRunning && !_updatingAll));
        else
            body.Children.Add(Ui.Filled(_t, _model.Busy ? "Checking…" : "Check now", "\uE72C", (_, _) => _ = _model.RefreshAsync(_life.Token), enabled: !_model.Busy));
        return Ui.Card(_t, body);
    }

    private async Task UpdateAllAsync(List<FeedTool> tools)
    {
        _updatingAll = true;
        try
        {
            foreach (var t in tools)
            {
                if (_life.IsCancellationRequested) break;
                await _model.InstallAsync(t, token: _life.Token);
            }
        }
        catch (OperationCanceledException) { }
        finally { _updatingAll = false; QueueRender(); }
    }

    /// <summary>One click to the apps people use most: the web apps inside, and installed programs.</summary>
    private UIElement QuickOpenCard()
    {
        var body = new StackPanel { Spacing = 10 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(Ui.Glyph("\uE945", 15, _t.Highlight));
        head.Children.Add(Ui.Text("Open quickly", 15, _t.Ink, FontWeights.SemiBold));
        body.Children.Add(head);
        var grid = Ui.Columns(3, 8);
        int i = 0;
        foreach (var (id, name) in Apps)
        {
            var tool = _model.Tools.FirstOrDefault(t => t.Id == id);
            var b = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
                Background = B(_t.CardSoft), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(12), Padding = new Thickness(6, 10, 6, 8),
            };
            var stack = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
            var tile = Ui.IconTile(_t, id, 34);
            tile.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(tile);
            var label = Ui.Text(QuickName(id, name), 11.5, _t.Ink);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextAlignment = TextAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            stack.Children.Add(label);
            b.Content = stack;
            b.Resources["ButtonBackgroundPointerOver"] = B(_t.Selected);
            ToolTipService.SetToolTip(b, name);
            b.Click += (_, _) => Navigate(id);
            Ui.Place(grid, b, i / 3, i % 3);
            i++;
            _ = tool;
        }
        body.Children.Add(grid);
        return Ui.Card(_t, body);
    }

    private static string QuickName(string id, string name) => id switch
    {
        "traverse" => "Traverse",
        "slope" => "Slope",
        "folder-manager" => "Folders",
        _ => name,
    };

    private UIElement ActivityCard()
    {
        var body = new StackPanel { Spacing = 12 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(Ui.Glyph("\uE945", 15, _t.Highlight));
        head.Children.Add(Ui.Text("Recent activity", 15, _t.Ink, FontWeights.SemiBold));
        body.Children.Add(head);
        var lines = new List<(string Name, string Text, string Glyph, Color Colour, DateTimeOffset? At)>();
        foreach (var t in _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable))
            lines.Add((t.Name, $"Update available: {t.Version}", "\uE74A", _t.Rise, _model.CheckedAt));
        foreach (var a in _model.Activity.Take(6))
            lines.Add(a.Action switch
            {
                "installed" => (a.Name, $"Installed {a.Version}".Trim(), "\uE896", _t.Highlight, a.At),
                "updated" => (a.Name, $"Updated to {a.Version}".Trim(), "\uE74A", _t.Rise, a.At),
                "uninstalled" => (a.Name, "Uninstalled", "\uE738", Hex(0x64748B), a.At),
                "opened" => (a.Name, "Opened", "\uE8A7", _t.Muted, a.At),
                _ => (a.Name, "Didn't finish", "\uE783", Hex(0xDC2626), a.At),
            });
        if (lines.Count == 0) body.Children.Add(Ui.Text("Installs and updates made by the Toolkit show here.", 12.5, _t.Muted, wrap: true));
        foreach (var (name, text, glyph, colour, at) in lines.Take(7))
        {
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = B(WithAlpha(colour, 0.12)), Child = new FontIcon { Glyph = glyph, FontFamily = ToolkitTheme.Icons, FontSize = 13, Foreground = B(colour) } });
            var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tx.Children.Add(Ui.Text(name, 13, _t.Ink, FontWeights.SemiBold));
            tx.Children.Add(Ui.Text(text, 12, _t.Muted));
            Grid.SetColumn(tx, 1);
            g.Children.Add(tx);
            var when = Ui.Text(Ago(at), 11.5, _t.Muted);
            when.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(when, 2);
            g.Children.Add(when);
            body.Children.Add(g);
        }
        return Ui.Card(_t, body);
    }
}

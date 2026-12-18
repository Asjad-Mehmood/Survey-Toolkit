using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using SurveyX.Toolkit.Tools;
using Windows.UI;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>Home, as the Flutter Toolkit draws it (lib/src/screens/tools_screen.dart, home_hero.dart): the welcome
/// banner with three figures and the survey scene; Your tools (All / Installed / Updates, searchable) as cards in
/// two or three columns; beside them the updates card with Update all, and Recent activity; the trust line at the
/// foot. The same sizes, gaps and breakpoints.</summary>
internal sealed partial class ToolkitWindow
{
    private List<FeedTool> VisibleTools()
    {
        IEnumerable<FeedTool> list = _model.Tools;
        if (_search.Trim() is { Length: > 0 } q)
            list = list.Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || t.Platform.Contains(q, StringComparison.OrdinalIgnoreCase));
        list = _filter switch
        {
            "installed" => list.Where(t => _model.InstalledOf(t.Id) is { Found: true }),
            "updates" => list.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable),
            _ => list,
        };
        // the website's order, as in the Flutter Toolkit
        return [.. list];
    }

    private Border Notice(string text, bool warn)
    {
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(Ui.Glyph(warn ? "\uE7BA" : "\uE946", 18, warn ? Hex(0xB45309) : _t.Highlight));
        var tb = Ui.Text(text, 13, _t.Ink, wrap: true);
        Grid.SetColumn(tb, 1);
        row.Children.Add(tb);
        return new Border
        {
            Background = B(warn ? WithAlpha(Hex(0xF59E0B), _t.Dark ? 0.16 : 0.10) : WithAlpha(_t.Highlight, 0.08)),
            BorderBrush = B(warn ? WithAlpha(Hex(0xF59E0B), 0.4) : WithAlpha(_t.Highlight, 0.25)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Child = row,
        };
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

    /// <summary>The status pill's dot: green up to date, gold an update, grey unknown, none otherwise.</summary>
    private Color? Dot(ToolState s) => s switch
    {
        ToolState.UpToDate => _t.Rise,
        ToolState.UpdateAvailable => _t.Accent,
        ToolState.Unknown => _t.Muted,
        _ => null,
    };

    private UIElement JobBar()
    {
        var p = _model.JobProgress;
        string step = p?.Step ?? "Starting";
        var box = new StackPanel { Spacing = 6 };
        box.Children.Add(Ui.Text(p?.Fraction is double f ? $"{step} {Math.Round(f * 100)} %" : step + "…", 12, _t.Muted));
        box.Children.Add(new ProgressBar
        {
            IsIndeterminate = p?.Fraction is null, Value = (p?.Fraction ?? 0) * 100, Maximum = 100, Height = 4, MinHeight = 4,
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
        row.Children.Add(Ui.Glyph(r.Ok ? "\uE73E" : r.Blocked ? "\uE7BA" : "\uE783", 18, c));
        var text = Ui.Text(r.Message, 13, _t.Ink, wrap: true);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return new Border { Background = B(WithAlpha(c, _t.Dark ? 0.16 : 0.08)), BorderBrush = B(WithAlpha(c, 0.35)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Child = row };
    }

    /// <summary>The buttons at a card's foot (Open, Update, Install; the rest under ⋯), as in the Flutter Toolkit.</summary>
    private UIElement CardButtons(FeedTool t, ToolState s, Installed? installed)
    {
        bool job = _model.JobTool == t.Id;
        bool canAct = _model.Installer is not null && t.Download is not null;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (installed?.Program is not null)
            left.Children.Add(Ui.Outlined(_t, "Open", null, (_, _) => _ = OpenProgramAsync(t), enabled: !job));
        if (s == ToolState.UpdateAvailable)
            left.Children.Add(canAct
                ? Ui.Filled(_t, "Update", null, (_, _) => _ = RunJobAsync(() => _model.InstallAsync(t, token: _life.Token)), enabled: _model.CanInstall(t))
                : Ui.Filled(_t, "Get the update", null, (_, _) => WindowsToolHost.OpenInBrowser(t.Page)));
        if (s is ToolState.NotInstalled or ToolState.NeedsAutocad)
            left.Children.Add(canAct
                ? Ui.Outlined(_t, "Install", "\uE896", (_, _) => _ = RunJobAsync(() => _model.InstallAsync(t, token: _life.Token)), enabled: _model.CanInstall(t))
                : Ui.Outlined(_t, "Get it", null, (_, _) => WindowsToolHost.OpenInBrowser(t.Page)));
        var scroll = new ScrollViewer
        {
            Content = left, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled,
        };
        row.Children.Add(scroll);

        var flyout = new MenuFlyout();
        void Add(string text, string glyph, Action act, bool danger = false, bool enabled = true)
        {
            var item = new MenuFlyoutItem
            {
                Text = text, IsEnabled = enabled, FontFamily = ToolkitTheme.Text, FontSize = 13,
                Icon = new FontIcon { Glyph = MapIcon(glyph), FontFamily = ToolkitTheme.Icons, FontSize = 16 },
            };
            if (danger) item.Foreground = B(_t.Fall);
            item.Click += (_, _) => act();
            flyout.Items.Add(item);
        }
        if (t.WebApp is not null)
        {
            if (Apps.Any(a => a.Id == t.Id)) Add("Open here", "\uE774", () => Navigate(t.Id));
            Add("Web app", "\uE774", () => WindowsToolHost.OpenInBrowser(t.WebApp));
        }
        if (t.Notes is not null) Add("What's new", "\uE789", () => WindowsToolHost.OpenInBrowser(t.Notes));
        if (installed?.Folder is { } folder && Directory.Exists(folder)) Add("Show its folder", "\uE838", () => OpenFolder(folder));
        if (t.Install.Kind == "zip" && s == ToolState.NotInstalled)
            Add("Already have it? Choose its folder", "\uE838", () => _ = ChooseFolderManagerAsync(), enabled: !job);
        if (installed is { Found: true } && _model.Installer is not null)
        {
            var mode = _model.ModeOf(t.Id);
            var automatic = new ToggleMenuFlyoutItem { Text = "Update automatically", IsChecked = mode == UpdateMode.Automatic, FontFamily = ToolkitTheme.Text, FontSize = 13 };
            automatic.Click += (_, _) => _model.SetMode(t.Id, mode == UpdateMode.Automatic ? UpdateMode.Ask : UpdateMode.Automatic);
            flyout.Items.Add(automatic);
            if (_model.CannotUninstall(t) is null)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                Add("Uninstall", "\uE74D", () => _ = ConfirmUninstallAsync(t), danger: true, enabled: !_model.JobRunning);
            }
        }
        if (flyout.Items.Count > 0)
        {
            var more = Ui.IconButton(_t, "\uE712", "More", (_, _) => { }, colour: _t.Muted);
            FlyoutBase.SetAttachedFlyout(more, flyout);
            more.Click += (_, _) => FlyoutBase.ShowAttachedFlyout(more);
            Grid.SetColumn(more, 1);
            row.Children.Add(more);
        }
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

    /// <summary>The line at the foot of Home.</summary>
    private UIElement TrustNote()
    {
        var row = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 20, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = Ui.Glyph(ToolkitTheme.VerifiedUser, 15, _t.Muted);
        icon.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(icon);
        var text = Ui.Text(_model.Installer is null
            ? "Look only: the Toolkit shows what is on this PC and what is new. \"Get it\" opens the tool's page in your browser."
            : "Each tool is installed with its own official installer, checked by its SHA-256 first. A tool that is open is never updated: it is updated once it is closed.", 12, _t.Muted, wrap: true);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    // ------------------------------------------------------------------ beside the tools

    /// <summary>The card beside the tools: the updates waiting and Update all, or that all is well.</summary>
    private UIElement UpdatesCard()
    {
        var waiting = _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable).ToList();
        int upToDate = _model.CountIn(ToolState.UpToDate);
        int installed = upToDate + waiting.Count + _model.CountIn(ToolState.Unknown);
        string headline = _model.Busy && _model.CheckedAt is null ? "Checking your tools…"
            : _model.NoFeed ? "Can't reach surveyxdigital.com yet"
            : waiting.Count > 0 ? $"{waiting.Count} {(waiting.Count == 1 ? "update" : "updates")} available"
            : installed == 0 ? "None of the tools is installed yet" : "Everything installed is up to date";
        string detail = $"{installed} of {_model.Tools.Length} installed" + (_model.CheckedAt is { } at ? $" · checked {Ago(at)}{(_model.FromKept ? " (offline)" : "")}" : "");
        bool canUpdate = waiting.Any(t => _model.Installer is not null && t.Download is not null);

        var body = new StackPanel();
        var head = new Grid { ColumnSpacing = 14 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.Children.Add(Ui.Tile(_t, ToolColour("toolkit"), ToolkitTheme.Rocket, 44));
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Ui.Text(headline, 15, _t.Ink, FontWeights.Bold, wrap: true));
        var d = Ui.Text(detail, 12, _t.Muted, wrap: true);
        d.Margin = new Thickness(0, 2, 0, 0);
        titles.Children.Add(d);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        body.Children.Add(head);
        if (waiting.Count > 0)
        {
            var list = new StackPanel { Spacing = 6, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var t in waiting)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                line.Children.Add(Ui.IconTile(_t, t.Id, 20));
                line.Children.Add(Ui.Text($"{t.Name}  {_model.InstalledOf(t.Id)?.Version} → {t.Version}", 12.5, _t.Ink));
                list.Children.Add(line);
            }
            body.Children.Add(list);
        }
        else body.Children.Add(new Border { Height = 6 });
        var button = waiting.Count > 0 && canUpdate
            ? Ui.Filled(_t, _updatingAll ? "Updating…" : "Update all", ToolkitTheme.SystemUpdate, (_, _) => _ = UpdateAllAsync(waiting.Where(_model.CanInstall).ToList()), enabled: !_model.JobRunning && !_updatingAll)
            : Ui.Filled(_t, "Check now", "\uE72C", (_, _) => _ = _model.RefreshAsync(_life.Token), enabled: !_model.Busy);
        button.Margin = new Thickness(0, 10, 0, 0);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(button);
        return Ui.Card(_t, body, padding: new Thickness(20));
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

    /// <summary>Recent activity, beside the tools: updates waiting, then what the Toolkit did.</summary>
    private List<(string Name, string Text, string Glyph, Color Colour, DateTimeOffset? At)> ActivityItems()
    {
        var lines = new List<(string, string, string, Color, DateTimeOffset?)>();
        foreach (var t in _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable))
            lines.Add((t.Name, $"Update available: {t.Version}", "\uE74A", _t.Rise, _model.CheckedAt));
        foreach (var a in _model.Activity)
            lines.Add(a.Action switch
            {
                "installed" => (a.Name, $"Installed {a.Version}".Trim(), "\uE896", _t.Highlight, a.At),
                "updated" => (a.Name, $"Updated to {a.Version}".Trim(), "\uE74A", _t.Rise, a.At),
                "uninstalled" => (a.Name, "Uninstalled", "\uE738", Hex(0x64748B), a.At),
                "opened" => (a.Name, "Opened", "\uE8A7", _t.Muted, a.At),
                _ => (a.Name, "Didn't finish", "\uE783", Hex(0xDC2626), a.At),
            });
        return lines;
    }

    private UIElement ActivityLine(string name, string text, string glyph, Color colour, DateTimeOffset? at, bool compact = false)
    {
        double size = compact ? 26 : 32;
        var g = new Grid { ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Glyph(glyph, compact ? 14 : 17, colour);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = B(WithAlpha(colour, 0.11)), Child = icon });
        var tx = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        tx.Children.Add(Ui.Text(name, 13, _t.Ink, FontWeights.SemiBold));
        tx.Children.Add(Ui.Text(text, 12, _t.Muted));
        Grid.SetColumn(tx, 1);
        g.Children.Add(tx);
        if (at is not null)
        {
            var when = Ui.Text(Ago(at), 11.5, _t.Muted);
            when.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(when, 2);
            g.Children.Add(when);
        }
        return g;
    }

    private UIElement ActivityCard()
    {
        var body = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(Ui.Glyph("\uE945", 20, _t.Highlight));
        head.Children.Add(Ui.Text("Recent activity", 15, _t.Ink, FontWeights.Bold));
        body.Children.Add(head);
        var items = ActivityItems().Take(6).ToList();
        if (items.Count == 0)
        {
            var empty = Ui.Text("Installs and updates made by the Toolkit show here.", 12.5, _t.Muted, wrap: true);
            empty.Margin = new Thickness(0, 0, 0, 8);
            body.Children.Add(empty);
        }
        foreach (var (name, text, glyph, colour, at) in items)
        {
            var line = ActivityLine(name, text, glyph, colour, at);
            ((FrameworkElement)line).Margin = new Thickness(0, 0, 0, 14);
            body.Children.Add(line);
        }
        return Ui.Card(_t, body, padding: new Thickness(20, 18, 20, 12));
    }
}

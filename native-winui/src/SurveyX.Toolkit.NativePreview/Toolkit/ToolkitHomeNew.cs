using System.Numerics;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using SurveyX.Toolkit.Tools;
using Windows.UI;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>Home in the new look: a navy banner that greets you and says what needs doing; the apps in one row to
/// open them; the tools as cards (press one for its details); beside them the latest articles, the community, a tip
/// and what the Toolkit did lately.</summary>
internal sealed partial class ToolkitWindow
{
    /// <summary>The page's width inside the window: the sidebar and the margins taken off, at most 1360.</summary>
    private double ContentWidth => Math.Min(1360, Math.Max(320, _width - SidebarWidth - (_width < 900 ? 33 : 57)));
    private string _animatedRoute = "";

    /// <summary>Pages slide in when you go to them (not when the same page redraws).</summary>
    private void Entrance(Panel page)
    {
        if (_animatedRoute == _route) return;
        _animatedRoute = _route;
        page.ChildrenTransitions = [new EntranceThemeTransition { FromVerticalOffset = 18, IsStaggeringEnabled = true }];
    }

    /// <summary>A card rises a little under the pointer.</summary>
    private static void Lift(UIElement e)
    {
        e.TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(140) };
        e.PointerEntered += (_, _) => e.Translation = new Vector3(0, -2, 16);
        e.PointerExited += (_, _) => e.Translation = new Vector3(0, 0, 6);
    }

    /// <summary>"today", "yesterday", "3 days ago", or the date.</summary>
    internal static string Since(DateTimeOffset? at)
    {
        if (at is null) return "";
        var days = (DateTimeOffset.Now.Date - at.Value.ToLocalTime().Date).Days;
        return days <= 0 ? "today" : days == 1 ? "yesterday" : days < 7 ? $"{days} days ago" : days < 28 ? $"{days / 7} {(days < 14 ? "week" : "weeks")} ago"
            : at.Value.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>A tool's icon on a gradient of its two colours, white on top.</summary>
    private static Border GradientTile(string id, double size)
    {
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        brush.GradientStops.Add(new GradientStop { Color = ToolLight(id), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = ToolColour(id), Offset = 1 });
        var icon = Ui.Glyph(ToolGlyph(id), size * 0.5, Microsoft.UI.Colors.White);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.28), Background = brush, Child = icon };
    }

    private UIElement Home()
    {
        double content = ContentWidth;
        var page = new StackPanel { MaxWidth = 1360, Spacing = 22 };
        Entrance(page);
        page.Children.Add(Banner(content));
        if (_model.Problem is { } problem) page.Children.Add(Notice(problem, warn: true));
        page.Children.Add(QuickLaunch(content));

        bool split = content >= 1020;
        double toolsWidth = split ? content - 22 - 330 : content;
        var tools = ToolsSection(toolsWidth);
        var rail = new StackPanel { Spacing = 18 };
        if (ArticlesCard() is { } articles) rail.Children.Add(articles);
        rail.Children.Add(CommunityCard());
        rail.Children.Add(TipCard());
        rail.Children.Add(ActivityCard());
        if (split)
        {
            var two = new Grid { ColumnSpacing = 22 };
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            two.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
            two.Children.Add(tools);
            Grid.SetColumn(rail, 1);
            two.Children.Add(rail);
            page.Children.Add(two);
        }
        else
        {
            page.Children.Add(tools);
            page.Children.Add(rail);
        }
        var trust = TrustNote();
        ((FrameworkElement)trust).Margin = new Thickness(0);
        page.Children.Add(trust);
        return page;
    }

    // ------------------------------------------------------------------ the banner

    private static string Greeting() => DateTime.Now.Hour switch { < 5 => "Working late", < 12 => "Good morning", < 17 => "Good afternoon", _ => "Good evening" };

    /// <summary>Navy, with the survey scene on the right: who you are, what needs doing, and the one button for it.</summary>
    private UIElement Banner(double width)
    {
        string first = Who?.Name is { Length: > 0 } n ? n.Split(' ')[0] : "";
        var waiting = _model.Tools.Where(t => _model.StateOfTool(t) == ToolState.UpdateAvailable).ToList();
        int installed = _model.Tools.Count(t => _model.InstalledOf(t.Id) is { Found: true });
        bool canUpdate = waiting.Any(t => _model.CanInstall(t));
        bool wide = width >= 820;

        var words = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        var hello = Ui.Text($"{Greeting()}{(first.Length > 0 ? ", " + first : "")}  ·  {DateTime.Now.ToString("dddd d MMMM", System.Globalization.CultureInfo.InvariantCulture)}", 13, WithAlpha(Gold, 0.9), FontWeights.SemiBold);
        words.Children.Add(hello);
        string headline = _model.Busy && _model.CheckedAt is null ? "Checking your tools…"
            : _model.NoFeed ? "Can't reach surveyxdigital.com yet"
            : waiting.Count == 1 ? $"{waiting[0].Name} has an update"
            : waiting.Count > 1 ? $"{waiting.Count} updates are ready"
            : installed == 0 ? "Install your first tool" : "Everything is up to date";
        var title = Ui.Text(headline, 28, Microsoft.UI.Colors.White, FontWeights.Bold, wrap: true);
        title.CharacterSpacing = -20;
        title.Margin = new Thickness(0, 8, 0, 0);
        words.Children.Add(title);
        string detail = $"{installed} of {_model.Tools.Length} tools on this PC" + (_model.CheckedAt is { } at ? $"  ·  checked {Ago(at)}" : "") + (_model.FromKept ? " (offline)" : "");
        var sub = Ui.Text(detail, 13.5, WithAlpha(Microsoft.UI.Colors.White, 0.75));
        sub.Margin = new Thickness(0, 8, 0, 0);
        words.Children.Add(sub);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 22, 0, 0) };
        if (waiting.Count > 0 && canUpdate)
            buttons.Children.Add(GoldButton(_updatingAll ? "Updating…" : waiting.Count > 1 ? $"Update all ({waiting.Count})" : "Update now", ToolkitTheme.SystemUpdate,
                () => _ = UpdateAllAsync(waiting.Where(_model.CanInstall).ToList()), !_model.JobRunning && !_updatingAll));
        else if (waiting.Count > 0)
            buttons.Children.Add(GoldButton("See the updates", ToolkitTheme.SystemUpdate, () => Navigate("updates"), true));
        else if (installed == 0)
            buttons.Children.Add(GoldButton("Choose a tool", "\uE896", () => { _filter = "all"; Navigate("home"); }, true));
        buttons.Children.Add(GlassButton(_model.Busy ? "Checking…" : "Check for updates", "\uE72C", () => _ = _model.RefreshAsync(_life.Token), !_model.Busy));
        buttons.Children.Add(GlassButton("Search", "\uE721", () => _ = ShowPaletteAsync(), true, "Ctrl+K"));
        words.Children.Add(buttons);
        if (wide) words.MaxWidth = Math.Max(420, width * 0.56);

        var g = new Grid { MinHeight = 210 };
        if (wide) g.Children.Add(new SurveyScene(true, Lerp(_t.BannerStart, _t.BannerEnd, 0.5)));
        g.Children.Add(new Border { Padding = new Thickness(32, 28, 32, 28), Child = words });
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        brush.GradientStops.Add(new GradientStop { Color = _t.BannerStart, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = _t.BannerEnd, Offset = 1 });
        // a thin gold line along the foot, as in every SurveyX program's title
        var card = new Border { Background = brush, CornerRadius = new CornerRadius(20), BorderBrush = B(Gold), BorderThickness = new Thickness(0, 0, 0, 3), Child = g };
        Ui.Raise(card, 8);
        return card;
    }

    private Button GoldButton(string text, string glyph, Action act, bool enabled)
    {
        var b = Ui.Filled(_t, text, glyph, (_, _) => act(), enabled);
        b.Height = 36;
        b.CornerRadius = new CornerRadius(18);
        b.Padding = new Thickness(20, 0, 22, 0);
        b.Background = B(Gold);
        foreach (var c in ((StackPanel)b.Content).Children)
        {
            if (c is TextBlock tb) { tb.Foreground = B(Hex(0x171802)); tb.FontWeight = FontWeights.SemiBold; tb.FontFamily = Font(FontWeights.SemiBold); }
            if (c is FontIcon fi) fi.Foreground = B(Hex(0x171802));
        }
        b.Resources["ButtonBackground"] = B(Gold);
        b.Resources["ButtonBackgroundPointerOver"] = B(Lerp(Gold, Microsoft.UI.Colors.White, 0.18));
        b.Resources["ButtonBackgroundPressed"] = B(Lerp(Gold, Microsoft.UI.Colors.Black, 0.06));
        b.Resources["ButtonBackgroundDisabled"] = B(WithAlpha(Gold, 0.5));
        return b;
    }

    /// <summary>A see-through button on the navy banner.</summary>
    private Button GlassButton(string text, string glyph, Action act, bool enabled, string? key = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(Ui.Glyph(glyph, 16, Microsoft.UI.Colors.White));
        row.Children.Add(Ui.Text(text, 13, Microsoft.UI.Colors.White, FontWeights.Medium));
        if (key is not null)
            row.Children.Add(new Border
            {
                Padding = new Thickness(6, 1, 6, 2), CornerRadius = new CornerRadius(5), Background = B(WithAlpha(Microsoft.UI.Colors.White, 0.14)), VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.Text(key, 11, WithAlpha(Microsoft.UI.Colors.White, 0.85), FontWeights.Medium),
            });
        var b = new Button
        {
            Content = row, Height = 36, Padding = new Thickness(16, 0, 16, 0), CornerRadius = new CornerRadius(18), IsEnabled = enabled,
            Background = B(WithAlpha(Microsoft.UI.Colors.White, 0.10)), BorderBrush = B(WithAlpha(Microsoft.UI.Colors.White, 0.22)), BorderThickness = new Thickness(1),
        };
        b.Resources["ButtonBackground"] = B(WithAlpha(Microsoft.UI.Colors.White, 0.10));
        b.Resources["ButtonBackgroundPointerOver"] = B(WithAlpha(Microsoft.UI.Colors.White, 0.18));
        b.Resources["ButtonBackgroundPressed"] = B(WithAlpha(Microsoft.UI.Colors.White, 0.24));
        b.Resources["ButtonBorderBrushPointerOver"] = B(WithAlpha(Microsoft.UI.Colors.White, 0.3));
        b.Resources["ButtonBackgroundDisabled"] = B(WithAlpha(Microsoft.UI.Colors.White, 0.06));
        b.Click += (_, _) => act();
        return b;
    }

    // ------------------------------------------------------------------ open an app

    /// <summary>The six apps in one row: one press opens each (inside the Toolkit, or its own program).</summary>
    private UIElement QuickLaunch(double width)
    {
        var section = new StackPanel { Spacing = 12 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(Ui.Glyph("\uE945", 20, _t.Highlight));
        var title = Ui.Text("Open an app", 17, _t.Ink, FontWeights.Bold);
        title.CharacterSpacing = -12;
        head.Children.Add(title);
        section.Children.Add(head);
        int cols = width >= 900 ? 6 : width >= 560 ? 3 : 2;
        var grid = Ui.Columns(cols, 12);
        for (int i = 0; i < Apps.Length; i++)
        {
            var (id, name) = Apps[i];
            var tool = _model.Tools.FirstOrDefault(t => t.Id == id);
            var state = tool is null ? ToolState.Unknown : _model.StateOfTool(tool);
            var inst = _model.InstalledOf(id);
            string sub = state == ToolState.UpdateAvailable ? "Update ready"
                : tool?.WebApp is not null ? "Opens here"
                : id == "roadpro" ? "Inside AutoCAD"
                : inst?.Program is not null ? $"Version {inst.Version}" : "Not installed";
            var stack = new StackPanel { Spacing = 10 };
            stack.Children.Add(GradientTile(id, 40));
            var names = new StackPanel { Spacing = 1 };
            names.Children.Add(Ui.Text(QuickName(id, name), 13.5, _t.Ink, FontWeights.SemiBold));
            names.Children.Add(Ui.Text(sub, 12, state == ToolState.UpdateAvailable ? (_t.Dark ? _t.Accent : Hex(0x9A6700)) : _t.Muted));
            stack.Children.Add(names);
            var b = new Button
            {
                Content = stack, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14), CornerRadius = new CornerRadius(14), Background = B(_t.Card), BorderBrush = B(_t.Line), BorderThickness = new Thickness(1),
            };
            b.Resources["ButtonBackground"] = B(_t.Card);
            b.Resources["ButtonBackgroundPointerOver"] = B(_t.Card);
            b.Resources["ButtonBackgroundPressed"] = B(Blend(_t.Card, _t.Ink, 0.04));
            b.Resources["ButtonBorderBrushPointerOver"] = B(WithAlpha(ToolColour(id), 0.5));
            Ui.Raise(b, 4);
            Lift(b);
            ToolTipService.SetToolTip(b, $"Open {name}");
            b.Click += (_, _) => Navigate(id);
            Ui.Place(grid, b, i / cols, i % cols);
        }
        section.Children.Add(grid);
        return section;
    }

    private static string QuickName(string id, string name) => id switch
    {
        "traverse" => "Traverse & Level",
        "folder-manager" => "Folder Manager",
        _ => name,
    };

    // ------------------------------------------------------------------ your tools

    private UIElement ToolsSection(double width)
    {
        var section = new StackPanel();
        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Ui.Glyph("\uF0E2", 20, _t.Highlight));
        var name = Ui.Text("Your tools", 17, _t.Ink, FontWeights.Bold);
        name.CharacterSpacing = -12;
        title.Children.Add(name);
        head.Children.Add(title);
        int updates = _model.CountIn(ToolState.UpdateAvailable);
        var seg = Ui.Segments(_t, [("all", "All"), ("installed", "Installed"), ("updates", updates > 0 ? $"Updates ({updates})" : "Updates")], _filter, id => { _filter = id; Render(); });
        Grid.SetColumn((FrameworkElement)seg, 1);
        head.Children.Add(seg);
        section.Children.Add(head);

        var tools = VisibleTools();
        if (tools.Count == 0)
        {
            string empty = _search.Trim().Length > 0 ? $"No tool matches \"{_search}\"." : _filter == "updates" ? "Everything is up to date." : "Nothing installed yet.";
            var tb = Ui.Text(empty, 13, _t.Muted);
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            tb.Margin = new Thickness(0, 56, 0, 40);
            section.Children.Add(tb);
            return section;
        }
        int cols = width >= 1040 ? 3 : width >= 600 ? 2 : 1;
        var grid = Ui.Columns(cols, 18);
        grid.Margin = new Thickness(0, 16, 0, 0);
        for (int i = 0; i < tools.Count; i++) Ui.Place(grid, ToolCard(tools[i]), i / cols, i % cols);
        section.Children.Add(grid);
        return section;
    }

    /// <summary>A tool's card: a tinted head with its icon, name and state (press it for the details), the version in
    /// large figures, when it came out, then the buttons.</summary>
    private UIElement ToolCard(FeedTool t)
    {
        var s = _model.StateOfTool(t);
        var installed = _model.InstalledOf(t.Id);
        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new Grid { ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(GradientTile(t.Id, 44));
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = Ui.Text(t.Name, 15, _t.Ink, FontWeights.Bold, wrap: true);
        name.MaxLines = 2;
        name.LineHeight = 20;
        names.Children.Add(name);
        names.Children.Add(Ui.Text(t.Platform, 12, _t.Muted));
        Grid.SetColumn(names, 1);
        head.Children.Add(names);
        var tag = Ui.Tag(_t, s.Label(), Dot(s));
        Grid.SetColumn(tag, 2);
        head.Children.Add(tag);
        var headButton = new Button
        {
            Content = head, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(16, 14, 14, 14), CornerRadius = new CornerRadius(15, 15, 0, 0), BorderThickness = new Thickness(0),
            Background = B(WithAlpha(ToolColour(t.Id), _t.Dark ? 0.12 : 0.06)),
        };
        headButton.Resources["ButtonBackgroundPointerOver"] = B(WithAlpha(ToolColour(t.Id), _t.Dark ? 0.18 : 0.10));
        headButton.Resources["ButtonBackgroundPressed"] = B(WithAlpha(ToolColour(t.Id), _t.Dark ? 0.22 : 0.14));
        ToolTipService.SetToolTip(headButton, $"{t.Name}: details");
        headButton.Click += (_, _) => Navigate("tool/" + t.Id);
        g.Children.Add(headButton);

        var body = new StackPanel { Spacing = 6, Padding = new Thickness(16, 14, 16, 14) };
        var version = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        string big = s is ToolState.UpToDate or ToolState.Unknown ? installed?.Version ?? t.Version ?? "—" : t.Version ?? "—";
        version.Children.Add(Ui.Text(big, 20, _t.Ink, FontWeights.Bold, family: Mono));
        string what = s switch
        {
            ToolState.UpdateAvailable => $"new · you have {installed?.Version}",
            ToolState.UpToDate => "installed, the latest",
            ToolState.Unknown => "installed",
            ToolState.Checking => "looking on this PC…",
            _ => "latest",
        };
        var whatText = Ui.Text(what, 12.5, s == ToolState.UpdateAvailable ? (_t.Dark ? _t.Accent : Hex(0x9A6700)) : _t.Muted, s == ToolState.UpdateAvailable ? FontWeights.SemiBold : FontWeights.Normal);
        whatText.VerticalAlignment = VerticalAlignment.Bottom;
        whatText.Margin = new Thickness(0, 0, 0, 3);
        version.Children.Add(whatText);
        body.Children.Add(version);
        if (t.Released is { } rel && DateTimeOffset.TryParse(rel, out var released))
            body.Children.Add(Ui.Text($"Released {Since(released)}", 12, _t.Muted));
        if ((s == ToolState.NeedsAutocad && t.Install.Needs is { } needs) || installed?.Note is not null)
            body.Children.Add(Ui.Text(s == ToolState.NeedsAutocad ? t.Install.Needs! : installed!.Note!, 12, _t.Muted, wrap: true));
        if (WaitText(t, s) is { } wait) body.Children.Add(Ui.Text(wait, 12, _t.Muted, wrap: true));
        if (t.Download is null && !_model.NoFeed)
            foreach (string problem in t.Problems)
            {
                var p = Ui.Text(problem, 12, _t.Muted, wrap: true);
                p.FontStyle = Windows.UI.Text.FontStyle.Italic;
                body.Children.Add(p);
            }
        if (_model.JobTool == t.Id) body.Children.Add(JobBar());
        else if (_model.Results.TryGetValue(t.Id, out var result)) body.Children.Add(ResultBox(result));
        Grid.SetRow(body, 1);
        g.Children.Add(body);

        var buttons = CardButtons(t, s, installed);
        ((FrameworkElement)buttons).Margin = new Thickness(16, 0, 12, 14);
        Grid.SetRow((FrameworkElement)buttons, 2);
        g.Children.Add(buttons);
        var card = Ui.Card(_t, g, padding: new Thickness(0));
        card.VerticalAlignment = VerticalAlignment.Stretch;
        Lift(card);
        return card;
    }

    // ------------------------------------------------------------------ the right column

    private Border RailCard(string glyph, string title, UIElement body, UIElement? action = null)
    {
        var stack = new StackPanel();
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        t.Children.Add(Ui.Glyph(glyph, 20, _t.Highlight));
        t.Children.Add(Ui.Text(title, 15, _t.Ink, FontWeights.Bold));
        head.Children.Add(t);
        if (action is FrameworkElement a) { Grid.SetColumn(a, 1); a.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(a); }
        stack.Children.Add(head);
        stack.Children.Add(body);
        return Ui.Card(_t, stack, padding: new Thickness(20, 18, 20, 16));
    }

    private Button LinkButton(string text, string url)
    {
        var b = Ui.Quiet(_t, text, null, (_, _) => WindowsToolHost.OpenInBrowser(url));
        b.Padding = new Thickness(8, 0, 8, 0);
        b.Height = 26;
        ((TextBlock)((StackPanel)b.Content).Children[^1]).Foreground = B(_t.Highlight);
        ((TextBlock)((StackPanel)b.Content).Children[^1]).FontSize = 12.5;
        return b;
    }

    /// <summary>The newest articles from the SurveyX blog.</summary>
    private UIElement? ArticlesCard()
    {
        if (_articles.Count == 0) return null;
        var list = new StackPanel { Spacing = 4 };
        foreach (var a in _articles)
        {
            var text = new StackPanel { Spacing = 3 };
            var title = Ui.Text(a.Title, 13, _t.Ink, FontWeights.SemiBold, wrap: true);
            title.MaxLines = 2;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(title);
            text.Children.Add(Ui.Text(Since(a.Date), 11.5, _t.Muted));
            list.Children.Add(RowLink(text, a.Url));
        }
        return RailCard("\uE789", "From the SurveyX blog", list, LinkButton("All articles", "https://blog.surveyxdigital.com/"));
    }

    /// <summary>A full-width quiet button that opens a website page.</summary>
    private Button RowLink(UIElement content, string url)
    {
        var b = new Button
        {
            Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 7, 8, 7), Margin = new Thickness(-8, 0, -8, 0), CornerRadius = new CornerRadius(8),
            Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        b.Resources["ButtonBackgroundPointerOver"] = B(WithAlpha(_t.Ink, 0.04));
        b.Resources["ButtonBackgroundPressed"] = B(WithAlpha(_t.Ink, 0.07));
        b.Click += (_, _) => WindowsToolHost.OpenInBrowser(url);
        return b;
    }

    /// <summary>The community: the latest questions about the programs, and Join.</summary>
    private UIElement CommunityCard()
    {
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(Ui.Text(_communityMembers > 0 ? $"{_communityMembers} surveyors ask, answer and share their methods, LISP routines and templates." : "Surveyors ask, answer and share their methods, LISP routines and templates.", 12.5, _t.Muted, wrap: true));
        var space = new Border { Height = 6 };
        body.Children.Add(space);
        foreach (var q in _questions.Take(3))
        {
            var text = new StackPanel { Spacing = 3 };
            var title = Ui.Text(q.Title, 13, _t.Ink, FontWeights.Medium, wrap: true);
            title.MaxLines = 2;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(title);
            text.Children.Add(Ui.Text($"{(q.Solved ? "✓ Solved · " : "")}{q.Answers} {(q.Answers == 1 ? "answer" : "answers")}", 11.5, q.Solved ? (_t.Dark ? Hex(0x34D399) : Hex(0x047857)) : _t.Muted));
            body.Children.Add(RowLink(text, q.Url));
        }
        var join = GoldButton("Join the community", ToolkitTheme.Groups, () => WindowsToolHost.OpenInBrowser(CommunityUrl), true);
        join.Height = 32;
        join.HorizontalAlignment = HorizontalAlignment.Stretch;
        ((StackPanel)join.Content).HorizontalAlignment = HorizontalAlignment.Center;
        join.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(join);
        return RailCard(ToolkitTheme.Groups, "Community", body, LinkButton("Ask a question", CommunityUrl));
    }

    private static readonly string[] Tips =
    [
        "Press Ctrl+K anywhere to jump to a tool, a page or an action.",
        "Set a tool to Automatic in Updates and it updates itself as soon as it is closed.",
        "On RoadPro's page, press a command to copy it, then paste it into AutoCAD.",
        "Turn on Start with Windows in Settings and updates go on from the tray.",
        "Excel to KML, Traverse and Slope open inside the Toolkit, already signed in.",
        "Ctrl+1 is Home; Ctrl+2 to Ctrl+7 open the apps; F1 opens Help.",
    ];

    private UIElement TipCard()
    {
        string tip = Tips[DateTime.Now.DayOfYear % Tips.Length];
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var bulb = Ui.Tile(_t, Hex(0xD97706), "\uE945", 36);
        bulb.VerticalAlignment = VerticalAlignment.Top;
        row.Children.Add(bulb);
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(Ui.Text("Tip", 12, _t.Muted, FontWeights.SemiBold));
        text.Children.Add(Ui.Text(tip, 13, _t.Ink, wrap: true));
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return Ui.Card(_t, row, padding: new Thickness(18, 16, 18, 16));
    }

    // ------------------------------------------------------------------ progress while something installs

    /// <summary>While a tool installs or updates: a small card in the corner, on every page.</summary>
    private FrameworkElement? ProgressCard()
    {
        if (!_model.JobRunning || _model.JobTool is not { } id) return null;
        var tool = _model.Tools.FirstOrDefault(t => t.Id == id);
        var p = _model.JobProgress;
        var g = new Grid { ColumnSpacing = 12, Width = 320 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.Children.Add(GradientTile(id, 36));
        var text = new StackPanel { Spacing = 4 };
        text.Children.Add(Ui.Text(tool?.Name ?? id, 13, _t.Ink, FontWeights.SemiBold));
        text.Children.Add(Ui.Text(p?.Fraction is double f ? $"{p.Step} {Math.Round(f * 100)} %" : (p?.Step ?? "Starting") + "…", 12, _t.Muted));
        text.Children.Add(new ProgressBar
        {
            IsIndeterminate = p?.Fraction is null, Value = (p?.Fraction ?? 0) * 100, Maximum = 100, Height = 4, MinHeight = 4,
            Foreground = B(_t.Action), Background = B(_t.CardSoft), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 2, 0, 0),
        });
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        var card = Ui.Card(_t, g, radius: 14, padding: new Thickness(14));
        card.HorizontalAlignment = HorizontalAlignment.Right;
        card.VerticalAlignment = VerticalAlignment.Bottom;
        card.Margin = new Thickness(0, 0, 24, 24);
        Ui.Raise(card, 24);
        return card;
    }
}

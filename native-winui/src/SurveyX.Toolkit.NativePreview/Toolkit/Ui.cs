using System.Numerics;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using FontWeight = Windows.UI.Text.FontWeight;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The small pieces every screen is built from, in code (no XAML pages), so the whole window can be
/// type-checked and its look changed in one place. Sizes are the Flutter Toolkit's (lib/src/ui/theme.dart,
/// widgets.dart): 36 px pill buttons with 13 px medium text, 16 px panel corners, 11.5 px status pills.</summary>
internal static class Ui
{
    /// <summary>Text in Inter at its weight (or JetBrains Mono when <paramref name="family"/> is <see cref="Mono"/>).</summary>
    public static TextBlock Text(string text, double size, Color colour, FontWeight? weight = null, bool wrap = false, FontFamily? family = null)
    {
        var w = weight ?? FontWeights.Normal;
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = B(colour),
            FontWeight = w,
            FontFamily = family == Mono ? MonoFont(w) : family ?? Font(w),
            TextWrapping = wrap ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            LineHeight = wrap ? Math.Round(size * 1.45) : 0,
        };
    }

    /// <summary>A Material icon (a Segoe Fluent code is drawn as the matching Material icon).</summary>
    public static FontIcon Glyph(string glyph, double size, Color colour) => new()
    { Glyph = MapIcon(glyph), FontSize = size, FontFamily = ToolkitTheme.Icons, Foreground = B(colour) };

    /// <summary>The soft shadow of a raised card (widgets.dart softShadow).</summary>
    public static void Raise(UIElement e, float z = 6)
    {
        e.Shadow = new ThemeShadow();
        e.Translation = new Vector3(0, 0, z);
    }

    /// <summary>A white panel with a thin line, 16 px corners and a soft shadow.</summary>
    public static Border Card(ToolkitTheme t, UIElement child, double radius = 16, Thickness? padding = null, bool raised = true)
    {
        var b = new Border
        {
            Background = B(t.Card),
            BorderBrush = B(t.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(radius),
            Padding = padding ?? new Thickness(20),
            Child = child,
        };
        if (raised) Raise(b);
        return b;
    }

    /// <summary>A tool's icon: drawn in the tool's colour on a very light tint of it (widgets.dart AppIcon).</summary>
    public static Border IconTile(ToolkitTheme t, string id, double size) => Tile(t, ToolColour(id), ToolGlyph(id), size);

    /// <summary>Any icon on a tile in a tool's colour.</summary>
    public static Border Tile(ToolkitTheme t, Color a, string glyph, double size) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size * 0.28),
        Background = B(WithAlpha(a, t.Dark ? 0.18 : 0.09)),
        Child = new FontIcon
        {
            Glyph = MapIcon(glyph),
            FontFamily = ToolkitTheme.Icons,
            FontSize = size * 0.5,
            Foreground = B(t.Dark ? Lerp(a, Microsoft.UI.Colors.White, 0.35) : a),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        },
    };

    /// <summary>A small rounded label with a coloured dot: "Update available", "Up to date" (widgets.dart Tag).
    /// Without a dot colour it is grey.</summary>
    public static Border Tag(ToolkitTheme t, string text, Color? dot)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (dot is { } d) row.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = B(d), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Text(text, 11.5, dot is null ? t.Muted : t.Ink, FontWeights.Medium));
        return new Border
        {
            Background = B(dot is { } c ? WithAlpha(c, 0.13) : t.CardSoft),
            CornerRadius = new CornerRadius(99),
            Padding = new Thickness(10, 4, 10, 4),
            Child = row,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
    }

    /// <summary>The navy pill button for the main action.</summary>
    public static Button Filled(ToolkitTheme t, string text, string? glyph = null, RoutedEventHandler? click = null, bool enabled = true)
    {
        var b = Base(text, glyph, t.OnAction);
        b.Background = B(t.Action);
        b.BorderThickness = new Thickness(0);
        b.IsEnabled = enabled;
        if (click is not null) b.Click += click;
        Resources(b, t.Action, Lerp(t.Action, Microsoft.UI.Colors.White, t.Dark ? 0.08 : 0.10), t.OnAction, t);
        return b;
    }

    /// <summary>A white pill button with a thin line.</summary>
    public static Button Outlined(ToolkitTheme t, string text, string? glyph = null, RoutedEventHandler? click = null, bool enabled = true)
    {
        var b = Base(text, glyph, t.Ink);
        b.Background = B(t.Card);
        b.BorderBrush = B(t.Line);
        b.BorderThickness = new Thickness(1);
        b.IsEnabled = enabled;
        if (click is not null) b.Click += click;
        Resources(b, t.Card, Blend(t.Card, t.Ink, 0.05), t.Ink, t);
        b.Resources["ButtonBorderBrushPointerOver"] = B(t.Line);
        b.Resources["ButtonBorderBrushPressed"] = B(t.Line);
        return b;
    }

    /// <summary>A plain button with no fill (theme.dart TextButton): links and quiet actions.</summary>
    public static Button Quiet(ToolkitTheme t, string text, string? glyph = null, RoutedEventHandler? click = null)
    {
        var b = Base(text, glyph, t.Ink);
        b.Background = B(Microsoft.UI.Colors.Transparent);
        b.BorderThickness = new Thickness(0);
        b.Padding = new Thickness(14, 0, 14, 0);
        b.CornerRadius = new CornerRadius(8);
        if (click is not null) b.Click += click;
        Resources(b, Microsoft.UI.Colors.Transparent, Blend(t.Background, t.Ink, 0.05), t.Ink, t);
        return b;
    }

    /// <summary>A 36 px icon-only button (theme.dart IconButton: 18 px icon, 8 px corners).</summary>
    public static Button IconButton(ToolkitTheme t, string glyph, string tip, RoutedEventHandler click, double size = 18, Color? colour = null)
    {
        var b = new Button
        {
            Content = Glyph(glyph, size, colour ?? t.Ink),
            Width = 36, Height = 36, Padding = new Thickness(0),
            Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(b, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, tip);
        b.Click += click;
        Resources(b, Microsoft.UI.Colors.Transparent, Blend(t.Background, t.Ink, 0.06), colour ?? t.Ink, t);
        return b;
    }

    private static Button Base(string text, string? glyph, Color fore)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (glyph is not null) row.Children.Add(Glyph(glyph, 16, fore));
        row.Children.Add(Text(text, 13, fore, FontWeights.Medium));
        return new Button
        {
            Content = row,
            Foreground = B(fore),
            FontSize = 13,
            // the Flutter Toolkit's compact density: 28 px tall, 20 px either side
            Height = 28,
            MinWidth = 32,
            Padding = new Thickness(20, 0, 20, 0),
            CornerRadius = new CornerRadius(14),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>Keeps a button's colours when pointed at, pressed or turned off (WinUI would otherwise use its own).</summary>
    private static void Resources(Button b, Color normal, Color hover, Color fore, ToolkitTheme t)
    {
        b.Resources["ButtonBackground"] = B(normal);
        b.Resources["ButtonBackgroundPointerOver"] = B(hover);
        b.Resources["ButtonBackgroundPressed"] = B(hover);
        b.Resources["ButtonForegroundPointerOver"] = B(fore);
        b.Resources["ButtonForegroundPressed"] = B(fore);
        b.Resources["ButtonBackgroundDisabled"] = B(normal.A == 0 ? normal : Blend(t.Card, t.Ink, 0.08));
        b.Resources["ButtonForegroundDisabled"] = B(WithAlpha(t.Ink, 0.38));
        b.Resources["ButtonBorderBrushDisabled"] = B(t.Line);
    }

    /// <summary>The 48 px bar at the top of a page (widgets.dart PageHeader): an icon, the title, and icon buttons on the right.</summary>
    public static Grid PageHeader(ToolkitTheme t, string title, string? glyph = null, IEnumerable<UIElement>? actions = null, TextBlock? subtitle = null)
    {
        var g = new Grid { Height = 48, Padding = new Thickness(16, 0, 8, 0), Background = B(t.Card), BorderBrush = B(t.Line), BorderThickness = new Thickness(0, 0, 0, 1), ColumnSpacing = 10 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (glyph is not null)
        {
            var icon = Glyph(glyph, 18, t.Ink);
            icon.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(icon);
        }
        var names = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text(title, 14, t.Ink, FontWeights.SemiBold));
        if (subtitle is not null) { subtitle.VerticalAlignment = VerticalAlignment.Center; names.Children.Add(subtitle); }
        Grid.SetColumn(names, 1);
        g.Children.Add(names);
        if (actions is not null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var a in actions) row.Children.Add(a);
            Grid.SetColumn(row, 2);
            g.Children.Add(row);
        }
        return g;
    }

    /// <summary>A card with a title and its content (widgets.dart SectionCard).</summary>
    public static Border Section(ToolkitTheme t, string title, UIElement child, UIElement? trailing = null)
    {
        var body = new StackPanel();
        var head = new Grid { Margin = new Thickness(0, 0, 0, 10), ColumnSpacing = 12 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Text(title, 14, t.Ink, FontWeights.SemiBold));
        if (trailing is FrameworkElement f) { Grid.SetColumn(f, 1); head.Children.Add(f); }
        body.Children.Add(head);
        body.Children.Add(child);
        return Card(t, body, padding: new Thickness(16, 14, 16, 16));
    }

    /// <summary>A titled group of rows with thin lines between them (widgets.dart Panel), as on Settings.</summary>
    public static StackPanel Panel(ToolkitTheme t, string title, IEnumerable<UIElement> rows, string? description = null, UIElement? trailing = null)
    {
        var outer = new StackPanel();
        var head = new Grid { Margin = new Thickness(2, 0, 2, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(Text(title, 13, t.Ink, FontWeights.SemiBold));
        if (trailing is FrameworkElement f) { Grid.SetColumn(f, 1); head.Children.Add(f); }
        outer.Children.Add(head);
        var inner = new StackPanel();
        if (description is not null)
        {
            var d = Text(description, 12.5, t.Muted, wrap: true);
            d.Margin = new Thickness(14, 12, 14, 4);
            inner.Children.Add(d);
        }
        bool first = true;
        foreach (var r in rows)
        {
            if (!first) inner.Children.Add(new Border { Height = 1, Background = B(t.Line) });
            first = false;
            inner.Children.Add(r);
        }
        outer.Children.Add(Card(t, inner, radius: 16, padding: new Thickness(0), raised: false));
        return outer;
    }

    /// <summary>One row of a Panel: a title (and a line under it) on the left, a control on the right.</summary>
    public static Grid Row(ToolkitTheme t, string title, UIElement trailing, string? detail = null)
    {
        var g = new Grid { Padding = new Thickness(14, 10, 14, 10), ColumnSpacing = 12 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text(title, 13, t.Ink, FontWeights.Medium, wrap: true));
        if (detail is not null) names.Children.Add(Text(detail, 12, t.Muted, wrap: true));
        g.Children.Add(names);
        if (trailing is FrameworkElement f) { f.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(f, 1); g.Children.Add(f); }
        return g;
    }

    /// <summary>A line of guidance or a warning on a soft tint (widgets.dart Notice).</summary>
    public static Border Notice(ToolkitTheme t, string text, bool warn = false)
    {
        var colour = warn ? Hex(0xD97706) : t.Highlight;
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = Glyph(warn ? "\uE7BA" : "\uE946", 16, colour);
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 1, 0, 0);
        row.Children.Add(icon);
        var tb = Text(text, 12.5, t.Ink, wrap: true);
        Grid.SetColumn(tb, 1);
        row.Children.Add(tb);
        return new Border
        {
            Background = B(WithAlpha(colour, t.Dark ? 0.14 : 0.07)), BorderBrush = B(WithAlpha(colour, 0.35)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Child = row,
        };
    }

    /// <summary>A grid of equal columns.</summary>
    public static Grid Columns(int count, double gap)
    {
        var g = new Grid { ColumnSpacing = gap, RowSpacing = gap };
        for (int i = 0; i < count; i++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        return g;
    }

    public static void Place(Grid g, UIElement e, int row, int column, int columnSpan = 1)
    {
        while (g.RowDefinitions.Count <= row) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow((FrameworkElement)e, row);
        Grid.SetColumn((FrameworkElement)e, column);
        if (columnSpan > 1) Grid.SetColumnSpan((FrameworkElement)e, columnSpan);
        g.Children.Add(e);
    }

    /// <summary>The Flutter SegmentedButton: one pill with thin lines between its parts; the chosen part is navy.</summary>
    public static UIElement Segments(ToolkitTheme t, IReadOnlyList<(string Id, string Label)> parts, string chosen, Action<string> pick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        // the parts are the same width, the widest label's, as Flutter draws them
        double each = parts.Max(p => p.Label.Length) * 7.0 + 40;
        for (int i = 0; i < parts.Count; i++)
        {
            var (id, label) = parts[i];
            bool on = id == chosen, first = i == 0, last = i == parts.Count - 1;
            var b = new Button
            {
                Content = Text(label, 12.5, on ? t.OnAction : t.Ink, FontWeights.Medium),
                Background = B(on ? t.Action : t.Card),
                BorderBrush = B(on ? t.Action : t.Line),
                BorderThickness = new Thickness(first ? 1 : 0, 1, 1, 1),
                Padding = new Thickness(12, 0, 12, 0),
                Height = 32, Width = each,
                CornerRadius = first ? new CornerRadius(16, 0, 0, 16) : last ? new CornerRadius(0, 16, 16, 0) : new CornerRadius(0),
            };
            Resources(b, on ? t.Action : t.Card, on ? t.Action : Blend(t.Card, t.Ink, 0.05), on ? t.OnAction : t.Ink, t);
            b.Resources["ButtonBorderBrushPointerOver"] = B(on ? t.Action : t.Line);
            b.Resources["ButtonBorderBrushPressed"] = B(on ? t.Action : t.Line);
            b.Click += (_, _) => pick(id);
            row.Children.Add(b);
        }
        return row;
    }
}

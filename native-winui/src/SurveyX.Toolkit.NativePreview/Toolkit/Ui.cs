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
            MinHeight = 36,
            MinWidth = 32,
            Padding = new Thickness(20, 0, 20, 0),
            CornerRadius = new CornerRadius(18),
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
                Padding = new Thickness(20, 0, 20, 0),
                MinHeight = 36, MinWidth = 36,
                CornerRadius = first ? new CornerRadius(18, 0, 0, 18) : last ? new CornerRadius(0, 18, 18, 0) : new CornerRadius(0),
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

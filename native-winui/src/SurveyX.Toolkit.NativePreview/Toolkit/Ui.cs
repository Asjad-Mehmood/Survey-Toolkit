using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using FontWeight = Windows.UI.Text.FontWeight;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The small pieces every screen is built from, in code (no XAML pages), so the whole window can be
/// type-checked and its look changed in one place.</summary>
internal static class Ui
{
    public static TextBlock Text(string text, double size, Color colour, FontWeight? weight = null, bool wrap = false, FontFamily? family = null) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = B(colour),
        FontWeight = weight ?? FontWeights.Normal,
        FontFamily = family ?? ToolkitTheme.Text,
        TextWrapping = wrap ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
    };

    public static FontIcon Glyph(string glyph, double size, Color colour) => new()
    { Glyph = glyph, FontSize = size, FontFamily = ToolkitTheme.Icons, Foreground = B(colour) };

    /// <summary>A white panel with a thin line and soft corners.</summary>
    public static Border Card(ToolkitTheme t, UIElement child, double radius = 16, Thickness? padding = null) => new()
    {
        Background = B(t.Card),
        BorderBrush = B(t.Line),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(radius),
        Padding = padding ?? new Thickness(20),
        Child = child,
    };

    /// <summary>A tool's icon on a soft tile of its colour.</summary>
    public static Border IconTile(ToolkitTheme t, string id, double size)
    {
        Color a = ToolColour(id);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size * 0.28),
            Background = B(WithAlpha(a, t.Dark ? 0.18 : 0.09)),
            Child = new FontIcon
            {
                Glyph = ToolGlyph(id),
                FontFamily = ToolkitTheme.Icons,
                FontSize = size * 0.46,
                Foreground = B(t.Dark ? Lerp(a, Microsoft.UI.Colors.White, 0.35) : a),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    /// <summary>A small rounded label: "Update available", "Up to date".</summary>
    public static Border Pill(string text, Color fore, Color back, bool dot = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (dot) row.Children.Add(new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = B(fore), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Text(text, 12, fore, FontWeights.Medium));
        return new Border { Background = B(back), CornerRadius = new CornerRadius(999), Padding = new Thickness(10, 3, 10, 4), Child = row, VerticalAlignment = VerticalAlignment.Top };
    }

    /// <summary>The navy button for the main action.</summary>
    public static Button Filled(ToolkitTheme t, string text, string? glyph = null, RoutedEventHandler? click = null, bool enabled = true)
    {
        var b = Base(text, glyph, t.OnAction);
        b.Background = B(t.Action);
        b.BorderThickness = new Thickness(0);
        b.IsEnabled = enabled;
        if (click is not null) b.Click += click;
        Resources(b, t.Action, Lerp(t.Action, Microsoft.UI.Colors.White, t.Dark ? 0 : 0.12), t.OnAction);
        return b;
    }

    /// <summary>A white button with a thin line.</summary>
    public static Button Outlined(ToolkitTheme t, string text, string? glyph = null, RoutedEventHandler? click = null, bool enabled = true)
    {
        var b = Base(text, glyph, t.Ink);
        b.Background = B(t.Card);
        b.BorderBrush = B(t.Line);
        b.BorderThickness = new Thickness(1);
        b.IsEnabled = enabled;
        if (click is not null) b.Click += click;
        Resources(b, t.Card, t.CardSoft, t.Ink);
        return b;
    }

    /// <summary>A round icon-only button in the top bar.</summary>
    public static Button IconButton(ToolkitTheme t, string glyph, string tip, RoutedEventHandler click)
    {
        var b = new Button
        {
            Content = Glyph(glyph, 16, t.Ink),
            Width = 36, Height = 36, Padding = new Thickness(0),
            Background = B(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(18),
        };
        ToolTipService.SetToolTip(b, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, tip);
        b.Click += click;
        Resources(b, Microsoft.UI.Colors.Transparent, t.CardSoft, t.Ink);
        return b;
    }

    private static Button Base(string text, string? glyph, Color fore)
    {
        object content = text;
        if (glyph is not null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(Glyph(glyph, 13, fore));
            row.Children.Add(Text(text, 13, fore, FontWeights.SemiBold));
            content = row;
        }
        return new Button
        {
            Content = content,
            Foreground = B(fore),
            FontWeight = FontWeights.SemiBold,
            FontSize = 13,
            MinHeight = 34,
            Padding = new Thickness(16, 6, 16, 7),
            CornerRadius = new CornerRadius(999),
        };
    }

    /// <summary>Keeps a button's colours when pointed at or pressed (WinUI would otherwise use its own).</summary>
    private static void Resources(Button b, Color normal, Color hover, Color fore)
    {
        b.Resources["ButtonBackgroundPointerOver"] = B(hover);
        b.Resources["ButtonBackgroundPressed"] = B(hover);
        b.Resources["ButtonForegroundPointerOver"] = B(fore);
        b.Resources["ButtonForegroundPressed"] = B(fore);
        b.Resources["ButtonBackground"] = B(normal);
    }

    /// <summary>A grid of equal columns that become fewer on a narrow window.</summary>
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
}

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The Survey Toolkit's look, from the Flutter Toolkit (lib/src/ui/theme.dart): a calm desktop
/// program like Windows 11. Grey page, white panels, thin lines; the logo's navy for actions and its
/// gold only for updates.</summary>
internal sealed class ToolkitTheme
{
    public bool Dark { get; }
    public Color Background, Card, CardSoft, Line, Ink, Muted, Accent, OnAccent, Rise, Fall, Action, OnAction, Highlight, Selected;

    public ToolkitTheme(bool dark)
    {
        Dark = dark;
        if (!dark)
        {
            Background = Hex(0xF3F5FC); Card = Hex(0xFFFFFF); CardSoft = Hex(0xEEF2FB); Line = Hex(0xE5E9F3);
            Ink = Hex(0x0F1B33); Muted = Hex(0x5F6B85); Accent = Hex(0xD9A62E); OnAccent = Hex(0x1B1405);
            Rise = Hex(0x1E7B47); Fall = Hex(0xB3402A); Action = Hex(0x1D3F8F); OnAction = Colors.White;
            Highlight = Hex(0x2563EB); Selected = Hex(0xE4ECFD);
        }
        else
        {
            Background = Hex(0x111522); Card = Hex(0x1A1F2E); CardSoft = Hex(0x222839); Line = Hex(0x2C3346);
            Ink = Hex(0xE7E9ED); Muted = Hex(0x9AA0AB); Accent = Hex(0xE9B949); OnAccent = Hex(0x1B1405);
            Rise = Hex(0x5BC48B); Fall = Hex(0xEE8670); Action = Hex(0x8DB4F5); OnAction = Hex(0x0A1A36);
            Highlight = Hex(0x7AA7FF); Selected = Hex(0x23304D);
        }
    }

    public static Color Hex(uint rgb, byte a = 255) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    public static SolidColorBrush B(Color c) => new(c);
    public static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B);

    public static Color Lerp(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Each tool's colour (lib/src/ui/widgets.dart toolColours).</summary>
    public static Color ToolColour(string id) => id switch
    {
        "excel-to-kml" => Hex(0x16A34A),
        "roadpro" => Hex(0xEA580C),
        "traverse" => Hex(0x4F46E5),
        "folder-manager" => Hex(0xD97706),
        "slope" => Hex(0x0891B2),
        "auto-draft" => Hex(0x7C3AED),
        "toolkit" => Hex(0x2563EB),
        _ => Hex(0x475569),
    };

    /// <summary>Segoe Fluent Icons glyphs for each tool and for the shell.</summary>
    public static string ToolGlyph(string id) => id switch
    {
        "excel-to-kml" => "\uE774", // globe
        "traverse" => "\uE707",     // map pin
        "slope" => "\uE8EF",        // calculator
        "auto-draft" => "\uE70F",   // pencil
        "folder-manager" => "\uE8B7", // folder
        "roadpro" => "\uE804",      // car
        _ => "\uE71D",
    };

    public static readonly FontFamily Text = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public ElementTheme ElementTheme => Dark ? ElementTheme.Dark : ElementTheme.Light;
}

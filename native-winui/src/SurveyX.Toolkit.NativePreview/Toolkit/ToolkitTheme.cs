using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using FontWeight = Windows.UI.Text.FontWeight;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The Survey Toolkit's look, taken from the Flutter Toolkit (lib/src/ui/theme.dart): a calm desktop
/// program like Windows 11. Grey page, white panels, thin lines, 13 px Inter text, 36 px controls; the logo's
/// navy for actions and its gold only for updates. Inter, JetBrains Mono and the Material icons ship inside the
/// program (Assets/Fonts), so it looks the same as the Flutter Toolkit and the same offline.</summary>
internal sealed class ToolkitTheme
{
    public bool Dark { get; }
    public Color Background, Card, CardSoft, Line, Ink, Muted, Accent, OnAccent, Rise, Fall, Action, OnAction, Highlight, Selected;
    /// <summary>The banner on Home: its gradient, its edge and the title.</summary>
    public Color HeroStart, HeroEnd, HeroLine, HeroTitle;

    public ToolkitTheme(bool dark)
    {
        Dark = dark;
        if (!dark)
        {
            Background = Hex(0xF3F5FC); Card = Hex(0xFFFFFF); CardSoft = Hex(0xEEF2FB); Line = Hex(0xE5E9F3);
            Ink = Hex(0x0F1B33); Muted = Hex(0x5F6B85); Accent = Hex(0xD9A62E); OnAccent = Hex(0x1B1405);
            Rise = Hex(0x1E7B47); Fall = Hex(0xB3402A); Action = Hex(0x1D3F8F); OnAction = Colors.White;
            Highlight = Hex(0x2563EB);
            HeroStart = Hex(0xF7FAFF); HeroEnd = Hex(0xE6EEFC); HeroLine = Hex(0xDCE5F7); HeroTitle = Hex(0x0B1A3A);
        }
        else
        {
            Background = Hex(0x111522); Card = Hex(0x1A1F2E); CardSoft = Hex(0x222839); Line = Hex(0x2C3346);
            Ink = Hex(0xE7E9ED); Muted = Hex(0x9AA0AB); Accent = Hex(0xE9B949); OnAccent = Hex(0x1B1405);
            Rise = Hex(0x5BC48B); Fall = Hex(0xEE8670); Action = Hex(0x8DB4F5); OnAction = Hex(0x0A1A36);
            Highlight = Hex(0x7AA7FF);
            HeroStart = Hex(0x172036); HeroEnd = Hex(0x1B2A4D); HeroLine = Hex(0x26314A); HeroTitle = Colors.White;
        }
        // the selected page in the sidebar: the highlight at 10 %
        Selected = Blend(Card, Highlight, 0.10);
    }

    public static Color Hex(uint rgb, byte a = 255) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    public static SolidColorBrush B(Color c) => new(c);
    public static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B);

    public static Color Lerp(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>A colour laid over another at some strength, as an opaque colour.</summary>
    public static Color Blend(Color under, Color over, double strength) => Lerp(under, over, strength);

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

    /// <summary>The lighter shade of each tool's colour (toolColours' second value), for the gradient icons.</summary>
    public static Color ToolLight(string id) => id switch
    {
        "excel-to-kml" => Hex(0x4ADE80),
        "roadpro" => Hex(0xFB923C),
        "traverse" => Hex(0x818CF8),
        "folder-manager" => Hex(0xFBBF24),
        "slope" => Hex(0x22D3EE),
        "auto-draft" => Hex(0xA78BFA),
        "toolkit" => Hex(0x60A5FA),
        _ => Hex(0x94A3B8),
    };

    /// <summary>Home's banner: the logo's navy, deeper in dark mode, and its gold.</summary>
    public Color BannerStart => Dark ? Hex(0x0E1730) : Hex(0x0B1A3A);
    public Color BannerEnd => Dark ? Hex(0x16305E) : Hex(0x1D3F8F);
    public static readonly Color Gold = Hex(0xFFD100);

    // ------------------------------------------------------------------ fonts

    private static FontFamily File(string file, string family) => new($"ms-appx:///Assets/Fonts/{file}#{family}");
    private static readonly FontFamily Inter400 = File("Inter_400Regular.ttf", "Inter"), Inter500 = File("Inter_500Medium.ttf", "Inter"),
        Inter600 = File("Inter_600SemiBold.ttf", "Inter"), Inter700 = File("Inter_700Bold.ttf", "Inter");
    private static readonly FontFamily Mono500 = File("JetBrainsMono_500Medium.ttf", "JetBrains Mono"), Mono700 = File("JetBrainsMono_700Bold.ttf", "JetBrains Mono");

    /// <summary>Inter at a weight: each weight is its own file, as in the Flutter Toolkit.</summary>
    public static FontFamily Font(FontWeight w) => w.Weight >= 700 ? Inter700 : w.Weight >= 600 ? Inter600 : w.Weight >= 500 ? Inter500 : Inter400;
    public static FontFamily MonoFont(FontWeight w) => w.Weight >= 700 ? Mono700 : Mono500;
    public static readonly FontFamily Text = Inter400;
    /// <summary>Marks text for JetBrains Mono (versions, codes, shortcuts).</summary>
    public static readonly FontFamily Mono = Mono500;
    /// <summary>Large titles: Inter bold.</summary>
    public static readonly FontFamily Display = Inter700;
    public static readonly FontFamily Icons = File("MaterialIcons-Regular.otf", "Material Icons");

    // ------------------------------------------------------------------ icons

    private static string Cp(int code) => char.ConvertFromUtf32(code);

    /// <summary>Each tool's Material icon (lib/src/workspace/apps.dart).</summary>
    public static string ToolGlyph(string id) => id switch
    {
        "excel-to-kml" => Cp(0xf00c6),   // public_rounded
        "traverse" => Cp(0xf037),        // explore_outlined
        "slope" => Cp(0xf0254),          // trending_up_rounded
        "auto-draft" => Cp(0xf56e),      // architecture_rounded
        "folder-manager" => Cp(0xf05ff), // folder_copy_outlined
        "roadpro" => Cp(0xf55e),         // alt_route_rounded
        "toolkit" => Cp(0xf0372),        // rocket_launch_rounded
        _ => Cp(0xf56d),                 // apps_rounded
    };

    /// <summary>The screens name icons by their Segoe Fluent code (easy to read in the code); each is drawn with the
    /// Material icon the Flutter Toolkit uses for the same thing.</summary>
    private static readonly Dictionary<string, int> Material = new(StringComparer.Ordinal)
    {
        ["\uE896"] = 0xf6df,  // download → download_rounded
        ["\uE8A7"] = 0xf0034, // open in new window → open_in_new_rounded
        ["\uE774"] = 0xf83f,  // globe → language_rounded
        ["\uE73E"] = 0xf636,  // check → check_rounded
        ["\uE72C"] = 0xf0207, // refresh → sync_rounded
        ["\uE708"] = 0xef9f,  // moon → dark_mode_outlined
        ["\uE706"] = 0xf162,  // sun → light_mode_outlined
        ["\uE945"] = 0xf5ca,  // lightning → bolt_rounded
        ["\uE897"] = 0xf7e4,  // help → help_outline_rounded
        ["\uE838"] = 0xf090,  // folder open → folder_open_outlined
        ["\uE7BA"] = 0xf02a0, // warning → warning_amber_rounded
        ["\uE789"] = 0xee93,  // notes → article_outlined
        ["\uE783"] = 0xf712,  // error → error_outline_rounded
        ["\uE74A"] = 0xf57e,  // up → arrow_upward_rounded
        ["\uE736"] = 0xf1c2,  // book → menu_book_outlined
        ["\uE71D"] = 0xf56d,  // all apps → apps_rounded
        ["\uE71B"] = 0xf85a,  // link → link_rounded
        ["\uF3B1"] = 0xf88b,  // sign out → logout_rounded
        ["\uF0E2"] = 0xf7c4,  // grid → grid_view_rounded
        ["\uEA8F"] = 0xf0027, // bell → notifications_none_rounded
        ["\uE946"] = 0xf815,  // info → info_outline_rounded
        ["\uE8FB"] = 0xf636,  // accept → check_rounded
        ["\uE8DA"] = 0xf090,  // open file → folder_open_outlined
        ["\uE8B7"] = 0xf05ff, // folder → folder_copy_outlined
        ["\uE80F"] = 0xf107,  // home → home_outlined
        ["\uE804"] = 0xf55e,  // RoadPro → alt_route_rounded
        ["\uE7F4"] = 0xefb2,  // monitor → desktop_windows_outlined
        ["\uE7C3"] = 0xefae,  // page → description_outlined
        ["\uE77B"] = 0xf006c, // person → person_outline_rounded
        ["\uE765"] = 0xf144,  // keyboard → keyboard_outlined
        ["\uE74D"] = 0xf696,  // delete → delete_outline_rounded
        ["\uE738"] = 0xf00f1, // remove → remove_rounded
        ["\uE72B"] = 0xf572,  // back → arrow_back_rounded
        ["\uE721"] = 0xf013d, // search → search_rounded
        ["\uE716"] = 0xf0d9,  // people → group_outlined
        ["\uE715"] = 0xf89b,  // mail → mail_outline_rounded
        ["\uE713"] = 0xf36e,  // settings → settings_outlined
        ["\uE712"] = 0xf8d9,  // more → more_horiz_rounded
        ["\uE70F"] = 0xf56e,  // edit → architecture_rounded
        ["\uE707"] = 0xf037,  // map pin → explore_outlined
        ["\uE8EF"] = 0xf0254, // calculator → trending_up_rounded
        ["\uE8C8"] = 0xf66c,  // copy → content_copy_rounded
        ["\uE711"] = 0xf647,  // close → close_rounded
        ["\uE76B"] = 0xf63a,  // chevron left → chevron_left_rounded
        ["\uE76C"] = 0xf63b,  // chevron right → chevron_right_rounded
        ["\uE7FC"] = 0xf0263, // up/down → unfold_more_rounded
    };

    /// <summary>The Material icon for a Segoe Fluent code; a Material code passes through unchanged.</summary>
    public static string MapIcon(string glyph) => Material.TryGetValue(glyph, out int code) ? Cp(code) : glyph;

    /// <summary>Icons that have no Segoe twin.</summary>
    public static readonly string SystemUpdate = Cp(0xf020b), Rocket = Cp(0xf0372), VerifiedUser = Cp(0xf47d), UnfoldMore = Cp(0xf0263),
        BugReport = Cp(0xef04), OpenInBrowserIcon = Cp(0xf0031), Gavel = Cp(0xf0c0), NewReleases = Cp(0xf20e), Groups = Cp(0xf0db);

    public ElementTheme ElementTheme => Dark ? ElementTheme.Dark : ElementTheme.Light;
}

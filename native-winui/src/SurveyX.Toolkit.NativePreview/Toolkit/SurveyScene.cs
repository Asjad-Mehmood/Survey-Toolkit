using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using static SurveyX.Toolkit.NativePreview.Toolkit.ToolkitTheme;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>The picture on the right of Home's banner, as in the Flutter Toolkit (lib/src/screens/home_hero.dart):
/// contour lines, layered hills with pines and a total station on its tripod. Drawn with shapes, so it is
/// sharp at any size and needs no image file. Redrawn when its box changes size.</summary>
internal sealed class SurveyScene : Canvas
{
    private readonly bool _dark;
    private readonly Color _fadeTo;
    /// <summary>Where the scene begins, as a share of the banner's width (it fades in from there).</summary>
    private const double Start = 0.44;

    /// <param name="fadeTo">The banner's colour where the scene begins, for the fade.</param>
    public SurveyScene(bool dark, Color fadeTo)
    {
        _dark = dark;
        _fadeTo = fadeTo;
        IsHitTestVisible = false;
        SizeChanged += (_, e) => Draw(e.NewSize.Width, e.NewSize.Height);
    }

    private double _x0;

    private void Draw(double full, double h)
    {
        Children.Clear();
        if (full < 40 || h < 40) return;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, full, h) };
        _x0 = full * Start;
        double w = full * (1 - Start);
        // contour lines, like a survey plan, faint across the scene
        var contour = WithAlpha(_dark ? Microsoft.UI.Colors.White : Hex(0x3B5BA8), _dark ? 0.07 : 0.09);
        for (int i = 0; i < 9; i++)
        {
            double y0 = h * (0.1 + i * 0.1);
            var line = new Polyline { Stroke = B(contour), StrokeThickness = 1 };
            for (double x = 0; x <= w + 20; x += 20)
            {
                double t = x / w * Math.PI * 2;
                line.Points.Add(P(x, y0 + Math.Sin(t * 1.3 + i * 0.7) * 10 + Math.Cos(t * 0.6 + i) * 6));
            }
            Children.Add(line);
        }
        // the hills, three layers, palest at the back
        Color[] hills = _dark ? [Hex(0x243150), Hex(0x2A3A60), Hex(0x314575)] : [Hex(0xD3DFF6), Hex(0xB9CBEE), Hex(0x9CB3E3)];
        Hill(w, h, 0.6, h * 0.26, 0.4, hills[0]);
        Hill(w, h, 0.78, h * 0.17, 1.6, hills[1]);
        Hill(w, h, 0.93, h * 0.08, 2.4, hills[2]);
        // pines on the near hill
        var pine = _dark ? Hex(0x3D5590) : Hex(0x7C97D2);
        foreach (var (fx, s) in new[] { (0.8, 1.0), (0.86, 0.8), (0.91, 1.15), (0.96, 0.75), (0.26, 0.7), (0.32, 0.9) })
        {
            double x = w * fx, ground = h * 0.9, ph = h * 0.2 * s;
            for (int k = 0; k < 3; k++)
            {
                double top = ground - ph + k * ph * 0.24, half = ph * (0.16 + k * 0.07);
                Children.Add(Polygon(pine, P(x, top), P(x - half, top + ph * 0.34), P(x + half, top + ph * 0.34)));
            }
            Children.Add(Rect(pine, _x0 + x - 1.2, ground - ph * 0.05, 2.4, ph * 0.08, 0));
        }
        TotalStation(w, h);
        // fades in from the left, so the scene has no edge and never sits behind the words
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        fade.GradientStops.Add(new GradientStop { Color = _fadeTo, Offset = 0 });
        fade.GradientStops.Add(new GradientStop { Color = _fadeTo, Offset = 0.04 / 0.24 });
        fade.GradientStops.Add(new GradientStop { Color = WithAlpha(_fadeTo, 0), Offset = 1 });
        var veil = new Rectangle { Width = full * 0.24 + 1, Height = h, Fill = fade };
        SetLeft(veil, _x0 - 1);
        Children.Add(veil);
    }

    private Point P(double x, double y) => new(_x0 + x, y);

    private void Hill(double w, double h, double baseline, double amp, double phase, Color colour)
    {
        var p = new Polygon { Fill = B(colour) };
        p.Points.Add(P(0, h));
        for (double x = 0; x <= w; x += 8)
        {
            double t = x / w;
            double y = h * baseline - Math.Sin(t * Math.PI * 1.4 + phase) * amp - Math.Sin(t * Math.PI * 3.1 + phase) * amp * 0.25;
            // rises gently out of the banner's foot on the left, no hard edge
            double e = Math.Clamp(t / 0.3, 0, 1), rise = e * e * (3 - 2 * e);
            p.Points.Add(P(x, h - (h - y) * rise));
        }
        p.Points.Add(P(w, h));
        Children.Add(p);
    }

    /// <summary>The total station on its tripod (home_hero.dart, the same sizes).</summary>
    private void TotalStation(double w, double h)
    {
        double cx = _x0 + w * 0.6, head = h * 0.4, ground = h * 1.02, u = h / 170;
        Color leg = Hex(0xE0A526), legDark = Hex(0xB57F12), dark = Hex(0x39445C);
        var top = new Point(cx, head + 20 * u);
        Children.Add(Line(leg, top, new Point(cx - 52 * u, ground), 6 * u));
        Children.Add(Line(legDark, top, new Point(cx + 52 * u, ground), 6 * u));
        Children.Add(Line(leg, top, new Point(cx + 8 * u, ground), 6 * u));
        // the leg clamps
        foreach (double dx in new[] { -52.0, 52.0, 8.0 })
        {
            double px = top.X + (cx + dx * u - top.X) * 0.55, py = top.Y + (ground - top.Y) * 0.55;
            Children.Add(Rect(dark, px - 5 * u, py - 3 * u, 10 * u, 6 * u, 2 * u));
        }
        // the tripod head and the base of the instrument
        Children.Add(Rect(dark, cx - 23 * u, head + 16 * u, 46 * u, 8 * u, 3 * u));
        Children.Add(Rect(Hex(0x4A5672), cx - 18 * u, head + 8 * u, 36 * u, 8 * u, 3 * u));
        // the body, with a soft shine on its left
        double bl = cx - 22 * u, bt = head - 22 * u - 28 * u, bw = 44 * u, bh = 56 * u;
        var shine = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        shine.GradientStops.Add(new GradientStop { Color = Hex(0xFFD36A), Offset = 0 });
        shine.GradientStops.Add(new GradientStop { Color = Hex(0xE9AE2C), Offset = 1 });
        var body = new Rectangle { Width = bw, Height = bh, RadiusX = 8 * u, RadiusY = 8 * u, Fill = shine };
        SetLeft(body, bl); SetTop(body, bt);
        Children.Add(body);
        // the handle over the top
        var handle = new Rectangle
        {
            Width = bw - 12 * u, Height = 18 * u, RadiusX = 6 * u, RadiusY = 6 * u,
            Stroke = B(dark), StrokeThickness = 4 * u,
        };
        SetLeft(handle, bl + 6 * u); SetTop(handle, bt - 14 * u);
        Children.Add(handle);
        // the keypad screen
        Children.Add(Rect(Hex(0x8FB4E8), bl + 7 * u, bt + bh - 20 * u, bw - 14 * u, 12 * u, 2 * u));
        // the telescope lens
        double lx = cx, ly = bt + 20 * u;
        Children.Add(Circle(dark, lx, ly, 13 * u));
        Children.Add(Circle(Hex(0x1B2540), lx, ly, 9 * u));
        Children.Add(Circle(Hex(0x4F7CD6), lx, ly, 5 * u));
        Children.Add(Circle(WithAlpha(Microsoft.UI.Colors.White, 0.85), lx - 3 * u, ly - 3 * u, 2 * u));
    }

    private static Ellipse Circle(Color c, double x, double y, double r)
    {
        var e = new Ellipse { Width = r * 2, Height = r * 2, Fill = B(c) };
        SetLeft(e, x - r); SetTop(e, y - r);
        return e;
    }

    private static Line Line(Color c, Point a, Point b, double width) => new()
    {
        X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = B(c), StrokeThickness = width,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
    };

    private static Polygon Polygon(Color c, params Point[] points)
    {
        var p = new Polygon { Fill = B(c) };
        foreach (var pt in points) p.Points.Add(pt);
        return p;
    }

    private static Rectangle Rect(Color c, double x, double y, double w, double h, double r)
    {
        var rect = new Rectangle { Width = Math.Max(0, w), Height = Math.Max(0, h), Fill = B(c), RadiusX = r, RadiusY = r };
        SetLeft(rect, x);
        SetTop(rect, y);
        return rect;
    }
}

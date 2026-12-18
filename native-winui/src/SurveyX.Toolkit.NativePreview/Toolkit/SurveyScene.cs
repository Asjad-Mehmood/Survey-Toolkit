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

    public SurveyScene(bool dark)
    {
        _dark = dark;
        IsHitTestVisible = false;
        SizeChanged += (_, e) => Draw(e.NewSize.Width, e.NewSize.Height);
    }

    private void Draw(double w, double h)
    {
        Children.Clear();
        if (w < 40 || h < 40) return;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, h) };
        // contour lines, faint, like a survey plan
        var contour = WithAlpha(_dark ? Microsoft.UI.Colors.White : Hex(0x3B5BA8), _dark ? 0.07 : 0.10);
        for (int i = 0; i < 9; i++)
        {
            double y0 = h * (0.1 + i * 0.1);
            var line = new Polyline { Stroke = B(contour), StrokeThickness = 1 };
            for (double x = 0; x <= w + 20; x += 20)
            {
                double t = x / w * Math.PI * 2;
                line.Points.Add(new Point(x, y0 + Math.Sin(t * 1.3 + i * 0.7) * 10 + Math.Cos(t * 0.6 + i) * 6));
            }
            Children.Add(line);
        }
        // the hills, palest at the back, rising gently out of the left
        Color[] hills = _dark ? [Hex(0x243150), Hex(0x2A3A60), Hex(0x314575)] : [Hex(0xD3DFF6), Hex(0xB9CBEE), Hex(0x9CB3E3)];
        Hill(w, h, 0.6, h * 0.26, 0.4, hills[0]);
        Hill(w, h, 0.78, h * 0.17, 1.6, hills[1]);
        Hill(w, h, 0.93, h * 0.08, 2.4, hills[2]);
        // pines
        var pine = _dark ? Hex(0x3D5590) : Hex(0x7C97D2);
        foreach (var (fx, s) in new[] { (0.8, 1.0), (0.86, 0.8), (0.91, 1.15), (0.96, 0.75), (0.26, 0.7), (0.32, 0.9) })
        {
            double x = w * fx, ground = h * 0.9, ph = h * 0.2 * s;
            for (int k = 0; k < 3; k++)
            {
                double top = ground - ph + k * ph * 0.24, half = ph * (0.16 + k * 0.07);
                Children.Add(Polygon(pine, new Point(x, top), new Point(x - half, top + ph * 0.34), new Point(x + half, top + ph * 0.34)));
            }
            Children.Add(Rect(pine, x - 1.2, ground - ph * 0.05, 2.4, ph * 0.08, 0));
        }
        TotalStation(w, h);
    }

    private void Hill(double w, double h, double baseline, double amp, double phase, Color colour)
    {
        var p = new Polygon { Fill = B(colour) };
        p.Points.Add(new Point(0, h));
        for (double x = 0; x <= w; x += 8)
        {
            double t = x / w;
            double y = h * baseline - Math.Sin(t * Math.PI * 1.4 + phase) * amp - Math.Sin(t * Math.PI * 3.1 + phase) * amp * 0.25;
            double e = Math.Clamp(t / 0.3, 0, 1), rise = e * e * (3 - 2 * e);
            p.Points.Add(new Point(x, h - (h - y) * rise));
        }
        p.Points.Add(new Point(w, h));
        Children.Add(p);
    }

    private void TotalStation(double w, double h)
    {
        double cx = w * 0.62, head = h * 0.4, ground = h * 1.02, u = h / 170;
        Color leg = Hex(0xE0A526), legDark = Hex(0xB57F12), clamp = Hex(0x39445C);
        var top = new Point(cx, head + 20 * u);
        Children.Add(Line(leg, top, new Point(cx - 52 * u, ground), 6 * u));
        Children.Add(Line(legDark, top, new Point(cx + 52 * u, ground), 6 * u));
        Children.Add(Line(leg, top, new Point(cx + 8 * u, ground), 6 * u));
        foreach (double dx in new[] { -52.0, 52.0, 8.0 })
        {
            double px = top.X + (cx + dx * u - top.X) * 0.55, py = top.Y + (ground - top.Y) * 0.55;
            Children.Add(Rect(clamp, px - 5 * u, py - 3 * u, 10 * u, 6 * u, 2 * u));
        }
        // the tripod head, the instrument's base and its yellow body with the dark telescope
        Children.Add(Rect(Hex(0x2B3448), cx - 30 * u, head + 12 * u, 60 * u, 9 * u, 3 * u));
        Children.Add(Rect(Hex(0x39445C), cx - 22 * u, head + 2 * u, 44 * u, 11 * u, 3 * u));
        Children.Add(Rect(Hex(0xF2C14E), cx - 26 * u, head - 52 * u, 52 * u, 56 * u, 8 * u));
        Children.Add(Rect(Hex(0xE0A526), cx - 26 * u, head - 52 * u, 10 * u, 56 * u, 4 * u));
        Children.Add(Rect(Hex(0x1C2436), cx - 20 * u, head - 72 * u, 40 * u, 22 * u, 6 * u));
        Children.Add(Rect(Hex(0xF2C14E), cx - 14 * u, head - 68 * u, 28 * u, 14 * u, 4 * u));
        var lens = new Ellipse { Width = 26 * u, Height = 26 * u, Fill = B(Hex(0x1C2436)) };
        SetLeft(lens, cx - 13 * u); SetTop(lens, head - 40 * u);
        Children.Add(lens);
        var glass = new Ellipse { Width = 14 * u, Height = 14 * u, Fill = B(Hex(0x4C79D8)) };
        SetLeft(glass, cx - 7 * u); SetTop(glass, head - 34 * u);
        Children.Add(glass);
        Children.Add(Rect(Hex(0x8FB0F0), cx - 18 * u, head - 10 * u, 36 * u, 8 * u, 2 * u));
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

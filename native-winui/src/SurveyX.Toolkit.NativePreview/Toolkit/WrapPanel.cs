using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace SurveyX.Toolkit.NativePreview.Toolkit;

/// <summary>Lays its children out in a row and starts a new row when the next does not fit (Flutter's Wrap).</summary>
internal sealed class WrapPanel : Panel
{
    public double Gap { get; set; } = 8;

    protected override Size MeasureOverride(Size available)
    {
        double x = 0, y = 0, row = 0, widest = 0;
        foreach (var c in Children)
        {
            c.Measure(new Size(available.Width, double.PositiveInfinity));
            var s = c.DesiredSize;
            if (x > 0 && x + s.Width > available.Width) { y += row + Gap; x = 0; row = 0; }
            x += s.Width + Gap;
            row = Math.Max(row, s.Height);
            widest = Math.Max(widest, x - Gap);
        }
        return new Size(double.IsInfinity(available.Width) ? widest : Math.Min(widest, available.Width), y + row);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double x = 0, y = 0, row = 0;
        foreach (var c in Children)
        {
            var s = c.DesiredSize;
            if (x > 0 && x + s.Width > final.Width) { y += row + Gap; x = 0; row = 0; }
            c.Arrange(new Rect(x, y, s.Width, s.Height));
            x += s.Width + Gap;
            row = Math.Max(row, s.Height);
        }
        return final;
    }
}

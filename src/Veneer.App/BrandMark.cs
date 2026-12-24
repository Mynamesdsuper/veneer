using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Veneer.Core.Identity;
using Veneer.Core.Themes;

namespace Veneer.App;

/// <summary>
/// Veneer's logo, the only place that draws it: a white rounded V on a square of thick glass in the user's tone (picked by
/// the author on 2026-12-23). The light rim turns around the edge, light comes through at the bottom right. In a 64-unit
/// box. The exe icon and docs/logo.png are pictures of it (self-test <c>logo</c>, packed by tools/app-icon/make-icon.ps1).
/// </summary>
static class BrandMark
{
    const double Box = 64;
    const int Small = 24; // pixels: up to here only the rim and a thicker V can be made out
    static readonly Geometry V = Geometry.Parse("M21,22 L32,44 L43,22");
    static readonly Geometry Square = new RectangleGeometry(new Rect(2, 2, 60, 60), 17, 17);

    /// <summary>The mark as a vector image for small places (the title bar).</summary>
    public static DrawingImage Image(IdentityColors colors)
    {
        var image = new DrawingImage(Drawing(colors, small: true));
        image.Freeze();
        return image;
    }

    /// <summary>The mark at <paramref name="px"/> square pixels.</summary>
    public static BitmapSource Bitmap(IdentityColors colors, int px)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / Box, px / Box));
            dc.DrawDrawing(Drawing(colors, px <= Small));
        }

        var bitmap = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>The mark at <paramref name="px"/> square pixels as PNG bytes (the notification-area icon).</summary>
    public static byte[] Png(IdentityColors colors, int px)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Bitmap(colors, px)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    static Drawing Drawing(IdentityColors colors, bool small)
    {
        var (from, to, shade) = (ToColor(colors.LogoFrom), ToColor(colors.LogoTo), ToColor(colors.LogoShade));
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            // A fixed 64-unit box, so the mark keeps its margins.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Box, Box));
            dc.DrawGeometry(Gradient(new(0.1, 0), new(0.9, 1), (from, 0), (to, 0.55), (from, 1)), null, Square);
            var rim = Gradient(new(0, 0), new(1, 1), (White(0.85), 0), (White(0.12), 0.32), (White(0.08), 0.68), (White(0.6), 1));
            var mark = new SolidColorBrush(ToColor(colors.LogoMark));
            if (small)
            {
                dc.DrawRoundedRectangle(null, new Pen(rim, 3), new Rect(3.5, 3.5, 57, 57), 15.5, 15.5);
                dc.DrawGeometry(null, Round(mark, 6.4), V);
            }
            else
            {
                dc.PushClip(Square);
                var glow = ToColor(colors.LogoGlow);
                dc.DrawGeometry(new RadialGradientBrush(At(glow, 0.34), At(glow, 0)) { Center = new(0.78, 0.96), GradientOrigin = new(0.78, 0.96), RadiusX = 0.55, RadiusY = 0.55 }, null, Square);
                dc.DrawGeometry(Gradient(new(0, 0), new(0, 1), (White(0.26), 0), (White(0), 0.3), (At(shade, 0), 0.62), (At(shade, 0.28), 1)), null, Square);
                Soft(dc, Square, White(0.3), width: 7, sigma: 2.2);
                dc.Pop();
                dc.DrawRoundedRectangle(null, new Pen(rim, 1.2), new Rect(2.6, 2.6, 58.8, 58.8), 16.4, 16.4);
                if (IdentityPalette.Luminance(colors.LogoMark) > 0.5) // a dark V would melt into it
                {
                    dc.PushTransform(new TranslateTransform(0, 1.8));
                    Soft(dc, V, At(shade, 0.55), width: 5.4, sigma: 1.6);
                    dc.Pop();
                }

                dc.DrawGeometry(null, Round(mark, 5.4), V);
            }
        }

        group.Freeze();
        return group;
    }

    // A blurred line without a blur effect, which would make the picture soft and is drawn by the CPU here: thin lines on top
    // of each other, from wide to narrow, that add up to what a Gaussian blur leaves at each distance.
    static void Soft(DrawingContext dc, Geometry line, Color color, double width, double sigma)
    {
        double full = color.A / 255.0, below = 0;
        const int layers = 24;
        double reach = width / 2 + 2.6 * sigma;
        for (int i = 0; i < layers; i++)
        {
            double from = reach * (layers - i) / layers, middle = from - reach / layers / 2;
            double wanted = full * (Step(middle + width / 2) - Step(middle - width / 2));
            dc.DrawGeometry(null, Round(new SolidColorBrush(Color.FromScRgb((float)Math.Max(0, (wanted - below) / (1 - below)), color.ScR, color.ScG, color.ScB)), 2 * from), line);
            below = Math.Max(below, wanted);
        }

        double Step(double x) => 1 / (1 + Math.Exp(-1.702 * x / sigma)); // the Gaussian's integral, within 0.01
    }

    static Pen Round(Brush brush, double width) =>
        new(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    static LinearGradientBrush Gradient(Point start, Point end, params (Color Color, double At)[] stops) =>
        new(new GradientStopCollection(stops.Select(s => new GradientStop(s.Color, s.At))), start, end);

    static Color White(double alpha) => At(Colors.White, alpha);

    static Color At(Color color, double alpha) => Color.FromArgb((byte)Math.Round(255 * alpha), color.R, color.G, color.B);

    static Color ToColor(ThemeColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);
}

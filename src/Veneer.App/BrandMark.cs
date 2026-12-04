using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Veneer.Core.Identity;
using Veneer.Core.Themes;

namespace Veneer.App;

/// <summary>
/// Veneer's logo (mark 1, chosen with the author on 2026-12-04): a white rounded V on a rounded square with a diagonal
/// gradient, drawn in the user's tone. The geometry is in a 64-unit box and must stay in step with
/// tools/app-icon/make-icon.ps1, which draws the same mark in Sage into the exe icon.
/// </summary>
static class BrandMark
{
    const double Box = 64, Radius = 16, Stroke = 5;
    static readonly Point[] V = [new(21, 22), new(32, 44), new(43, 22)];

    /// <summary>The mark as a vector image, sharp at any size (the title bar).</summary>
    public static DrawingImage Image(IdentityColors colors)
    {
        var image = new DrawingImage(Drawing(colors, Stroke));
        image.Freeze();
        return image;
    }

    /// <summary>The mark at <paramref name="px"/> square pixels.</summary>
    public static BitmapSource Bitmap(IdentityColors colors, int px)
    {
        // Below 24 px the 5-unit stroke would drop under 1.6 px and blur away: keep it at least that thick.
        double stroke = Math.Max(Stroke, 1.6 * Box / px);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / Box, px / Box));
            dc.DrawDrawing(Drawing(colors, stroke));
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

    static Drawing Drawing(IdentityColors colors, double stroke)
    {
        var square = new GeometryDrawing(
            new LinearGradientBrush(ToColor(colors.LogoFrom), ToColor(colors.LogoTo), new Point(0, 0), new Point(1, 1)),
            null, new RectangleGeometry(new Rect(2, 2, Box - 4, Box - 4), Radius, Radius));
        var figure = new PathFigure { StartPoint = V[0], IsFilled = false };
        figure.Segments.Add(new PolyLineSegment(V[1..], isStroked: true));
        var pen = new Pen(new SolidColorBrush(ToColor(colors.LogoMark)), stroke)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        };
        var mark = new GeometryDrawing(null, pen, new PathGeometry([figure]));
        var group = new DrawingGroup();
        group.Children.Add(square);
        group.Children.Add(mark);
        // A fixed 64-unit box, so the mark keeps its margins whatever the stroke.
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, Box, Box))));
        group.Freeze();
        return group;
    }

    static Color ToColor(ThemeColor c) => Color.FromArgb(c.A, c.R, c.G, c.B);
}

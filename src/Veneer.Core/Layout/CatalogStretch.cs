using Veneer.Core.Themes;

namespace Veneer.Core.Layout;

/// <summary>
/// The widget catalog coming out of a surface on <paramref name="edge"/> as if its glass stretched.
/// <paramref name="progress"/> (already eased): 0 = still in the bar, 1 = fully out. Coordinates are the panel window's.
/// </summary>
public static class CatalogStretch
{
    /// <summary>The part of the panel that shows: it grows from the side against the bar.</summary>
    public static (double X, double Y, double Width, double Height) Shown(Edge edge, double width, double height, double progress)
    {
        double p = Math.Clamp(progress, 0, 1), w = width * p, h = height * p;
        return edge switch
        {
            Edge.Top => (0, 0, width, h),
            Edge.Bottom => (0, height - h, width, h),
            Edge.Left => (0, 0, w, height),
            _ => (width - w, 0, w, height),
        };
    }

    /// <summary>
    /// The glass for <see cref="Shown"/>: it runs on past the bar side by its corner radius, so the window cuts those
    /// corners off and the panel meets the bar square.
    /// </summary>
    public static (double X, double Y, double Width, double Height) Glass(Edge edge, double width, double height, double progress, double radius)
    {
        var (x, y, w, h) = Shown(edge, width, height, progress);
        return edge switch
        {
            Edge.Top => (x, y - radius, w, h + radius),
            Edge.Bottom => (x, y, w, h + radius),
            Edge.Left => (x - radius, y, w + radius, h),
            _ => (x, y, w + radius, h),
        };
    }

    /// <summary>
    /// The one shape of a plate with the panel standing on it (screen coordinates), when the panel stretches out of a
    /// plate on <paramref name="edge"/>: the plate itself at 0, the plate and the whole panel at 1. The far side moves
    /// out and the ends go from the plate's to the outer ones of the two,
    /// so the shape never shrinks under what stands on the plate.
    /// </summary>
    public static (double X, double Y, double Width, double Height) Union(Edge edge,
        (double X, double Y, double Width, double Height) plate, (double X, double Y, double Width, double Height) panel, double progress)
    {
        double p = Math.Clamp(progress, 0, 1);
        double Toward(double from, double to) => from + (to - from) * p;
        if (edge is Edge.Top or Edge.Bottom)
        {
            double left = Toward(plate.X, Math.Min(plate.X, panel.X));
            double right = Toward(plate.X + plate.Width, Math.Max(plate.X + plate.Width, panel.X + panel.Width));
            double grown = panel.Height * p;
            return (left, edge == Edge.Bottom ? plate.Y - grown : plate.Y, right - left, plate.Height + grown);
        }

        double top = Toward(plate.Y, Math.Min(plate.Y, panel.Y));
        double bottom = Toward(plate.Y + plate.Height, Math.Max(plate.Y + plate.Height, panel.Y + panel.Height));
        double across = panel.Width * p;
        return (edge == Edge.Right ? plate.X - across : plate.X, top, plate.Width + across, bottom - top);
    }

    /// <summary>The content comes in during the second half of the stretch.</summary>
    public static double ContentOpacity(double progress) => Math.Clamp(2 * progress - 1, 0, 1);
}

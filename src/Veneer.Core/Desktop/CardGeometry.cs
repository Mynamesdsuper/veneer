using Veneer.Core.Themes;

namespace Veneer.Core.Desktop;

/// <summary>A rectangle in device-independent pixels.</summary>
public readonly record struct DipRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public double CenterX => X + Width / 2;

    public double CenterY => Y + Height / 2;
}

/// <summary>A snapped rectangle and the guide lines it snapped to (null on an axis that did not snap).</summary>
public sealed record SnapResult(DipRect Rect, double? GuideX, double? GuideY);

/// <summary>Where desktop cards go. Everything is in device-independent pixels.</summary>
public static class CardGeometry
{
    /// <summary>The card for a saved position, pushed inside the work area; the saved values are not changed.</summary>
    public static DipRect Place(CardAnchor anchor, double x, double y, CardSize size, DipRect workArea) => Clamp(
        new DipRect(
            anchor is CardAnchor.TopLeft or CardAnchor.BottomLeft ? workArea.X + x : workArea.Right - x - size.Width,
            anchor is CardAnchor.TopLeft or CardAnchor.TopRight ? workArea.Y + y : workArea.Bottom - y - size.Height,
            size.Width,
            size.Height),
        workArea);

    /// <summary>The corner nearest the card's center and the card's distances from that corner's two edges.</summary>
    public static (CardAnchor Anchor, double X, double Y) Store(DipRect card, DipRect workArea)
    {
        bool left = card.CenterX <= workArea.CenterX;
        bool top = card.CenterY <= workArea.CenterY;
        var anchor = top
            ? left ? CardAnchor.TopLeft : CardAnchor.TopRight
            : left ? CardAnchor.BottomLeft : CardAnchor.BottomRight;
        return (
            anchor,
            Math.Max(0, left ? card.X - workArea.X : workArea.Right - card.Right), // never negative, even for a card
            Math.Max(0, top ? card.Y - workArea.Y : workArea.Bottom - card.Bottom)); // larger than the work area
    }

    /// <summary>
    /// The first place at least <paramref name="gap"/> away from the taken cards and the work area's edges, scanning
    /// rows from the top, each from the right. With no free place, the top-right one (overlapping), kept inside.
    /// </summary>
    public static DipRect FirstFree(CardSize size, IReadOnlyList<DipRect> taken, DipRect workArea, double gap)
    {
        double step = Math.Max(gap, 1);
        var start = new DipRect(workArea.Right - gap - size.Width, workArea.Y + gap, size.Width, size.Height);
        for (double y = start.Y; y + size.Height <= workArea.Bottom - gap; y += step)
        {
            for (double x = start.X; x >= workArea.X + gap; x -= step)
            {
                var card = start with { X = x, Y = y };
                if (!taken.Any(t => card.X < t.Right + gap && t.X < card.Right + gap
                    && card.Y < t.Bottom + gap && t.Y < card.Bottom + gap))
                {
                    return card;
                }
            }
        }

        return Clamp(start, workArea);
    }

    /// <summary>
    /// Where a moved card goes: <paramref name="free"/> (Alt) leaves it where it is, else the grid when
    /// <paramref name="gridStep"/> is given, else the snap guides. Always inside the work area.
    /// </summary>
    public static SnapResult Drag(
        DipRect moving, IReadOnlyList<DipRect> others, DipRect workArea, double? gridStep, double distance, bool free) =>
        free ? new SnapResult(Clamp(moving, workArea), null, null)
        : gridStep is { } step ? new SnapResult(SnapToGrid(moving, workArea, step), null, null)
        : Snap(moving, others, workArea, distance);

    /// <summary>
    /// Aligns the dragged card with the other cards and the work area: edges to edges, center to center. On each
    /// axis the closest line within <paramref name="distance"/> wins. The result is inside the work area: a line
    /// that would put the card partly off it is ignored.
    /// </summary>
    public static SnapResult Snap(DipRect moving, IReadOnlyList<DipRect> others, DipRect workArea, double distance)
    {
        moving = Clamp(moving, workArea);
        DipRect[] targets = [.. others, workArea];
        var x = SnapAxis(moving.X, moving.Width, targets.Select(t => (t.X, t.Width)), distance, workArea.X, workArea.Right);
        var y = SnapAxis(moving.Y, moving.Height, targets.Select(t => (t.Y, t.Height)), distance, workArea.Y, workArea.Bottom);
        return new SnapResult(moving with { X = moving.X + x.Shift, Y = moving.Y + y.Shift }, x.Guide, y.Guide);
    }

    /// <summary>Moves the top-left corner to the nearest grid step from the work area's, staying inside it.</summary>
    public static DipRect SnapToGrid(DipRect moving, DipRect workArea, double step) => Clamp(
        moving with
        {
            X = workArea.X + Math.Round((moving.X - workArea.X) / step) * step,
            Y = workArea.Y + Math.Round((moving.Y - workArea.Y) / step) * step,
        },
        workArea);

    /// <summary>Two small cards and their gaps span four steps, so cards of any size line up on the grid.</summary>
    public static double GridStep(CardSizes sizes, double gap) => (sizes.Small.Width + gap) / 2;

    // A card larger than the work area is pinned to its top or left edge.
    private static DipRect Clamp(DipRect card, DipRect area) => card with
    {
        X = Math.Max(area.X, Math.Min(card.X, area.Right - card.Width)),
        Y = Math.Max(area.Y, Math.Min(card.Y, area.Bottom - card.Height)),
    };

    private static (double Shift, double? Guide) SnapAxis(
        double start, double length, IEnumerable<(double Start, double Length)> targets, double distance, double min, double max)
    {
        double shift = 0;
        double? guide = null;
        foreach (var t in targets)
        {
            double end = t.Start + t.Length;
            foreach (var (from, to) in new[]
            {
                (start, t.Start), (start, end), (start + length, t.Start), (start + length, end),
                (start + length / 2, t.Start + t.Length / 2),
            })
            {
                double d = to - from;
                if (start + d >= min && start + d + length <= max && Math.Abs(d) <= distance && (guide is null || Math.Abs(d) < Math.Abs(shift)))
                {
                    (shift, guide) = (d, to);
                }
            }
        }

        return (shift, guide);
    }
}

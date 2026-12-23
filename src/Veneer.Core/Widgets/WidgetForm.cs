namespace Veneer.Core.Widgets;

public enum WidgetLayout
{
    /// <summary>One line, for thin bars (the 28 px top bar).</summary>
    Compact,

    /// <summary>The tile: two lines or more.</summary>
    Tile,

    /// <summary>A card on the desktop.</summary>
    Card,
}

public static class WidgetForm
{
    /// <summary>
    /// Tile when two text lines (and 4 px of air) fit in the bar's thickness minus the space kept above and below
    /// modules (<paramref name="inset"/>, the bar style's <c>highlightInset</c>); computed from the text, not a fixed
    /// thickness.
    /// </summary>
    public static WidgetLayout Choose(double barThickness, double inset, double lineHeight) =>
        barThickness - 2 * inset >= 2 * lineHeight + 4 ? WidgetLayout.Tile : WidgetLayout.Compact;

    /// <summary>
    /// Whether <paramref name="added"/> more width fits in <paramref name="group"/>: start grows from the left edge, end
    /// from the right, center stays centered, and none may reach into another (with <paramref name="gap"/> between).
    /// Only the sides the change touches are checked, so a bar already too full elsewhere still takes a widget here.
    /// </summary>
    public static bool Fits(double barWidth, double start, double center, double end, BarGroup group, double added, double gap)
    {
        switch (group)
        {
            case BarGroup.Start:
                start += added;
                break;
            case BarGroup.Center:
                center += added;
                break;
            default:
                end += added;
                break;
        }

        if (center <= 0)
            return start + end + gap <= barWidth;
        double side = (barWidth - center) / 2 - gap;
        return group switch
        {
            BarGroup.Start => start <= side,
            BarGroup.End => end <= side,
            _ => start <= side && end <= side,
        };
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>
/// Where things land in a bar while the widget catalog is open: each placed module carries its group and its index in
/// the bar's list (a module that could not be built is skipped in the bar, so panel and list positions can differ).
/// </summary>
static class BarDrop
{
    public const string Format = "Veneer.Widget";

    public static readonly DependencyProperty EntryProperty =
        DependencyProperty.RegisterAttached("Entry", typeof(BarEntry), typeof(BarDrop), new PropertyMetadata(null));

    public static void SetEntry(DependencyObject element, BarEntry entry) => element.SetValue(EntryProperty, entry);

    public static BarEntry? GetEntry(DependencyObject element) => (BarEntry?)element.GetValue(EntryProperty);

    /// <summary>The placed module an element belongs to (walking up from where the mouse is).</summary>
    public static (FrameworkElement Element, BarEntry Entry)? EntryAt(DependencyObject? node)
    {
        for (; node is not null; node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement e && GetEntry(e) is { } entry)
                return (e, entry);
        }

        return null;
    }

    /// <summary>
    /// Where a drop at <paramref name="x"/> (in <paramref name="zones"/> coordinates) goes: the group, the placed module
    /// it lands next to (<paramref name="x"/> before it, or after it when <c>After</c>; none in an empty group), and the
    /// x of the insertion mark. The zones grid holds the start, center and end panels, in that order.
    /// </summary>
    public static (BarGroup Group, BarEntry? Anchor, bool After, double MarkX) Target(Grid zones, double x)
    {
        var panels = zones.Children.OfType<StackPanel>().ToArray();
        var groups = new[] { BarGroup.Start, BarGroup.Center, BarGroup.End };
        int best = 0;
        double bestDistance = double.MaxValue;
        for (int g = 0; g < panels.Length && g < 3; g++)
        {
            var bounds = Bounds(panels[g], zones);
            double distance = x < bounds.Left ? bounds.Left - x : x > bounds.Right ? x - bounds.Right : 0;
            // An empty group still accepts drops at its side of the bar.
            if (bounds.Width < 1)
                distance = g switch { 0 => x < zones.ActualWidth / 3 ? 0 : double.MaxValue / 2, 1 => Math.Abs(x - zones.ActualWidth / 2) < zones.ActualWidth / 6 ? 0 : double.MaxValue / 2, _ => x > zones.ActualWidth * 2 / 3 ? 0 : double.MaxValue / 2 };
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = g;
            }
        }

        var panel = panels[best];
        var placed = panel.Children.OfType<FrameworkElement>().Where(c => GetEntry(c) is not null && c.Visibility == Visibility.Visible).ToList();
        if (placed.Count == 0)
            return (groups[best], null, false, Bounds(panel, zones).Left);
        foreach (var child in placed)
        {
            var b = Bounds(child, zones);
            if (x < b.Left + b.Width / 2)
                return (groups[best], GetEntry(child), false, b.Left);
        }

        return (groups[best], GetEntry(placed[^1]), true, Bounds(placed[^1], zones).Right);
    }

    static Rect Bounds(FrameworkElement element, Visual relativeTo) =>
        element.ActualWidth <= 0 && element.ActualHeight <= 0
            ? new Rect(element.TranslatePoint(new Point(0, 0), (UIElement)relativeTo), new Size(0, 0))
            : element.TransformToVisual(relativeTo).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
}

/// <summary>A module's place in its bar: its group and its index in that group's list.</summary>
sealed record BarEntry(BarGroup Group, int Index, string Module, string? WidgetId);

/// <summary>What a drag carries: a widget from the catalog, or a module moved inside a bar.</summary>
sealed record DragPayload(string BarId, string Module, WidgetSize? Size, BarEntry? From);

/// <summary>The insertion mark: a short vertical line where the dragged widget will land.</summary>
sealed class InsertionMark : Adorner
{
    double x = -1;
    readonly Pen pen;

    public InsertionMark(UIElement adorned, Brush brush) : base(adorned)
    {
        IsHitTestVisible = false;
        pen = new Pen(brush, 2);
        if (pen.CanFreeze)
            pen.Freeze(); // a theme resource brush may not freeze

    }

    public void Show(double at)
    {
        x = at;
        InvalidateVisual();
    }

    public void Hide()
    {
        x = -1;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (x < 0)
            return;
        double h = AdornedElement.RenderSize.Height;
        dc.DrawLine(pen, new Point(x, h * 0.2), new Point(x, h * 0.8));
    }
}

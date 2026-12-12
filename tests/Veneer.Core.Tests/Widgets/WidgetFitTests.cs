using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

// The bar's groups: start from the left edge, center centered, end from the right edge (W = 1000, gap = 8).
public class WidgetFitTests
{
    [Fact]
    public void Room_beside_the_center() => Assert.True(WidgetForm.Fits(1000, 100, 400, 200, BarGroup.End, 50, 8));

    [Fact]
    public void End_would_cross_the_center() => Assert.False(WidgetForm.Fits(1000, 100, 400, 280, BarGroup.End, 50, 8));

    [Fact]
    public void Start_would_cross_the_center() => Assert.False(WidgetForm.Fits(1000, 280, 400, 0, BarGroup.Start, 50, 8));

    [Fact]
    public void Center_growth_checks_both_sides() => Assert.False(WidgetForm.Fits(1000, 290, 400, 0, BarGroup.Center, 40, 8));

    [Fact]
    public void Empty_center_uses_the_whole_width()
    {
        Assert.True(WidgetForm.Fits(1000, 500, 0, 400, BarGroup.End, 50, 8));
        Assert.False(WidgetForm.Fits(1000, 500, 0, 400, BarGroup.End, 100, 8));
    }

    [Fact]
    public void Overlap_on_the_other_side_does_not_block() => Assert.True(WidgetForm.Fits(1000, 600, 400, 100, BarGroup.End, 50, 8));
}

using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

public class WidgetFormTests
{
    [Fact]
    public void Thin_bar_is_compact() => Assert.Equal(WidgetLayout.Compact, WidgetForm.Choose(28, 2, 16));

    [Fact]
    public void Tall_bar_is_tile() => Assert.Equal(WidgetLayout.Tile, WidgetForm.Choose(64, 4, 16));

    [Fact]
    public void Boundary_is_tile() => Assert.Equal(WidgetLayout.Tile, WidgetForm.Choose(2 * 16 + 4 + 2 * 3, 3, 16));

    [Fact]
    public void Just_below_boundary_is_compact() => Assert.Equal(WidgetLayout.Compact, WidgetForm.Choose(2 * 16 + 4 + 2 * 3 - 0.5, 3, 16));
}

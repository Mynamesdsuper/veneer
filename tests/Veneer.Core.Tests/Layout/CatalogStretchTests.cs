using Veneer.Core.Layout;
using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Layout;

public class CatalogStretchTests
{
    [Theory]
    [InlineData(Edge.Top, 0, 0, 800, 100)]
    [InlineData(Edge.Bottom, 0, 300, 800, 100)]
    [InlineData(Edge.Left, 0, 0, 200, 400)]
    [InlineData(Edge.Right, 600, 0, 200, 400)]
    public void Shown_grows_from_the_bar_side(Edge edge, double x, double y, double width, double height) =>
        Assert.Equal((x, y, width, height), CatalogStretch.Shown(edge, 800, 400, 0.25));

    [Theory]
    [InlineData(Edge.Top, 0, -10, 800, 110)]
    [InlineData(Edge.Bottom, 0, 300, 800, 110)]
    [InlineData(Edge.Left, -10, 0, 210, 400)]
    [InlineData(Edge.Right, 600, 0, 210, 400)]
    public void Glass_runs_past_the_bar_side_by_the_radius(Edge edge, double x, double y, double width, double height) =>
        Assert.Equal((x, y, width, height), CatalogStretch.Glass(edge, 800, 400, 0.25, 10));

    // A 400x60 plate with an 800x300 panel standing on it, a quarter out.
    [Theory]
    [InlineData(Edge.Bottom, 200, 700, 400, 60, 0, 400, 800, 300, 150, 625, 500, 135)]
    [InlineData(Edge.Top, 200, 0, 400, 60, 0, 60, 800, 300, 150, 0, 500, 135)]
    [InlineData(Edge.Left, 0, 200, 60, 400, 60, 0, 300, 800, 0, 150, 135, 500)]
    [InlineData(Edge.Right, 700, 200, 60, 400, 400, 0, 300, 800, 625, 150, 135, 500)]
    public void Union_goes_from_the_plate_to_plate_and_panel(Edge edge, double px, double py, double pw, double ph,
        double x, double y, double w, double h, double ux, double uy, double uw, double uh)
    {
        var plate = (px, py, pw, ph);
        Assert.Equal(plate, CatalogStretch.Union(edge, plate, (x, y, w, h), 0));
        Assert.Equal((ux, uy, uw, uh), CatalogStretch.Union(edge, plate, (x, y, w, h), 0.25));
    }

    [Theory]
    [InlineData(Edge.Left, 0, 0, 60, 800, 60, 300, 300, 200, 0, 0, 210, 800)]
    [InlineData(Edge.Bottom, 0, 700, 800, 60, 300, 400, 200, 300, 0, 550, 800, 210)]
    public void Union_never_shrinks_a_plate_longer_than_the_panel(Edge edge, double px, double py, double pw, double ph,
        double x, double y, double w, double h, double ux, double uy, double uw, double uh) =>
        Assert.Equal((ux, uy, uw, uh), CatalogStretch.Union(edge, (px, py, pw, ph), (x, y, w, h), 0.5));

    [Fact]
    public void Union_fully_out_holds_both() =>
        Assert.Equal((0, 400, 800, 360), CatalogStretch.Union(Edge.Bottom, (200, 700, 400, 60), (0, 400, 800, 300), 1));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.5, 0)]
    [InlineData(0.75, 0.5)]
    [InlineData(1, 1)]
    public void Content_fades_in_over_the_second_half(double progress, double opacity) =>
        Assert.Equal(opacity, CatalogStretch.ContentOpacity(progress));
}

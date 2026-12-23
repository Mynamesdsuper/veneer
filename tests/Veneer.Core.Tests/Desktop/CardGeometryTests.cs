using Veneer.Core.Desktop;
using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Desktop;

public class CardGeometryTests
{
    private static readonly DipRect Work = new(0, 30, 1920, 1000);
    private static readonly CardSize Small = new(150, 150);

    [Theory]
    [InlineData(20, 50, CardAnchor.TopLeft, 20, 20)]
    [InlineData(1750, 50, CardAnchor.TopRight, 20, 20)]
    [InlineData(20, 860, CardAnchor.BottomLeft, 20, 20)]
    [InlineData(1750, 860, CardAnchor.BottomRight, 20, 20)]
    public void Store_then_place_round_trips(double left, double top, CardAnchor anchor, double x, double y)
    {
        var card = new DipRect(left, top, 150, 150);

        var stored = CardGeometry.Store(card, Work);

        Assert.Equal((anchor, x, y), stored);
        Assert.Equal(card, CardGeometry.Place(stored.Anchor, stored.X, stored.Y, Small, Work));
    }

    [Fact]
    public void Anchor_keeps_distance_to_nearest_corner()
    {
        var bigger = new DipRect(0, 30, 2560, 1400);

        var card = CardGeometry.Place(CardAnchor.BottomRight, 20, 20, Small, bigger);

        Assert.Equal((bigger.Right - 20, bigger.Bottom - 20), (card.Right, card.Bottom));
    }

    [Theory]
    [InlineData(CardAnchor.TopLeft, 650, 350)]
    [InlineData(CardAnchor.BottomRight, 0, 30)]
    public void Clamp_keeps_card_inside_smaller_work_area(CardAnchor anchor, double left, double top)
    {
        var smaller = new DipRect(0, 30, 800, 470);

        var card = CardGeometry.Place(anchor, 900, 900, Small, smaller);

        Assert.Equal(new DipRect(left, top, 150, 150), card);
    }

    [Fact]
    public void FirstFree_skips_taken_and_starts_top_right()
    {
        var first = CardGeometry.FirstFree(Small, [], Work, 16);
        var second = CardGeometry.FirstFree(Small, [first], Work, 16);

        Assert.Equal(new DipRect(1754, 46, 150, 150), first);
        Assert.Equal(46, second.Y);
        Assert.True(second.Right <= first.X - 16);
    }

    [Fact]
    public void FirstFree_when_full_returns_top_right_clamped()
    {
        var card = CardGeometry.FirstFree(Small, [Work], Work, 16);

        Assert.Equal(new DipRect(1754, 46, 150, 150), card);
        // Too small for the margins: still inside the work area.
        Assert.Equal(new DipRect(0, 40, 150, 150), CardGeometry.FirstFree(Small, [], new(0, 30, 160, 160), 16));
    }

    [Fact]
    public void Snap_aligns_left_edges_within_distance()
    {
        var other = new DipRect(400, 100, 316, 150);

        var snap = CardGeometry.Snap(new(405, 500, 150, 150), [other], Work, 8);

        Assert.Equal(new SnapResult(new(400, 500, 150, 150), 400, null), snap);
    }

    [Fact]
    public void Snap_aligns_centers()
    {
        var other = new DipRect(400, 100, 316, 316);

        // Center (558, 258): x center of the other card; y center too.
        var snap = CardGeometry.Snap(new(480, 186, 150, 150), [other], Work, 8);

        Assert.Equal(new SnapResult(new(483, 183, 150, 150), 558, 258), snap);
    }

    [Fact]
    public void Snap_picks_the_closest_line_and_the_work_area_counts()
    {
        var snap = CardGeometry.Snap(new(6, 500, 150, 150), [new(9, 100, 150, 150)], Work, 8);

        Assert.Equal((9d, 9d), (snap.Rect.X, snap.GuideX!.Value));
        Assert.Equal(0, CardGeometry.Snap(new(3, 500, 150, 150), [], Work, 8).GuideX);
    }

    [Fact]
    public void Snap_beyond_distance_leaves_rect()
    {
        var moving = new DipRect(600, 500, 150, 150);

        Assert.Equal(new SnapResult(moving, null, null), CardGeometry.Snap(moving, [new(400, 100, 150, 150)], Work, 8));
    }

    [Fact]
    public void Grid_snaps_to_nearest_step()
    {
        Assert.Equal(new DipRect(83, 196, 150, 150), CardGeometry.SnapToGrid(new(100, 180, 150, 150), Work, 83));
        // The nearest step would leave the work area: stay inside.
        Assert.Equal(1770, CardGeometry.SnapToGrid(new(1910, 180, 150, 150), Work, 83).X);
    }

    [Fact]
    public void Grid_step_with_bundled_values_is_83() => Assert.Equal(83, CardGeometry.GridStep(CardSizes.Default, 16));

    [Fact]
    public void Snap_ignores_a_line_that_would_put_the_card_off_the_work_area()
    {
        // Centers 3 apart, but aligning them would push the wider card past the left edge.
        var snap = CardGeometry.Snap(new(0, 500, 316, 150), [new(5, 100, 300, 150)], Work, 8);

        Assert.Equal(Work.X, snap.Rect.X);
        Assert.Equal(Work.X, snap.GuideX);
    }

    [Fact]
    public void Drag_stays_inside_and_stores_no_negative_offset()
    {
        foreach (var (step, free) in new (double?, bool)[] { (null, false), (null, true), (83, false) })
        {
            var rect = CardGeometry.Drag(new(-40, Work.Bottom + 40, 150, 150), [], Work, step, 8, free).Rect;
            var (_, x, y) = CardGeometry.Store(rect, Work);

            Assert.True(x >= 0 && y >= 0 && rect.X >= Work.X && rect.Bottom <= Work.Bottom);
        }
    }

    [Fact]
    public void Drag_with_alt_does_not_snap()
    {
        var snap = CardGeometry.Drag(new(405, 500, 150, 150), [new(400, 100, 150, 150)], Work, 83, 8, free: true);

        Assert.Equal(405, snap.Rect.X);
        Assert.Null(snap.GuideX);
    }
}

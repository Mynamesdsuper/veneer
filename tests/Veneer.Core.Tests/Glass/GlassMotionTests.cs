using Veneer.Core.Glass;

namespace Veneer.Core.Tests.Glass;

public class GlassMotionTests
{
    const double Frame = 1 / 60.0;

    static double Settle(GlassMotion m, Action<GlassMotion>? each = null)
    {
        int frames = 0;
        while (m.Advance(Frame))
        {
            each?.Invoke(m);
            Assert.True(++frames < 300, "never comes to rest");
        }

        return frames * Frame;
    }

    [Fact]
    public void It_overshoots_a_little_and_comes_to_rest_exactly_on_its_target()
    {
        var m = new GlassMotion { Elasticity = 0.6 };
        m.MoveTo(100, -40);
        double furthest = 0;
        double seconds = Settle(m, m => furthest = Math.Max(furthest, m.X));
        Assert.InRange(furthest, 101, 105);
        Assert.InRange(seconds, 0.2, 1.5);
        Assert.Equal((100, -40, 1, 1, 0), (m.X, m.Y, m.ScaleX, m.ScaleY, m.Light));
        Assert.False(m.Advance(Frame));
    }

    [Fact]
    public void Moving_it_grows_along_its_way_and_gets_thinner_across()
    {
        var m = new GlassMotion { Elasticity = 0.6, Held = true };
        for (int i = 1; i <= 60; i++)
        {
            m.MoveTo(i * 1000 * Frame, 0);
            m.Advance(Frame);
        }

        Assert.Equal(1.093, m.ScaleX, 0.006); // held 2.7%, and 6.6% at 1000 DIP a second
        Assert.Equal(0.994, m.ScaleY, 0.006);
        Assert.Equal(1.027, m.Lift, 0.001); // the text: held, and not stretched
    }

    [Fact]
    public void After_a_fast_stop_the_shape_bounces()
    {
        var m = new GlassMotion { Elasticity = 0.6 };
        m.MoveTo(600, 0);
        double widest = 0, narrowest = 2;
        Settle(m, m => (widest, narrowest) = (Math.Max(widest, m.ScaleX), Math.Min(narrowest, m.ScaleX)));
        Assert.True(widest > 1.1, $"widest {widest}");
        Assert.True(narrowest < 1, $"narrowest {narrowest}");
    }

    [Fact]
    public void The_pointer_lifts_it_and_lights_it()
    {
        var m = new GlassMotion { Elasticity = 0.5, Over = true, Near = true };
        Assert.True(m.Advance(Frame));
        Assert.InRange(m.Light, 0.05, 0.5);
        Settle(m);
        Assert.Equal((1.008, 1.008, 1.008, 1), (m.ScaleX, m.ScaleY, m.Lift, m.Light));
        m.Over = false;
        Settle(m);
        Assert.Equal((1, 1), (m.ScaleX, m.Light)); // beside the card: lit, not lifted
        m.Near = false;
        Settle(m);
        Assert.Equal(0, m.Light);
    }

    [Theory]
    [InlineData(150, 150, true)] // inside
    [InlineData(400, 150, true)] // 200 to the right
    [InlineData(600, 150, false)]
    [InlineData(-200, -200, false)] // 300 both ways: too far across the corner
    public void The_light_reaches_the_glass_from_outside(int x, int y, bool reaches)
    {
        Assert.Equal(reaches, GlassMotion.Reaches(new(100, 100, 200, 200), x, y, 1));
        Assert.True(GlassMotion.Reaches(new(100, 100, 200, 200), x, y, 2)); // the same pixels are half as far
    }

    [Fact]
    public void Without_elasticity_it_is_there_at_once_and_only_the_light_fades()
    {
        var m = new GlassMotion { Over = true, Near = true, Held = true };
        m.MoveTo(500, 200);
        Assert.True(m.Advance(Frame));
        Assert.Equal((500, 200, 1, 1), (m.X, m.Y, m.ScaleX, m.ScaleY));
        Assert.True(m.Light < 0.5);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(316)]
    public void It_never_outgrows_its_room(double size)
    {
        var m = new GlassMotion { Elasticity = 1, Held = true };
        double most = 0;
        for (int i = 0; i < 240; i++)
        {
            m.MoveTo(i / 40 % 2 * 1800, 0);
            m.Advance(Frame);
            most = Math.Max(most, m.ScaleX);
        }

        Assert.True((most - 1) * size / 2 < GlassMotion.Room(size) - 20, $"grew to {most}"); // 20: most of the shadow
    }

    [Fact]
    public void A_long_pause_between_frames_does_not_throw_it_away()
    {
        var m = new GlassMotion { Elasticity = 1 };
        m.MoveTo(100, 0);
        m.Advance(30);
        Assert.InRange(m.X, 0, 150);
    }
}

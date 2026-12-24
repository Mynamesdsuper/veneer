using Veneer.Core.Glass;
using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Glass;

public class GlassRuleTests
{
    [Theory]
    [InlineData(true, true, true, false, GlassKind.Lens)]
    [InlineData(true, true, false, false, GlassKind.Frosted)]
    [InlineData(true, false, true, false, GlassKind.Frosted)]
    [InlineData(true, true, true, true, GlassKind.Solid)]
    [InlineData(false, true, true, false, GlassKind.Solid)]
    public void Which_glass(bool blur, bool on, bool available, bool reduced, GlassKind expected) =>
        Assert.Equal(expected, GlassRule.Decide(blur, on, available, reduced));

    [Theory]
    [InlineData(316, 150, 42, 24)]
    [InlineData(1920, 28, 14, 8)]
    [InlineData(14, 7, 3.5, 2)]
    public void Rim_fits_the_surface(double width, double height, double rim, double strength)
    {
        var fit = GlassRule.Fit(GlassStyle.Default, width, height);
        Assert.Equal(rim, fit.Rim, 9);
        Assert.Equal(strength, fit.Strength, 9);
    }
}

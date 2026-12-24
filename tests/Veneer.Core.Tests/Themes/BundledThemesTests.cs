using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Themes;

/// <summary>The themes in <c>themes/</c>, as shipped.</summary>
public class BundledThemesTests
{
    [Theory]
    [InlineData("aqua", "light", 0.38)]
    [InlineData("aqua", "dark", 0.3)]
    [InlineData("strip", "light", 0.38)]
    [InlineData("strip", "dark", 0.3)]
    public void Loads_without_a_word_and_brings_its_own_glass(string name, string variant, double tint)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Veneer.slnx")))
            root = root.Parent!;
        var r = ThemeLoader.Load(Path.Combine(root.FullName, "themes", name), variant);
        Assert.Empty(r.Diagnostics);
        Assert.Equal(GlassStyle.Default with { Tint = tint }, r.Theme!.Glass);
        Assert.Equal(ThemeLayer.Theme, r.Theme.OriginOf("glass.strength"));
    }
}

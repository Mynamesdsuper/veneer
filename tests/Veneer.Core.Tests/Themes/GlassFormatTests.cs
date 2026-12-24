using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Themes;

public class GlassFormatTests
{
    static ThemeLoadResult Load(string? glass, string? variantGlass = null, string? variant = null, string? overrides = null)
    {
        string json = TempTheme.Sample;
        if (glass is not null)
            json = json.Replace("\"surfaces\": [", $"\"glass\": {glass}, \"surfaces\": [");
        if (variantGlass is not null)
            json = json.Replace("\"dark\": {", $"\"light\": {{ \"glass\": {variantGlass} }}, \"dark\": {{");
        using var t = new TempTheme(json, TempTheme.SampleAssets);
        return ThemeLoader.LoadFromJson(json, t.Root, variant, overrides);
    }

    [Fact]
    public void Without_glass_the_defaults_hold()
    {
        Assert.Null(Load(null).Theme!.Glass);
        Assert.Equal(new GlassStyle(24, 42, 0.12, 0.9, 0.35, 3, 1.12, 0.3, 0.6, 0.15), GlassStyle.Default);
    }

    [Fact]
    public void Missing_values_are_the_defaults()
    {
        var r = Load("{ \"rim\": 20, \"elasticity\": 0 }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(GlassStyle.Default with { Rim = 20, Elasticity = 0 }, r.Theme!.Glass);
    }

    [Fact]
    public void A_variant_changes_only_its_values() =>
        Assert.Equal(GlassStyle.Default with { Rim = 20, Tint = 0.38 }, Load("{ \"rim\": 20 }", "{ \"tint\": 0.38 }", "light").Theme!.Glass);

    [Fact]
    public void The_users_value_wins()
    {
        var theme = Load("{ \"tint\": 0.4 }", overrides: "{ \"glass\": { \"tint\": 0.1 } }").Theme!;
        Assert.Equal(0.1, theme.Glass!.Tint);
        Assert.Equal(ThemeLayer.User, theme.OriginOf("glass.tint"));
    }

    [Theory]
    [InlineData("strength", 61)]
    [InlineData("rim", 3)]
    [InlineData("rainbow", 1.1)]
    [InlineData("pointerLight", -0.1)]
    [InlineData("edgeLight", 2)]
    [InlineData("blur", 21)]
    [InlineData("saturation", 2.1)]
    [InlineData("tint", 1.1)]
    [InlineData("elasticity", 1.1)]
    [InlineData("shadow", 1.1)]
    public void Out_of_range_is_a_readable_error(string key, double value)
    {
        var r = Load($"{{ \"{key}\": {value.ToString(System.Globalization.CultureInfo.InvariantCulture)} }}");
        Assert.False(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Error && d.Path == $"glass.{key}");
    }

    [Theory]
    [InlineData("dock")]
    [InlineData("bars")]
    [InlineData("shine")]
    public void A_theme_cannot_switch_the_lens_on(string key)
    {
        var r = Load($"{{ \"{key}\": true }}");
        Assert.True(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == $"glass.{key}");
    }
}

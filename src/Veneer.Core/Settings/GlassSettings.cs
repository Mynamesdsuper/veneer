using Veneer.Core.Themes;

namespace Veneer.Core.Settings;

/// <summary>One number of the theme's <c>glass</c> object: its range for the theme loader and its slider's step.</summary>
public sealed record GlassValue(string Key, double Min, double Max, double Step, Func<GlassStyle, double> Get, Func<GlassStyle, double, GlassStyle> With);

/// <summary>The glass values, in the order Settings shows them.</summary>
public static class GlassSettings
{
    public static IReadOnlyList<GlassValue> Values { get; } =
    [
        new("strength", 0, 60, 1, g => g.Strength, (g, v) => g with { Strength = v }),
        new("rim", 4, 80, 1, g => g.Rim, (g, v) => g with { Rim = v }),
        new("blur", 0, 20, 0.5, g => g.Blur, (g, v) => g with { Blur = v }),
        new("tint", 0, 1, 0.01, g => g.Tint, (g, v) => g with { Tint = v }),
        new("saturation", 0, 2, 0.01, g => g.Saturation, (g, v) => g with { Saturation = v }),
        new("rainbow", 0, 1, 0.01, g => g.Rainbow, (g, v) => g with { Rainbow = v }),
        new("edgeLight", 0, 1, 0.01, g => g.EdgeLight, (g, v) => g with { EdgeLight = v }),
        new("pointerLight", 0, 1, 0.01, g => g.PointerLight, (g, v) => g with { PointerLight = v }),
        new("elasticity", 0, 1, 0.01, g => g.Elasticity, (g, v) => g with { Elasticity = v }),
        new("shadow", 0, 1, 0.01, g => g.Shadow, (g, v) => g with { Shadow = v }),
    ];

    /// <summary>The rows of Settings; they belong to no surface (<see cref="SurfaceSetting.SurfaceId"/> is empty).</summary>
    public static IReadOnlyList<SurfaceSetting> For(Theme theme) =>
        [.. Values.Select(v => new SurfaceSetting("", $"glass.{v.Key}", SettingKind.Number, v.Get(theme.Glass ?? GlassStyle.Default),
            theme.OriginOf($"glass.{v.Key}"), v.Min, v.Max, v.Step))];
}

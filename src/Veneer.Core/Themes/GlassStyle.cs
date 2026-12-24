namespace Veneer.Core.Themes;

/// <summary>
/// How the lens looks (theme object <c>glass</c>, one set for all surfaces). The defaults are those of the
/// demo the author chose (docs/decisions.md), so older themes get the lens too. Lengths are in device-independent
/// pixels. Where the lens goes is the user's choice alone (<see cref="Settings.GlassSwitches"/>), never the theme's.
/// </summary>
/// <param name="Strength">How far the rim shifts the picture behind it.</param>
/// <param name="Rainbow">How much more the rim bends blue than red.</param>
/// <param name="Tint">Opacity of the surface's <c>background</c> color over the picture.</param>
/// <param name="Elasticity">How softly a moved widget follows, stretches and bounces. 0: not at all.</param>
/// <param name="Shadow">How dark the shadow around the glass is.</param>
public sealed record GlassStyle(
    double Strength = 24,
    double Rim = 42,
    double Rainbow = 0.12,
    double PointerLight = 0.9,
    double EdgeLight = 0.35,
    double Blur = 3,
    double Saturation = 1.12,
    double Tint = 0.3,
    double Elasticity = 0.6,
    double Shadow = 0.15)
{
    public static GlassStyle Default { get; } = new();
}

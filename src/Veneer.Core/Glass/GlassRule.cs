using Veneer.Core.Themes;

namespace Veneer.Core.Glass;

public enum GlassKind
{
    /// <summary>Clear glass that bends what is behind it.</summary>
    Lens,

    /// <summary>Windows' own blur.</summary>
    Frosted,

    /// <summary>No glass: the surface's background.</summary>
    Solid,
}

public static class GlassRule
{
    public static GlassKind Decide(bool blur, bool lensOn, bool lensAvailable, bool reduced) =>
        !blur || reduced ? GlassKind.Solid : lensOn && lensAvailable ? GlassKind.Lens : GlassKind.Frosted;

    /// <summary>The rim of a small surface is half its short side, and bends less by the same share.</summary>
    public static (double Rim, double Strength) Fit(GlassStyle style, double width, double height)
    {
        double rim = Math.Min(style.Rim, Math.Min(width, height) / 2);
        return (rim, style.Strength * rim / style.Rim);
    }
}

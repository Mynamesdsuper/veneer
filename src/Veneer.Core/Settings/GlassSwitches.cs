namespace Veneer.Core.Settings;

/// <summary>
/// Where the user wants the lens; off means frosted glass. The lens of a bar, a dock or one of Veneer's own windows reads
/// the screen behind it and leaves that surface out of screenshots, so these start off and no theme can turn them on.
/// </summary>
public sealed record GlassSwitches(bool Widgets, bool Bars, bool Dock, bool Windows = false)
{
    public static GlassSwitches Default { get; } = new(true, false, false);

    public static GlassSwitches AllOn { get; } = new(true, true, true, true);

    public static GlassSwitches AllOff { get; } = new(false, false, false);
}

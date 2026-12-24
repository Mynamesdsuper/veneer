using System.Text.Json.Nodes;

namespace Veneer.Core.Themes;

/// <summary>Which layer set a value: the theme itself, the selected variant, or the user's overrides.</summary>
public enum ThemeLayer
{
    Theme,
    Variant,
    User,
}

public enum Edge
{
    Top,
    Bottom,
    Left,
    Right,
}

public enum Appearance
{
    Light,
    Dark,
    System,
}

public enum IndicatorShape
{
    Dot,
    Line,
}

/// <summary>One indicator per running app, or one per open window (up to three, like macOS).</summary>
public enum IndicatorMode
{
    App,
    Window,
}

/// <summary>
/// A fully merged (theme → variant → user overrides), token-resolved and validated theme.
/// Asset paths are absolute and guaranteed to be inside <see cref="RootDirectory"/>.
/// </summary>
public sealed record Theme(
    string Id,
    string Name,
    string? Author,
    string? Version,
    string? License,
    string RootDirectory,
    WindowsSettings Windows,
    IReadOnlyDictionary<string, string> Fonts,
    IReadOnlyList<Surface> Surfaces,
    IReadOnlyDictionary<string, string> IconOverrides,
    string? IconFolder,
    IReadOnlyDictionary<string, ThemeLayer> Origins,
    PopupStyle? Menu = null,
    DesktopSurface? Desktop = null,
    GlassStyle? Glass = null)
{
    /// <summary>Where a value came from, by path (e.g. <c>surfaces[id=dock].iconSize</c>). Null when the value is a default.</summary>
    public ThemeLayer? OriginOf(string path) => Origins.TryGetValue(path, out var layer) ? layer : null;
}

/// <summary>Windows settings a theme may change. Each one is optional and the user can turn it off.</summary>
public sealed record WindowsSettings(string? Wallpaper, Appearance? Appearance, ThemeColor? AccentColor);

/// <summary>
/// Text settings. <see cref="Font"/> is a key of the theme's <c>fonts</c> map or an installed font family name.
/// <see cref="FontWeight"/> is 100–900 (400 regular, 700 bold). Null means "inherit".
/// </summary>
public sealed record TextStyle(string? Font, double? FontSize, int? FontWeight);

/// <summary>
/// <see cref="Padding"/> is the inner space at both ends of a bar; <see cref="Spacing"/> is the gap between modules.
/// Both are in device-independent pixels (1/96 inch).
/// </summary>
public sealed record SurfaceStyle(
    ThemeColor? Background,
    ThemeColor? Foreground,
    ThemeColor? Border,
    bool Blur,
    TextStyle Text,
    double Padding,
    double Spacing,
    ThemeColor? Hover = null,
    ThemeColor? Pressed = null,
    double HighlightRadius = 0,
    double HighlightInset = 2,
    ThemeColor? BorderHighlight = null);

/// <summary>
/// <see cref="BorderHighlight"/> (also on surfaces) turns the border into a vertical gradient: that color at the top,
/// <c>border</c> at the bottom, like light catching the edge of glass.
/// The look of a pop-up: the theme's menus (<c>menu</c>) or the dock's name label (<c>label</c>). A null style keeps
/// the Windows 11 look. <see cref="Highlight"/> is the background of the menu item under the mouse.
/// </summary>
public sealed record PopupStyle(
    ThemeColor? Background,
    ThemeColor? Foreground,
    ThemeColor? Border,
    bool Blur,
    double CornerRadius,
    TextStyle Text,
    double Padding,
    ThemeColor? Highlight,
    ThemeColor? HighlightForeground,
    ThemeColor? Separator,
    bool Shadow,
    ThemeColor? BorderHighlight = null);

/// <summary>
/// A module's own look. Null values inherit from the surface. <see cref="Background"/> puts the module on a tile of
/// that color, with <see cref="CornerRadius"/> corners; <see cref="Border"/> outlines that tile with a 1 px line (a
/// border alone makes a tile too).
/// </summary>
public sealed record ModuleStyle(ThemeColor? Foreground, TextStyle Text, double? Padding, ThemeColor? Background = null, double CornerRadius = 0, ThemeColor? Border = null)
{
    /// <summary>The module sits on a tile of its own.</summary>
    public bool Tiled => Background is not null || Border is not null;
}

public abstract record Surface(string Id, Edge Edge, string Monitor, SurfaceStyle Style);

/// <summary>
/// <see cref="Thickness"/> is the size across the edge in device-independent pixels: height for top/bottom bars,
/// width for left/right. A <see cref="Margin"/> above 0 makes the bar float: it keeps that distance from the screen
/// edge and from the two screen sides next to it. <see cref="DefaultPinned"/> is the pinned list of its
/// <c>apps</c> modules (kept on the surface, like a dock's, so the user's changes are one override key).
/// An <see cref="AutoHide"/> bar reserves no space and slides in when the mouse touches its screen edge.
/// </summary>
/// <summary>How the <c>tray</c> module's panel shows background apps (bar field <c>trayLayout</c>, also a user setting).</summary>
public enum TrayLayout
{
    Tiles,
    List,
    Grid,
}

public sealed record BarSurface(
    string Id,
    Edge Edge,
    string Monitor,
    SurfaceStyle Style,
    int Thickness,
    bool ReserveSpace,
    IReadOnlyList<ModuleSpec> Start,
    IReadOnlyList<ModuleSpec> Center,
    IReadOnlyList<ModuleSpec> End,
    double Margin = 0,
    double CornerRadius = 0,
    IReadOnlyList<string>? DefaultPinned = null,
    bool AutoHide = false,
    TrayLayout TrayLayout = TrayLayout.Tiles) : Surface(Id, Edge, Monitor, Style)
{
    /// <summary>The bar's <c>widgets</c> object, or the documented fallback when the theme sets none.</summary>
    public BarWidgets Widgets { get; init; } = BarWidgets.Default;

    public IEnumerable<ModuleSpec> Modules => Start.Concat(Center).Concat(End);

    /// <summary>The strip the bar takes from the screen edge: its thickness plus its margin from that edge.</summary>
    public double Strip => Thickness + Margin;
}

public sealed record DockSurface(
    string Id,
    Edge Edge,
    string Monitor,
    SurfaceStyle Style,
    int IconSize,
    Magnification Magnification,
    double CornerRadius,
    double Padding,
    RunningIndicator RunningIndicator,
    bool AutoHide,
    IReadOnlyList<string> DefaultPinned,
    double Margin,
    bool ReserveSpace,
    bool SeparateRunning,
    PopupStyle? Label = null,
    bool BounceOnLaunch = false,
    bool Downloads = false,
    bool Trash = false) : Surface(Id, Edge, Monitor, Style);

public sealed record Magnification(bool Enabled, double MaxScale, int Radius);

public sealed record RunningIndicator(IndicatorShape Shape, ThemeColor? Color, double Size, IndicatorMode Mode = IndicatorMode.App)
{
    /// <summary>How many marks a running app with <paramref name="windows"/> open windows gets.</summary>
    public int Count(int windows) => Mode == IndicatorMode.Window ? Math.Clamp(windows, 1, 3) : 1;
}

/// <summary>
/// A module in a bar. <see cref="Options"/> holds the module's own settings (already token-resolved and checked).
/// <see cref="Icon"/> is the resolved absolute path of an <c>icon</c> option; <see cref="StateIcons"/> maps a
/// state name (e.g. <c>muted</c>, <c>wifi</c>) to the resolved path of the theme's image for it.
/// </summary>
public sealed record ModuleSpec(
    string Module,
    string Path,
    string? Icon,
    IReadOnlyDictionary<string, string> StateIcons,
    ModuleStyle Style,
    JsonObject Options,
    WidgetSize? Size = null,
    string? WidgetId = null);

/// <summary>A widget's size in a bar: its width in the tile form (the bar's <see cref="BarWidgets.Sizes"/>).</summary>
public enum WidgetSize
{
    Small,
    Medium,
    Large,
}

/// <summary>Tile widths per size, in device-independent pixels.</summary>
public sealed record WidgetSizes(double Small, double Medium, double Large)
{
    public double Of(WidgetSize size) => size switch
    {
        WidgetSize.Small => Small,
        WidgetSize.Medium => Medium,
        _ => Large,
    };
}

/// <summary>
/// A bar's <c>widgets</c> object: the style of sized entries that have none of their own, the tile widths, and the
/// color of an "on" state (a running Focus timer), the color of a tile's small caption line (<see cref="Label"/>: the
/// weekday, "Focus 1/4"; default: the "on" color) and the font size of a tile's large figure (<see cref="FigureSize"/>:
/// the time, a percent; default: computed from the bar). <see cref="Default"/> is the fallback for themes without one.
/// </summary>
public sealed record BarWidgets(ModuleStyle? Style, WidgetSizes Sizes, ThemeColor? Active, ThemeColor? Label = null, double? FigureSize = null)
{
    public static readonly BarWidgets Default = new(null, new WidgetSizes(48, 160, 240), null);
}

/// <summary>The corner of the primary work area a card's position is measured from.</summary>
public enum CardAnchor
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>A desktop card's size in device-independent pixels.</summary>
public sealed record CardSize(double Width, double Height);

public sealed record CardSizes(CardSize Small, CardSize Medium, CardSize Large)
{
    public static readonly CardSizes Default = new(new(150, 150), new(316, 150), new(316, 316));

    public CardSize Of(WidgetSize size) => size switch
    {
        WidgetSize.Small => Small,
        WidgetSize.Medium => Medium,
        _ => Large,
    };
}

/// <summary>A widget on the desktop: <see cref="X"/>, <see cref="Y"/> are the distances from the two edges of <see cref="Anchor"/>.</summary>
public sealed record DesktopCard(ModuleSpec Spec, CardAnchor Anchor, double X, double Y);

/// <summary>
/// The widget cards on the desktop. Not a <see cref="Surface"/>: it has no screen edge. <see cref="Widgets"/> styles
/// the cards' text; the cards themselves are the user's.
/// </summary>
public sealed record DesktopSurface(
    string Id,
    SurfaceStyle Style,
    BarWidgets Widgets,
    CardSizes Sizes,
    double Gap,
    IReadOnlyList<DesktopCard> Cards,
    double CornerRadius);

using System.Text.Json;

namespace Veneer.Core.Themes;

/// <summary>What changed between two loads of a theme.</summary>
public static class ThemeChanges
{
    static readonly JsonSerializerOptions Options = new() { IncludeFields = false };

    /// <summary>
    /// True when the only difference is the pinned list of some docks or bars (the user pinned, unpinned or reordered
    /// an app, which writes the overrides file and reloads the theme). Then the app updates the surfaces in place
    /// instead of rebuilding every one, which would release and reserve the screen strips and resize maximized windows.
    /// </summary>
    public static bool OnlyPinnedChanged(Theme before, Theme after) => SameExcept(before, after, Unpinned);

    /// <summary>
    /// True when the only difference is the module lists of some bars (the widget catalog wrote the overrides). The
    /// bars then rebuild their content only: no screen strip is released, no maximized window moves.
    /// </summary>
    public static bool OnlyBarModulesChanged(Theme before, Theme after) =>
        SameExcept(before, after, s => s is BarSurface b ? b with { Start = [], Center = [], End = [] } : s);

    /// <summary>True when the only difference is the desktop cards: no bar or dock is touched, no strip released.</summary>
    public static bool OnlyDesktopCardsChanged(Theme before, Theme after) =>
        !SameExcept(before, after, s => s) && SameExcept(Cardless(before), Cardless(after), s => s);

    /// <summary>True when the only difference is the glass values: the surfaces draw their lens anew, nothing is rebuilt.</summary>
    public static bool OnlyGlassChanged(Theme before, Theme after) =>
        before.Glass != after.Glass && SameExcept(before with { Glass = null }, after with { Glass = null }, s => s);

    /// <summary>
    /// Whether desktop cards built from <paramref name="before"/> still look right: same theme, desktop style and text
    /// color fallback (the first bar's). The bars' and docks' own changes, the glass values and the cards themselves do not
    /// count.
    /// </summary>
    public static bool SameDesktopLook(Theme before, Theme after) =>
        TextColor(before) == TextColor(after)
        && SameExcept(Cardless(before) with { Surfaces = [], Glass = null }, Cardless(after) with { Surfaces = [], Glass = null }, s => s);

    static ThemeColor? TextColor(Theme theme) => theme.Surfaces.OfType<BarSurface>().FirstOrDefault()?.Style.Foreground;

    static Theme Cardless(Theme theme) => theme.Desktop is { } d ? theme with { Desktop = d with { Cards = [] } } : theme;

    static bool SameExcept(Theme before, Theme after, Func<Surface, Surface> ignore)
    {
        if (before.Surfaces.Count != after.Surfaces.Count)
            return false;
        if (Json(before with { Surfaces = [], Origins = NoOrigins }) != Json(after with { Surfaces = [], Origins = NoOrigins }))
            return false;
        for (int i = 0; i < before.Surfaces.Count; i++)
        {
            if (before.Surfaces[i].GetType() != after.Surfaces[i].GetType() || Json(ignore(before.Surfaces[i])) != Json(ignore(after.Surfaces[i])))
                return false;
        }

        return true;
    }

    static readonly IReadOnlyDictionary<string, ThemeLayer> NoOrigins = new Dictionary<string, ThemeLayer>();

    static Surface Unpinned(Surface s) => s switch
    {
        DockSurface d => d with { DefaultPinned = [] },
        BarSurface b => b with { DefaultPinned = [] },
        _ => s,
    };

    // Serialized with the runtime type, so DockSurface and BarSurface fields are all compared.
    static string Json(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);
}

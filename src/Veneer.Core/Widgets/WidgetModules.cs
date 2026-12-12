using System.Text.RegularExpressions;

namespace Veneer.Core.Widgets;

/// <summary>Which bar modules are widgets, which take a size, which keep data, and which a bar holds only once.</summary>
public static partial class WidgetModules
{
    /// <summary>The widgets added in block 11 (local, no network).</summary>
    public static readonly IReadOnlySet<string> New = new HashSet<string> { "date-time", "focus", "note", "quick-toggles", "photo" };

    /// <summary>Widgets with data of their own in <c>widgets.json</c>, kept under the entry's <c>id</c>.</summary>
    public static readonly IReadOnlySet<string> Stateful = new HashSet<string> { "focus", "note", "photo" };

    /// <summary>Modules that take a <c>size</c> and then show the tile form.</summary>
    public static readonly IReadOnlySet<string> Sizable = new HashSet<string>(New) { "battery", "clock" };

    /// <summary>Modules a bar holds at most once.</summary>
    public static readonly IReadOnlySet<string> OnePerBar = new HashSet<string> { "logo-menu", "active-app", "apps", "tray" };

    /// <summary>Every module the catalog offers, widgets first, then the other bar modules by name.</summary>
    public static IReadOnlyList<string> Catalog { get; } =
        [.. New.Order(), .. Veneer.Core.Themes.ThemeBinder.KnownModules.Except(New).Where(m => m != "spacer").Order()];

    [GeneratedRegex("^[a-z0-9]{6,16}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string id) => IdPattern().IsMatch(id);
}

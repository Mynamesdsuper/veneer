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

    /// <summary>
    /// The catalog's sections, in order: each catalog module in exactly one. A module the list does not name (a new
    /// one) lands in "bar".
    /// </summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<string> Modules)> Groups { get; } = GroupCatalog();

    static IReadOnlyList<(string, IReadOnlyList<string>)> GroupCatalog()
    {
        var named = new (string Group, string[] Modules)[]
        {
            ("time", ["date-time", "clock", "focus"]),
            ("notes", ["note", "photo"]),
            ("system", ["quick-toggles", "battery", "network", "volume", "tray", "show-desktop"]),
            ("bar", ["logo-menu", "active-app", "apps"]),
        };
        var rest = Catalog.Except(named.SelectMany(g => g.Modules)).ToArray();
        return [.. named.Select(g => (g.Group, (IReadOnlyList<string>)[.. g.Modules.Where(Catalog.Contains), .. g.Group == "bar" ? rest : []]))];
    }

    [GeneratedRegex("^[a-z0-9]{6,16}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string id) => IdPattern().IsMatch(id);
}

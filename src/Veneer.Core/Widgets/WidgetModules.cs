using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Veneer.Core.Themes;

namespace Veneer.Core.Widgets;

/// <summary>Which bar modules are widgets, which take a size, which keep data, and which a bar holds only once.</summary>
public static partial class WidgetModules
{
    /// <summary>The widgets added since block 11 (only <c>weather</c> uses the network).</summary>
    public static readonly IReadOnlySet<string> New = new HashSet<string> { "date-time", "focus", "note", "quick-toggles", "photo", "weather" };

    /// <summary>Widgets with data of their own in <c>widgets.json</c>, kept under the entry's <c>id</c>.</summary>
    public static readonly IReadOnlySet<string> Stateful = new HashSet<string> { "focus", "note", "photo", "weather" };

    /// <summary>The widgets a desktop card can show.</summary>
    public static readonly IReadOnlySet<string> Desktop = new HashSet<string> { "date-time", "weather", "focus" };

    /// <summary>The card sizes a desktop widget offers: date and time has no large one.</summary>
    public static IReadOnlyList<WidgetSize> DesktopSizes(string module) =>
        module == "date-time" ? [WidgetSize.Small, WidgetSize.Medium] : [WidgetSize.Small, WidgetSize.Medium, WidgetSize.Large];

    /// <summary>Desktop widgets that bars do not hold.</summary>
    public static readonly IReadOnlySet<string> DesktopOnly = new HashSet<string> { "weather" };

    /// <summary>Widgets the desktop holds at most once: a second Focus card would share the first one's id.</summary>
    public static readonly IReadOnlySet<string> OnePerDesktop = new HashSet<string> { "focus" };

    /// <summary>Modules that take a <c>size</c> and then show the tile form.</summary>
    public static readonly IReadOnlySet<string> Sizable = new HashSet<string>(New) { "battery", "clock" };

    /// <summary>Modules a bar holds at most once.</summary>
    public static readonly IReadOnlySet<string> OnePerBar = new HashSet<string> { "logo-menu", "active-app", "apps", "tray" };

    /// <summary>Every module the bar catalog offers, widgets first, then the other bar modules by name.</summary>
    public static IReadOnlyList<string> Catalog { get; } =
        [.. New.Except(DesktopOnly).Order(), .. Veneer.Core.Themes.ThemeBinder.KnownModules.Except(New).Where(m => m != "spacer").Order()];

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

    /// <summary>
    /// The id a new Focus entry takes so the profile has one timer: that of the first Focus entry in the bar lists, in
    /// order, then on the desktop. Null when there is none.
    /// </summary>
    public static string? SharedFocusId(IEnumerable<JsonArray> barLists, JsonArray desktopCards) =>
        Entries(barLists, desktopCards).Where(e => e["module"]?.ToString() == "focus").Select(IdOf)
            .FirstOrDefault(id => id is not null && IsValidId(id));

    /// <summary>Whether any entry still uses <paramref name="id"/>: its data is deleted only when none does.</summary>
    public static bool InUse(string id, IEnumerable<JsonArray> barLists, JsonArray desktopCards) =>
        Entries(barLists, desktopCards).Any(e => IdOf(e) == id);

    internal static string? IdOf(JsonObject entry) => entry["id"] is JsonValue v && v.TryGetValue(out string? id) ? id : null;

    static IEnumerable<JsonObject> Entries(IEnumerable<JsonArray> barLists, JsonArray desktopCards) =>
        barLists.Append(desktopCards).SelectMany(list => list.OfType<JsonObject>());

    [GeneratedRegex("^[a-z0-9]{6,16}$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string id) => IdPattern().IsMatch(id);
}

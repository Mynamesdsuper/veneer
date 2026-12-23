using System.Text.Json.Nodes;
using Veneer.Core.Themes;

namespace Veneer.Core.Widgets;

/// <summary>
/// Edits of the user's desktop cards, as raw JSON entries. Every edit returns a new list and leaves its input alone.
/// Cards are addressed by their <c>id</c> (the first one with it).
/// </summary>
public static class DesktopLayout
{
    /// <summary>The user's cards, else those the theme ships: an edit must not drop them.</summary>
    public static JsonArray Current(JsonObject? themeSurface, JsonObject? userSurface) =>
        BarLists.CopyOf(userSurface?["cards"] is JsonArray user ? user : themeSurface?["cards"]);

    /// <summary><paramref name="focusId"/> (see <see cref="WidgetModules.SharedFocusId"/>) applies to a Focus card only.</summary>
    public static JsonArray Add(JsonArray cards, string module, WidgetSize size, CardAnchor anchor, double x, double y, string? focusId)
    {
        var copy = BarLists.CopyOf(cards);
        if (WidgetModules.OnePerDesktop.Contains(module) && copy.OfType<JsonObject>().Any(c => c["module"]?.ToString() == module))
            return copy;
        copy.Add((JsonNode)new JsonObject
        {
            ["module"] = module,
            ["size"] = BarLayout.Name(size),
            ["id"] = module == "focus" && focusId is not null ? focusId : WidgetId.New(),
            ["anchor"] = Name(anchor),
            ["x"] = x,
            ["y"] = y,
        });
        return copy;
    }

    public static JsonArray Move(JsonArray cards, string id, CardAnchor anchor, double x, double y) => Edit(cards, id, card =>
    {
        card["anchor"] = Name(anchor);
        card["x"] = x;
        card["y"] = y;
    });

    public static JsonArray Resize(JsonArray cards, string id, WidgetSize size) => Edit(cards, id, card => card["size"] = BarLayout.Name(size));

    public static JsonArray Remove(JsonArray cards, string id)
    {
        var copy = BarLists.CopyOf(cards);
        if (Find(copy, id) is { } card)
            copy.Remove(card);
        return copy;
    }

    /// <summary>Writes the desktop surface's <c>cards</c>; every other override stays.</summary>
    public static bool Save(string overridesPath, JsonArray cards, out string? error) =>
        OverridesFile.TrySetSurfaceValue(overridesPath, "desktop", "cards", cards, out error);

    static JsonArray Edit(JsonArray cards, string id, Action<JsonObject> edit)
    {
        var copy = BarLists.CopyOf(cards);
        if (Find(copy, id) is { } card)
            edit(card);
        return copy;
    }

    static JsonObject? Find(JsonArray cards, string id) => cards.OfType<JsonObject>().FirstOrDefault(c => WidgetModules.IdOf(c) == id);

    static string Name(CardAnchor anchor) => anchor switch
    {
        CardAnchor.TopLeft => "top-left",
        CardAnchor.TopRight => "top-right",
        CardAnchor.BottomLeft => "bottom-left",
        _ => "bottom-right",
    };
}

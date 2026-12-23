using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Veneer.Core.Themes;

namespace Veneer.Core.Widgets;

/// <summary>The three module groups of a bar.</summary>
public enum BarGroup
{
    Start,
    Center,
    End,
}

/// <summary>A bar's module lists as raw JSON entries (tokens kept), as the user's overrides hold them.</summary>
public sealed record BarLists(JsonArray Start, JsonArray Center, JsonArray End)
{
    public JsonArray this[BarGroup group] => group switch
    {
        BarGroup.Start => Start,
        BarGroup.Center => Center,
        _ => End,
    };

    public BarLists Copy() => new(CopyOf(Start), CopyOf(Center), CopyOf(End));

    internal static JsonArray CopyOf(JsonNode? list) => list is JsonArray a ? (JsonArray)a.DeepClone() : [];
}

/// <summary>
/// Edits of a bar's module lists made by the widget catalog. Every edit returns new lists and leaves its input alone.
/// The lists live in the profile's overrides under the bar's surface id; once the user edits a bar, all three are the
/// user's (module lists are replaced as a whole by the theme loader), until <see cref="Reset"/>.
/// </summary>
public static class BarLayout
{
    static readonly string[] Keys = ["start", "center", "end"];

    /// <summary>
    /// The lists to edit: the user's where the overrides set any of them (a group they do not set comes from the
    /// theme), otherwise the theme's. <paramref name="themeSurface"/> is the bar in <c>ThemeLoadResult.Unresolved</c>.
    /// </summary>
    public static BarLists Current(JsonObject? themeSurface, JsonObject? userSurface)
    {
        JsonArray Pick(string key) => BarLists.CopyOf(userSurface?[key] is JsonArray user ? user : themeSurface?[key]);
        return new BarLists(Pick("start"), Pick("center"), Pick("end"));
    }

    /// <summary><paramref name="focusId"/> (see <see cref="WidgetModules.SharedFocusId"/>) applies to Focus only.</summary>
    public static BarLists Insert(BarLists lists, BarGroup group, int index, string module, WidgetSize? size, string? focusId = null)
    {
        var copy = lists.Copy();
        var entry = new JsonObject { ["module"] = module };
        if (size is { } s && WidgetModules.Sizable.Contains(module))
            entry["size"] = Name(s);
        if (WidgetModules.Stateful.Contains(module))
            entry["id"] = module == "focus" && focusId is not null ? focusId : WidgetId.New();
        var list = copy[group];
        list.Insert(Math.Clamp(index, 0, list.Count), entry);
        return copy;
    }

    /// <summary><paramref name="toIndex"/> counts in the target group after the entry left its place.</summary>
    public static BarLists Move(BarLists lists, BarGroup from, int fromIndex, BarGroup to, int toIndex)
    {
        var copy = lists.Copy();
        var source = copy[from];
        if (fromIndex < 0 || fromIndex >= source.Count)
            return copy;
        var entry = source[fromIndex];
        source.RemoveAt(fromIndex);
        var target = copy[to];
        target.Insert(Math.Clamp(toIndex, 0, target.Count), entry);
        return copy;
    }

    /// <summary><paramref name="removedId"/> is the widget id of a stateful entry, so its data can go too.</summary>
    public static BarLists Remove(BarLists lists, BarGroup group, int index, out string? removedId)
    {
        removedId = null;
        var copy = lists.Copy();
        var list = copy[group];
        if (index < 0 || index >= list.Count)
            return copy;
        if (list[index] is JsonObject o && o["module"] is JsonValue m && WidgetModules.Stateful.Contains(m.ToString())
            && o["id"] is JsonValue id && id.TryGetValue(out string? text))
            removedId = text;
        list.RemoveAt(index);
        return copy;
    }

    public static BarLists Resize(BarLists lists, BarGroup group, int index, WidgetSize size)
    {
        var copy = lists.Copy();
        var list = copy[group];
        if (index >= 0 && index < list.Count && list[index] is JsonObject o && o["module"] is JsonValue m && WidgetModules.Sizable.Contains(m.ToString()))
            o["size"] = Name(size);
        return copy;
    }

    /// <summary>
    /// The index in <paramref name="group"/>'s list of the module the bar shows at <paramref name="index"/>. The bar
    /// numbers only the modules it built (it skips unknown ones, id-less stateful ones, values left out), and it keeps
    /// the old numbers until it is rebuilt after an edit, so the number is only a hint: the entry must have the same
    /// module and id. Null when no single entry matches.
    /// </summary>
    public static int? Locate(BarLists lists, BarGroup group, int index, string module, string? id)
    {
        var list = lists[group];
        bool Same(int i) => list[i] is JsonObject o && o["module"]?.ToString() == module
            && (o["id"] is JsonValue v && v.TryGetValue(out string? entryId) ? entryId : null) == id;
        if (index >= 0 && index < list.Count && Same(index))
            return index;
        var matches = Enumerable.Range(0, list.Count).Where(Same).Take(2).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    public static bool Has(BarLists lists, string module) =>
        new[] { lists.Start, lists.Center, lists.End }.Any(l => l.OfType<JsonObject>().Any(o => o["module"] is JsonValue m && m.ToString() == module));

    /// <summary>Writes all three lists in one write; every other override stays.</summary>
    public static bool Save(string overridesPath, string surfaceId, BarLists lists, out string? error) =>
        OverridesFile.TrySetSurfaceValues(overridesPath, surfaceId,
            new Dictionary<string, JsonNode?> { ["start"] = lists.Start, ["center"] = lists.Center, ["end"] = lists.End }, out error);

    /// <summary>The theme's lists apply again. Widget data is the caller's to remove.</summary>
    public static bool Reset(string overridesPath, string surfaceId, out string? error) =>
        OverridesFile.TrySetSurfaceValues(overridesPath, surfaceId, Keys.ToDictionary(k => k, _ => (JsonNode?)null), out error);

    internal static string Name(WidgetSize size) => size.ToString().ToLowerInvariant();
}

/// <summary>Ids that keep a widget's data apart from another of the same kind.</summary>
public static class WidgetId
{
    const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>8 characters from <c>[a-z0-9]</c>: about 2.8e12 values.</summary>
    public static string New() => RandomNumberGenerator.GetString(Alphabet, 8);
}

using Veneer.Core.Settings;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Veneer.Core.Dock;
using Veneer.Core.Modules;
using Veneer.Core.Widgets;

namespace Veneer.Core.Themes;

/// <summary>Turns the merged, token-resolved JSON tree into a <see cref="Theme"/>, validating every value it reads.</summary>
internal sealed partial class ThemeBinder(string root, List<Diagnostic> diagnostics, IReadOnlyDictionary<string, ThemeLayer> origins)
{
    public static readonly IReadOnlySet<string> KnownModules =
        new HashSet<string> { "logo-menu", "active-app", "clock", "volume", "network", "battery", "spacer", "apps", "show-desktop", "tray",
            "date-time", "focus", "note", "quick-toggles", "photo", "weather" };

    static readonly HashSet<string> ReservedNames =
        ["con", "prn", "aux", "nul", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"com{i}", $"lpt{i}" })];

    // The id doubles as the install folder name, so keep it to safe characters.
    [GeneratedRegex("^[a-z0-9](?:[a-z0-9.-]{0,98}[a-z0-9])?$")]
    private static partial Regex IdPattern();

    public static bool IsValidId(string id) => IdPattern().IsMatch(id) && !ReservedNames.Contains(id.Split('.')[0]);

    bool HasErrors => diagnostics.Any(d => d.Severity == Severity.Error);

    public Theme? Bind(JsonObject o)
    {
        string? id = Str(o, "id", "", required: true);
        if (id is not null && !IdPattern().IsMatch(id))
            Error("id", "use lowercase letters, digits, '.' and '-' only (for example com.example.my-theme)");
        else if (id is not null && !IsValidId(id))
            Error("id", $"\"{id.Split('.')[0]}\" is a reserved Windows name and cannot start a theme id");
        string? name = Str(o, "name", "", required: true);
        string? author = Str(o, "author", "");
        string? version = Str(o, "version", "");
        string? license = Str(o, "license", "");

        var windowsObj = Obj(o, "windows", "");
        var windows = new WindowsSettings(
            windowsObj is null ? null : Asset(windowsObj, "wallpaper", "windows", AssetPaths.WallpaperExtensions),
            windowsObj is null ? null : Enum<Appearance>(windowsObj, "appearance", "windows"),
            windowsObj is null ? null : Color(windowsObj, "accentColor", "windows"));

        var fonts = AssetMap(Obj(o, "fonts", ""), "fonts", AssetPaths.FontExtensions, key => true, "");
        var icons = AssetMap(Obj(o, "iconOverrides", ""), "iconOverrides", AssetPaths.ImageExtensions,
            key => key.StartsWith("exe:", StringComparison.Ordinal) || key.StartsWith("aumid:", StringComparison.Ordinal) || DockModel.ExtraIconKeys.Contains(key) || WeatherIconKeys.Contains(key),
            $"use \"exe:name.exe\", \"aumid:AppUserModelId\", \"weather:<kind>\" or one of {string.Join(", ", DockModel.ExtraIconKeys)}");
        string? iconFolder = Folder(o, "iconFolder", "");
        var surfaces = Surfaces(o["surfaces"], out var desktop);

        if (HasErrors)
            return null;
        var menu = Popup(Obj(o, "menu", ""), "menu");
        if (HasErrors)
            return null;
        var glass = Glass(Obj(o, "glass", ""));
        if (HasErrors)
            return null;
        return new Theme(id!, name!, author, version, license, root, windows, fonts, surfaces, icons, iconFolder, origins, menu, desktop, glass);
    }

    /// <summary>The lens values. Where the lens goes is the user's switch: a theme that tries to say so gets a warning.</summary>
    GlassStyle? Glass(JsonObject? o)
    {
        if (o is null)
            return null;
        var glass = GlassStyle.Default;
        foreach (var value in GlassSettings.Values)
            glass = value.With(glass, Num(o, value.Key, "glass", value.Min, value.Max) ?? value.Get(glass));
        foreach (string key in o.Select(p => p.Key).Where(k => GlassSettings.Values.All(v => v.Key != k)))
            Warning(ThemeLayers.Join("glass", key), "unknown value skipped (where the lens goes is the user's choice, in Settings)");
        return glass;
    }

    /// <summary>A theme's own images for the weather card's sky icons.</summary>
    static readonly HashSet<string> WeatherIconKeys = [.. System.Enum.GetNames<Weather.WeatherKind>().Select(k => "weather:" + k.ToLowerInvariant())];

    List<Surface> Surfaces(JsonNode? node, out DesktopSurface? desktop)
    {
        desktop = null;
        (JsonObject Json, string Id, string Path)? desktopSource = null;
        var list = new List<Surface>();
        if (node is null)
            return list;
        if (node is not JsonArray array)
        {
            Error("surfaces", "must be an array");
            return list;
        }

        var seen = new HashSet<string>();
        for (int i = 0; i < array.Count; i++)
        {
            string fallbackPath = $"surfaces[{i}]";
            if (array[i] is not JsonObject s)
            {
                Error(fallbackPath, "must be an object");
                continue;
            }

            string? id = Str(s, "id", fallbackPath, required: true);
            if (id is null)
                continue;
            string p = $"surfaces[id={id}]";
            if (!seen.Add(id))
            {
                Error(p, "two surfaces have the same id");
                continue;
            }

            string? type = Str(s, "type", p, required: true);
            if (type == "desktop")
            {
                // The user's cards are saved under this id: any other one would orphan them on a theme switch.
                // The loader makes sure a surface with that id exists, and ids are unique.
                if (id != "desktop")
                    Warning(ThemeLayers.Join(p, "id"), "a theme has one desktop surface, with id \"desktop\"; skipped");
                else
                    desktopSource = (s, id, p);
                continue;
            }

            if (type is not ("bar" or "dock"))
            {
                if (type is not null)
                    Warning(ThemeLayers.Join(p, "type"), $"unknown surface type \"{type}\" skipped (it may need a newer Veneer)");
                continue;
            }

            Edge? edge = Enum<Edge>(s, "edge", p, required: true);
            if (type == "dock" && edge == Edge.Top)
                Error(ThemeLayers.Join(p, "edge"), "a dock can sit on the bottom, left or right edge, not the top");
            string monitor = Str(s, "monitor", p) ?? "primary";
            if (monitor != "primary")
            {
                Warning(ThemeLayers.Join(p, "monitor"), $"\"{monitor}\" is not supported yet, using \"primary\"");
                monitor = "primary";
            }

            var style = Style(s, p);

            if (edge is not { } e)
                continue;
            list.Add(type == "bar" ? Bar(s, p, id, e, monitor, style) : Dock(s, p, id, e, monitor, style));
        }

        if (desktopSource is { } d)
            desktop = Desktop(d.Json, d.Id, d.Path, list);
        return list;
    }

    SurfaceStyle Style(JsonObject s, string p)
    {
        var styleObj = Obj(s, "style", p);
        string sp = ThemeLayers.Join(p, "style");
        return styleObj is null
            ? new SurfaceStyle(null, null, null, false, new TextStyle(null, null, null), 0, 0)
            : new SurfaceStyle(
                Color(styleObj, "background", sp),
                Color(styleObj, "foreground", sp),
                Color(styleObj, "border", sp),
                Bool(styleObj, "blur", sp) ?? false,
                Text(styleObj, sp),
                Num(styleObj, "padding", sp, 0, 200) ?? 0,
                Num(styleObj, "spacing", sp, 0, 200) ?? 0,
                Color(styleObj, "hover", sp),
                Color(styleObj, "pressed", sp),
                Num(styleObj, "highlightRadius", sp, 0, 100) ?? 0,
                Num(styleObj, "highlightInset", sp, 0, 50) ?? 2,
                Color(styleObj, "borderHighlight", sp));
    }

    /// <summary>Without its own style, the cards look like the dock's glass, else the first horizontal bar's, else the built-in theme's.</summary>
    DesktopSurface Desktop(JsonObject s, string id, string p, List<Surface> surfaces)
    {
        if ((Str(s, "monitor", p) ?? "primary") is var monitor && monitor != "primary")
            Warning(ThemeLayers.Join(p, "monitor"), $"\"{monitor}\" is not supported yet, using \"primary\"");

        var dock = surfaces.OfType<DockSurface>().FirstOrDefault();
        var bar = surfaces.OfType<BarSurface>().FirstOrDefault(b => b.Edge is Edge.Top or Edge.Bottom);
        var glass = (Surface?)dock ?? bar;

        var sizes = CardSizes.Default;
        if (Obj(s, "sizes", p) is { } so)
        {
            string zp = ThemeLayers.Join(p, "sizes");
            CardSize One(string key, CardSize fallback)
            {
                if (Obj(so, key, zp) is not { } o)
                    return fallback;
                string op = ThemeLayers.Join(zp, key);
                return new(Num(o, "width", op, 16, 1000) ?? fallback.Width, Num(o, "height", op, 16, 1000) ?? fallback.Height);
            }

            sizes = new(One("small", sizes.Small), One("medium", sizes.Medium), One("large", sizes.Large));
        }

        return new DesktopSurface(
            id,
            s["style"] is null ? glass?.Style ?? BuiltInTheme.Theme.Desktop!.Style : Style(s, p),
            s["widgets"] is null && bar is not null ? bar.Widgets : Widgets(s, p),
            sizes,
            Num(s, "gap", p, 0, 200) ?? 16,
            Cards(s, p),
            Num(s, "cornerRadius", p, 0, 100) ?? dock?.CornerRadius ?? bar?.CornerRadius ?? (s["style"] is null ? BuiltInTheme.Theme.Desktop!.CornerRadius : 0));
    }

    /// <summary>Cards are the user's: a broken one is skipped with a warning, the rest are kept.</summary>
    List<DesktopCard> Cards(JsonObject s, string p)
    {
        var list = new List<DesktopCard>();
        string lp = ThemeLayers.Join(p, "cards");
        if (s["cards"] is not JsonArray array)
        {
            if (s["cards"] is not null)
                Warning(lp, "must be an array of cards; skipped");
            return list;
        }

        for (int i = 0; i < array.Count; i++)
        {
            int before = diagnostics.Count;
            var card = Card(array[i], $"{lp}[{i}]");
            bool broken = false;
            for (int d = before; d < diagnostics.Count; d++)
            {
                if (diagnostics[d].Severity != Severity.Error)
                    continue;
                diagnostics[d] = diagnostics[d] with { Severity = Severity.Warning };
                broken = true;
            }

            if (card is not null && !broken)
                list.Add(card);
        }

        return list;
    }

    DesktopCard? Card(JsonNode? node, string p)
    {
        if (node is not JsonObject c)
        {
            Error(p, "must be an object like { \"module\": \"date-time\" }");
            return null;
        }

        if (Str(c, "module", p, required: true) is not { } module)
            return null;
        if (!WidgetModules.Desktop.Contains(module))
        {
            Warning(ThemeLayers.Join(p, "module"), $"\"{module}\" is not a desktop widget; skipped");
            return null;
        }

        var size = Enum<WidgetSize>(c, "size", p) ?? WidgetSize.Small;
        if (!WidgetModules.DesktopSizes(module).Contains(size)) // only date and time lacks one
        {
            Warning(ThemeLayers.Join(p, "size"), "date and time has no large card; using medium");
            size = WidgetSize.Medium;
        }

        string? id = c["id"] is JsonValue v && v.TryGetValue(out string? text) && WidgetModules.IsValidId(text) ? text : null;
        if (id is null)
        {
            // Every card needs one, not only those with data: the edits address cards by id.
            Warning(ThemeLayers.Join(p, "id"), "\"id\" must be 6 to 16 lowercase letters and digits; skipped");
            return null;
        }

        ModuleOptions(module, c, p);
        var style = Obj(c, "style", p) is { } so
            ? ModuleStyleOf(so, ThemeLayers.Join(p, "style"))
            : new ModuleStyle(null, new TextStyle(null, null, null), null);
        return new DesktopCard(
            new ModuleSpec(module, p, null, new Dictionary<string, string>(), style, (JsonObject)c.DeepClone(), size, id),
            Enum<CardAnchor>(c, "anchor", p) ?? CardAnchor.TopLeft,
            Num(c, "x", p, 0, 10000) ?? 0,
            Num(c, "y", p, 0, 10000) ?? 0);
    }

    BarSurface Bar(JsonObject s, string p, string id, Edge edge, string monitor, SurfaceStyle style) => new(
        id, edge, monitor, style,
        Int(s, "thickness", p, 8, 200) ?? 28,
        Bool(s, "reserveSpace", p) ?? true,
        Modules(s, "start", p, edge),
        Modules(s, "center", p, edge),
        Modules(s, "end", p, edge),
        Num(s, "margin", p, 0, 200) ?? 0,
        Num(s, "cornerRadius", p, 0, 100) ?? 0,
        Pinned(s, p),
        Bool(s, "autoHide", p) ?? false,
        Enum<TrayLayout>(s, "trayLayout", p) ?? TrayLayout.Tiles)
    {
        Widgets = Widgets(s, p),
    };

    BarWidgets Widgets(JsonObject s, string p)
    {
        if (Obj(s, "widgets", p) is not { } w)
            return BarWidgets.Default;
        string wp = ThemeLayers.Join(p, "widgets");
        var fallback = BarWidgets.Default.Sizes;
        var sizes = Obj(w, "sizes", wp) is { } so
            ? new WidgetSizes(
                Num(so, "small", ThemeLayers.Join(wp, "sizes"), 16, 1000) ?? fallback.Small,
                Num(so, "medium", ThemeLayers.Join(wp, "sizes"), 16, 1000) ?? fallback.Medium,
                Num(so, "large", ThemeLayers.Join(wp, "sizes"), 16, 1000) ?? fallback.Large)
            : fallback;
        var style = Obj(w, "style", wp) is { } so2 ? ModuleStyleOf(so2, ThemeLayers.Join(wp, "style")) : null;
        return new BarWidgets(style, sizes, Color(w, "active", wp), Color(w, "label", wp), Num(w, "figureSize", wp, 6, 200));
    }

    ModuleStyle ModuleStyleOf(JsonObject styleObj, string sp) =>
        new(Color(styleObj, "foreground", sp), Text(styleObj, sp), Num(styleObj, "padding", sp, 0, 200),
            Color(styleObj, "background", sp), Num(styleObj, "cornerRadius", sp, 0, 100) ?? 0, Color(styleObj, "border", sp));

    DockSurface Dock(JsonObject s, string p, string id, Edge edge, string monitor, SurfaceStyle style)
    {
        var mag = Obj(s, "magnification", p);
        string mp = ThemeLayers.Join(p, "magnification");
        var ind = Obj(s, "runningIndicator", p);
        string ip = ThemeLayers.Join(p, "runningIndicator");
        return new DockSurface(
            id, edge, monitor, style,
            Int(s, "iconSize", p, 16, 256) ?? 48,
            mag is null
                ? new Magnification(false, 1.5, 3)
                : new Magnification(Bool(mag, "enabled", mp) ?? true, Num(mag, "maxScale", mp, 1, 3) ?? 1.5, Int(mag, "radius", mp, 0, 10) ?? 3),
            Num(s, "cornerRadius", p, 0, 100) ?? 0,
            Num(s, "padding", p, 0, 100) ?? 0,
            ind is null
                ? new RunningIndicator(IndicatorShape.Dot, null, 4)
                : new RunningIndicator(Enum<IndicatorShape>(ind, "shape", ip) ?? IndicatorShape.Dot, Color(ind, "color", ip), Num(ind, "size", ip, 1, 20) ?? 4,
                    Enum<IndicatorMode>(ind, "mode", ip) ?? IndicatorMode.App),
            Bool(s, "autoHide", p) ?? false,
            Pinned(s, p),
            Num(s, "margin", p, 0, 200) ?? 0,
            Bool(s, "reserveSpace", p) ?? true,
            Bool(s, "separateRunning", p) ?? true,
            Popup(Obj(s, "label", p), ThemeLayers.Join(p, "label")),
            Bool(s, "bounceOnLaunch", p) ?? false,
            Bool(s, "downloads", p) ?? false,
            Bool(s, "trash", p) ?? false);
    }

    List<ModuleSpec> Modules(JsonObject s, string key, string p, Edge edge)
    {
        var list = new List<ModuleSpec>();
        string lp = ThemeLayers.Join(p, key);
        switch (s[key])
        {
            case null:
                return list;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                {
                    string mp = $"{lp}[{i}]";
                    if (array[i] is not JsonObject m)
                    {
                        Error(mp, "must be an object like { \"module\": \"clock\" }");
                        continue;
                    }

                    string? module = Str(m, "module", mp, required: true);
                    if (module is null)
                        continue;
                    if (WidgetModules.DesktopOnly.Contains(module))
                    {
                        Warning(ThemeLayers.Join(mp, "module"), $"\"{module}\" goes only on the desktop; skipped");
                        continue;
                    }

                    if (!KnownModules.Contains(module))
                    {
                        Warning(ThemeLayers.Join(mp, "module"), $"unknown module \"{module}\" skipped (it may need a newer Veneer)");
                        continue;
                    }

                    string? icon = m["icon"] is null ? null : Asset(m, "icon", mp, AssetPaths.ImageExtensions);
                    var styleObj = Obj(m, "style", mp);
                    string sp = ThemeLayers.Join(mp, "style");
                    var style = styleObj is null
                        ? new ModuleStyle(null, new TextStyle(null, null, null), null)
                        : ModuleStyleOf(styleObj, sp);
                    ModuleOptions(module, m, mp);
                    if (!WidgetEntry(module, m, mp, edge, out var size, out string? widgetId))
                        continue;
                    var stateIcons = ModuleStates.IconStates.TryGetValue(module, out var states)
                        ? AssetMap(Obj(m, "icons", mp), ThemeLayers.Join(mp, "icons"), AssetPaths.ImageExtensions, key => states.Contains(key), $"allowed: {string.Join(", ", states)}")
                        : [];
                    list.Add(new ModuleSpec(module, mp, icon, stateIcons, style, (JsonObject)m.DeepClone(), size, widgetId));
                }

                return list;
            default:
                Error(lp, "must be an array of modules");
                return list;
        }
    }

    static readonly Dictionary<string, int> FontWeights = new()
    {
        ["thin"] = 100, ["extralight"] = 200, ["light"] = 300, ["regular"] = 400, ["medium"] = 500,
        ["semibold"] = 600, ["bold"] = 700, ["extrabold"] = 800, ["black"] = 900,
    };

    TextStyle Text(JsonObject style, string p)
    {
        int? weight = null;
        if (Str(style, "fontWeight", p) is { } w)
        {
            if (FontWeights.TryGetValue(w, out int n))
                weight = n;
            else
                Error(ThemeLayers.Join(p, "fontWeight"), $"\"{w}\" is not valid (allowed: {string.Join(", ", FontWeights.Keys)})");
        }

        string? font = Str(style, "font", p);
        // WPF reads anything with these characters as a place to load fonts from, which may be another PC.
        if (font?.IndexOfAny(['\\', '/', ':', '#']) >= 0)
        {
            Error(ThemeLayers.Join(p, "font"), $"\"{font}\" is not a key of \"fonts\" or the name of an installed font");
            font = null;
        }

        return new TextStyle(font, Num(style, "fontSize", p, 4, 200), weight);
    }

    PopupStyle? Popup(JsonObject? o, string p) => o is null ? null : new PopupStyle(
        Color(o, "background", p),
        Color(o, "foreground", p),
        Color(o, "border", p),
        Bool(o, "blur", p) ?? false,
        Num(o, "cornerRadius", p, 0, 50) ?? 0,
        Text(o, p),
        Num(o, "padding", p, 0, 100) ?? 4,
        Color(o, "highlight", p),
        Color(o, "highlightForeground", p),
        Color(o, "separator", p),
        Bool(o, "shadow", p) ?? true,
        Color(o, "borderHighlight", p));

    /// <summary>Checks the options each module understands. A new module adds its case here and its view in the app.</summary>
    /// <summary>
    /// The widget keys of a module entry: <c>size</c> (only on <see cref="WidgetModules.Sizable"/> modules; the spacer's
    /// own <c>size</c> is a number) and <c>id</c> (required on <see cref="WidgetModules.Stateful"/> ones). False skips
    /// the entry: a stateful widget without a valid id, or a sized entry on a vertical bar.
    /// </summary>
    bool WidgetEntry(string module, JsonObject m, string p, Edge edge, out WidgetSize? size, out string? widgetId)
    {
        size = null;
        widgetId = null;
        if (m["size"] is not null && module != "spacer")
        {
            if (!WidgetModules.Sizable.Contains(module))
                Warning(ThemeLayers.Join(p, "size"), $"\"{module}\" has no sizes; ignored");
            else if (Enum<WidgetSize>(m, "size", p) is { } s)
            {
                if (edge is Edge.Left or Edge.Right)
                {
                    Warning(ThemeLayers.Join(p, "size"), "widgets with a size go only in top and bottom bars; skipped");
                    return false;
                }

                size = s;
            }
        }

        if (WidgetModules.Stateful.Contains(module))
        {
            string? id = m["id"] is JsonValue v && v.TryGetValue(out string? text) ? text : null;
            if (id is null || !WidgetModules.IsValidId(id))
            {
                Warning(ThemeLayers.Join(p, "id"), $"\"{module}\" needs an \"id\" of 6 to 16 lowercase letters and digits, to keep its data; skipped");
                return false;
            }

            widgetId = id;
        }

        return true;
    }

    void ModuleOptions(string module, JsonObject m, string p)
    {
        switch (module)
        {
            case "clock":
                DateFormat(m, "format", p);
                break;
            case "spacer":
                Num(m, "size", p, 0, 1000);
                break;
            case "date-time":
                DateFormat(m, "dateFormat", p);
                DateFormat(m, "timeFormat", p);
                break;
            case "focus":
                Int(m, "focusMinutes", p, 1, 180);
                Int(m, "breakMinutes", p, 1, 60);
                Int(m, "rounds", p, 1, 12);
                break;
            case "photo":
                Int(m, "intervalMinutes", p, 1, 1440);
                break;
            case "logo-menu":
                if (Obj(m, "badge", p) is { } badge)
                {
                    string bp = ThemeLayers.Join(p, "badge");
                    Color(badge, "color", bp);
                    Num(badge, "size", bp, 2, 32);
                }

                break;
            case "active-app":
                Str(m, "desktopName", p);
                if (Obj(m, "names", p) is { } names && names.Any(kv => kv.Value is not JsonValue v || v.GetValueKind() != JsonValueKind.String))
                    Error(ThemeLayers.Join(p, "names"), "must map exe names to display names, e.g. { \"explorer.exe\": \"Files\" }");
                break;
            case "volume":
            case "battery":
                Bool(m, "showPercent", p);
                break;
            case "tray":
                Int(m, "columns", p, 1, 12);
                Int(m, "iconSize", p, 12, 64);
                break;
            case "apps":
                Int(m, "iconSize", p, 12, 64);
                Num(m, "itemPadding", p, 0, 50);
                Bool(m, "separateRunning", p);
                if (Obj(m, "runningIndicator", p) is { } ind)
                {
                    string ip = ThemeLayers.Join(p, "runningIndicator");
                    Enum<IndicatorShape>(ind, "shape", ip);
                    Color(ind, "color", ip);
                    Num(ind, "size", ip, 1, 20);
                }

                break;
        }
    }

    Dictionary<string, string> AssetMap(JsonObject? map, string p, IReadOnlySet<string> extensions, Func<string, bool> validKey, string keyHint)
    {
        var result = new Dictionary<string, string>();
        if (map is null)
            return result;
        foreach (var (key, _) in map)
        {
            if (!validKey(key))
            {
                Warning(ThemeLayers.Join(p, key), $"key ignored ({keyHint})");
                continue;
            }

            if (Asset(map, key, p, extensions) is { } full)
                result[key] = full;
        }

        return result;
    }

    // ----- typed readers: each one reports its own errors and returns null when the value is missing or invalid -----

    JsonObject? Obj(JsonObject o, string key, string p)
    {
        var node = o[key];
        if (node is null || node is JsonObject)
            return node as JsonObject;
        Error(ThemeLayers.Join(p, key), "must be an object");
        return null;
    }

    JsonValue? Value(JsonObject o, string key, string p, JsonValueKind kind, string expected, bool required)
    {
        string path = ThemeLayers.Join(p, key);
        var node = o[key];
        if (node is null)
        {
            if (required)
                Error(path, "is required");
            return null;
        }

        if (node is JsonValue v && (v.GetValueKind() == kind || (kind == JsonValueKind.True && v.GetValueKind() == JsonValueKind.False)))
            return v;
        Error(path, $"must be {expected}");
        return null;
    }

    string? Str(JsonObject o, string key, string p, bool required = false) =>
        Value(o, key, p, JsonValueKind.String, "a string", required)?.GetValue<string>();

    bool? Bool(JsonObject o, string key, string p) =>
        Value(o, key, p, JsonValueKind.True, "true or false", false)?.GetValue<bool>();

    double? Num(JsonObject o, string key, string p, double min, double max)
    {
        if (Value(o, key, p, JsonValueKind.Number, "a number", false) is not { } v)
            return null;
        if (!v.TryGetValue(out double n) || !double.IsFinite(n))
        {
            Error(ThemeLayers.Join(p, key), $"{v.ToJsonString()} is not a usable number");
            return null;
        }

        if (n >= min && n <= max)
            return n;
        Error(ThemeLayers.Join(p, key), $"{n} is out of range ({min}–{max})");
        return null;
    }

    int? Int(JsonObject o, string key, string p, int min, int max)
    {
        if (Num(o, key, p, min, max) is not { } n)
            return null;
        if (n == Math.Floor(n))
            return (int)n;
        Error(ThemeLayers.Join(p, key), $"{n} must be a whole number");
        return null;
    }

    ThemeColor? Color(JsonObject o, string key, string p)
    {
        if (Str(o, key, p) is not { } text)
            return null;
        if (ThemeColor.TryParse(text, out var color))
            return color;
        Error(ThemeLayers.Join(p, key), $"\"{text}\" is not a color: use #RRGGBB or #AARRGGBB");
        return null;
    }

    T? Enum<T>(JsonObject o, string key, string p, bool required = false) where T : struct, Enum
    {
        if (Str(o, key, p, required) is not { } text)
            return null;
        foreach (T value in System.Enum.GetValues<T>())
        {
            if (string.Equals(JsonName(value.ToString()), text, StringComparison.OrdinalIgnoreCase))
                return value;
        }

        string allowed = string.Join(", ", System.Enum.GetNames<T>().Select(JsonName));
        Error(ThemeLayers.Join(p, key), $"\"{text}\" is not valid (allowed: {allowed})");
        return null;
    }

    // TopLeft is written "top-left"; one-word names are just lowercased.
    static string JsonName(string name) => JsonNamingPolicy.KebabCaseLower.ConvertName(name);

    List<string> StringList(JsonObject o, string key, string p)
    {
        var list = new List<string>();
        string path = ThemeLayers.Join(p, key);
        switch (o[key])
        {
            case null:
                break;
            case JsonArray a when a.All(n => n is JsonValue v && v.GetValueKind() == JsonValueKind.String):
                list.AddRange(a.Select(n => n!.GetValue<string>()));
                break;
            default:
                Error(path, "must be an array of strings");
                break;
        }

        return list;
    }

    // Showing a pinned app reads its icon and a click starts it: a theme may only name an app, the user may pin any path.
    List<string> Pinned(JsonObject s, string p)
    {
        var list = StringList(s, "defaultPinned", p);
        string path = ThemeLayers.Join(p, "defaultPinned");
        if (origins.GetValueOrDefault(path) == ThemeLayer.User)
            return list;
        foreach (string entry in list.Where(e => !DockModel.IsPlainApp(e)))
            Warning(path, $"\"{entry}\" skipped: a theme can pin an exe file name, an AppUserModelID, \"ms-settings:\" or \"{DockModel.Separator}\"");
        return [.. list.Where(DockModel.IsPlainApp)];
    }

    /// <summary>A theme file. Unsafe paths are errors; a missing file is only a warning and the value is dropped.</summary>
    string? Asset(JsonObject o, string key, string p, IReadOnlySet<string> extensions)
    {
        if (Str(o, key, p) is not { } relative)
            return null;
        string path = ThemeLayers.Join(p, key);
        if (!AssetPaths.TryResolve(root, relative, extensions, out string full, out string error))
        {
            Error(path, $"\"{relative}\": {error}");
            return null;
        }

        if (File.Exists(full))
            return full;
        Warning(path, $"\"{relative}\" not found in the theme folder, ignored");
        return null;
    }

    string? Folder(JsonObject o, string key, string p)
    {
        if (Str(o, key, p) is not { } relative)
            return null;
        string path = ThemeLayers.Join(p, key);
        if (!AssetPaths.TryResolve(root, relative, null, out string full, out string error))
        {
            Error(path, $"\"{relative}\": {error}");
            return null;
        }

        if (Directory.Exists(full))
            return full;
        Warning(path, $"folder \"{relative}\" not found in the theme, ignored");
        return null;
    }

    void DateFormat(JsonObject m, string key, string p)
    {
        if (Str(m, key, p) is not { } format)
            return;
        try
        {
            _ = DateTime.Now.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            Error(ThemeLayers.Join(p, key), $"\"{format}\" is not a valid date/time format");
        }
    }

    void Error(string path, string message) => diagnostics.Add(Diagnostic.Error(path, message));

    void Warning(string path, string message) => diagnostics.Add(Diagnostic.Warning(path, message));
}

using System.Text.Json.Nodes;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

public class BarLayoutTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "veneer-tests", Guid.NewGuid().ToString("N"));

    string FilePath => Path.Combine(dir, "profile", "overrides.json");

    public void Dispose()
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }

    static JsonObject ThemeBar() => JsonNode.Parse("""
        { "id": "menubar", "type": "bar", "thickness": 24,
          "start": [ { "module": "logo-menu", "icon": "$logo" } ],
          "center": [],
          "end": [ { "module": "volume" }, { "module": "clock", "style": { "background": "$tile" } } ] }
        """)!.AsObject();

    static string[] Modules(JsonArray list) => list.Select(n => (string)n!["module"]!).ToArray();

    static BarLists Sample() => BarLayout.Current(ThemeBar(), null);

    [Fact]
    public void First_edit_copies_theme_lists_with_tokens()
    {
        var l = Sample();
        Assert.Equal(["logo-menu"], Modules(l.Start));
        Assert.Empty(l.Center);
        Assert.Equal("$tile", (string?)l.End[1]!["style"]!["background"]);
        Assert.Equal("$logo", (string?)l.Start[0]!["icon"]);
    }

    [Fact]
    public void Current_mixes_user_and_theme_groups()
    {
        var user = JsonNode.Parse("""{ "id": "menubar", "end": [ { "module": "battery" } ] }""")!.AsObject();
        var l = BarLayout.Current(ThemeBar(), user);
        Assert.Equal(["logo-menu"], Modules(l.Start));
        Assert.Equal(["battery"], Modules(l.End));
    }

    [Fact]
    public void Current_does_not_share_nodes_with_its_sources()
    {
        var theme = ThemeBar();
        var l = BarLayout.Current(theme, null);
        l.End.Clear();
        Assert.Equal(2, theme["end"]!.AsArray().Count);
    }

    [Fact]
    public void Insert_gives_stateful_widgets_an_id()
    {
        var l = BarLayout.Insert(Sample(), BarGroup.Center, 0, "note", WidgetSize.Medium);
        var entry = l.Center[0]!.AsObject();
        Assert.Equal("note", (string?)entry["module"]);
        Assert.Equal("medium", (string?)entry["size"]);
        Assert.True(WidgetModules.IsValidId((string)entry["id"]!));
    }

    [Fact]
    public void Insert_gives_no_id_to_stateless_widgets_and_no_size_when_null()
    {
        var entry = BarLayout.Insert(Sample(), BarGroup.End, 0, "volume", null).End[0]!.AsObject();
        Assert.False(entry.ContainsKey("id"));
        Assert.False(entry.ContainsKey("size"));
    }

    [Fact]
    public void Insert_clamps_index()
    {
        var l = BarLayout.Insert(Sample(), BarGroup.End, 99, "date-time", WidgetSize.Small);
        Assert.Equal(["volume", "clock", "date-time"], Modules(l.End));
        l = BarLayout.Insert(l, BarGroup.End, -5, "battery", null);
        Assert.Equal("battery", Modules(l.End)[0]);
    }

    [Fact]
    public void Edits_leave_the_input_unchanged()
    {
        var before = Sample();
        _ = BarLayout.Insert(before, BarGroup.End, 0, "battery", null);
        Assert.Equal(2, before.End.Count);
    }

    [Fact]
    public void Move_between_groups()
    {
        var l = BarLayout.Move(Sample(), BarGroup.End, 1, BarGroup.Start, 1);
        Assert.Equal(["logo-menu", "clock"], Modules(l.Start));
        Assert.Equal(["volume"], Modules(l.End));
    }

    [Fact]
    public void Move_inside_a_group_counts_the_target_after_removal()
    {
        var l = BarLayout.Insert(Sample(), BarGroup.End, 2, "battery", null); // volume, clock, battery
        l = BarLayout.Move(l, BarGroup.End, 0, BarGroup.End, 2);
        Assert.Equal(["clock", "battery", "volume"], Modules(l.End));
    }

    [Fact]
    public void Remove_returns_widget_id()
    {
        var l = BarLayout.Insert(Sample(), BarGroup.End, 0, "photo", WidgetSize.Large);
        string id = (string)l.End[0]!["id"]!;
        l = BarLayout.Remove(l, BarGroup.End, 0, out string? removed);
        Assert.Equal(id, removed);
        Assert.Equal(["volume", "clock"], Modules(l.End));
        _ = BarLayout.Remove(l, BarGroup.End, 0, out removed);
        Assert.Null(removed);
    }

    [Fact]
    public void Resize_sets_size_on_sizable_modules()
    {
        var l = BarLayout.Resize(Sample(), BarGroup.End, 1, WidgetSize.Large);
        Assert.Equal("large", (string?)l.End[1]!["size"]);
    }

    [Fact]
    public void Resize_ignored_for_apps()
    {
        var l = BarLayout.Insert(Sample(), BarGroup.Center, 0, "apps", null);
        l = BarLayout.Resize(l, BarGroup.Center, 0, WidgetSize.Large);
        Assert.False(l.Center[0]!.AsObject().ContainsKey("size"));
    }

    [Fact]
    public void Has_finds_a_module_in_any_group()
    {
        Assert.True(BarLayout.Has(Sample(), "logo-menu"));
        Assert.False(BarLayout.Has(Sample(), "tray"));
    }

    [Fact]
    public void Save_writes_three_keys_in_one_write_and_keeps_other_overrides()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "surfaces": [ { "id": "menubar", "thickness": 30 }, { "id": "dock", "iconSize": 56 } ] }""");

        var l = BarLayout.Insert(Sample(), BarGroup.Center, 0, "focus", WidgetSize.Medium);
        Assert.True(BarLayout.Save(FilePath, "menubar", l, out string? error), error);

        var root = JsonNode.Parse(File.ReadAllText(FilePath))!;
        var menubar = root["surfaces"]![0]!.AsObject();
        Assert.Equal(30, (int)menubar["thickness"]!);
        Assert.Equal(["logo-menu"], Modules(menubar["start"]!.AsArray()));
        Assert.Equal(["focus"], Modules(menubar["center"]!.AsArray()));
        Assert.Equal(["volume", "clock"], Modules(menubar["end"]!.AsArray()));
        Assert.Equal(56, (int)root["surfaces"]![1]!["iconSize"]!);
    }

    [Fact]
    public void Reset_removes_only_the_lists()
    {
        Assert.True(BarLayout.Save(FilePath, "menubar", Sample(), out _));
        Assert.True(OverridesFile.TrySetSurfaceValue(FilePath, "menubar", "thickness", 30, out _));

        Assert.True(BarLayout.Reset(FilePath, "menubar", out string? error), error);

        var menubar = JsonNode.Parse(File.ReadAllText(FilePath))!["surfaces"]![0]!.AsObject();
        Assert.False(menubar.ContainsKey("start"));
        Assert.False(menubar.ContainsKey("center"));
        Assert.False(menubar.ContainsKey("end"));
        Assert.Equal(30, (int)menubar["thickness"]!);
    }

    [Fact]
    public void Read_surface_returns_the_user_entry_or_null()
    {
        Assert.Null(OverridesFile.ReadSurface(FilePath, "menubar"));
        Assert.True(BarLayout.Save(FilePath, "menubar", Sample(), out _));
        Assert.Equal(["logo-menu"], Modules(OverridesFile.ReadSurface(FilePath, "menubar")!["start"]!.AsArray()));
    }

    [Fact]
    public void Read_surface_with_a_duplicate_key_is_null_not_a_crash()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "surfaces": [ { "id": "menubar", "start": [], "start": [] } ] }""");
        Assert.Null(OverridesFile.ReadSurface(FilePath, "menubar"));
    }

    static BarLists Lists(string endJson) =>
        new([], [], System.Text.Json.Nodes.JsonNode.Parse(endJson)!.AsArray());

    [Fact]
    public void Locate_keeps_a_matching_index() =>
        Assert.Equal(1, BarLayout.Locate(Lists("""[{"module":"clock"},{"module":"note","id":"note01"}]"""), BarGroup.End, 1, "note", "note01"));

    [Fact]
    public void Locate_finds_the_entry_after_a_skipped_one()
    {
        // The bar skipped the id-less note, so it numbers the clock 0; the list has it at 1.
        var lists = Lists("""[{"module":"note"},{"module":"clock"},{"module":"focus","id":"focus01"}]""");
        Assert.Equal(1, BarLayout.Locate(lists, BarGroup.End, 0, "clock", null));
        Assert.Equal(2, BarLayout.Locate(lists, BarGroup.End, 1, "focus", "focus01"));
    }

    [Fact]
    public void Locate_refuses_an_ambiguous_entry() =>
        Assert.Null(BarLayout.Locate(Lists("""[{"module":"note"},{"module":"clock"},{"module":"clock"}]"""), BarGroup.End, 0, "clock", null));

    [Fact]
    public void Locate_refuses_a_missing_entry() =>
        Assert.Null(BarLayout.Locate(Lists("""[{"module":"clock"}]"""), BarGroup.End, 0, "focus", "focus01"));

    [Fact]
    public void Ids_are_unique_over_10000()
    {
        var ids = Enumerable.Range(0, 10000).Select(_ => WidgetId.New()).ToHashSet();
        Assert.Equal(10000, ids.Count);
        Assert.All(ids, id => Assert.True(WidgetModules.IsValidId(id)));
    }
}

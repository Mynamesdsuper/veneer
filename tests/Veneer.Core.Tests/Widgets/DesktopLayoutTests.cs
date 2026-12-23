using System.Text.Json.Nodes;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

public class DesktopLayoutTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "veneer-tests", Guid.NewGuid().ToString("N"));

    string FilePath => Path.Combine(dir, "profile", "overrides.json");

    public void Dispose()
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }

    static JsonArray Cards(string json) => JsonNode.Parse(json)!.AsArray();

    static JsonObject Card(JsonArray cards, int i) => cards[i]!.AsObject();

    [Fact]
    public void Current_starts_from_the_theme_cards_until_the_user_has_a_list()
    {
        var theme = new JsonObject { ["cards"] = new JsonArray(new JsonObject { ["module"] = "date-time" }) };
        Assert.Single(DesktopLayout.Current(theme, null));
        Assert.Single(DesktopLayout.Current(theme, new JsonObject { ["id"] = "desktop" }));
        Assert.Empty(DesktopLayout.Current(theme, new JsonObject { ["cards"] = new JsonArray() }));
    }

    [Fact]
    public void Current_is_a_copy_of_the_users_cards_or_empty()
    {
        Assert.Empty(DesktopLayout.Current(null, null));
        var user = JsonNode.Parse("""{ "id": "desktop", "cards": [ { "module": "weather", "id": "abc123" } ] }""")!.AsObject();
        var cards = DesktopLayout.Current(null, user);
        cards.Clear();
        Assert.Single(user["cards"]!.AsArray());
    }

    [Fact]
    public void Add_places_card_with_id_and_position()
    {
        JsonArray before = [];
        var cards = DesktopLayout.Add(before, "date-time", WidgetSize.Medium, CardAnchor.BottomRight, 16, 32, "abc123");
        Assert.Empty(before);
        var card = Card(cards, 0);
        Assert.Equal("date-time", (string?)card["module"]);
        Assert.Equal("medium", (string?)card["size"]);
        Assert.Equal("bottom-right", (string?)card["anchor"]);
        Assert.Equal(16, (double)card["x"]!);
        Assert.Equal(32, (double)card["y"]!);
        Assert.True(WidgetModules.IsValidId((string)card["id"]!));
        Assert.NotEqual("abc123", (string?)card["id"]); // the shared id is Focus's only
    }

    [Fact]
    public void Second_focus_card_is_refused()
    {
        var cards = DesktopLayout.Add([], "focus", WidgetSize.Small, CardAnchor.TopLeft, 0, 0, null);
        var again = DesktopLayout.Add(cards, "focus", WidgetSize.Large, CardAnchor.TopRight, 0, 0, null);
        Assert.NotSame(cards, again);
        Assert.True(JsonNode.DeepEquals(cards, again));
    }

    [Fact]
    public void Move_resize_remove_address_by_id()
    {
        var cards = DesktopLayout.Add([], "weather", WidgetSize.Small, CardAnchor.TopLeft, 0, 0, null);
        cards = DesktopLayout.Add(cards, "date-time", WidgetSize.Small, CardAnchor.TopLeft, 0, 0, null);
        string id = (string)Card(cards, 1)["id"]!;

        var moved = DesktopLayout.Move(cards, id, CardAnchor.TopRight, 8, 24);
        Assert.Equal("top-right", (string?)Card(moved, 1)["anchor"]);
        Assert.Equal(8, (double)Card(moved, 1)["x"]!);
        Assert.Equal(24, (double)Card(moved, 1)["y"]!);
        Assert.Equal("top-left", (string?)Card(moved, 0)["anchor"]);
        Assert.Equal("top-left", (string?)Card(cards, 1)["anchor"]);

        Assert.Equal("medium", (string?)Card(DesktopLayout.Resize(cards, id, WidgetSize.Medium), 1)["size"]);

        var left = DesktopLayout.Remove(cards, id);
        Assert.Equal("weather", (string?)Card(Assert.IsType<JsonArray>(left), 0)["module"]);
        Assert.Single(left);
        Assert.Equal(2, DesktopLayout.Remove(cards, "nosuch1").Count);
    }

    [Fact]
    public void Second_focus_takes_the_existing_id()
    {
        var bar = Cards("""[ { "module": "clock" }, { "module": "focus", "id": "abc123" } ]""");
        var cards = DesktopLayout.Add([], "focus", WidgetSize.Small, CardAnchor.TopLeft, 0, 0, WidgetModules.SharedFocusId([bar], []));
        Assert.Equal("abc123", (string?)Card(cards, 0)["id"]);

        var desktop = Cards("""[ { "module": "focus", "id": "def456" } ]""");
        var lists = BarLayout.Insert(new BarLists([], [], []), BarGroup.End, 0, "focus", null, WidgetModules.SharedFocusId([[]], desktop));
        Assert.Equal("def456", (string?)lists.End[0]!["id"]);
    }

    [Fact]
    public void Removing_one_focus_view_keeps_data_while_another_uses_it()
    {
        var bar = Cards("""[ { "module": "focus", "id": "abc123" } ]""");
        var cards = Cards("""[ { "module": "focus", "id": "abc123" } ]""");
        Assert.True(WidgetModules.InUse("abc123", [bar], DesktopLayout.Remove(cards, "abc123")));
        Assert.True(WidgetModules.InUse("abc123", [[]], cards));
        Assert.False(WidgetModules.InUse("abc123", [[]], []));
    }

    [Fact]
    public void Different_existing_focus_ids_are_left_alone()
    {
        var first = Cards("""[ { "module": "focus", "id": "BAD" }, { "module": "focus", "id": "abc123" } ]""");
        var second = Cards("""[ { "module": "focus", "id": "def456" } ]""");
        var desktop = Cards("""[ { "module": "focus", "id": "ghi789" } ]""");
        Assert.Equal("abc123", WidgetModules.SharedFocusId([first, second], desktop));
        var lists = BarLayout.Insert(new BarLists(first, [], []), BarGroup.Start, 2, "focus", null, "abc123");
        Assert.Equal("BAD", (string?)lists.Start[0]!["id"]);
        Assert.Equal("ghi789", (string?)desktop[0]!["id"]);
        Assert.Equal("def456", (string?)second[0]!["id"]);
        Assert.Null(WidgetModules.SharedFocusId([[]], []));
    }

    [Fact]
    public void Save_writes_only_the_desktop_cards()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "variant": "dark", "surfaces": [ { "id": "dock", "iconSize": 56 } ] }""");
        var cards = DesktopLayout.Add([], "weather", WidgetSize.Small, CardAnchor.TopLeft, 0, 0, null);

        Assert.True(DesktopLayout.Save(FilePath, cards, out string? error), error);

        var root = JsonNode.Parse(File.ReadAllText(FilePath))!;
        Assert.Equal("dark", (string?)root["variant"]);
        Assert.Equal("""{"id":"dock","iconSize":56}""", root["surfaces"]![0]!.ToJsonString());
        var desktop = root["surfaces"]![1]!.AsObject();
        Assert.Equal(["id", "cards"], desktop.Select(p => p.Key));
        Assert.Equal("desktop", (string?)desktop["id"]);
        Assert.True(JsonNode.DeepEquals(cards, desktop["cards"]));
    }
}

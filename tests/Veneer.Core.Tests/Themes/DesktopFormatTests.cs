using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Themes;

public class DesktopFormatTests
{
    static ThemeLoadResult Load(string json, string? overrides = null)
    {
        using var t = new TempTheme(json, TempTheme.SampleAssets);
        return ThemeLoader.LoadFromJson(json, t.Root, null, overrides);
    }

    static string Replace(string from, string to)
    {
        Assert.Contains(from, TempTheme.Sample);
        return TempTheme.Sample.Replace(from, to);
    }

    static string WithSurface(string surface) => Replace("\"surfaces\": [", $"\"surfaces\": [ {surface},");

    static ThemeLoadResult WithCards(string cards) => Load(WithSurface($"{{ \"id\": \"desktop\", \"type\": \"desktop\", \"cards\": [ {cards} ] }}"));

    const string Good = "{ \"module\": \"weather\", \"id\": \"keep01\" }";

    static void AssertSkipped(ThemeLoadResult r, string path)
    {
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == path);
        Assert.Equal("keep01", Assert.Single(r.Theme!.Desktop!.Cards).Spec.WidgetId);
    }

    [Fact]
    public void Desktop_surface_binds_style_sizes_gap_cards()
    {
        var r = Load(WithSurface("""
            { "id": "desktop", "type": "desktop", "style": { "background": "#FF112233", "blur": true }, "cornerRadius": 22,
              "widgets": { "figureSize": 30 }, "sizes": { "small": { "width": 100, "height": 110 }, "large": { "height": 400 } }, "gap": 8,
              "cards": [ { "module": "date-time", "id": "date01", "size": "medium", "anchor": "bottom-right", "x": 24, "y": 32 },
                         { "module": "focus", "id": "abc123", "size": "large" } ] }
            """));
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Empty(r.Diagnostics);
        var d = r.Theme!.Desktop!;
        Assert.Equal("desktop", d.Id);
        Assert.True(d.Style.Blur);
        Assert.Equal(22, d.CornerRadius);
        Assert.Equal(30, d.Widgets.FigureSize);
        Assert.Equal(new CardSizes(new CardSize(100, 110), new CardSize(316, 150), new CardSize(316, 400)), d.Sizes);
        Assert.Equal(new CardSize(316, 150), d.Sizes.Of(WidgetSize.Medium));
        Assert.Equal(8, d.Gap);
        Assert.Equal(2, d.Cards.Count);
        Assert.Equal(("date-time", WidgetSize.Medium, CardAnchor.BottomRight, 24d, 32d),
            (d.Cards[0].Spec.Module, d.Cards[0].Spec.Size!.Value, d.Cards[0].Anchor, d.Cards[0].X, d.Cards[0].Y));
        Assert.Equal(("abc123", WidgetSize.Large, CardAnchor.TopLeft), (d.Cards[1].Spec.WidgetId, d.Cards[1].Spec.Size!.Value, d.Cards[1].Anchor));
        Assert.DoesNotContain(r.Theme.Surfaces, s => s.Id == "desktop");
    }

    [Fact]
    public void Theme_without_desktop_surface_keeps_user_cards()
    {
        var r = Load(TempTheme.Sample, """{ "surfaces": [ { "id": "desktop", "cards": [ { "module": "weather", "id": "abc123", "size": "small" } ] } ] }""");
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Empty(r.Diagnostics);
        Assert.Empty(r.OrphanOverrides);
        Assert.Single(r.Theme!.Desktop!.Cards);
        Assert.Equal(CardSizes.Default, r.Theme.Desktop.Sizes);
        Assert.Equal(16, r.Theme.Desktop.Gap);
    }

    [Theory]
    [InlineData("note")]
    [InlineData("apps")]
    [InlineData("nope")]
    public void Card_with_unknown_or_bar_only_module_is_skipped_with_warning(string module) =>
        AssertSkipped(WithCards($"{{ \"module\": \"{module}\", \"id\": \"abc123\" }}, {Good}"), "surfaces[id=desktop].cards[0].module");

    [Theory]
    [InlineData("{ \"module\": \"focus\" }")]
    [InlineData("{ \"module\": \"weather\", \"id\": \"Bad id!\" }")]
    public void Stateful_card_without_id_is_skipped_with_warning(string card) =>
        AssertSkipped(WithCards($"{card}, {Good}"), "surfaces[id=desktop].cards[0].id");

    [Theory]
    [InlineData("{ \"module\": \"date-time\" }")]
    [InlineData("{ \"module\": \"date-time\", \"id\": \"Bad id!\" }")]
    public void Card_without_id_is_skipped_with_warning(string card) =>
        AssertSkipped(WithCards($"{card}, {Good}"), "surfaces[id=desktop].cards[0].id");

    [Fact]
    public void Card_id_binds_on_a_stateless_module()
    {
        var r = WithCards("{ \"module\": \"date-time\", \"id\": \"abc123\" }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal("abc123", r.Theme!.Desktop!.Cards[0].Spec.WidgetId);
    }

    [Fact]
    public void Large_date_time_card_is_a_warning_and_becomes_medium()
    {
        var r = WithCards("{ \"module\": \"date-time\", \"id\": \"abc123\", \"size\": \"large\" }");
        Assert.True(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=desktop].cards[0].size");
        Assert.Equal(WidgetSize.Medium, r.Theme!.Desktop!.Cards[0].Spec.Size);
    }

    [Theory]
    [InlineData("\"x\": -1", "x")]
    [InlineData("\"y\": 10001", "y")]
    [InlineData("\"anchor\": \"middle\"", "anchor")]
    [InlineData("\"size\": \"huge\"", "size")]
    public void Card_position_out_of_range_is_skipped_with_warning(string value, string key) =>
        AssertSkipped(WithCards($"{{ \"module\": \"date-time\", \"id\": \"abc123\", {value} }}, {Good}"), $"surfaces[id=desktop].cards[0].{key}");

    [Fact]
    public void Unknown_token_in_a_user_card_is_only_a_warning()
    {
        var r = Load(TempTheme.Sample, """{ "surfaces": [ { "id": "desktop", "cards": [ { "module": "date-time", "id": "abc123", "dateFormat": "$gone" } ] } ] }""");
        Assert.Contains(r.Diagnostics, d => d.Path == "surfaces[id=desktop].cards[0].dateFormat" && d.Severity == Severity.Warning);
        Assert.Single(r.Theme!.Desktop!.Cards);
    }

    [Theory]
    [InlineData("{ \"id\": \"desktop\", \"type\": \"desktop\", \"gap\": 8 }, { \"id\": \"desktop2\", \"type\": \"desktop\", \"gap\": 40 }", "surfaces[id=desktop2].id", 8)]
    [InlineData("{ \"id\": \"other\", \"type\": \"desktop\", \"gap\": 40 }", "surfaces[id=other].id", 16)]
    public void Second_or_misnamed_desktop_surface_is_a_warning_and_skipped(string surfaces, string path, double gap)
    {
        var r = Load(WithSurface(surfaces));
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == path);
        Assert.Equal(("desktop", gap), (r.Theme!.Desktop!.Id, r.Theme.Desktop.Gap));
    }

    [Theory]
    [InlineData("{ \"id\": \"desktop\", \"type\": \"bar\", \"edge\": \"bottom\" }")]
    [InlineData("{ \"id\": \"desktop\", \"type\": \"later\" }")]
    public void Non_desktop_surface_with_id_desktop_is_skipped_and_cards_survive(string surface)
    {
        var r = Load(WithSurface(surface), $"{{ \"surfaces\": [ {{ \"id\": \"desktop\", \"cards\": [ {Good} ] }} ] }}");
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=desktop].type");
        Assert.Single(r.Theme!.Desktop!.Cards);
        Assert.DoesNotContain(r.Theme.Surfaces, s => s.Id == "desktop");
    }

    [Fact]
    public void Variant_cannot_take_the_desktop_id()
    {
        string json = Replace("\"dark\": {", "\"dark\": { \"surfaces\": [ { \"id\": \"desktop\", \"type\": \"dock\" } ],");
        using var t = new TempTheme(json, TempTheme.SampleAssets);
        var r = ThemeLoader.Load(t.Root, "dark");
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=desktop].type");
        Assert.NotNull(r.Theme!.Desktop);
    }

    [Theory]
    [InlineData("\"dock\"")]
    [InlineData("\"later\"")]
    [InlineData("null")]
    public void User_override_cannot_change_desktop_type(string type)
    {
        var r = Load(TempTheme.Sample, $"{{ \"surfaces\": [ {{ \"id\": \"desktop\", \"type\": {type}, \"gap\": 8, \"cards\": [ {Good} ] }} ] }}");
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        var warning = Assert.Single(r.Diagnostics);
        Assert.Equal((Severity.Warning, "surfaces[id=desktop].type"), (warning.Severity, warning.Path));
        Assert.Equal(8, r.Theme!.Desktop!.Gap);
        Assert.Single(r.Theme.Desktop.Cards);
    }

    [Fact]
    public void Theme_with_only_side_bars_gets_built_in_card_style()
    {
        var r = Load("""
            { "schemaVersion": 1, "id": "t.side", "name": "Side",
              "surfaces": [ { "id": "side", "type": "bar", "edge": "left", "thickness": 40, "cornerRadius": 30 } ] }
            """);
        var builtIn = BuiltInTheme.Theme.Desktop!;
        Assert.Equal(builtIn.Style, r.Theme!.Desktop!.Style);
        Assert.Equal(builtIn.CornerRadius, r.Theme.Desktop.CornerRadius);
        Assert.Equal(builtIn.Widgets, r.Theme.Desktop.Widgets);
    }

    [Fact]
    public void Non_array_cards_is_a_warning_and_other_overrides_apply()
    {
        var r = Load(TempTheme.Sample, """{ "surfaces": [ { "id": "desktop", "cards": 5 }, { "id": "dock", "iconSize": 56 } ] }""");
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=desktop].cards");
        Assert.Empty(r.Theme!.Desktop!.Cards);
        Assert.Equal(56, r.Theme.Surfaces.OfType<DockSurface>().Single().IconSize);
    }

    [Fact]
    public void Missing_style_falls_back_to_dock_glass_then_bar()
    {
        string json = Replace("\"thickness\": 24,", "\"thickness\": 24, \"cornerRadius\": 6, \"widgets\": { \"figureSize\": 20 },");
        var theme = Load(json).Theme!;
        var dock = theme.Surfaces.OfType<DockSurface>().Single();
        Assert.Equal(dock.Style, theme.Desktop!.Style);
        Assert.Equal(18, theme.Desktop.CornerRadius);
        Assert.Equal(20, theme.Desktop.Widgets.FigureSize);

        theme = Load(json.Replace("\"type\": \"dock\"", "\"type\": \"later\"")).Theme!;
        var bar = theme.Surfaces.OfType<BarSurface>().Single();
        Assert.Equal(bar.Style, theme.Desktop!.Style);
        Assert.Equal(6, theme.Desktop.CornerRadius);
        Assert.Equal(20, theme.Desktop.Widgets.FigureSize);
    }

    [Fact]
    public void Built_in_theme_has_a_desktop() => Assert.Equal(CardSizes.Default, BuiltInTheme.Theme.Desktop!.Sizes);

    [Fact]
    public void Weather_in_a_bar_is_skipped_with_warning()
    {
        var r = Load(Replace("\"center\": [],", "\"center\": [ { \"module\": \"weather\", \"id\": \"abc123\" } ],"));
        Assert.True(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=menubar].center[0].module");
        Assert.Empty(r.Theme!.Surfaces.OfType<BarSurface>().Single().Center);
    }

    [Fact]
    public void Catalog_does_not_offer_weather() => Assert.DoesNotContain("weather", WidgetModules.Catalog);
}

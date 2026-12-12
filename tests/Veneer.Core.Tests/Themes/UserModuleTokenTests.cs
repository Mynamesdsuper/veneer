using System.Text.Json.Nodes;
using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Themes;

public class UserModuleTokenTests
{
    static ThemeLoadResult Load(string? overrides, string? variant = null, string json = TempTheme.Sample)
    {
        using var t = new TempTheme(json, TempTheme.SampleAssets);
        string? path = overrides is null ? null : t.Write("../" + Path.GetFileName(t.Root) + ".overrides.json", overrides);
        try
        {
            return ThemeLoader.Load(t.Root, variant, path);
        }
        finally
        {
            if (path is not null)
                File.Delete(path);
        }
    }

    static BarSurface Menubar(ThemeLoadResult r) => r.Theme!.Surfaces.OfType<BarSurface>().Single(b => b.Id == "menubar");

    [Fact]
    public void Unknown_token_in_user_module_entry_drops_only_that_value()
    {
        var r = Load("""
            { "surfaces": [
              { "id": "menubar", "start": [ { "module": "clock", "style": { "background": "$gone", "foreground": "$text" } } ] },
              { "id": "dock", "iconSize": 56 } ] }
            """);
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        var clock = Menubar(r).Start.Single();
        Assert.Equal("clock", clock.Module);
        Assert.Null(clock.Style.Background);
        Assert.NotNull(clock.Style.Foreground);
        Assert.Equal(56, r.Theme!.Surfaces.OfType<DockSurface>().Single().IconSize);
        var warning = Assert.Single(r.Diagnostics);
        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Equal("surfaces[id=menubar].start[0].style.background", warning.Path);
    }

    [Fact]
    public void Unknown_token_elsewhere_in_overrides_still_falls_back_as_today()
    {
        var r = Load("""{ "surfaces": [ { "id": "dock", "style": { "background": "$gone" } } ] }""");
        Assert.True(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Path == "overrides" && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Unknown_token_in_theme_module_list_is_still_an_error()
    {
        string json = TempTheme.Sample.Replace("{ \"module\": \"volume\" },", "{ \"module\": \"volume\", \"style\": { \"background\": \"$gone\" } },");
        var r = Load(null, json: json);
        Assert.False(r.Success);
        Assert.Contains(r.Errors, e => e.Path == "surfaces[id=menubar].end[0].style.background");
    }

    [Fact]
    public void Unresolved_keeps_tokens_and_variant()
    {
        var r = Load("""{ "surfaces": [ { "id": "menubar", "thickness": 30 } ] }""", variant: "dark");
        Assert.True(r.Success);
        var root = r.Unresolved!;
        var menubar = root["surfaces"]!.AsArray().OfType<JsonObject>().Single(s => (string?)s["id"] == "menubar");
        Assert.Equal("$glass", (string?)menubar["style"]!["background"]);
        Assert.Equal(24, (int)menubar["thickness"]!);
        Assert.Equal("#99202022", (string?)root["tokens"]!["glass"]);
        Assert.Equal(30, Menubar(r).Thickness);
    }
}

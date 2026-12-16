using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Themes;

public class WidgetFormatTests
{
    const string EndList = "\"end\": [ { \"module\": \"volume\" }, { \"module\": \"clock\", \"format\": \"ddd d MMM HH:mm\" } ],";

    static ThemeLoadResult Load(string json)
    {
        using var t = new TempTheme(json, TempTheme.SampleAssets);
        return ThemeLoader.Load(t.Root);
    }

    static string Replace(string from, string to)
    {
        Assert.Contains(from, TempTheme.Sample);
        return TempTheme.Sample.Replace(from, to);
    }

    static ThemeLoadResult WithEnd(string modules) => Load(Replace(EndList, $"\"end\": [ {modules} ],"));

    static BarSurface Menubar(ThemeLoadResult r) => r.Theme!.Surfaces.OfType<BarSurface>().Single(b => b.Id == "menubar");

    [Fact]
    public void Bar_widgets_object_binds_style_sizes_active()
    {
        var r = Load(Replace("\"thickness\": 24,",
            "\"thickness\": 24, \"widgets\": { \"style\": { \"background\": \"#FF112233\", \"cornerRadius\": 8, \"padding\": 6 }, \"sizes\": { \"small\": 40, \"medium\": 150, \"large\": 220 }, \"active\": \"#FFFF0000\" },"));
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Empty(r.Diagnostics);
        var w = Menubar(r).Widgets;
        Assert.Equal(new WidgetSizes(40, 150, 220), w.Sizes);
        Assert.Equal(150, w.Sizes.Of(WidgetSize.Medium));
        Assert.NotNull(w.Style!.Background);
        Assert.Equal(8, w.Style.CornerRadius);
        Assert.Equal(6, w.Style.Padding);
        Assert.NotNull(w.Active);
    }

    [Fact]
    public void Tile_border_label_and_figure_size_bind()
    {
        var r = Load(Replace("\"thickness\": 24,",
            "\"thickness\": 24, \"widgets\": { \"style\": { \"border\": \"#1CFFFFFF\", \"cornerRadius\": 14 }, \"label\": \"#FFFF453A\", \"figureSize\": 16 },"));
        Assert.Empty(r.Diagnostics);
        var w = Menubar(r).Widgets;
        Assert.NotNull(w.Style!.Border);
        Assert.Null(w.Style.Background);
        Assert.True(w.Style.Tiled); // a border alone puts the module on a tile
        Assert.NotNull(w.Label);
        Assert.Equal(16, w.FigureSize);
    }

    [Fact]
    public void Figure_size_out_of_range_is_an_error()
    {
        var r = Load(Replace("\"thickness\": 24,", "\"thickness\": 24, \"widgets\": { \"figureSize\": 2 },"));
        Assert.Contains(r.Errors, e => e.Path == "surfaces[id=menubar].widgets.figureSize");
    }

    [Fact]
    public void Missing_widgets_object_uses_fallback()
    {
        var w = Menubar(Load(TempTheme.Sample)).Widgets;
        Assert.Equal(BarWidgets.Default, w);
        Assert.Equal(new WidgetSizes(48, 160, 240), w.Sizes);
        Assert.Null(w.Style);
        Assert.Null(w.Active);
    }

    [Fact]
    public void Widget_sizes_out_of_range_are_errors()
    {
        var r = Load(Replace("\"thickness\": 24,", "\"thickness\": 24, \"widgets\": { \"sizes\": { \"small\": 4 } },"));
        Assert.Contains(r.Errors, e => e.Path == "surfaces[id=menubar].widgets.sizes.small");
    }

    [Fact]
    public void Size_on_a_module_that_has_no_sizes_is_a_warning_and_ignored()
    {
        var r = WithEnd("{ \"module\": \"volume\", \"size\": \"small\" }");
        Assert.True(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=menubar].end[0].size");
        Assert.Null(Menubar(r).End[0].Size);
    }

    [Fact]
    public void Size_binds_on_sizable_modules()
    {
        var r = WithEnd("{ \"module\": \"date-time\", \"size\": \"large\" }, { \"module\": \"battery\", \"size\": \"small\" }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(WidgetSize.Large, Menubar(r).End[0].Size);
        Assert.Equal(WidgetSize.Small, Menubar(r).End[1].Size);
    }

    [Fact]
    public void Unknown_size_is_an_error()
    {
        var r = WithEnd("{ \"module\": \"date-time\", \"size\": \"huge\" }");
        Assert.Contains(r.Errors, e => e.Path == "surfaces[id=menubar].end[0].size");
    }

    [Fact]
    public void Spacer_size_stays_a_number()
    {
        var r = WithEnd("{ \"module\": \"spacer\", \"size\": 12 }");
        Assert.Empty(r.Diagnostics);
        Assert.Null(Menubar(r).End[0].Size);
    }

    [Fact]
    public void Stateful_widget_without_id_is_skipped_with_warning()
    {
        var r = WithEnd("{ \"module\": \"note\", \"size\": \"medium\" }, { \"module\": \"volume\" }");
        Assert.True(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=menubar].end[0].id");
        Assert.Equal(["volume"], Menubar(r).End.Select(m => m.Module));
    }

    [Fact]
    public void Stateful_widget_with_bad_id_is_skipped_with_warning()
    {
        var r = WithEnd("{ \"module\": \"photo\", \"id\": \"Bad id!\" }");
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=menubar].end[0].id");
        Assert.Empty(Menubar(r).End);
    }

    [Fact]
    public void Stateful_widget_id_binds()
    {
        var r = WithEnd("{ \"module\": \"note\", \"size\": \"medium\", \"id\": \"note01\" }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal("note01", Menubar(r).End[0].WidgetId);
    }

    [Fact]
    public void Sized_entry_on_a_vertical_bar_is_skipped_with_warning()
    {
        var r = Load(Replace("\"surfaces\": [",
            "\"surfaces\": [ { \"id\": \"side\", \"type\": \"bar\", \"edge\": \"left\", \"thickness\": 40, \"start\": [ { \"module\": \"date-time\", \"size\": \"small\" }, { \"module\": \"volume\" } ] },"));
        Assert.True(r.Success, string.Join("\n", r.Diagnostics));
        Assert.Contains(r.Diagnostics, d => d.Severity == Severity.Warning && d.Path == "surfaces[id=side].start[0].size");
        var side = r.Theme!.Surfaces.OfType<BarSurface>().Single(b => b.Id == "side");
        Assert.Equal(["volume"], side.Start.Select(m => m.Module));
    }

    [Fact]
    public void New_modules_are_known()
    {
        var r = WithEnd("{ \"module\": \"date-time\" }, { \"module\": \"quick-toggles\" }, { \"module\": \"focus\", \"id\": \"abc123\" }, { \"module\": \"note\", \"id\": \"abc124\" }, { \"module\": \"photo\", \"id\": \"abc125\" }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(5, Menubar(r).End.Count);
    }

    [Theory]
    [InlineData("{ \"module\": \"focus\", \"id\": \"abc123\", \"focusMinutes\": 0 }", "focusMinutes")]
    [InlineData("{ \"module\": \"focus\", \"id\": \"abc123\", \"breakMinutes\": 61 }", "breakMinutes")]
    [InlineData("{ \"module\": \"focus\", \"id\": \"abc123\", \"rounds\": 13 }", "rounds")]
    [InlineData("{ \"module\": \"photo\", \"id\": \"abc123\", \"intervalMinutes\": 1441 }", "intervalMinutes")]
    [InlineData("{ \"module\": \"date-time\", \"dateFormat\": \"%\" }", "dateFormat")]
    [InlineData("{ \"module\": \"date-time\", \"timeFormat\": \"%\" }", "timeFormat")]
    public void Widget_options_validated(string module, string option)
    {
        var r = WithEnd(module);
        Assert.Contains(r.Errors, e => e.Path == $"surfaces[id=menubar].end[0].{option}");
    }
}

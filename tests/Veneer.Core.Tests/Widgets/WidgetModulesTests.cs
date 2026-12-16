using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

public class WidgetModulesTests
{
    [Fact]
    public void Every_catalog_module_is_in_exactly_one_section()
    {
        var listed = WidgetModules.Groups.SelectMany(g => g.Modules).ToList();
        Assert.Equal(listed.Count, listed.Distinct().Count());
        Assert.Equal(WidgetModules.Catalog.Order(), listed.Order());
    }

    [Fact]
    public void Sections_keep_their_order_and_widgets_come_first()
    {
        Assert.Equal(["time", "notes", "system", "bar"], WidgetModules.Groups.Select(g => g.Group));
        Assert.Equal("date-time", WidgetModules.Groups[0].Modules[0]);
    }
}

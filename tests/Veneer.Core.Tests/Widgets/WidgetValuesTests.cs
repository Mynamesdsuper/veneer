using System.Text.Json.Nodes;
using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

// Hand-edited widgets.json and theme options: a wrong type reads as missing, never throws.
public class WidgetValuesTests
{
    [Fact]
    public void Whole_numbers_read_as_int()
    {
        Assert.Equal(25, WidgetValues.Int(JsonNode.Parse("25")));
        Assert.Equal(25, WidgetValues.Int(JsonNode.Parse("25.0")));
    }

    [Fact]
    public void Other_values_are_not_ints()
    {
        Assert.Null(WidgetValues.Int(JsonNode.Parse("25.5")));
        Assert.Null(WidgetValues.Int(JsonNode.Parse("\"25\"")));
        Assert.Null(WidgetValues.Int(JsonNode.Parse("{}")));
        Assert.Null(WidgetValues.Int(JsonNode.Parse("1e300")));
        Assert.Null(WidgetValues.Int(null));
    }

    [Fact]
    public void Only_strings_are_text()
    {
        Assert.Equal("a", WidgetValues.Text(JsonNode.Parse("\"a\"")));
        Assert.Null(WidgetValues.Text(JsonNode.Parse("5")));
        Assert.Null(WidgetValues.Text(JsonNode.Parse("[]")));
        Assert.Null(WidgetValues.Text(null));
    }
}

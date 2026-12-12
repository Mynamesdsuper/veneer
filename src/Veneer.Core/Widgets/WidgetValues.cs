using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veneer.Core.Widgets;

/// <summary>Reads widget options and saved data: a value of the wrong type reads as missing instead of throwing.</summary>
public static class WidgetValues
{
    /// <summary>A whole number (<c>25</c> or <c>25.0</c>) in int range, else null.</summary>
    public static int? Int(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out double d)
            && d == Math.Floor(d) && d is >= int.MinValue and <= int.MaxValue
            ? (int)d
            : null;

    /// <summary>A string, else null.</summary>
    public static string? Text(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
}

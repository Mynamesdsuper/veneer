using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veneer.Core.Weather;

/// <summary>Requests to Open-Meteo and their answers. No network here.</summary>
public static class OpenMeteo
{
    private const int HoursShown = 6;
    private const int DaysShown = 4;

    public static Uri GeocodeUri(string city, string language)
    {
        // The API takes two letters; "fil" and the invariant culture's "iv" are not languages it knows.
        string two = language.Split('-')[0].ToLowerInvariant();
        two = two.Length == 2 && two.All(char.IsAsciiLetter) && two != "iv" ? two : "en";
        return new Uri("https://geocoding-api.open-meteo.com/v1/search" +
            $"?name={Uri.EscapeDataString(city)}&count=5&language={two}&format=json");
    }

    public static Uri ForecastUri(double latitude, double longitude, bool fahrenheit) => new(
        string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.####}&longitude={longitude:0.####}") +
        "&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code" +
        "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5" +
        (fahrenheit ? "&temperature_unit=fahrenheit" : ""));

    /// <summary>Empty for no match or an unreadable answer; an entry without a name or position is skipped.</summary>
    public static IReadOnlyList<Place> ParsePlaces(string json)
    {
        var places = new List<Place>();
        try
        {
            foreach (var item in JsonNode.Parse(json)?["results"] as JsonArray ?? [])
            {
                if (item is JsonObject o && Text(o["name"]) is { } name
                    && o["latitude"] is JsonValue lat && lat.TryGetValue(out double latitude) && double.IsFinite(latitude)
                    && o["longitude"] is JsonValue lon && lon.TryGetValue(out double longitude) && double.IsFinite(longitude))
                {
                    places.Add(new Place(name, Text(o["admin1"]), Text(o["country"]), latitude, longitude));
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return [];
        }

        return places;
    }

    /// <summary>
    /// The next six hours from <paramref name="now"/> (the running hour included) and the four days after today,
    /// in the place's own time. Null when the answer is unreadable or lacks any of it.
    /// </summary>
    public static Forecast? ParseForecast(string json, DateTimeOffset now)
    {
        try
        {
            var root = JsonNode.Parse(json);
            var offset = TimeSpan.FromSeconds(Code(Get(root, "utc_offset_seconds")));
            var local = now.ToOffset(offset);
            var thisHour = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, 0, 0, offset);
            var current = Get(root, "current");
            var hourly = Get(root, "hourly");
            var daily = Get(root, "daily");

            var hours = new List<HourForecast>();
            var times = Get(hourly, "time").AsArray();
            for (int i = 0; i < times.Count && hours.Count < HoursShown; i++)
            {
                var time = new DateTimeOffset(
                    DateTime.ParseExact(Item(times, i).GetValue<string>(), "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
                    offset);
                if (time >= thisHour)
                {
                    hours.Add(new HourForecast(
                        time, Number(Item(Get(hourly, "temperature_2m"), i)), Code(Item(Get(hourly, "weather_code"), i))));
                }
            }

            var max = Get(daily, "temperature_2m_max");
            var min = Get(daily, "temperature_2m_min");
            var days = Enumerable.Range(1, DaysShown).Select(i => new DayForecast(
                DateOnly.ParseExact(Item(Get(daily, "time"), i).GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                Code(Item(Get(daily, "weather_code"), i)),
                Number(Item(max, i)),
                Number(Item(min, i)))).ToList();

            return hours.Count < HoursShown ? null : new Forecast(
                Number(Get(current, "temperature_2m")),
                Code(Get(current, "weather_code")),
                Code(Get(current, "is_day")) == 1,
                Number(Item(max, 0)),
                Number(Item(min, 0)),
                hours,
                days);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static JsonNode Get(JsonNode? node, string name) => node?[name] ?? throw new FormatException($"no {name}");

    private static JsonNode Item(JsonNode array, int i) =>
        array.AsArray() is var a && i < a.Count && a[i] is { } item ? item : throw new FormatException("short array");

    private static double Number(JsonNode node) =>
        node.GetValue<double>() is var d && double.IsFinite(d) ? d : throw new FormatException("not a number");

    private static int Code(JsonNode node) => node.GetValue<int>();
}

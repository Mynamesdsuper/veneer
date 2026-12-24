using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veneer.Core.Weather;

public sealed record Place(string Name, string? Region, string? Country, double Latitude, double Longitude);

public sealed record HourForecast(DateTimeOffset Time, double Temperature, int Code);

public sealed record DayForecast(DateOnly Day, int Code, double Max, double Min);

public sealed record Forecast(
    double Temperature, int Code, bool IsDay, double TodayMax, double TodayMin,
    IReadOnlyList<HourForecast> Hours, IReadOnlyList<DayForecast> Days)
{
    /// <summary>
    /// What of a saved forecast can still be shown at <paramref name="now"/>: the hours not over yet, the days after
    /// the place's today, and whether <see cref="TodayMax"/> and <see cref="TodayMin"/> are still today's.
    /// </summary>
    public (IReadOnlyList<HourForecast> Hours, IReadOnlyList<DayForecast> Days, bool TodayCurrent) At(DateTimeOffset now)
    {
        // Sums on now, never on the forecast's dates: those come from outside and may be the last of the calendar.
        var hourAgo = now.AddHours(-1);
        if (Days.Count == 0 || Hours.Count == 0)
            return ([.. Hours.Where(h => h.Time > hourAgo)], [], false);
        var today = DateOnly.FromDateTime(now.ToOffset(Hours[0].Time.Offset).DateTime);
        return ([.. Hours.Where(h => h.Time > hourAgo)], [.. Days.Where(d => d.Day > today)], Days[0].Day == today.AddDays(1));
    }
}

/// <summary>The chosen place and the last forecast fetched for it, as kept between runs.</summary>
public sealed record WeatherData(Place Place, Forecast? Last, DateTimeOffset? FetchedAt)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public JsonObject Save() => JsonSerializer.SerializeToNode(this, Options)!.AsObject();

    /// <summary>
    /// Null when nothing was saved or the place cannot be read. An unreadable forecast or time keeps the place alone.
    /// </summary>
    public static WeatherData? Load(JsonObject? saved)
    {
        if (saved is null)
        {
            return null;
        }

        // The serializer's null check does not reach list items.
        if (Read(() => saved.Deserialize<WeatherData>(Options)) is { } data
            && data.Last?.Hours.Contains(null!) != true && data.Last?.Days.Contains(null!) != true)
        {
            return data;
        }

        return Read(() => saved["place"].Deserialize<Place>(Options) is { } place ? new WeatherData(place, null, null) : null);
    }

    private static WeatherData? Read(Func<WeatherData?> read)
    {
        try
        {
            var data = read();
            _ = data?.Save(); // Infinity (1e999) is read but cannot be written back.
            return data;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>30 minutes old, in either direction (the clock may have gone back), or never fetched.</summary>
    public bool IsStale(DateTimeOffset now) =>
        Last is null || FetchedAt is not { } at || (now - at).Duration() >= WeatherSchedule.Refresh;
}

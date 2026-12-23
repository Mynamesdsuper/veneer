using System.Globalization;

namespace Veneer.Core.Weather;

/// <summary>When the next forecast request is due.</summary>
public static class WeatherSchedule
{
    public static readonly TimeSpan Refresh = TimeSpan.FromMinutes(30);

    /// <summary>Due when reached, or further ahead than any wait: the clock was set back.</summary>
    public static bool IsDue(DateTimeOffset due, DateTimeOffset now) => due <= now || due - now > Refresh;

    /// <summary>When a forecast is from, in local time: the time, with the day when that is not today.</summary>
    public static string Stamp(DateTime at, DateTime now, CultureInfo culture) =>
        at.Date == now.Date ? at.ToString("t", culture) : $"{at.ToString("d MMM", culture)}, {at.ToString("t", culture)}";

    /// <summary>
    /// The wait before the next request. After a failure: 1, 5, then 30 minutes. Otherwise 30 minutes after the last
    /// success, and none when there is no success that recent (a clock set back counts as old).
    /// </summary>
    public static TimeSpan Next(DateTimeOffset? lastSuccess, int failures, DateTimeOffset now) =>
        failures > 0 ? TimeSpan.FromMinutes(failures == 1 ? 1 : failures == 2 ? 5 : 30)
        : lastSuccess is { } at && (now - at).Duration() < Refresh ? Refresh - (now - at).Duration()
        : TimeSpan.Zero;
}

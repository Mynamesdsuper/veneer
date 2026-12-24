using Veneer.Core.Weather;

namespace Veneer.Core.Tests.Weather;

public class WeatherScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Next_is_now_when_never_fetched()
    {
        Assert.Equal(TimeSpan.Zero, WeatherSchedule.Next(null, 0, Now));
        Assert.Equal(TimeSpan.Zero, WeatherSchedule.Next(Now.AddHours(-2), 0, Now));
        Assert.Equal(TimeSpan.Zero, WeatherSchedule.Next(Now.AddHours(2), 0, Now)); // the clock went back
    }

    [Fact]
    public void Next_waits_until_30_minutes_after_success()
    {
        Assert.Equal(TimeSpan.FromMinutes(30), WeatherSchedule.Next(Now, 0, Now));
        Assert.Equal(TimeSpan.FromMinutes(20), WeatherSchedule.Next(Now.AddMinutes(-10), 0, Now));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 30)]
    [InlineData(40, 30)]
    public void Failures_back_off_1_5_30(int failures, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), WeatherSchedule.Next(null, failures, Now));

    [Theory]
    [InlineData(0, true)]
    [InlineData(-5, true)]
    [InlineData(1, false)]
    [InlineData(30, false)]
    [InlineData(31, true)] // only a clock set back puts the due time that far ahead
    public void Due_when_reached_or_further_than_a_refresh(int minutesAhead, bool due) =>
        Assert.Equal(due, WeatherSchedule.IsDue(Now.AddMinutes(minutesAhead), Now));

    [Theory]
    [InlineData("it-IT")]
    [InlineData("en-US")]
    public void Stamp_is_the_time_and_the_day_when_it_is_not_today(string name)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(name);
        var at = new DateTime(2026, 12, 21, 14, 5, 0);

        Assert.Equal(at.ToString("t", culture), WeatherSchedule.Stamp(at, at.AddHours(1), culture));
        Assert.Equal($"{at.ToString("d MMM", culture)}, {at.ToString("t", culture)}", WeatherSchedule.Stamp(at, at.AddDays(1), culture));
        Assert.Contains(name == "it-IT" ? "14:05" : "PM", WeatherSchedule.Stamp(at, at.AddDays(1), culture));
    }

    [Fact]
    public void A_saved_forecast_drops_past_hours_and_days()
    {
        var offset = TimeSpan.FromHours(1);
        var start = new DateTimeOffset(2026, 12, 22, 23, 0, 0, offset);
        var forecast = new Forecast(7, 3, false, 12, 4,
            [.. Enumerable.Range(0, 6).Select(i => new HourForecast(start.AddHours(i), i, 0))],
            [.. Enumerable.Range(23, 4).Select(d => new DayForecast(new DateOnly(2026, 12, d), 0, 10, 1))]);

        var fresh = forecast.At(start.AddMinutes(59));
        Assert.Equal(6, fresh.Hours.Count);
        Assert.Equal(4, fresh.Days.Count);
        Assert.True(fresh.TodayCurrent);

        // 00:30 the next day at the place (given in UTC): one hour and tomorrow's row are over, today's max/min too.
        var later = forecast.At(new DateTimeOffset(2026, 12, 22, 23, 30, 0, TimeSpan.Zero));
        Assert.Equal(5, later.Hours.Count);
        Assert.Equal(new DateOnly(2026, 12, 24), later.Days[0].Day);
        Assert.False(later.TodayCurrent);

        var empty = new Forecast(7, 3, false, 12, 4, [], []).At(start);
        Assert.Empty(empty.Hours);
        Assert.False(empty.TodayCurrent);
    }

    [Fact]
    public void Dates_at_the_ends_of_the_calendar_do_not_throw()
    {
        var now = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
        var last = new HourForecast(new DateTimeOffset(9999, 12, 31, 23, 0, 0, TimeSpan.Zero), 1, 1);
        var (hours, days, today) = new Forecast(7, 3, false, 12, 4, [last], [new DayForecast(DateOnly.MinValue, 1, 1, 1)]).At(now);
        Assert.Equal([last], hours);
        Assert.Empty(days);
        Assert.False(today);
    }
}

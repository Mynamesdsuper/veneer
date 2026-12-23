using System.Globalization;
using System.Text.Json.Nodes;
using Veneer.Core.Weather;

namespace Veneer.Core.Tests.Weather;

public class OpenMeteoTests
{
    // Real answers for Rome (41.89, 12.48) and "Roma", fetched once on 2026-12-22; hourly and results cut short.
    private const string ForecastJson = """
        {"latitude":41.923637,"longitude":12.477454,"generationtime_ms":0.11265277862548828,"utc_offset_seconds":3600,
        "timezone":"Europe/Rome","timezone_abbreviation":"GMT+1","elevation":18.0,
        "current_units":{"time":"iso8601","interval":"seconds","temperature_2m":"°C","weather_code":"wmo code","is_day":""},
        "current":{"time":"2026-12-22T23:15","interval":900,"temperature_2m":7.2,"weather_code":3,"is_day":0},
        "hourly_units":{"time":"iso8601","temperature_2m":"°C","weather_code":"wmo code"},
        "hourly":{"time":["2026-12-22T21:00","2026-12-22T22:00","2026-12-22T23:00","2026-12-23T00:00","2026-12-23T01:00",
        "2026-12-23T02:00","2026-12-23T03:00","2026-12-23T04:00","2026-12-23T05:00","2026-12-23T06:00"],
        "temperature_2m":[8.0,7.4,7.2,7.5,7.6,7.7,7.6,7.6,7.7,7.8],"weather_code":[3,3,3,3,3,3,3,3,3,3]},
        "daily_units":{"time":"iso8601","weather_code":"wmo code","temperature_2m_max":"°C","temperature_2m_min":"°C"},
        "daily":{"time":["2026-12-22","2026-12-23","2026-12-24","2026-12-25","2026-12-26"],"weather_code":[45,3,3,3,0],
        "temperature_2m_max":[12.9,15.0,13.9,16.5,14.3],"temperature_2m_min":[4.3,7.3,5.2,5.3,5.0]}}
        """;

    private const string PlacesJson = """
        {"results":[
        {"id":3169070,"name":"Roma","latitude":41.89193,"longitude":12.51133,"country_code":"IT","timezone":"Europe/Rome",
        "country":"Italia","admin1":"Lazio"},
        {"id":798549,"name":"Romania","latitude":46.0,"longitude":25.0,"country_code":"RO","country":"Romania"}],
        "generationtime_ms":0.170935}
        """;

    // 23:20 in Rome, given in UTC to check that the answer's own offset is used.
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 22, 20, 0, TimeSpan.Zero);

    [Fact]
    public void Forecast_uri_has_all_fields_and_unit()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("it-IT");
        try
        {
            string celsius = OpenMeteo.ForecastUri(41.891234, -12.5, fahrenheit: false).AbsoluteUri;
            Assert.Equal(
                "https://api.open-meteo.com/v1/forecast?latitude=41.8912&longitude=-12.5" +
                "&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code" +
                "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5",
                celsius);
            Assert.Equal(celsius + "&temperature_unit=fahrenheit", OpenMeteo.ForecastUri(41.891234, -12.5, true).AbsoluteUri);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void City_is_escaped_in_geocode_uri()
    {
        Assert.Equal(
            "https://geocoding-api.open-meteo.com/v1/search?name=S%C3%A3o%20Paulo%20%26%20co&count=5&language=pt&format=json",
            OpenMeteo.GeocodeUri("São Paulo & co", "pt-BR").AbsoluteUri);
    }

    [Theory]
    [InlineData("it-IT", "it")]
    [InlineData("PT", "pt")]
    [InlineData("fil-PH", "en")]
    [InlineData("iv", "en")]
    [InlineData("", "en")]
    [InlineData("a&", "en")]
    public void Geocode_language_is_two_letters_or_english(string language, string sent) =>
        Assert.Contains($"&language={sent}&", OpenMeteo.GeocodeUri("Roma", language).AbsoluteUri);

    [Fact]
    public void Parses_canned_forecast()
    {
        var f = OpenMeteo.ParseForecast(ForecastJson, Now)!;

        Assert.Equal((7.2, 3, false, 12.9, 4.3), (f.Temperature, f.Code, f.IsDay, f.TodayMax, f.TodayMin));
        Assert.Equal(6, f.Hours.Count);
        Assert.Equal(new HourForecast(new DateTimeOffset(2026, 12, 22, 23, 0, 0, TimeSpan.FromHours(1)), 7.2, 3), f.Hours[0]);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 4, 0, 0, TimeSpan.FromHours(1)), f.Hours[5].Time);
        Assert.Equal(4, f.Days.Count);
        Assert.Equal(new DayForecast(new DateOnly(2026, 12, 23), 3, 15.0, 7.3), f.Days[0]);
        Assert.Equal(new DateOnly(2026, 12, 26), f.Days[3].Day);
    }

    [Fact]
    public void Parses_canned_places()
    {
        Assert.Equal(
            [new Place("Roma", "Lazio", "Italia", 41.89193, 12.51133), new Place("Romania", null, "Romania", 46, 25)],
            OpenMeteo.ParsePlaces(PlacesJson));
    }

    [Theory]
    [InlineData("""{"generationtime_ms":0.1}""")]
    [InlineData("""{"results":[]}""")]
    [InlineData("""{"results":[null,3,{"name":"x"},{"name":5,"latitude":1,"longitude":2}]}""")]
    [InlineData("<html>429</html>")]
    [InlineData("[]")]
    [InlineData("")]
    public void No_results_is_an_empty_list(string json) => Assert.Empty(OpenMeteo.ParsePlaces(json));

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("<html>502</html>")]
    [InlineData("""{"error":true,"reason":"Too many requests"}""")]
    public void Junk_or_truncated_json_parses_to_null(string json)
    {
        Assert.Null(OpenMeteo.ParseForecast(json, Now));
        Assert.Null(OpenMeteo.ParseForecast(ForecastJson[..(ForecastJson.Length / 2)], Now));
    }

    [Theory]
    [InlineData("\"utc_offset_seconds\":3600", "\"utc_offset_seconds\":999999")]
    [InlineData("\"temperature_2m\":7.2", "\"temperature_2m\":null")]
    [InlineData("\"temperature_2m\":7.2", "\"temperature_2m\":1e999")]
    [InlineData("\"weather_code\":3,", "\"weather_code\":\"x\",")]
    [InlineData("[8.0,7.4,7.2,7.5,7.6,7.7,7.6,7.6,7.7,7.8]", "[8.0,7.4,7.2]")]
    [InlineData("[4.3,7.3,5.2,5.3,5.0]", "[4.3]")]
    [InlineData("\"2026-12-23T00:00\"", "\"soon\"")]
    [InlineData("\"daily\":", "\"other\":")]
    public void Missing_short_or_wrong_values_parse_to_null(string find, string replace)
    {
        Assert.Contains(find, ForecastJson);
        Assert.Null(OpenMeteo.ParseForecast(ForecastJson.Replace(find, replace), Now));
    }

    [Fact]
    public void Too_few_hours_left_parses_to_null() =>
        Assert.Null(OpenMeteo.ParseForecast(ForecastJson, Now.AddHours(5)));

    [Theory]
    [InlineData(0, WeatherKind.Clear)]
    [InlineData(2, WeatherKind.PartlyCloudy)]
    [InlineData(3, WeatherKind.Cloudy)]
    [InlineData(48, WeatherKind.Fog)]
    [InlineData(57, WeatherKind.Drizzle)]
    [InlineData(61, WeatherKind.Rain)]
    [InlineData(77, WeatherKind.Snow)]
    [InlineData(86, WeatherKind.Snow)]
    [InlineData(80, WeatherKind.Showers)]
    [InlineData(99, WeatherKind.Thunder)]
    [InlineData(4, WeatherKind.Unknown)]
    [InlineData(-1, WeatherKind.Unknown)]
    public void Codes_map_to_kinds(int code, WeatherKind kind) => Assert.Equal(kind, WeatherCodes.Kind(code));

    [Fact]
    public void Save_load_round_trips()
    {
        var data = new WeatherData(
            new Place("Roma", null, "Italia", 41.89, 12.48), OpenMeteo.ParseForecast(ForecastJson, Now), Now);

        var loaded = WeatherData.Load((JsonObject)JsonNode.Parse(data.Save().ToJsonString())!)!;

        Assert.Equal((data.Place, data.FetchedAt), (loaded.Place, loaded.FetchedAt));
        Assert.Equal(data.Last!.Hours, loaded.Last!.Hours);
        Assert.Equal(data.Last.Days, loaded.Last.Days);
        Assert.Equal(data.Save().ToJsonString(), loaded.Save().ToJsonString());

        var empty = new WeatherData(data.Place, null, null);
        Assert.Equal(empty, WeatherData.Load(empty.Save()));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"place":null}""")]
    [InlineData("""{"place":{"name":"Roma"}}""")]
    [InlineData("""{"place":{"name":null,"region":null,"country":null,"latitude":1,"longitude":2},"last":null,"fetchedAt":null}""")]
    [InlineData("""{"place":3,"last":null,"fetchedAt":null}""")]
    [InlineData("""{"place":{"name":"Roma","region":null,"country":null,"latitude":1e999,"longitude":2},"last":null,"fetchedAt":null}""")]
    public void Bad_saved_data_loads_as_null(string json)
    {
        Assert.Null(WeatherData.Load((JsonObject)JsonNode.Parse(json)!));
        Assert.Null(WeatherData.Load(null));
    }

    [Theory]
    [InlineData("\"temperature\":7.2", "\"temperature\":1e999")]
    [InlineData("\"max\":15", "\"max\":-1e999")]
    [InlineData("\"hours\":[", "\"hours\":[null,")]
    [InlineData("\"isDay\":false", "\"isDay\":\"no\"")]
    [InlineData("\"last\":{", "\"last\":3,\"old\":{")]
    [InlineData("\"fetchedAt\":\"", "\"fetchedAt\":\"x")]
    [InlineData("\"fetchedAt\":", "\"other\":")]
    public void Bad_forecast_or_time_keeps_the_place(string find, string replace)
    {
        var place = new Place("Roma", null, "Italia", 41.89, 12.48);
        string saved = new WeatherData(place, OpenMeteo.ParseForecast(ForecastJson, Now), Now).Save().ToJsonString();
        Assert.Contains(find, saved);

        var loaded = WeatherData.Load((JsonObject)JsonNode.Parse(saved.Replace(find, replace))!);

        Assert.Equal(new WeatherData(place, null, null), loaded);
    }

    [Fact]
    public void Stale_after_30_minutes()
    {
        var place = new Place("Roma", null, null, 41.89, 12.48);
        var data = new WeatherData(place, OpenMeteo.ParseForecast(ForecastJson, Now), Now);

        Assert.False(data.IsStale(Now.AddMinutes(29)));
        Assert.True(data.IsStale(Now.AddMinutes(30)));
        Assert.True(data.IsStale(Now.AddHours(-2))); // the clock went back
        Assert.True(new WeatherData(place, null, null).IsStale(Now));
    }
}

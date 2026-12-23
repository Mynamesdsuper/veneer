namespace Veneer.Core.Weather;

public enum WeatherKind { Clear, PartlyCloudy, Cloudy, Fog, Drizzle, Rain, Snow, Showers, Thunder, Unknown }

/// <summary>WMO weather codes, as Open-Meteo reports them.</summary>
public static class WeatherCodes
{
    public static WeatherKind Kind(int wmo) => wmo switch
    {
        0 => WeatherKind.Clear,
        1 or 2 => WeatherKind.PartlyCloudy,
        3 => WeatherKind.Cloudy,
        45 or 48 => WeatherKind.Fog,
        >= 51 and <= 57 => WeatherKind.Drizzle,
        >= 61 and <= 67 => WeatherKind.Rain,
        >= 71 and <= 77 or 85 or 86 => WeatherKind.Snow,
        >= 80 and <= 82 => WeatherKind.Showers,
        >= 95 and <= 99 => WeatherKind.Thunder,
        _ => WeatherKind.Unknown,
    };
}

using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Microsoft.Win32;
using Veneer.Core;
using Veneer.Core.Profiles;
using Veneer.Core.Weather;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>
/// The weather cards' data, one per app. Asks Open-Meteo only while weather is on (Settings › General) and a card is
/// watching: every 30 minutes, after the PC wakes up, and 1, 5, then 30 minutes after a failure. Place and last forecast
/// are kept in the card's entry of <c>widgets.json</c>. Lives on the UI thread; the network and the disk are awaited.
/// </summary>
sealed class WeatherService
{
    static readonly HttpClient Http = VeneerHttp.Create();

    readonly ProfileStore profiles;
    readonly Func<WidgetState?> state;
    readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
    readonly DispatcherTimer timer = new(DispatcherPriority.Background);
    readonly Dictionary<string, int> watched = []; // id → views showing it
    readonly Dictionary<string, (DateTimeOffset Due, int Failures)> schedule = [];
    readonly HashSet<string> fetching = [];
    bool enabled;
    bool chosen; // the user flipped the switch before the setting was read
    Task saving = Task.CompletedTask; // one write after another: the last switch wins on disk
    (Forecast Forecast, DateTimeOffset Now)? canned = null; // set by the self-test only (Debug)

    public WeatherService(ProfileStore profiles, Func<WidgetState?> state)
    {
        this.profiles = profiles;
        this.state = state;
        timer.Tick += (_, _) => Pump();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    /// <summary>SystemEvents is static: let go of it on exit.</summary>
    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        timer.Stop();
    }

    void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            dispatcher.BeginInvoke(Resume);
    }

    public bool Enabled => enabled || canned is not null;

    /// <summary>The time the views measure the forecast against (a canned answer brings its own).</summary>
    public DateTimeOffset Now => canned?.Now ?? DateTimeOffset.Now;

    /// <summary>A watched card's data, or whether weather is on, changed.</summary>
    public event Action<string>? Updated;

    public event Action? EnabledChanged;

    public async Task Start()
    {
        bool on = await Task.Run(() => profiles.WeatherEnabled);
        if (chosen || !on)
            return;
        enabled = true;
        EnabledChanged?.Invoke();
        Reload();
    }

    public async Task SetEnabled(bool on)
    {
        chosen = true;
        enabled = on;
        Log.Write($"weather: {(on ? "on" : "off")}");
        EnabledChanged?.Invoke();
        Reload();
        saving = saving.ContinueWith(_ =>
        {
            try
            {
                profiles.WeatherEnabled = on;
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
            {
                Log.Write($"could not save the weather setting: {e.Message}");
            }
        }, TaskScheduler.Default);
        await saving;
    }

    /// <summary>Cities with that name; empty while weather is off. Throws what the request throws (offline, timeout).</summary>
    public async Task<IReadOnlyList<Place>> FindAsync(string city) =>
        enabled
            ? OpenMeteo.ParsePlaces(await Http.GetStringAsync(OpenMeteo.GeocodeUri(city, CultureInfo.CurrentUICulture.Name)))
            : [];

    public WeatherData? Data(string id)
    {
        var saved = WeatherData.Load(state()?.Get(id));
        return canned is { } c
            ? new WeatherData(saved?.Place ?? new Place("Rome", null, null, 41.89, 12.48), c.Forecast, c.Now)
            : saved;
    }

    public bool Failed(string id) => schedule.TryGetValue(id, out var s) && s.Failures > 0;

    /// <summary>The city the user picked for a card. False while <c>widgets.json</c> is not read yet.</summary>
    public bool SetPlace(string id, Place place)
    {
        if (state()?.Set(id, new WeatherData(place, null, null).Save()) != true)
        {
            Log.Write("weather: widgets.json is not ready, the city was not saved");
            return false;
        }

        schedule.Remove(id);
        Updated?.Invoke(id);
        Pump();
        return true;
    }

    public void Watch(string id)
    {
        watched[id] = watched.GetValueOrDefault(id) + 1;
        Pump();
    }

    public void Unwatch(string id)
    {
        if (!watched.TryGetValue(id, out int views))
            return;
        if (views > 1)
            watched[id] = views - 1;
        else
            watched.Remove(id);
        Pump();
    }

    /// <summary>The widget data or the switch changed: plan again and redraw.</summary>
    public void Reload()
    {
        schedule.Clear();
        Pump();
        RaiseAll();
    }

    void Resume()
    {
        foreach (string id in watched.Keys)
            schedule[id] = (DateTimeOffset.Now, 0); // due now; the network may not be back yet, then the back-off applies
        Pump();
        RaiseAll();
    }

    void RaiseAll()
    {
        foreach (string id in watched.Keys.ToArray())
            Updated?.Invoke(id);
    }

    // Starts what is due and sets the timer to the next due time. Nothing runs while off or with no card watching.
    void Pump()
    {
        timer.Stop();
        if (!enabled || canned is not null)
            return;
        var now = DateTimeOffset.Now;
        DateTimeOffset? next = null;
        foreach (string id in watched.Keys.ToArray())
        {
            if (fetching.Contains(id) || Data(id) is not { } data)
                continue;
            if (!schedule.TryGetValue(id, out var plan))
                schedule[id] = plan = (now + WeatherSchedule.Next(data.Last is null ? null : data.FetchedAt, 0, now), 0);
            if (WeatherSchedule.IsDue(plan.Due, now))
                _ = Fetch(id, data.Place);
            else if (next is null || plan.Due < next)
                next = plan.Due;
        }

        if (next is { } at)
        {
            timer.Interval = at - now;
            timer.Start();
        }
    }

    async Task Fetch(string id, Place place)
    {
        fetching.Add(id);
        var asked = state();
        Forecast? forecast = null;
        try
        {
            var uri = OpenMeteo.ForecastUri(place.Latitude, place.Longitude, fahrenheit: !RegionInfo.CurrentRegion.IsMetric);
            forecast = OpenMeteo.ParseForecast(await Http.GetStringAsync(uri), DateTimeOffset.Now);
            if (forecast is null)
                Log.Write("weather: the answer could not be read");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Log.Write($"weather: no forecast: {(e is TaskCanceledException ? "no answer in time" : e.Message)}");
        }
        finally
        {
            fetching.Remove(id);
        }

        // Turned off, another profile or another city meanwhile: the answer is not wanted.
        if (!enabled || asked != state() || Data(id)?.Place != place)
        {
            schedule.Remove(id);
        }
        else
        {
            var now = DateTimeOffset.Now;
            int failures = forecast is null ? schedule.GetValueOrDefault(id).Failures + 1 : 0;
            if (forecast is not null)
                asked?.Set(id, new WeatherData(place, forecast, now).Save());
            schedule[id] = (now + WeatherSchedule.Next(forecast is null ? null : now, failures, now), failures);
            Updated?.Invoke(id);
        }

        Pump();
    }

#if DEBUG
    /// <summary>Self-test: every weather card shows this answer, as of its own time; no network, nothing saved.</summary>
    public void Canned(string json)
    {
        var root = JsonNode.Parse(json)!;
        var offset = TimeSpan.FromSeconds(root["utc_offset_seconds"]!.GetValue<int>());
        var now = new DateTimeOffset(DateTime.Parse(root["current"]!["time"]!.GetValue<string>(), CultureInfo.InvariantCulture), offset);
        if (OpenMeteo.ParseForecast(json, now) is not { } forecast)
        {
            Log.Write("weather-canned: the file could not be read");
            return;
        }

        canned = (forecast, now);
        Log.Write($"weather-canned: {forecast.Temperature}° as of {now:O}, {watched.Count} card(s)");
        EnabledChanged?.Invoke();
        Reload();
    }
#endif
}

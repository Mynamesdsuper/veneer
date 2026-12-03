using System.Net.Http;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Profiles;
using Veneer.Core.Updates;

namespace Veneer.App;

/// <summary>
/// The opt-in update check: at most once a day, one request to GitHub's "latest release" API, nothing sent but the
/// request itself (User-Agent "Veneer/&lt;version&gt;"). A newer release is announced once, with a link to its page;
/// nothing is downloaded. Lives on the UI thread; the network and the settings file are awaited, never waited for.
/// </summary>
sealed class UpdateChecker
{
    // Before Http: static initializers run in text order, and the client's User-Agent needs it.
    /// <summary>The running version, as the release tags write it.</summary>
    public static Version Current { get; } = typeof(UpdateChecker).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);

    static readonly HttpClient Http = CreateClient();

    readonly ProfileStore profiles;
    readonly Action<UpdateInfo> announce;
    readonly DispatcherTimer timer;
    bool enabled;

    public UpdateChecker(ProfileStore profiles, Action<UpdateInfo> announce)
    {
        this.profiles = profiles;
        this.announce = announce;
        timer = new DispatcherTimer(DispatcherPriority.Background);
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await Check();
        };
    }

    /// <summary>The newer release found by the last check, if any.</summary>
    public UpdateInfo? Available { get; private set; }

    /// <summary>Why the last check failed, or null.</summary>
    public string? Error { get; private set; }

    public DateTimeOffset? LastCheck { get; private set; }

    public bool Checking { get; private set; }

    public bool Enabled => enabled;

    /// <summary>Available, Error, LastCheck or Checking changed.</summary>
    public event Action? Changed;

    /// <summary>Reads the setting off the UI thread, then checks now or schedules the next check.</summary>
    public async Task Start()
    {
        (enabled, LastCheck) = await Task.Run(() => (profiles.CheckForUpdates, profiles.LastUpdateCheck));
        Schedule();
    }

    public async Task SetEnabled(bool on)
    {
        enabled = on;
        await Disk("save the update setting", () => profiles.CheckForUpdates = on);
        Log.Write($"update check: {(on ? "on" : "off")}");
        Schedule();
    }

    /// <summary>Asks GitHub now (Settings › "Check now", or the daily timer).</summary>
    public async Task Check()
    {
        if (Checking)
            return;
        Checking = true;
        Changed?.Invoke();
        try
        {
            string json = await Http.GetStringAsync(UpdateCheck.LatestReleaseUrl);
            Available = UpdateCheck.Newer(json, Current);
            Error = null;
            Log.Write($"update check: {(Available is { } a ? $"{a.Version} is available" : $"{Current} is the latest")}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException)
        {
            Error = e is TaskCanceledException ? "no answer in time" : e.Message;
            Log.Write($"update check failed: {Error}");
        }

        var now = DateTimeOffset.Now;
        LastCheck = now;
        var found = Available;
        string? announced = null;
        await Disk("save the update check time", () =>
        {
            profiles.LastUpdateCheck = now; // failures count too: an offline PC retries tomorrow, not in a loop
            announced = profiles.UpdateAnnounced;
        });
        Checking = false;
        Changed?.Invoke();
        Schedule();
        if (found is not null && announced != found.Version.ToString())
        {
            announce(found);
            await Disk("save the announced version", () => profiles.UpdateAnnounced = found.Version.ToString());
        }
    }

#if DEBUG
    /// <summary>Self-test: acts as if GitHub had answered with <paramref name="version"/>, without the network.</summary>
    public void Pretend(Version version)
    {
        Available = new UpdateInfo(version, "https://github.com/Mynamesdsuper/veneer/releases/tag/v" + version);
        Changed?.Invoke();
        announce(Available);
    }
#endif

    void Schedule()
    {
        timer.Stop();
        if (!enabled)
            return;
        // shortcut: a sleeping PC fires the timer late, at wake-up; that is fine for a daily check.
        timer.Interval = UpdateCheck.DueIn(LastCheck, DateTimeOffset.Now);
        timer.Start();
    }

    // Off the UI thread; a locked or unwritable settings file is logged, never thrown into a timer tick.
    static Task Disk(string what, Action action) => Task.Run(() =>
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Write($"could not {what}: {e.Message}");
        }
    });

    static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1 << 20 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Veneer/{Current}"); // GitHub refuses requests without one
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }
}

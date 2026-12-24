using System.Windows.Threading;
using Microsoft.Win32;
using Veneer.Core;
using Veneer.Core.Glass;
using Veneer.Core.Layout;
using Veneer.Core.Settings;
using Veneer.Core.Themes;
using Veneer.Interop;
using Veneer.Interop.Lens;

namespace Veneer.App;

/// <summary>
/// One captured thing (Explorer's desktop, the primary monitor), on the UI thread: opened when a surface wants it, closed
/// with the last one. While there is none (not ready yet, not possible on this PC, lost) the surfaces are frosted;
/// <see cref="Changed"/> tells them to look again.
/// </summary>
sealed class LensFeed
{
    static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    static readonly TimeSpan Worked = TimeSpan.FromMinutes(1); // a capture that lasted this long may be tried again when lost

    readonly string name;
    readonly Func<nint> target;
    readonly Func<nint, Task<LensSource>> open;
    readonly DispatcherTimer retry;
    nint opened;
    long openedAt; // Environment.TickCount64
    bool wanted, starting, paused, retried;

    public LensFeed(string name, Dispatcher dispatcher, Func<nint> target, Func<nint, Task<LensSource>> open)
    {
        (this.name, this.target, this.open) = (name, target, open);
        retry = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = RetryDelay };
        retry.Tick += (_, _) =>
        {
            retry.Stop();
            Start();
        };
    }

    public event Action? Changed;

    /// <summary>Null while its surfaces must be frosted.</summary>
    public LensSource? Source { get; private set; }

    public bool Paused
    {
        set
        {
            paused = value;
            if (Source is { } source)
                source.Paused = value;
        }
    }

    /// <summary>Whether any surface shows the lens. Nothing is captured while none does.</summary>
    public void Want(bool value)
    {
        if (wanted == value)
            return;
        wanted = value;
        retry.Stop();
        retried = false;
        if (value)
            Start();
        else
            Stop();
    }

    /// <summary>Something that may have broken the capture is over (Explorer, the display, sleep): try again now.</summary>
    public void Kick(bool replace = false)
    {
        retried = false;
        if (replace || Source is not null && opened != target())
            Stop();
        Start();
    }

    void Stop()
    {
        if (Source is not { } source)
            return;
        Source = null;
        Log.Write($"lens: {name} capture stopped");
        Changed?.Invoke(); // the surfaces let go of their pictures first, so that the source can free everything
        source.Dispose();
    }

    async void Start()
    {
        if (!wanted || starting || Source is not null)
            return;
        starting = true;
        retry.Stop();
        nint now = target();
        try
        {
            if (now == 0)
                throw new InvalidOperationException($"there is no {name}");
            var source = await open(now);
            source.Lost += reason => retry.Dispatcher.BeginInvoke(() => OnLost(source, reason));
            if (!wanted || now != target())
            {
                source.Dispose();
                starting = false;
                Start(); // Explorer restarted, or the monitors changed, meanwhile
                return;
            }

            source.Paused = paused;
            (Source, opened, openedAt) = (source, now, Environment.TickCount64);
            Log.Write($"lens: {name} capture ready");
        }
        catch (Exception e)
        {
            Log.Write($"lens: {name} not available, its surfaces are frosted: {e.Message}");
            RetryOnce();
        }

        starting = false;
        if (Source is not null)
            Changed?.Invoke();
    }

    void OnLost(LensSource source, string reason)
    {
        if (!ReferenceEquals(source, Source))
            return;
        Source = null;
        Log.Write($"lens: {name} lost, its surfaces are frosted: {reason}");
        Changed?.Invoke();
        if (Environment.TickCount64 - openedAt > Worked.TotalMilliseconds)
            retried = false;
        RetryOnce();
    }

    // Once: a PC that cannot do it, or loses it at once, must not try for ever. Explorer, the display or a resume start over (Kick).
    void RetryOnce()
    {
        if (retried)
            return;
        retried = true;
        retry.Start();
    }

    public void Dispose()
    {
        wanted = false;
        retry.Stop();
        Stop();
    }
}

/// <summary>The lens for the whole app: the user's switches and the two feeds.</summary>
sealed class LensService
{
    readonly Dispatcher dispatcher;

    public LensService(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        // Explorer's desktop, wallpaper and icons: all there is behind a widget.
        Desktop = new LensFeed("desktop", dispatcher, () => DesktopOrder.ShellWindow,
            window => LensSource.ForWindowAsync(window, () => WindowTools.CoversPrimaryWorkArea(ForegroundWatcher.Current)));
        // Bars and docks stand on other apps' windows: only when the user turned that on.
        Screen = new LensFeed("screen", dispatcher, () => Monitors.PrimaryHandle, LensSource.ForMonitorAsync);
        SystemEvents.PowerModeChanged += OnPowerMode;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    public GlassSwitches Switches { get; set; } = GlassSwitches.Default;

    public LensFeed Desktop { get; }

    public LensFeed Screen { get; }

    public bool Paused
    {
        set => Desktop.Paused = Screen.Paused = PointerWatch.Paused = value;
    }

    public void Kick()
    {
        Desktop.Kick();
        Screen.Kick();
    }

    void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            dispatcher.BeginInvoke(Kick);
    }

    void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock)
            dispatcher.BeginInvoke(Kick);
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerMode;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        Desktop.Dispose();
        Screen.Dispose();
    }

    /// <summary>What a surface of this size (physical pixels) looks like through the lens.</summary>
    public static LensLook Look(GlassStyle glass, SurfaceStyle style, double radius, int width, int height, uint dpi, LensSides sides = LensSides.All)
    {
        double scale = dpi / 96.0;
        var (rim, strength) = GlassRule.Fit(glass, width / scale, height / scale);
        return new LensLook(
            (float)scale, (float)(radius * scale), (float)(rim * scale), (float)(strength * scale), (float)glass.Rainbow,
            (float)glass.PointerLight, (float)glass.EdgeLight, (float)(glass.Blur * scale), (float)glass.Saturation, (float)glass.Shadow,
            style.Background is { } c ? c with { A = (byte)Math.Round(255 * glass.Tint) } : default,
            sides);
    }
}

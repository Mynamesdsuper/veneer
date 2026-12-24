using Veneer.Core.Layout;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Veneer.Interop;

public readonly record struct MonitorInfo(PixelRect Bounds, uint Dpi);

public static class Monitors
{
    /// <summary>The primary monitor: full bounds in physical pixels and its effective DPI (96 = 100%).</summary>
    public static MonitorInfo Primary() => Describe(PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY)).Info;

    /// <summary>The primary monitor's handle (HMONITOR); another one after the monitors change.</summary>
    public static nint PrimaryHandle => PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);

    /// <summary>The mouse pointer on the screen, in physical pixels.</summary>
    public static (int X, int Y) CursorPosition() => PInvoke.GetCursorPos(out var p) ? (p.X, p.Y) : default;

    /// <summary>The primary monitor without the reserved strips (taskbar, app bars), in physical pixels.</summary>
    public static unsafe PixelRect PrimaryWorkArea()
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        PInvoke.GetMonitorInfo(PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY), &info);
        var r = info.rcWork;
        return new PixelRect(r.left, r.top, r.right, r.bottom);
    }

    /// <summary>Every monitor, for the diagnostics report.</summary>
    public static unsafe IReadOnlyList<(MonitorInfo Info, bool Primary)> All()
    {
        var list = new List<(MonitorInfo, bool)>();
        PInvoke.EnumDisplayMonitors(default, (RECT?)null, (monitor, _, _, _) =>
        {
            list.Add(Describe(monitor));
            return true;
        }, default);
        return list;
    }

    static unsafe (MonitorInfo Info, bool Primary) Describe(HMONITOR monitor)
    {
        const uint MONITORINFOF_PRIMARY = 1;
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        PInvoke.GetMonitorInfo(monitor, &info);
        if (PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpi, out _).Failed)
            dpi = 96;
        var r = info.rcMonitor;
        return (new MonitorInfo(new PixelRect(r.left, r.top, r.right, r.bottom), dpi), (info.dwFlags & MONITORINFOF_PRIMARY) != 0);
    }
}

/// <summary>The mouse's moves anywhere on the screen, as <c>WM_INPUT</c> messages.</summary>
public static class PointerMoves
{
    /// <summary>Starts or stops the messages to this window. Only the mouse, never the keyboard.</summary>
    public static unsafe void Listen(nint hwnd, bool on)
    {
        var mouse = new Windows.Win32.UI.Input.RAWINPUTDEVICE
        {
            usUsagePage = 1, // generic desktop
            usUsage = 2, // mouse
            dwFlags = on ? Windows.Win32.UI.Input.RAWINPUTDEVICE_FLAGS.RIDEV_INPUTSINK : Windows.Win32.UI.Input.RAWINPUTDEVICE_FLAGS.RIDEV_REMOVE,
            hwndTarget = on ? (HWND)hwnd : default,
        };
        PInvoke.RegisterRawInputDevices(&mouse, 1, (uint)sizeof(Windows.Win32.UI.Input.RAWINPUTDEVICE));
    }
}

/// <summary>
/// DWM's frame clock, so animations step exactly once per composed frame at the display's own rate (60, 144 Hz...),
/// with the time of the frame they will appear in, instead of a fixed timer that beats against the refresh rate.
/// </summary>
public static class FrameClock
{
    /// <summary>
    /// The display refresh count (one per vblank; DWM's own frame count runs faster), and when the next refresh reaches the screen (QPC ticks, the clock of
    /// <see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>). Null when DWM does not answer.
    /// </summary>
    public static unsafe (ulong Frame, long ShownAt)? Now()
    {
        var info = new Windows.Win32.Graphics.Dwm.DWM_TIMING_INFO { cbSize = (uint)sizeof(Windows.Win32.Graphics.Dwm.DWM_TIMING_INFO) };
        if (PInvoke.DwmGetCompositionTimingInfo(default, &info).Failed)
            return null;
        return (info.cRefresh, (long)(info.qpcVBlank + info.qpcRefreshPeriod));
    }

    /// <summary>
    /// Blocks until DWM's next composition (call it on a background thread only). False when DWM does not answer.
    /// </summary>
    public static bool WaitForFrame() => PInvoke.DwmFlush().Succeeded;

    /// <summary>
    /// DWM's counters for <c>--frame-log</c>: the refresh count, the refresh period (QPC ticks) and the running totals of
    /// frames DWM missed, dropped or composed late. Null when DWM does not answer.
    /// </summary>
    public static unsafe (ulong Frame, long RefreshPeriod, ulong Missed, ulong Dropped, ulong Late)? Counters()
    {
        var info = new Windows.Win32.Graphics.Dwm.DWM_TIMING_INFO { cbSize = (uint)sizeof(Windows.Win32.Graphics.Dwm.DWM_TIMING_INFO) };
        if (PInvoke.DwmGetCompositionTimingInfo(default, &info).Failed)
            return null;
        return (info.cRefresh, (long)info.qpcRefreshPeriod, info.cFramesMissed, info.cFramesDropped, info.cFramesLate);
    }
}

/// <summary>Reports the foreground window as it changes (WinEvent hook, no polling). Create it on a thread with a message loop.</summary>
public sealed class ForegroundWatcher : IDisposable
{
    const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    readonly WINEVENTPROC callback; // kept in a field: the hook holds only a native pointer to it
    readonly UnhookWinEventSafeHandle hook;

    public ForegroundWatcher()
    {
        Remember(Current);
        callback = (_, _, hwnd, _, _, _, _) =>
        {
            Remember(hwnd);
            Changed?.Invoke(hwnd);
        };
        hook = PInvoke.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, default, callback, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);
    }

    public event Action<nint>? Changed;

    public static nint Current => PInvoke.GetForegroundWindow();

    /// <summary>
    /// The last foreground window of another process: the user's app, even when a click on one of our surfaces or menus
    /// briefly made our window the foreground one.
    /// </summary>
    public nint LastOther { get; private set; }

    unsafe void Remember(nint hwnd)
    {
        uint pid;
        PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid);
        if (hwnd != 0 && pid != Environment.ProcessId)
            LastOther = hwnd;
    }

    public void Dispose() => hook.Dispose();
}

/// <summary>System-wide hotkeys bound to one window. Feed its messages to <see cref="WndProc"/>.</summary>
public sealed class HotKeys(nint hwnd) : IDisposable
{
    const int WM_HOTKEY = 0x0312;
    readonly List<int> ids = [];

    public event Action<int>? Pressed;

    /// <summary>Registers Ctrl+Alt+Shift+<paramref name="key"/> (a virtual-key code, e.g. 'Q'). False when another app owns it.</summary>
    public bool Register(int id, char key)
    {
        var mods = HOT_KEY_MODIFIERS.MOD_CONTROL | HOT_KEY_MODIFIERS.MOD_ALT | HOT_KEY_MODIFIERS.MOD_SHIFT | HOT_KEY_MODIFIERS.MOD_NOREPEAT;
        bool ok = PInvoke.RegisterHotKey((HWND)hwnd, id, mods, key);
        if (ok)
            ids.Add(id);
        return ok;
    }

    public bool WndProc(int msg, nint wParam)
    {
        if (msg != WM_HOTKEY || !ids.Contains((int)wParam))
            return false;
        Pressed?.Invoke((int)wParam);
        return true;
    }

    public void Dispose()
    {
        foreach (int id in ids)
            PInvoke.UnregisterHotKey((HWND)hwnd, id);
        ids.Clear();
    }
}

public static class ScreenCapture
{
    /// <summary>Copies a screen area as composed by DWM (blur included). Returns top-down BGRA pixels.</summary>
    public static unsafe byte[] Capture(PixelRect area)
    {
        var screen = PInvoke.GetDC(default);
        var memory = PInvoke.CreateCompatibleDC(screen);
        var bitmap = PInvoke.CreateCompatibleBitmap(screen, area.Width, area.Height);
        var old = PInvoke.SelectObject(memory, bitmap);
        try
        {
            PInvoke.BitBlt(memory, 0, 0, area.Width, area.Height, screen, area.Left, area.Top, ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT);
            var info = new BITMAPINFO();
            info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
            info.bmiHeader.biWidth = area.Width;
            info.bmiHeader.biHeight = -area.Height; // top-down
            info.bmiHeader.biPlanes = 1;
            info.bmiHeader.biBitCount = 32;
            var pixels = new byte[area.Width * area.Height * 4];
            fixed (byte* p = pixels)
                PInvoke.GetDIBits(memory, bitmap, 0, (uint)area.Height, p, &info, DIB_USAGE.DIB_RGB_COLORS);
            return pixels;
        }
        finally
        {
            PInvoke.SelectObject(memory, old);
            PInvoke.DeleteObject(bitmap);
            PInvoke.DeleteDC(memory);
            PInvoke.ReleaseDC(default, screen);
        }
    }
}

public readonly record struct BatteryStatus(bool Present, int Percent, bool Charging);

public static class Power
{
    public static BatteryStatus Battery()
    {
        if (!PInvoke.GetSystemPowerStatus(out var s))
            return default;
        const byte NoSystemBattery = 128, UnknownStatus = 255, UnknownPercent = 255;
        bool present = s.BatteryFlag != UnknownStatus && (s.BatteryFlag & NoSystemBattery) == 0 && s.BatteryLifePercent != UnknownPercent;
        return new BatteryStatus(present, s.BatteryLifePercent, s.ACLineStatus == 1 && s.BatteryLifePercent < 100);
    }
}

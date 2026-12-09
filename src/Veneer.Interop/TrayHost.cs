using System.Runtime.InteropServices;
using Veneer.Core;
using Veneer.Core.Tray;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.DataExchange;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Veneer.Interop;

/// <summary>
/// The tray host's window: a hidden topmost <c>Shell_TrayWnd</c>. <c>Shell_NotifyIcon</c> and <c>SHAppBarMessage</c>
/// send their data to the first <c>Shell_TrayWnd</c> in z-order, so apps reach this one first; it keeps the icon list
/// and passes every message on to Explorer unchanged, whose answer goes back to the app. Runs on its own thread, so
/// apps never wait for anything else. Facts measured in spike 10a (docs/decisions.md).
/// </summary>
public sealed unsafe class TrayHostWindow : IDisposable
{
    const uint WM_COPYDATA = 0x004A, WM_DESTROY = 0x0002, WM_CLOSE = 0x0010, WM_COMMAND = 0x0111, WM_RETAKE = 0x8000;
    const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_REORDER = 0x8004;
    const uint NIM_ADD = 0, NIF_ICON = 0x2, WM_TIMER = 0x0113;
    const nuint SettleTimer = 1;

    readonly int iconSize;
    readonly TrayIcons icons = new();
    readonly Dictionary<nint, (int Pid, string? Exe, string? Aumid)> owners = [];
    readonly uint taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
    WNDPROC? proc; // kept alive: the window holds only a native pointer to it
    WINEVENTPROC? onEvent;
    UnhookWinEventSafeHandle? explorerHook;
    uint explorerPid;
    int settleChecks;
    bool lostFirstPlace;
    long lastAsk;
    Thread? thread;
    HWND hwnd;

    /// <param name="iconSize">The small icon's size in physical pixels.</param>
    public TrayHostWindow(int iconSize) => this.iconSize = Math.Clamp(iconSize, 8, TrayWire.MaxIconSize);

    /// <summary>The host's window (0 before <see cref="Start"/>).</summary>
    public nint Handle => hwnd;

    /// <summary>The icon list changed. Raised on the host's thread.</summary>
    public event Action<IReadOnlyList<TrayEntry>>? Changed;

    /// <summary>Creates the window on its own thread, then asks every app to send its icons again.</summary>
    public void Start()
    {
        using var ready = new ManualResetEventSlim();
        thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "tray host" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (hwnd.IsNull)
            throw new InvalidOperationException("the tray host window could not be created");
        // Apps re-send their icons to the first Shell_TrayWnd: ours. Explorer keeps its own copies.
        AskForIcons();
    }

    void Run(ManualResetEventSlim ready)
    {
        proc = WndProc;
        var instance = PInvoke.GetModuleHandle((string?)null);
        fixed (char* name = "Shell_TrayWnd")
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = proc,
                hInstance = (HINSTANCE)instance.DangerousGetHandle(),
                lpszClassName = name,
            };
            if (PInvoke.RegisterClassEx(wc) == 0)
                Log.Write($"tray host: RegisterClassEx failed ({Marshal.GetLastWin32Error()})");
            // Topmost tool window, never shown: FindWindow walks the z-order, hidden windows too.
            hwnd = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, "Shell_TrayWnd", null,
                WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, default, default, instance, null);
        }

        if (hwnd.IsNull)
        {
            ready.Set();
            return;
        }

        TakeFirstPlace();
        // Take first place back when Explorer reorders its windows or anything comes to the front: events, no polling.
        onEvent = (_, _, _, _, _, _, _) =>
        {
            CheckFirstPlace();
            // Explorer also reorders its hidden taskbar about 150 ms after hiding it, with no event at all (measured):
            // look again once things settle. Restarted by every event, so it never runs on its own.
            settleChecks = 2;
            PInvoke.SetTimer(hwnd, SettleTimer, 500, null);
        };
        using var foreground = PInvoke.SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, null, onEvent, 0, 0, 0);
        WatchExplorer();
        ready.Set();
        MSG msg;
        while (PInvoke.GetMessage(&msg, default, 0, 0) > 0)
        {
            PInvoke.TranslateMessage(&msg);
            PInvoke.DispatchMessage(&msg);
        }

        explorerHook?.Dispose();
    }

    // Explorer's own window events, from its current process (a restarted Explorer is a new one).
    void WatchExplorer()
    {
        uint pid;
        PInvoke.GetWindowThreadProcessId((HWND)ExplorerTray.Find(), &pid);
        if (pid == explorerPid && explorerHook is not null)
            return;
        explorerHook?.Dispose();
        explorerPid = pid;
        explorerHook = pid == 0 ? null : PInvoke.SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_REORDER, null, onEvent, pid, 0, 0);
    }

    void TakeFirstPlace() =>
        PInvoke.SetWindowPos(hwnd, (HWND)(nint)(-1) /* HWND_TOPMOST */, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    void CheckFirstPlace()
    {
        if (PInvoke.FindWindow("Shell_TrayWnd", null) == hwnd)
            return;
        TakeFirstPlace();
        // Apps answering our last request re-add their icons, and Explorer reorders its taskbar for them: that loss is
        // ours, and asking again for it would never end (measured: every 3 s).
        if (Environment.TickCount64 - lastAsk > 10_000)
            lostFirstPlace = true;
    }

    // Apps send their icons again on TaskbarCreated, to the first Shell_TrayWnd: ours.
    void AskForIcons()
    {
        lastAsk = Environment.TickCount64;
        PInvoke.SendNotifyMessage((HWND)(nint)0xFFFF /* HWND_BROADCAST */, taskbarCreated, 0, 0);
    }

    // The same, without Explorer: on TaskbarCreated it shows its taskbar again, Veneer hides it, Explorer takes first
    // place again, and asking again would never end (measured).
    void AskAgainForIcons()
    {
        lastAsk = Environment.TickCount64;
        uint found;
        PInvoke.GetWindowThreadProcessId((HWND)ExplorerTray.Find(), &found);
        uint explorer = found;
        PInvoke.EnumWindows((w, _) =>
        {
            uint pid;
            PInvoke.GetWindowThreadProcessId(w, &pid);
            if (pid != explorer && pid != Environment.ProcessId)
                PInvoke.SendNotifyMessage(w, taskbarCreated, 0, 0);
            return true;
        }, 0);
    }

    LRESULT WndProc(HWND h, uint msg, WPARAM w, LPARAM l)
    {
        try
        {
            switch (msg)
            {
                case WM_COPYDATA:
                    return new LRESULT(CopyData(w, l));
                case WM_DESTROY:
                    PInvoke.PostQuitMessage(0);
                    return new LRESULT(0);
                case WM_RETAKE:
                    TakeFirstPlace();
                    return new LRESULT(0);
                case WM_TIMER when w.Value == SettleTimer:
                    CheckFirstPlace();
                    if (--settleChecks > 0)
                    {
                        PInvoke.SetTimer(hwnd, SettleTimer, 1500, null);
                    }
                    else
                    {
                        PInvoke.KillTimer(hwnd, SettleTimer);
                        if (lostFirstPlace)
                        {
                            // Settled: ask once for what we may have missed (Explorer answers adds it has already).
                            lostFirstPlace = false;
                            AskAgainForIcons();
                        }
                    }
                    return new LRESULT(0);
                case WM_COMMAND when ExplorerTray.Find() is var e and not 0:
                    PInvoke.PostMessage((HWND)e, msg, w, l); // no pointers: safe to pass on
                    return new LRESULT(0);
            }

            if (msg == taskbarCreated)
            {
                // Explorer restarted (or our own broadcast came back): stay first.
                TakeFirstPlace();
                WatchExplorer();
                return new LRESULT(0);
            }
        }
        catch (Exception e)
        {
            Log.Write($"tray host: message 0x{msg:X} failed: {e}"); // never let it escape into native code
            return new LRESULT(0);
        }

        return PInvoke.DefWindowProc(h, msg, w, l);
    }

    nint CopyData(WPARAM sender, LPARAM l)
    {
        var cds = (COPYDATASTRUCT*)l.Value;
        if (cds is null)
            return 0; // a broken sender: reading it would crash the host, and Explorer has nothing to get
        bool icon = cds->dwData == 1;
        uint nim = uint.MaxValue;
        if (icon && cds->lpData is not null && cds->cbData <= 64 * 1024)
        {
            var data = new ReadOnlySpan<byte>(cds->lpData, (int)cds->cbData);
            if (TrayPayload.Parse(data) is { } request)
            {
                nim = (uint)request.Command;
                Record(request);
            }
        }

        // Pass it on unchanged: Windows copies the data again for Explorer, and its answer goes back to the app.
        var explorer = (HWND)ExplorerTray.Find();
        if (explorer.IsNull)
            return icon ? 1 : 0;
        nuint result;
        var ok = PInvoke.SendMessageTimeout(explorer, WM_COPYDATA, sender, l, SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, 4000, &result);
        // An add for an icon Explorer already has (after our TaskbarCreated) fails there, and some apps then retry every
        // second for ever. The icon is on the taskbar already, so tell the app it worked.
        if (icon && nim == NIM_ADD && result == 0)
            return 1;
        return ok == 0 ? 0 : (nint)result;
    }

    void Record(TrayRequest r)
    {
        var (pid, exe, aumid) = r.Window != 0 ? Owner((nint)r.Window) : (0, null, null);
        byte[]? pixels = (r.Flags & NIF_ICON) != 0 && r.Icon != 0 ? Pixels((nint)r.Icon) : null;
        bool changed = icons.Apply(r, pid, exe, aumid, pixels, iconSize);
        if (icons.RemoveDead(w => PInvoke.IsWindow((HWND)w)))
        {
            changed = true;
            foreach (var gone in owners.Keys.Where(w => !PInvoke.IsWindow((HWND)w)).ToList())
                owners.Remove(gone);
        }

        if (changed)
            Changed?.Invoke([.. icons.Entries]);
    }

    (int, string?, string?) Owner(nint window)
    {
        if (owners.TryGetValue(window, out var known))
            return known;
        uint pid;
        PInvoke.GetWindowThreadProcessId((HWND)window, &pid);
        var owner = ((int)pid, WindowTools.ExePath(pid), AppWindowTracker.AumidOf(window));
        owners[window] = owner;
        return owner;
    }

    /// <summary>
    /// The icon drawn at the small-icon size into premultiplied BGRA. The handle belongs to the app and may be destroyed
    /// later: copied at once. Apps send 16, 32 or odd sizes: all are drawn at one size, like the taskbar does.
    /// </summary>
    byte[]? Pixels(nint handle)
    {
        var copy = PInvoke.CopyIcon((HICON)handle);
        if (copy.IsNull)
            return null;
        var dc = PInvoke.CreateCompatibleDC(default);
        try
        {
            var info = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = iconSize, biHeight = -iconSize, biPlanes = 1, biBitCount = 32,
                },
            };
            void* bits;
            var bitmap = PInvoke.CreateDIBSection(dc, &info, DIB_USAGE.DIB_RGB_COLORS, &bits, default, 0);
            if (bitmap.IsNull)
                return null;
            try
            {
                var old = PInvoke.SelectObject(dc, bitmap);
                bool drawn = PInvoke.DrawIconEx(dc, 0, 0, copy, iconSize, iconSize, 0, default, DI_FLAGS.DI_NORMAL);
                PInvoke.SelectObject(dc, old);
                if (!drawn)
                    return null;
                var pixels = new ReadOnlySpan<byte>(bits, iconSize * iconSize * 4).ToArray();
                // Icons without an alpha channel come out with alpha 0 everywhere: their drawn pixels are opaque.
                // shortcut: black pixels of such icons stay transparent; read the icon's mask if that ever shows.
                if (!HasAlpha(pixels))
                    for (int i = 0; i < pixels.Length; i += 4)
                        if ((pixels[i] | pixels[i + 1] | pixels[i + 2]) != 0)
                            pixels[i + 3] = 255;
                return pixels;
            }
            finally
            {
                PInvoke.DeleteObject(bitmap);
            }
        }
        finally
        {
            PInvoke.DeleteDC(dc);
            PInvoke.DestroyIcon(copy);
        }
    }

    static bool HasAlpha(byte[] bgra)
    {
        for (int i = 3; i < bgra.Length; i += 4)
            if (bgra[i] != 0)
                return true;
        return false;
    }

    public void Dispose()
    {
        if (!hwnd.IsNull)
            PInvoke.PostMessage(hwnd, WM_CLOSE, 0, 0);
        thread?.Join(3000);
    }
}

/// <summary>What Veneer does with the host's icons: clicks for the apps, and the list from the host.</summary>
public static unsafe class TrayActions
{
    const uint WM_COPYDATA = 0x004A;

    /// <summary>
    /// Sends the click to the icon's app the way Explorer would. The app may then bring a window or its menu to the
    /// front: the foreground right is passed on first. False when the app takes no clicks.
    /// </summary>
    public static bool Click(TrayEntry entry, TrayClick click, int x, int y)
    {
        if (entry.CallbackMessage == 0 || !PInvoke.IsWindow((HWND)entry.Window))
            return false;
        if (entry.ProcessId != 0)
            PInvoke.AllowSetForegroundWindow((uint)entry.ProcessId);
        foreach (var (_, w, l) in TrayClicks.Messages(entry.Version, entry.Id, click, x, y))
            PInvoke.PostMessage((HWND)entry.Window, entry.CallbackMessage, (nuint)w, l);
        return true;
    }

    /// <summary>
    /// Sends the encoded list to Veneer's message window, from the host's window (Veneer checks whose it is). False when
    /// Veneer did not take it in time.
    /// </summary>
    public static bool SendList(nint from, nint to, byte[] data)
    {
        fixed (byte* p = data)
        {
            var cds = new COPYDATASTRUCT { dwData = (nuint)TrayWire.Kind, cbData = (uint)data.Length, lpData = p };
            nuint result;
            return PInvoke.SendMessageTimeout((HWND)to, WM_COPYDATA, (nuint)from, (nint)(&cds), SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, 2000, &result) != 0;
        }
    }

    /// <summary>The COPYDATASTRUCT a WM_COPYDATA carries: its kind and its bytes (copied).</summary>
    public static (nint Kind, byte[] Data) ReadCopyData(nint lParam)
    {
        var cds = (COPYDATASTRUCT*)lParam;
        if (cds is null)
            return (0, []);
        if (cds->lpData is null || cds->cbData > 16 * 1024 * 1024)
            return ((nint)cds->dwData, []);
        return ((nint)cds->dwData, new ReadOnlySpan<byte>(cds->lpData, (int)cds->cbData).ToArray());
    }

    /// <summary>The process that owns a window (0 if none).</summary>
    public static int ProcessOf(nint window)
    {
        uint pid;
        PInvoke.GetWindowThreadProcessId((HWND)window, &pid);
        return (int)pid;
    }
}

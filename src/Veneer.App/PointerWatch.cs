using System.Windows.Interop;
using System.Windows.Threading;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Where the mouse pointer goes on the whole screen, for the light on the glass: a rim lights up before the pointer
/// reaches it. Windows tells of each move (raw input), so nothing is polled, and only while a lens shows and is not paused.
/// On the UI thread.
/// </summary>
static class PointerWatch
{
    const int WM_INPUT = 0x00FF;

    static readonly HashSet<Action<int, int>> watchers = [];
    static HwndSource? window;
    static bool paused, listening, pending;

    /// <summary>The window that Windows sends the moves to; it lives as long as the app.</summary>
    public static void Attach(HwndSource messages)
    {
        window = messages;
        window.AddHook(Hook);
        Update();
    }

    /// <summary>A full-screen app is in front, or the like: no lens is drawn.</summary>
    public static bool Paused
    {
        set
        {
            paused = value;
            Update();
        }
    }

    /// <summary>Calls <paramref name="moved"/> with the pointer's place on screen (physical pixels), or no longer.</summary>
    public static void Watch(Action<int, int> moved, bool on)
    {
        if (on ? watchers.Add(moved) : watchers.Remove(moved))
            Update();
    }

    static void Update()
    {
        bool listen = watchers.Count > 0 && !paused;
        if (window is null || window.IsDisposed || listen == listening)
            return;
        listening = listen;
        PointerMoves.Listen(window.Handle, listen);
    }

    static nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // A fast mouse tells of up to 1000 moves and more a second: those that come before the UI thread is free count as one.
        if (msg == WM_INPUT && !pending)
        {
            pending = true;
            window!.Dispatcher.BeginInvoke(Moved, DispatcherPriority.Input);
        }

        return 0;
    }

    static void Moved()
    {
        pending = false;
        var (x, y) = Monitors.CursorPosition();
        Tell(x, y);
    }

    /// <summary>Also for the self-test, which must not move the author's mouse.</summary>
    public static void Tell(int x, int y)
    {
        foreach (var moved in watchers.ToArray())
            moved(x, y);
    }
}

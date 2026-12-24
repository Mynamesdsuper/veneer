using Veneer.Core.Desktop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Veneer.Interop;

/// <summary>
/// Z-order of a desktop widget's window pair (a glass backing that owns the content window): directly above the shell's
/// desktop window (above wallpaper and icons, below every app), topmost while the desktop is in front. No parent or
/// owner in Explorer. Recipe: docs/decisions.md, "Desktop widgets, spike 12a". The content takes the level and the
/// backing goes right under it: ordering the owner alone left the glass above the content (measured).
/// </summary>
public static class DesktopOrder
{
    const int WM_WINDOWPOSCHANGING = 0x0046;

    /// <summary>Moves the pair to its place for <paramref name="level"/>, without activating it.</summary>
    public static void Settle(nint backing, nint content, DesktopLevel level)
    {
        Order(content, After(level, backing, content));
        Order(backing, (HWND)content);
    }

    /// <summary>
    /// Call for every message of both windows: any z-order change is redirected to that window's place for
    /// <paramref name="level"/>. True when it rewrote one; the message must still reach the default procedure.
    /// </summary>
    public static unsafe bool WndProc(nint hwnd, int msg, nint lParam, nint backing, nint content, DesktopLevel level)
    {
        if (msg != WM_WINDOWPOSCHANGING)
            return false;
        var pos = (WINDOWPOS*)lParam;
        if ((pos->flags & SET_WINDOW_POS_FLAGS.SWP_NOZORDER) != 0)
            return false;
        pos->hwndInsertAfter = hwnd == content ? After(level, backing, content) : (HWND)content;
        return true;
    }

    static void Order(nint hwnd, HWND after) =>
        PInvoke.SetWindowPos((HWND)hwnd, after, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
            | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);

    /// <summary>Whether <paramref name="upper"/> stands above <paramref name="lower"/>, whatever is between them.</summary>
    public static bool IsAbove(nint upper, nint lower)
    {
        var h = PInvoke.GetWindow((HWND)lower, GET_WINDOW_CMD.GW_HWNDPREV);
        while (!h.IsNull && h != (HWND)upper)
            h = PInvoke.GetWindow(h, GET_WINDOW_CMD.GW_HWNDPREV);
        return !h.IsNull;
    }

    /// <summary>No visible window between <paramref name="upper"/> and <paramref name="lower"/> (self-tests).</summary>
    public static bool IsDirectlyAbove(nint upper, nint lower)
    {
        var h = PInvoke.GetWindow((HWND)lower, GET_WINDOW_CMD.GW_HWNDPREV);
        while (!h.IsNull && h != (HWND)upper && !PInvoke.IsWindowVisible(h))
            h = PInvoke.GetWindow(h, GET_WINDOW_CMD.GW_HWNDPREV);
        return h == (HWND)upper;
    }

    /// <summary>The shell's desktop window; 0 while Explorer is down.</summary>
    public static nint ShellWindow => PInvoke.GetShellWindow();

    public static bool IsTopmost(nint hwnd) =>
        (PInvoke.GetWindowLongPtr((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & (nint)WINDOW_EX_STYLE.WS_EX_TOPMOST) != 0;

    // Raised is HWND_TOPMOST: on Win+D the shell lifts the desktop over HWND_TOP.
    static HWND After(DesktopLevel level, nint backing, nint content)
    {
        if (level == DesktopLevel.Raised)
            return (HWND)(nint)(-1);
        // Rest: after the window just above the desktop. Placing after a non-topmost window also drops the topmost flag.
        // After a topmost one (nothing else above the desktop) the card would become topmost and stay so, and a null
        // anchor (Explorer down) means HWND_TOP: both become HWND_NOTOPMOST.
        var shell = PInvoke.GetShellWindow();
        var anchor = shell.IsNull ? default : PInvoke.GetWindow(shell, GET_WINDOW_CMD.GW_HWNDPREV);
        while (!anchor.IsNull && (anchor == (HWND)backing || anchor == (HWND)content))
            anchor = PInvoke.GetWindow(anchor, GET_WINDOW_CMD.GW_HWNDPREV); // the pair's own windows are not an anchor
        return anchor.IsNull || IsTopmost(anchor) ? (HWND)(nint)(-2) : anchor;
    }
}

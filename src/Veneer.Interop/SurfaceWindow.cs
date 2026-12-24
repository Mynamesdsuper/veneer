using Veneer.Core.Layout;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Veneer.Interop;

/// <summary>
/// Window setup for bars and docks: topmost, hidden from Alt+Tab, never activated, with real blur and rounded
/// corners. Recipe and its reasons: docs/decisions.md, "Blurred overlay windows".
/// The window must have WS_CAPTION (WPF: SingleBorderWindow with a WindowChrome, GlassFrameThickness -1).
/// </summary>
public static class SurfaceWindow
{
    const int WM_NCACTIVATE = 0x0086;
    const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    // Without WS_SYSMENU Windows can never show its own window menu (Move, Size, Close...) over a surface.
    const nint SystemMenuStyles = (nint)(WINDOW_STYLE.WS_SYSMENU | WINDOW_STYLE.WS_MINIMIZEBOX | WINDOW_STYLE.WS_MAXIMIZEBOX);

    /// <summary>
    /// Above this radius DWM cannot round the window, and its backdrop and frame fill the whole rectangle whatever
    /// the window region or alpha: such surfaces must be per-pixel transparent (see <see cref="GlassPlate"/>).
    /// </summary>
    public const int MaxNativeCornerRadius = 8;

    public static unsafe void Apply(nint hwnd, bool blur, int cornerRadiusPx)
    {
        var h = (HWND)hwnd;
        PInvoke.SetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_STYLE, PInvoke.GetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_STYLE) & ~SystemMenuStyles);
        PInvoke.SetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE,
            PInvoke.GetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) | (nint)(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE));

        var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        PInvoke.DwmExtendFrameIntoClientArea(h, &margins);

        var backdrop = blur ? DWM_SYSTEMBACKDROP_TYPE.DWMSBT_TRANSIENTWINDOW : DWM_SYSTEMBACKDROP_TYPE.DWMSBT_NONE;
        PInvoke.DwmSetWindowAttribute(h, DWMWINDOWATTRIBUTE.DWMWA_SYSTEMBACKDROP_TYPE, &backdrop, sizeof(DWM_SYSTEMBACKDROP_TYPE));

        var corner = cornerRadiusPx switch
        {
            0 or > MaxNativeCornerRadius => DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_DONOTROUND,
            <= 4 => DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUNDSMALL,
            _ => DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND,
        };
        PInvoke.DwmSetWindowAttribute(h, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(DWM_WINDOW_CORNER_PREFERENCE));

        uint none = DWMWA_COLOR_NONE;
        PInvoke.DwmSetWindowAttribute(h, DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR, &none, sizeof(uint));
        PInvoke.DwmSetWindowAttribute(h, DWMWINDOWATTRIBUTE.DWMWA_CAPTION_COLOR, &none, sizeof(uint));

        // Keep DWM drawing the window as active: an inactive window gets a solid backdrop instead of blur.
        PInvoke.SendMessage(h, WM_NCACTIVATE, 1, 0);
    }

    /// <summary>
    /// Blur behind a per-pixel transparent pop-up (a WPF menu or label): the DWM backdrop does not work on those, so
    /// this uses the undocumented <c>SetWindowCompositionAttribute</c> acrylic (the Phase 0 fallback), plus Windows
    /// 11 rounding. <paramref name="tintAbgr"/> is a faint base tint; the theme's color is painted by WPF on top.
    /// </summary>
    public static unsafe void ApplyPopupBlur(nint hwnd, uint tintAbgr, bool round, bool acrylic = true)
    {
        SetAccent(hwnd, acrylic ? 4 /* ACCENT_ENABLE_ACRYLICBLURBEHIND */ : 3 /* ACCENT_ENABLE_BLURBEHIND */, tintAbgr);
        var corner = round ? DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND : DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_DONOTROUND;
        PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(DWM_WINDOW_CORNER_PREFERENCE));
    }

    /// <summary>Sets the undocumented <c>SetWindowCompositionAttribute</c> accent state of a window.</summary>
    internal static unsafe void SetAccent(nint hwnd, int state, uint tintAbgr)
    {
        var accent = new AccentPolicy { AccentState = state, GradientColor = tintAbgr };
        var data = new CompositionData { Attribute = 19 /* WCA_ACCENT_POLICY */, Data = (nint)(&accent), SizeOfData = sizeof(AccentPolicy) };
        SetWindowCompositionAttribute(hwnd, ref data);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct CompositionData
    {
        public int Attribute;
        public nint Data;
        public int SizeOfData;
    }

    // Undocumented (user32), declared by hand.
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowCompositionAttribute(nint hwnd, ref CompositionData data);

    /// <summary>For a plain overlay window (no blur): hidden from Alt+Tab, never activated, no system menu.</summary>
    public static void MakeOverlay(nint hwnd)
    {
        var h = (HWND)hwnd;
        PInvoke.SetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_STYLE, PInvoke.GetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_STYLE) & ~SystemMenuStyles);
        PInvoke.SetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE,
            PInvoke.GetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) | (nint)(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE));
    }

    /// <summary>
    /// Lets a click activate the window (it still never activates when shown). Needed where a click starts or switches
    /// apps: Windows gives the right to bring another app to the front only to the foreground process, and a click on a
    /// never-activated window does not make us that (the Windows taskbar takes the activation too).
    /// </summary>
    public static void AllowActivation(nint hwnd)
    {
        var h = (HWND)hwnd;
        PInvoke.SetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE,
            PInvoke.GetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & ~(nint)WINDOW_EX_STYLE.WS_EX_NOACTIVATE);
    }

    /// <summary>Where a window is, in physical pixels (self-tests).</summary>
    public static PixelRect BoundsOf(nint hwnd) =>
        PInvoke.GetWindowRect((HWND)hwnd, out RECT r) ? new PixelRect(r.left, r.top, r.right, r.bottom) : default;

    /// <summary>Moves a window and puts it at the top of the topmost band, without activating it.</summary>
    public static void PlaceTopmost(nint hwnd, PixelRect bounds) =>
        PInvoke.SetWindowPos((HWND)hwnd, (HWND)(nint)(-1) /* HWND_TOPMOST */, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    /// <summary>
    /// Leaves a window out of every screen capture (screenshots, recordings, screen sharing), or puts it back. False when
    /// Windows refuses.
    /// </summary>
    public static bool ExcludeFromCapture(nint hwnd, bool on) =>
        PInvoke.SetWindowDisplayAffinity((HWND)hwnd, on ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE : WINDOW_DISPLAY_AFFINITY.WDA_NONE);

    /// <summary>
    /// The opacity of a whole window (not a per-pixel transparent one): no repaint, only composition. A WPF window must
    /// pass its messages to <see cref="KeepLayered"/> first, or the call does nothing and the window stays opaque.
    /// </summary>
    public static void SetAlpha(nint hwnd, byte alpha)
    {
        var h = (HWND)hwnd;
        nint style = PInvoke.GetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        if ((style & (nint)WINDOW_EX_STYLE.WS_EX_LAYERED) == 0)
            PInvoke.SetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style | (nint)WINDOW_EX_STYLE.WS_EX_LAYERED);
        PInvoke.SetLayeredWindowAttributes(h, default, alpha, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
    }

    const int WM_STYLECHANGING = 0x007C;

    /// <summary>
    /// Call first for every message of a WPF window given <see cref="SetAlpha"/>. WPF takes WS_EX_LAYERED out of every
    /// extended-style change of a window without AllowsTransparency, and Window.Show writes its own copy of the style
    /// without it (measured: the bit was gone right after SetWindowLongPtr, and again after Show). True when it kept
    /// the bit: the message is handled and must not reach WPF.
    /// </summary>
    public static unsafe bool KeepLayered(int msg, nint wParam, nint lParam)
    {
        if (msg != WM_STYLECHANGING || wParam != (nint)WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE)
            return false;
        ((STYLESTRUCT*)lParam)->styleNew |= (uint)WINDOW_EX_STYLE.WS_EX_LAYERED;
        return true;
    }

    /// <summary>Whether a window is layered, and its <see cref="SetAlpha"/> alpha (-1: none). For self-tests.</summary>
    public static unsafe (bool Layered, int Alpha) LayeredAlpha(nint hwnd)
    {
        var h = (HWND)hwnd;
        bool layered = (PInvoke.GetWindowLongPtr(h, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & (nint)WINDOW_EX_STYLE.WS_EX_LAYERED) != 0;
        byte alpha;
        LAYERED_WINDOW_ATTRIBUTES_FLAGS flags;
        bool read = PInvoke.GetLayeredWindowAttributes(h, null, &alpha, &flags)
            && flags.HasFlag(LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        return (layered, read ? alpha : -1);
    }

    /// <summary>Moves a window and puts it at the top of its band (topmost or not), without activating it.</summary>
    public static void PlaceTop(nint hwnd, PixelRect bounds) =>
        PInvoke.SetWindowPos((HWND)hwnd, default /* HWND_TOP */, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    // Documented with ITaskbarList2::MarkFullscreenWindow: the shell does not take a window with it for a full-screen app.
    const string NonRude = "NonRudeHWND";

    /// <summary>
    /// For a window that covers the monitor without being a full-screen app: bars and taskbars stay. Set it before the
    /// window shows, and take it off (<paramref name="on"/> false) before the window is destroyed.
    /// </summary>
    public static unsafe void NotFullScreen(nint hwnd, bool on)
    {
        fixed (char* name = NonRude)
        {
            if (on)
                PInvoke.SetProp((HWND)hwnd, new PCWSTR(name), new HANDLE((void*)1));
            else
                PInvoke.RemoveProp((HWND)hwnd, new PCWSTR(name));
        }
    }

    /// <summary>Puts a window (and the windows it owns) at the top of the topmost band, where it is, not activated.</summary>
    public static void Raise(nint hwnd) =>
        PInvoke.SetWindowPos((HWND)hwnd, (HWND)(nint)(-1) /* HWND_TOPMOST */, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    /// <summary>Moves and resizes a window, keeping its place in the z-order.</summary>
    public static void Move(nint hwnd, PixelRect bounds) =>
        PInvoke.SetWindowPos((HWND)hwnd, default, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    /// <summary>Moves and resizes two stacked windows in one screen update, keeping their places in the z-order.</summary>
    public static void Move(nint first, nint second, PixelRect bounds)
    {
        const SET_WINDOW_POS_FLAGS flags = SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        var batch = PInvoke.BeginDeferWindowPos(2);
        if (!batch.IsNull)
            batch = PInvoke.DeferWindowPos(batch, (HWND)first, default, bounds.Left, bounds.Top, bounds.Width, bounds.Height, flags);
        if (!batch.IsNull)
            batch = PInvoke.DeferWindowPos(batch, (HWND)second, default, bounds.Left, bounds.Top, bounds.Width, bounds.Height, flags);
        if (!batch.IsNull)
        {
            PInvoke.EndDeferWindowPos(batch);
            return;
        }

        Move(first, bounds); // out of memory for the batch: one after the other
        Move(second, bounds);
    }

    /// <summary>
    /// Turns off DWM's window shadow: a forced-active bar would otherwise cast a dark band about 60 px deep onto the
    /// desktop. DWM draws no shadow around a window that has a region; this one is larger than any window, so it clips
    /// nothing and never needs updating when the window is resized.
    /// </summary>
    public static void RemoveShadow(nint hwnd) =>
        PInvoke.SetWindowRgn((HWND)hwnd, PInvoke.CreateRectRgn(0, 0, short.MaxValue, short.MaxValue), true); // the system owns the region

    /// <summary>Call for every window message. Returns true (with <paramref name="result"/>) when handled.</summary>
    public static bool WndProc(nint hwnd, int msg, nint wParam, nint lParam, out nint result)
    {
        result = 0;
        if (msg != WM_NCACTIVATE)
            return false;
        // Always active, for the blur. lParam -1: DefWindowProc must not repaint the frame. The window has WS_CAPTION,
        // and a bar without shadow has a window region, so DWM leaves its frame to GDI: the repaint drew a classic
        // light-blue title bar ("Veneer menubar") over the bar, which stayed until our content redrew (measured).
        result = PInvoke.DefWindowProc((HWND)hwnd, WM_NCACTIVATE, 1, -1);
        return true;
    }
}

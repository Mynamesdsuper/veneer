using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Veneer.Core;
using Veneer.Core.Identity;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Interop;
using Veneer.Interop.Lens;

namespace Veneer.App;

/// <summary>
/// The lens of one of Veneer's own windows. A <see cref="GlassPlate"/> hides what its window draws, but not the window's
/// children: the content moves into a transparent child window, which Windows moves together with the real one. The real
/// window keeps the frame: shadow, corners, snap, resize, activation. The child stays until the window closes, also with the
/// lens off (then Windows' blur shows through both): after a second one screen readers no longer find the content.
/// </summary>
sealed class WindowGlass
{
    const int WM_SETFOCUS = 0x0007, WM_GETOBJECT = 0x003D, WM_WINDOWPOSCHANGED = 0x0047, WM_NCHITTEST = 0x0084, HTTRANSPARENT = -1;
    const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000;
    const int SizeStep = 128; // the picture's: the window can be resized a little without a new one

    // Not quite transparent: a click or the wheel over a fully transparent pixel would go to the window under it.
    static readonly Brush Touchable = Frozen(Color.FromArgb(1, 0, 0, 0));

    readonly Window window;
    readonly FrameworkElement root;
    readonly HwndSource owner, layer;
    readonly GlassPlate plate;
    ScreenLens lens;
    ThemeColor tint;
    readonly Func<Point, bool> frame;

    /// <param name="root">The window's content, taken off the window by the caller.</param>
    /// <param name="frame">Whether a point of the content (DIP) belongs to the window's frame: title bar, resize edges.</param>
    public WindowGlass(Window window, FrameworkElement root, IdentityColors colors, Func<Point, bool> frame)
    {
        (this.window, this.root, this.frame) = (window, root, frame);
        nint hwnd = new WindowInteropHelper(window).Handle;
        owner = HwndSource.FromHwnd(hwnd);
        plate = new GlassPlate(hwnd, 0, null, null, null, 0, blurred: false);

        var bounds = SurfaceWindow.BoundsOf(hwnd);
        layer = new HwndSource(new HwndSourceParameters("Veneer content", bounds.Width, bounds.Height)
        {
            ParentWindow = hwnd,
            WindowStyle = WS_CHILD | WS_VISIBLE,
            UsesPerPixelTransparency = true,
        });
        // What the content took from the window: colors by key, type.
        root.Resources.MergedDictionaries.Add(window.Resources);
        TextElement.SetFontFamily(root, window.FontFamily);
        TextElement.SetFontSize(root, window.FontSize);
        root.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        ((System.Windows.Controls.Panel)root).Background = Touchable;
        // And its keyboard manners: it has the focus while no control does (Enter and Escape work at once), and Tab goes round.
        root.Focusable = true;
        root.FocusVisualStyle = null;
        KeyboardNavigation.SetIsTabStop(root, false);
        KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(root, KeyboardNavigationMode.Cycle);
        layer.RootVisual = root;
        Host = new LayerHost(layer);
        layer.AddHook(LayerHook);
        owner.AddHook(OwnerHook);
        window.StateChanged += OnShownChanged;
        window.DpiChanged += (_, _) =>
        {
            Renew(); // the lens is measured in pixels
            (Application.Current as App)?.RefreshLens();
        };

        tint = colors.Tint;
        lens = CreateLens();
        Place();
    }

    public ScreenLens Lens => lens;

    /// <summary>The window's content now: it keeps the child window as large as the window.</summary>
    public UIElement Host { get; }

    public void Paint(LensSource? source, GlassStyle glass) => lens.Paint(source, glass);

    /// <summary>Another tone or mode.</summary>
    public void Tint(IdentityColors colors)
    {
        if (tint == colors.Tint)
            return;
        tint = colors.Tint;
        Renew();
    }

    // Without a picture: App.RefreshLens gives it one.
    void Renew()
    {
        lens.Close();
        lens = CreateLens();
        Place();
    }

    ScreenLens CreateLens()
    {
        uint dpi = (uint)Math.Round(VisualTreeHelper.GetDpi(window).PixelsPerInchX);
        var style = new SurfaceStyle(tint, null, null, true, new TextStyle(null, null, null), 0, 0);
        return new ScreenLens(plate, $"window \"{window.Title}\"", style, SurfaceWindow.MaxNativeCornerRadius, dpi, LensSides.All, () => [owner.Handle], tint.A / 255.0,
            () => WindowTools.CoversPrimaryWorkArea(ForegroundWatcher.Current)); // open behind a maximized app: nothing to draw
    }

    /// <summary>The window is closed. The child window goes by hand: left to Windows, WPF keeps it and all the content.</summary>
    public void Close()
    {
        lens.Close();
        plate.Remove();
        layer.RootVisual = null;
        ((IDisposable)Host).Dispose(); // the child window with it
        layer.Dispose();
    }

    void OnShownChanged(object? sender, EventArgs e) => Place();

    void Place()
    {
        var at = SurfaceWindow.BoundsOf(owner.Handle);
        lens.Hidden = window.WindowState == WindowState.Minimized || !window.IsVisible;
        if (window.WindowState == WindowState.Minimized)
            return;
        // Only the primary monitor is captured.
        var screen = Monitors.Primary().Bounds;
        int x = (at.Left + at.Right) / 2, y = (at.Top + at.Bottom) / 2;
        lens.Blocked = x < screen.Left || x >= screen.Right || y < screen.Top || y >= screen.Bottom;
        static int Up(int size) => (size + SizeStep - 1) / SizeStep * SizeStep;
        lens.Place(new PixelRect(at.Left, at.Top, at.Left + Up(at.Width), at.Top + Up(at.Height)), new PixelRect(0, 0, at.Width, at.Height));
    }

    nint OwnerHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_WINDOWPOSCHANGED:
                Place();
                break;
            case WM_SETFOCUS: // the keyboard belongs to the content
                WindowTools.Focus(layer.Handle);
                handled = true;
                break;
        }

        return 0;
    }

    nint LayerHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg != WM_NCHITTEST || !frame(root.PointFromScreen(new Point((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)))))
            return 0;
        handled = true;
        return HTTRANSPARENT; // Windows asks the real window next
    }

    sealed class LayerHost(HwndSource layer) : HwndHost
    {
        protected override HandleRef BuildWindowCore(HandleRef hwndParent) => new(this, layer.Handle);

        protected override void DestroyWindowCore(HandleRef hwnd) => layer.Dispose();

        // Screen readers find the child window by themselves; with the host's own entry they would find it twice, in a loop.
        protected override System.Windows.Automation.Peers.AutomationPeer? OnCreateAutomationPeer() => null;

        // And the content answers them, not the base class, which calls it an empty window.
        protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
            msg == WM_GETOBJECT ? 0 : base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

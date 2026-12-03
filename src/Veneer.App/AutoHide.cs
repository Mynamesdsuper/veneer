using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Auto-hide slide of a surface: <see cref="Progress"/> 0 is shown, 1 is tucked past its screen edge. The surface
/// moves its windows and fades them (opacity 1 - progress) in <c>apply</c>; <c>finished</c> gets true once it is
/// fully tucked away.
/// </summary>
sealed class SlideAnimation(Action<double> apply, Action<bool> finished)
{
    static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(300);
    static readonly TimeSpan MinFrame = TimeSpan.FromMilliseconds(8); // Rendering runs far above the display rate for layered windows
    double from, to;
    long started;
    TimeSpan lastFrame;
    bool running;

    /// <summary>Reduced effects (transparency off, energy saver): surfaces appear and go without sliding.</summary>
    public static bool Instant { get; set; }

    public double Progress { get; private set; }

    public bool Running => running;

    public void Run(bool hide, bool instant = false)
    {
        to = hide ? 1 : 0;
        if (instant || Instant || Progress == to)
        {
            Stop();
            Progress = to;
            apply(to);
            finished(hide);
            return;
        }

        from = Progress;
        started = Stopwatch.GetTimestamp();
        if (!running)
        {
            running = true;
            CompositionTarget.Rendering += Tick;
        }
    }

    public void Stop()
    {
        if (!running)
            return;
        running = false;
        CompositionTarget.Rendering -= Tick;
    }

    void Tick(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (now - lastFrame < MinFrame)
            return;
        lastFrame = now;
        double t = Math.Min(1, Stopwatch.GetElapsedTime(started) / Duration);
        Progress = from + (to - from) * SurfaceLayout.EaseOut(t); // fast start, soft landing, both ways
        apply(Progress);
        if (t < 1)
            return;
        Stop();
        finished(to == 1);
    }
}

/// <summary>
/// The bottom-right screen corner: a click shows the desktop, as the end of the Windows taskbar does. An almost
/// invisible 4 px square, so a mouse thrown into the corner lands on it.
/// </summary>
sealed class DesktopCorner : Window
{
    public DesktopCorner(MonitorInfo monitor)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // alpha 1: invisible but receives the mouse
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SourceInitialized += (_, _) => SurfaceWindow.MakeOverlay(new WindowInteropHelper(this).Handle);
        MouseLeftButtonUp += (_, _) => ShowDesktop.Toggle();
        Show();
        // Placed in physical pixels once shown, as EdgeTrigger does.
        int size = SurfaceLayout.ToPhysical(4, monitor.Dpi);
        var b = monitor.Bounds;
        SurfaceWindow.PlaceTopmost(new WindowInteropHelper(this).Handle, new PixelRect(b.Right - size, b.Bottom - size, b.Right, b.Bottom));
    }

    public PixelRect Bounds => SurfaceWindow.BoundsOf(new WindowInteropHelper(this).Handle);
}

/// <summary>Auto-hide: a thin, almost invisible strip on the screen edge that brings a tucked-away surface back on hover.</summary>
sealed class EdgeTrigger : Window
{
    nint hwnd;

    public EdgeTrigger(Action reveal)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // alpha 1: invisible but receives the mouse
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            SurfaceWindow.MakeOverlay(hwnd);
        };
        MouseEnter += (_, _) => reveal();
        Show();
    }

    /// <summary>A 2 px strip on the outer side of <paramref name="outer"/>, as long as the surface.</summary>
    public void Place(PixelRect surface, PixelRect outer, Edge edge)
    {
        const int Px = 2;
        var r = edge switch
        {
            Edge.Top => new PixelRect(surface.Left, outer.Top, surface.Right, outer.Top + Px),
            Edge.Left => new PixelRect(outer.Left, surface.Top, outer.Left + Px, surface.Bottom),
            Edge.Right => new PixelRect(outer.Right - Px, surface.Top, outer.Right, surface.Bottom),
            _ => new PixelRect(surface.Left, outer.Bottom - Px, surface.Right, outer.Bottom),
        };
        SurfaceWindow.PlaceTopmost(hwnd, r);
    }
}

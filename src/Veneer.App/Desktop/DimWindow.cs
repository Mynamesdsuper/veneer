using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Veneer.Core;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Edit mode's wash over the primary monitor. A plain black window whose opacity is a window attribute: it fades
/// without repainting anything, over 300 ms, after the widget catalog's stretch and never with it. Not topmost: it sits over the
/// apps and under every topmost window (bars, docks, the Windows taskbar, the raised cards, the edit layer, the catalog).
/// </summary>
sealed class DimWindow : Window
{
    // 40% black. It cannot break the cards' text contrast: that is measured over a white and a black wallpaper, and a
    // black wash only moves what is behind the glass between those two.
    const double Full = 0x66;

    readonly nint hwnd;
    readonly SlideAnimation fade;
    bool closing;

    public DimWindow()
    {
        Title = "Veneer dim";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Background = Brushes.Black;
        ShowInTaskbar = false;
        ShowActivated = false;
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        // Before any style change: without it WPF drops the layered style and the window is shown opaque.
        HwndSource.FromHwnd(hwnd).AddHook((nint _, int msg, nint wParam, nint lParam, ref bool handled) =>
        {
            handled = SurfaceWindow.KeepLayered(msg, wParam, lParam);
            return 0;
        });
        SurfaceWindow.MakeOverlay(hwnd);
        SurfaceWindow.NotFullScreen(hwnd, true);
        Closing += (_, _) => SurfaceWindow.NotFullScreen(hwnd, false);
        fade = new SlideAnimation("dim", progress => SurfaceWindow.SetAlpha(hwnd, (byte)Math.Round(Full * (1 - progress))), hidden =>
        {
            if (!hidden)
            {
                var (layered, alpha) = SurfaceWindow.LayeredAlpha(hwnd);
                Log.Write($"dim: faded in, layered {layered}, alpha {alpha}"); // a sandbox run checks the wash without eyes
            }
            else if (closing)
                Close();
        });
        fade.Run(hide: true, instant: true); // clear before it is ever shown
        Closed += (_, _) => fade.Stop();
    }

    /// <summary>Covers the primary monitor, above the apps.</summary>
    public void Cover()
    {
        var monitor = Monitors.Primary();
        double scale = monitor.Dpi / 96.0;
        SurfaceWindow.PlaceTop(hwnd, monitor.Bounds);
        Left = monitor.Bounds.Left / scale;
        Top = monitor.Bounds.Top / scale;
        Width = monitor.Bounds.Width / scale;
        Height = monitor.Bounds.Height / scale;
    }

    /// <summary>Edit mode is back while it fades out: it must not close under the new layer.</summary>
    public void Keep() => closing = false;

    public void FadeIn()
    {
        closing = false;
        fade.Run(hide: false);
    }

    /// <summary>Fades away, then closes (unless <see cref="FadeIn"/> comes first).</summary>
    public void FadeOut()
    {
        closing = true;
        fade.Run(hide: true);
    }
}

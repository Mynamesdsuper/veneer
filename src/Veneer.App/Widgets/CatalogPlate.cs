using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Veneer.Core;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// The widget catalog's glass: a per-pixel transparent window under the panel whose only content is a
/// <see cref="GlassPlate"/> with the bar's tint and border. A GlassPlate hides its own window's WPF content, so the
/// panel's controls live in the catalog window, which this one owns (owned windows stay above their owner).
/// </summary>
sealed class CatalogPlate : Window
{
    readonly nint hwnd;
    GlassPlate? glass;

    CatalogPlate()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = Height = 1;
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        SurfaceWindow.MakeOverlay(hwnd);
    }

    /// <summary>The window's size in physical pixels, as last placed.</summary>
    public int PixelWidth { get; private set; }

    public int PixelHeight { get; private set; }

    /// <summary>The plate, shown and still invisible (opacity 0); null when the rounded glass is not available.</summary>
    public static CatalogPlate? TryCreate(SurfaceStyle style, float radiusPx, int edgePx)
    {
        var window = new CatalogPlate();
        try
        {
            window.glass = new GlassPlate(window.hwnd, radiusPx, style.Background, style.Border, style.BorderHighlight, edgePx);
        }
        catch (Exception e)
        {
            Log.Write($"widget catalog: rounded glass not available, painting the panel instead: {e.Message}");
            window.Close();
            return null;
        }

        window.glass.Opacity = 0;
        window.Show(); // a window must have been shown before it can own another
        return window;
    }

    public void Place(PixelRect bounds, uint dpi)
    {
        SurfaceWindow.PlaceTopmost(hwnd, bounds);
        double scale = dpi / 96.0;
        Left = bounds.Left / scale;
        Top = bounds.Top / scale;
        Width = bounds.Width / scale;
        Height = bounds.Height / scale;
        PixelWidth = bounds.Width;
        PixelHeight = bounds.Height;
    }

    /// <summary>Where the glass sits inside the window (physical pixels; the window clips it) and how opaque it is.</summary>
    public void Glass((int X, int Y, int Width, int Height) bounds, float opacity)
    {
        if (glass is null || PixelWidth == 0)
            return; // not placed yet
        glass.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        glass.Opacity = opacity;
    }
}

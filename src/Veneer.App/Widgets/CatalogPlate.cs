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

    readonly bool topmost;

    CatalogPlate(bool topmost)
    {
        this.topmost = topmost;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = topmost;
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
        var window = Create(style, radiusPx, edgePx);
        if (window.HasGlass)
            return window;
        window.Close();
        return null;
    }

    public bool HasGlass => glass is not null;

    /// <summary>The window even without glass (<see cref="HasGlass"/>), for a caller that paints its own background.</summary>
    public static CatalogPlate Create(SurfaceStyle style, float radiusPx, int edgePx, bool topmost = true)
    {
        var window = new CatalogPlate(topmost);
        try
        {
            window.glass = new GlassPlate(window.hwnd, radiusPx, style.Background, style.Border, style.BorderHighlight, edgePx) { Opacity = 0 };
        }
        catch (Exception e)
        {
            Log.Write($"rounded glass not available, painting the background instead: {e.Message}");
        }

        window.Show(); // a window must have been shown before it can own another
        return window;
    }

    public void Place(PixelRect bounds, uint dpi)
    {
        if (topmost)
            SurfaceWindow.PlaceTopmost(hwnd, bounds);
        else
            SurfaceWindow.Move(hwnd, bounds);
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

    /// <summary>A lens picture in place of the blur; 0: the blur again. See <see cref="GlassPlate.ShowSwapChain"/>.</summary>
    public void ShowSwapChain(nint swapChain) => glass?.ShowSwapChain(swapChain);

    /// <summary>
    /// Moves the opaque glass from one rectangle to another, by DWM at the display's rate; the next <see cref="Glass"/>
    /// ends it. False when there is none to move.
    /// </summary>
    public bool Glide(PixelRect from, PixelRect to)
    {
        if (glass is null || PixelWidth == 0)
            return false;
        glass.Opacity = 1;
        glass.Glide(from, to, SlideAnimation.Duration);
        return true;
    }
}

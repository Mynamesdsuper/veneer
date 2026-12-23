using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Desktop;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// One desktop card: a glass window that owns a transparent window with the widget (a GlassPlate hides its own
/// window's WPF content). <see cref="DesktopOrder"/> keeps the pair at the desktop's z-order.
/// </summary>
sealed class DesktopCardWindow
{
    // Alpha 0 would let clicks through to the desktop.
    static readonly Brush Clickable = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

    readonly CatalogPlate plate;
    readonly Window content;
    readonly Border back;
    readonly Border host = new(); // the widget, under the edit mode's chrome
    readonly Border ring = new() { BorderThickness = new Thickness(2), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    readonly HwndSourceHook hook; // kept here: WPF holds hooks weakly
    readonly nint owner, handle;
    readonly SurfaceStyle style;
    readonly uint dpi;
    DesktopLevel level;
    bool editing, closed, redrawing;

    public DesktopCardWindow(string id, DesktopCard card, DesktopSurface surface, uint dpi, FrameworkElement view, DesktopLevel level)
    {
        Id = id;
        Card = card;
        this.dpi = dpi;
        this.level = level;
        style = surface.Style;
        double scale = dpi / 96.0;
        plate = CatalogPlate.Create(style, (float)(surface.CornerRadius * scale), (int)Math.Round(scale), topmost: false);
        owner = new WindowInteropHelper(plate).Handle;
        host.Child = view;
        ring.CornerRadius = new CornerRadius(surface.CornerRadius);
        if (surface.Widgets.Active is { } active)
            ring.BorderBrush = ThemeVisuals.Brush(active);
        else
            ring.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        // Veneer's own chrome, readable on any card: a white cross on a dark disc.
        CloseButton = new Button
        {
            Template = CloseTemplate,
            Width = 24,
            Height = 24,
            Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Focusable = false, // the keyboard removes with Delete
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(CloseButton, $"{Strings.Remove} {Strings.WidgetName(card.Spec.Module)}");
        back = new Border { CornerRadius = new CornerRadius(surface.CornerRadius), Child = new Grid { Children = { host, ring, CloseButton } } };
        content = new Window
        {
            Owner = plate,
            Title = "Veneer widget",
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Width = 1,
            Height = 1,
            Content = back,
        };
        handle = new WindowInteropHelper(content).EnsureHandle();
        SurfaceWindow.MakeOverlay(handle);
        hook = (nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
        {
            DesktopOrder.WndProc(hwnd, msg, lParam, owner, handle, Effective);
            return 0;
        };
        HwndSource.FromHwnd(owner).AddHook(hook);
        HwndSource.FromHwnd(handle).AddHook(hook);
    }

    public string Id { get; }

    /// <summary>The card put itself back at the top while editing: what belongs above the cards must follow.</summary>
    public Action? Redrawn { get; set; }

    public DesktopCard Card { get; set; }

    /// <summary>The DPI the glass was built for: another one needs a new window.</summary>
    public uint Dpi => dpi;

    /// <summary>Swaps the widget, keeping the card's windows (no flash).</summary>
    public void SetView(FrameworkElement view)
    {
        host.Child = view;
        Redraw();
    }

    /// <summary>What is on screen right now, for the log: a blank card shows up here or in its z-order.</summary>
    public string Diagnose()
    {
        var view = host.Child as FrameworkElement;
        return $"window {SurfaceWindow.BoundsOf(handle)}, view loaded {view?.IsLoaded}, wants {view?.DesiredSize}, content above glass {DesktopOrder.IsDirectlyAbove(handle, owner)}";
    }

    /// <summary>The card's surface and widget, for the self-test's drawing.</summary>
    public FrameworkElement Drawing => back;

    /// <summary>The widget's area: edit mode drags the card from here.</summary>
    public UIElement DragSurface => host;

    public Button CloseButton { get; }

    /// <summary>The ring around the card the keyboard moves.</summary>
    public bool Selected
    {
        set => ring.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Where the card is, in device-independent pixels.</summary>
    public Rect Bounds { get; private set; }

    DesktopLevel Effective => editing ? DesktopLevel.Raised : level;

    /// <summary>
    /// Moves and resizes both windows together. False, and nothing touched, when the card is already there.
    /// <paramref name="dragging"/>: a move only, with no redraw and no log line.
    /// </summary>
    public bool Place(Rect bounds, bool dragging = false)
    {
        if (bounds == Bounds)
            return false;
        Bounds = bounds;
        double scale = dpi / 96.0;
        int left = (int)Math.Round(bounds.Left * scale), top = (int)Math.Round(bounds.Top * scale);
        var pixels = new PixelRect(left, top, left + (int)Math.Round(bounds.Width * scale), top + (int)Math.Round(bounds.Height * scale));
        SurfaceWindow.Move(owner, handle, pixels); // one step: two separate resizes would show in between
        plate.Place(pixels, dpi);
        content.Left = pixels.Left / scale;
        content.Top = pixels.Top / scale;
        content.Width = pixels.Width / scale;
        content.Height = pixels.Height / scale;
        if (!content.IsVisible)
        {
            content.Show();
            SurfaceWindow.Move(handle, pixels);
            Settle();
        }

        if (!dragging)
            Redraw();
        return true;
    }

    public void SetLevel(DesktopLevel value)
    {
        level = value;
        Settle();
    }

    /// <summary>
    /// While editing the card stays above the apps. Without <paramref name="settle"/> it only loses its edit marks:
    /// it keeps its place until the next call.
    /// </summary>
    public void SetEditing(bool on, bool settle = true)
    {
        editing = on;
        CloseButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on)
            Selected = false;
        if (settle)
            Settle();
    }

    /// <summary>Glass, or (reduced effects, no blur, no glass available) the style's own background.</summary>
    public void Paint(bool reduced)
    {
        bool glass = plate.HasGlass && style.Blur && !reduced;
        plate.Glass((0, 0, plate.PixelWidth, plate.PixelHeight), glass ? 1 : 0);
        var fill = style.Background is { } c ? style.Blur ? c with { A = 255 } : c : (ThemeColor?)null;
        back.Background = glass ? Clickable : ThemeVisuals.Brush(fill) ?? Clickable;
        var edge = glass ? null : ThemeVisuals.BorderBrush(style.Border, style.BorderHighlight);
        back.BorderBrush = edge;
        back.BorderThickness = new Thickness(edge is null ? 0 : 1);
    }

    public void Close()
    {
        closed = true;
        content.Content = null; // the view's Unloaded stops its timers and subscriptions
        host.Child = null;
        HwndSource.FromHwnd(owner)?.RemoveHook(hook);
        HwndSource.FromHwnd(handle)?.RemoveHook(hook);
        content.Close();
        plate.Close();
    }

    // After a resize or a new widget, once layout and the first frame are done: put the pair in order again and draw
    // the whole layered window anew. A card was seen left with only its glass after quick resizes (cause not found);
    // a still card has nothing else that would repaint it.
    void Redraw()
    {
        if (redrawing)
            return;
        redrawing = true;
        content.Dispatcher.BeginInvoke(() =>
        {
            redrawing = false;
            if (closed)
                return;
            string before = Diagnose(); // before Settle, so an inverted z-order shows
            Settle();
            if (editing)
                Redrawn?.Invoke();
            back.InvalidateVisual();
            Log.Write($"desktop: {Id} drawn: {before}");
        }, DispatcherPriority.ApplicationIdle);
    }

    void Settle() => DesktopOrder.Settle(owner, handle, Effective);

    static readonly ControlTemplate CloseTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <Border x:Name="Back" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Background="#E6202020" BorderBrush="#66FFFFFF" BorderThickness="1" CornerRadius="12">
            <TextBlock Text="&#xE8BB;" FontFamily="Segoe Fluent Icons, Segoe MDL2 Assets" FontSize="10" Foreground="White" HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Back" Property="Background" Value="#FFC42B1C"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
}

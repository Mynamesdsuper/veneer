using System.Diagnostics;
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
using Veneer.Core.Glass;
using Veneer.Interop;
using Veneer.Interop.Lens;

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
    readonly ScaleTransform lift = new(), stretch = new(); // of the widget; of the ring, as the glass
    readonly TranslateTransform corner = new(); // the close button stays in the stretched corner
    readonly HwndSourceHook hook; // kept here: WPF holds hooks weakly
    readonly nint owner, handle;
    readonly SurfaceStyle style;
    readonly uint dpi;
    readonly double radius;
    DesktopLevel level;
    bool editing, closed, redrawing;
    PixelRect pixels, shown; // where the card is, and where it is drawn on its way there
    readonly GlassMotion motion = new();
    readonly Stopwatch clock = new(); // of the motion's last frame
    (int X, int Y) pointer;
    bool ticking;
    readonly LensPicture lens;
    LensLook look;

    public DesktopCardWindow(string id, DesktopCard card, DesktopSurface surface, uint dpi, FrameworkElement view, DesktopLevel level)
    {
        Id = id;
        Card = card;
        this.dpi = dpi;
        this.level = level;
        style = surface.Style;
        radius = surface.CornerRadius;
        double scale = dpi / 96.0;
        plate = CatalogPlate.Create(style, (float)(surface.CornerRadius * scale), (int)Math.Round(scale), topmost: false);
        lens = new LensPicture(plate.ShowSwapChain, $"desktop: {id}");
        lens.Changed += OnLensChanged;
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
        host.RenderTransformOrigin = ring.RenderTransformOrigin = new Point(0.5, 0.5);
        host.RenderTransform = lift;
        ring.RenderTransform = stretch;
        CloseButton.RenderTransform = corner;
        back = new Border
        {
            CornerRadius = new CornerRadius(surface.CornerRadius),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Grid { Children = { host, ring, CloseButton } },
        };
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
            Content = new Grid { Children = { back } }, // around the card: room to grow, clicks go through
        };
        handle = new WindowInteropHelper(content).EnsureHandle();
        SurfaceWindow.MakeOverlay(handle);
        hook = (nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
        {
            DesktopOrder.WndProc(hwnd, msg, lParam, owner, handle, Effective);
            return 0;
        };
        content.MouseMove += (_, _) =>
        {
            motion.Over = true;
            Animate();
        };
        content.MouseLeave += (_, _) =>
        {
            motion.Over = false;
            Animate();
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

    /// <summary>The card's surface and widget with the room around them, for the self-test's drawing.</summary>
    public FrameworkElement Drawing => (FrameworkElement)content.Content;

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
        pixels = new PixelRect(left, top, left + (int)Math.Round(bounds.Width * scale), top + (int)Math.Round(bounds.Height * scale));
        motion.MoveTo(pixels.Left / scale, pixels.Top / scale);
        if (lens.Showing && (shown.Width, shown.Height) == (pixels.Width, pixels.Height))
        {
            Animate();
        }
        else
        {
            motion.Jump(pixels.Left / scale, pixels.Top / scale);
            Show();
        }

        if (!content.IsVisible)
        {
            content.Show();
            SurfaceWindow.Move(handle, Outer);
            Settle();
        }

        if (!dragging)
            Redraw();
        return true;
    }

    /// <summary>The mouse has the card: its glass lifts a little.</summary>
    public bool Held
    {
        set
        {
            motion.Held = value;
            Animate();
        }
    }

    // Both windows to where the motion has the card. They have room around it, for the shadow and the stretch.
    void Show()
    {
        double scale = dpi / 96.0;
        int left = (int)Math.Round(motion.X * scale), top = (int)Math.Round(motion.Y * scale);
        var next = new PixelRect(left, top, left + pixels.Width, top + pixels.Height);
        if (next != shown)
        {
            shown = next;
            SurfaceWindow.Move(owner, handle, Outer); // one step: two separate resizes would show in between
            plate.Place(Outer, dpi);
            content.Left = Outer.Left / scale;
            content.Top = Outer.Top / scale;
            content.Width = Outer.Width / scale;
            content.Height = Outer.Height / scale;
            back.Width = shown.Width / scale;
            back.Height = shown.Height / scale;
        }

        bool elastic = lens.Showing; // frosted glass keeps its shape
        lift.ScaleX = lift.ScaleY = elastic ? motion.Lift : 1;
        (stretch.ScaleX, stretch.ScaleY) = elastic ? (motion.ScaleX, motion.ScaleY) : (1, 1);
        (corner.X, corner.Y) = ((stretch.ScaleX - 1) * back.Width / 2, (1 - stretch.ScaleY) * back.Height / 2);

        lens.Set(Outer, Inside, look, new LensPose((float)motion.ScaleX, (float)motion.ScaleY, pointer.X, pointer.Y, (float)motion.Light));
    }

    // One step per DWM composition until the motion rests: a still card costs nothing.
    void Animate()
    {
        if (!lens.Showing)
            return;
        pointer = Monitors.CursorPosition();
        if (ticking)
            return;
        ticking = true;
        clock.Restart();
        FrameTicker.Add(Tick);
    }

    void Tick()
    {
        double seconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        bool moving = motion.Advance(seconds);
        Show();
        if (!moving)
            StopTicking();
    }

    void StopTicking()
    {
        if (ticking)
            FrameTicker.Remove(Tick);
        ticking = false;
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

    int RoomX => (int)Math.Ceiling(GlassMotion.Room(pixels.Width * 96.0 / dpi) * dpi / 96);

    int RoomY => (int)Math.Ceiling(GlassMotion.Room(pixels.Height * 96.0 / dpi) * dpi / 96);

    // The glass window, and the card inside it.
    PixelRect Outer => new(shown.Left - RoomX, shown.Top - RoomY, shown.Right + RoomX, shown.Bottom + RoomY);

    PixelRect Inside => new(RoomX, RoomY, RoomX + pixels.Width, RoomY + pixels.Height);

    /// <summary>
    /// Lens (through <paramref name="source"/>), frosted glass, or (reduced effects, no blur, no glass available) the
    /// style's own background.
    /// </summary>
    public void Paint(GlassKind kind, LensSource? source, GlassStyle values)
    {
        bool glass = plate.HasGlass && kind != GlassKind.Solid;
        if (glass && kind == GlassKind.Lens && source is not null && pixels.Width > 0)
        {
            look = LensService.Look(values, style, radius, pixels.Width, pixels.Height, dpi);
            motion.Elasticity = values.Elasticity;
            lens.Use(source, Outer.Width, Outer.Height, Show);
        }
        else
        {
            lens.Drop();
        }

        plate.Glass((Inside.Left, Inside.Top, Inside.Width, Inside.Height), glass ? 1 : 0);
        var fill = style.Background is { } c ? style.Blur ? c with { A = 255 } : c : (ThemeColor?)null;
        back.Background = glass ? Clickable : ThemeVisuals.Brush(fill) ?? Clickable;
        var edge = glass ? null : ThemeVisuals.BorderBrush(style.Border, style.BorderHighlight);
        back.BorderBrush = edge;
        back.BorderThickness = new Thickness(edge is null ? 0 : 1);
    }

    /// <summary>"lens", or what shows in its place, for the log.</summary>
    public string GlassNow => lens.State ?? (back.Background == Clickable ? "frosted" : "solid");

    // The pointer moved, anywhere on screen: the rim lights up near it. Not under a window that covers all the cards.
    void OnPointer(int x, int y)
    {
        bool near = GlassMotion.Reaches(pixels, x, y, dpi / 96.0) && !WindowTools.CoversPrimaryWorkArea(ForegroundWatcher.Current);
        if (!near && !motion.Near)
            return;
        motion.Near = near;
        Animate();
    }

    // Frosted glass has no motion: there at once.
    void OnLensChanged()
    {
        PointerWatch.Watch(OnPointer, lens.Showing);
        if (lens.Showing || closed)
            return;
        StopTicking();
        motion.Over = motion.Near = false;
        motion.Jump(pixels.Left * 96.0 / dpi, pixels.Top * 96.0 / dpi);
        Show();
    }

    public void Close()
    {
        closed = true;
        StopTicking();
        lens.Drop();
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

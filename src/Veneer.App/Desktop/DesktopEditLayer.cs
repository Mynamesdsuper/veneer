using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Veneer.Core.Desktop;
using Veneer.Core.Themes;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>What a drag from the catalog onto the desktop carries.</summary>
public sealed record DesktopDrop(string Module, WidgetSize Size)
{
    public const string Format = "Veneer.DesktopWidget";
}

/// <summary>
/// Edit mode's full-screen layer on the primary monitor, above the apps and below the raised cards: the snap guides or
/// the grid's dots, the drop target for new widgets and the window that has the keyboard. It stands on a DimWindow.
/// </summary>
sealed class DesktopEditLayer : Window
{
    // Alpha 1: nothing to see (the wash is DimWindow's), but it takes the clicks and the drops.
    static readonly Brush Catch = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

    readonly Marks marks;

    public DesktopEditLayer(DesktopSurface surface)
    {
        Title = Strings.EditDesktopWidgets;
        AutomationProperties.SetName(this, Strings.EditDesktopWidgets);
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Catch;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true;
        Content = marks = new Marks();
        Restyle(surface);
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        SurfaceWindow.MakeOverlay(hwnd);
        SurfaceWindow.AllowActivation(hwnd); // unlike the cards: it takes the keyboard
        // It covers the monitor: without this the shell reports a full-screen app, and the bars hide.
        SurfaceWindow.NotFullScreen(hwnd, true);
        Closing += (_, _) => SurfaceWindow.NotFullScreen(hwnd, false);

        // A click that both starts and ends here; not the release of a drag that began elsewhere.
        bool pressed = false;
        MouseLeftButtonDown += (_, _) => pressed = true;
        MouseLeftButtonUp += (_, _) =>
        {
            if (pressed)
                Clicked?.Invoke();
        };
        DragOver += (_, e) => Over(e, release: false);
        Drop += (_, e) => Over(e, release: true);
        DragLeave += (_, _) => DragLeft?.Invoke();
    }

    public event Action? Clicked;

    public event Action? DragLeft;

    /// <summary>A widget dragged over the layer: what, where (DIP), whether Alt is held, whether it was released.</summary>
    public event Action<DesktopDrop, Point, bool, bool>? Dropping;

    /// <summary>The guides take the theme's <c>widgets.active</c>, else the accent.</summary>
    public void Restyle(DesktopSurface surface)
    {
        marks.Guide = surface.Widgets.Active is { } active
            ? ThemeVisuals.Brush(active)!
            : Application.Current.TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.White;
        marks.InvalidateVisual();
    }

    /// <summary>Tells a screen reader which widget the keyboard is on.</summary>
    public void Announce(string widget)
    {
        AutomationProperties.SetName(this, widget);
        UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>Covers the primary monitor; <paramref name="gridStep"/> draws the grid's dots over the work area.</summary>
    public void Place(DipRect workArea, double? gridStep)
    {
        var monitor = Monitors.Primary();
        double scale = monitor.Dpi / 96.0;
        SurfaceWindow.Move(new WindowInteropHelper(this).Handle, monitor.Bounds);
        Left = monitor.Bounds.Left / scale;
        Top = monitor.Bounds.Top / scale;
        Width = monitor.Bounds.Width / scale;
        Height = monitor.Bounds.Height / scale;
        marks.Area = workArea;
        marks.Step = gridStep;
        marks.InvalidateVisual();
    }

    public void Guides(double? x, double? y)
    {
        if (marks.X == x && marks.Y == y)
            return; // a full-screen layered window: redraw only on a change
        (marks.X, marks.Y) = (x, y);
        marks.InvalidateVisual();
    }

    void Over(DragEventArgs e, bool release)
    {
        e.Handled = true;
        if (e.Data.GetData(DesktopDrop.Format) is not DesktopDrop widget)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Copy;
        Dropping?.Invoke(widget, e.GetPosition(this), e.KeyStates.HasFlag(DragDropKeyStates.AltKey), release);
    }

    sealed class Marks : FrameworkElement
    {
        static readonly Brush Dot = new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));

        public DipRect Area;
        public double? Step, X, Y;
        public Brush Guide = Brushes.White;

        protected override void OnRender(DrawingContext dc)
        {
            if (Step is { } step and > 0)
            {
                for (double x = Area.X; x <= Area.Right; x += step)
                {
                    for (double y = Area.Y; y <= Area.Bottom; y += step)
                        dc.DrawEllipse(Dot, null, new Point(x, y), 1.5, 1.5);
                }
            }

            var pen = new Pen(Guide, 1.5);
            if (X is { } gx)
                dc.DrawLine(pen, new Point(gx, 0), new Point(gx, ActualHeight));
            if (Y is { } gy)
                dc.DrawLine(pen, new Point(0, gy), new Point(ActualWidth, gy));
        }
    }
}

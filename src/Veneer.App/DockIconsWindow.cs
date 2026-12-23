using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Veneer.Core;
using Veneer.Core.Dock;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// The dock's icons, in a per-pixel transparent window above the plate. It is larger than the plate so magnified
/// icons can grow out of it; fully transparent pixels let clicks through. Over the plate itself it has an almost
/// invisible fill (alpha 1), so the mouse stays "inside the dock" in the gaps between icons.
/// Hover, click, right click and drag are handled here; actions go back to <see cref="DockWindow"/>.
/// </summary>
sealed class DockIconsWindow : Window
{
    const double DragThreshold = 6;
    static readonly TimeSpan Ramp = TimeSpan.FromMilliseconds(160);

    readonly System.Windows.Threading.DispatcherTimer concealDelay = new() { Interval = TimeSpan.FromMilliseconds(600) };

    readonly DockWindow owner;
    readonly Canvas canvas = new();
    readonly Rectangle hitArea = new() { Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)) };
    readonly List<FrameworkElement> cellViews = [];
    readonly List<FrameworkElement?> indicators = [];
    nint hwnd;
    PixelRect bounds; // where Place() put this window
    Rect plate; // the plate inside this window, in DIPs
    double? cursor; // along the row, from its start
    double strength; // 0 = no magnification, 1 = full
    double targetStrength;
    bool animating;
    TimeSpan lastFrame;
    bool hoverDirty, hoverTicking;
    int pressIndex = -1;
    Point pressPoint;
    bool dragging;
    MagnifiedCell[] layout = [];
    Border? label; // the theme's name label (dock "label"); null keeps Windows tooltips
    int bounceIndex = -1;
    long bounceStart;
    const double LabelGap = 6, BounceSeconds = 1.4, BouncePeriod = 0.47;

    public DockIconsWindow(DockWindow owner)
    {
        this.owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Content = canvas;
        canvas.Children.Add(hitArea);
        // 256 px icons drawn at 48: the default bilinear filter makes jagged edges.
        RenderOptions.SetBitmapScalingMode(canvas, BitmapScalingMode.HighQuality);
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            SurfaceWindow.MakeOverlay(hwnd);
            SurfaceWindow.AllowActivation(hwnd); // a click must give us the right to bring an app to the front
        };
        MouseMove += OnMouseMove;
        MouseEnter += (_, _) =>
        {
            concealDelay.Stop();
            HoverTicks(true);
        };
        MouseLeave += (_, _) =>
        {
            HoverTicks(false);
            hoverDirty = false;
            if (dragging)
                return;
            Animate(0);
            if (Dock.AutoHide)
                concealDelay.Start();
        };
        concealDelay.Tick += (_, _) =>
        {
            concealDelay.Stop();
            if (Modules.MenuOpen)
                concealDelay.Start(); // a dock menu is open: ask again later
            else if (!IsMouseOver)
                owner.SetRevealed(false);
        };
        AllowDrop = true; // files dragged from Explorer onto the Recycle Bin item
        DragOver += OnDragOver;
        Drop += OnDrop;
        MouseLeftButtonDown += OnLeftDown;
        MouseLeftButtonUp += OnLeftUp;
        MouseRightButtonUp += (_, e) =>
        {
            if (IndexAt(Along(e.GetPosition(canvas))) is >= 0 and var i)
                OpenMenu(i);
        };
        MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle && !dragging && IndexAt(Along(e.GetPosition(canvas))) is >= 0 and var i)
                owner.LaunchNew(owner.Items[i]);
        };
        Closed += (_, _) =>
        {
            HoverTicks(false);
            StopAnimation();
            concealDelay.Stop();
        };
        LostMouseCapture += (_, _) =>
        {
            // Alt+Tab or a menu took the mouse mid-drag: drop the drag instead of staying stuck in it.
            if (!dragging)
                return;
            dragging = false;
            pressIndex = -1;
            Relayout();
        };
    }

    bool flat;

    /// <summary>No magnification and no name label: something stands on the dock.</summary>
    public bool Flat
    {
        set
        {
            flat = value;
            Relayout();
        }
    }

    DockSurface Dock => owner.Dock;

    bool Horizontal => Dock.Edge == Edge.Bottom;

    double MaxScale => Dock.Magnification.Enabled ? Dock.Magnification.MaxScale : 1;

    double RowStart => (Horizontal ? plate.Left : plate.Top) + Dock.Padding;

    /// <summary>Covers the plate, plus room for magnified icons toward the screen and beyond both ends.</summary>
    public void Place(PixelRect plateBounds, PixelRect area)
    {
        double scale = owner.Dpi / 96.0;
        // Room toward the screen for magnified icons, the name label and the launch bounce.
        double grow = Dock.IconSize * (MaxScale - 1) + LabelRoom;
        if (Dock.BounceOnLaunch)
            grow = Math.Max(grow, Dock.IconSize * 0.45);
        int across = SurfaceLayout.ToPhysical(grow, owner.Dpi);
        int along = SurfaceLayout.ToPhysical(grow * (Dock.Magnification.Radius + 1), owner.Dpi);
        var r = Dock.Edge switch
        {
            Edge.Left => new PixelRect(plateBounds.Left, plateBounds.Top - along, plateBounds.Right + across, plateBounds.Bottom + along),
            Edge.Right => new PixelRect(plateBounds.Left - across, plateBounds.Top - along, plateBounds.Right, plateBounds.Bottom + along),
            _ => new PixelRect(plateBounds.Left - along, plateBounds.Top - across, plateBounds.Right + along, plateBounds.Bottom),
        };
        r = new PixelRect(Math.Max(r.Left, area.Left), Math.Max(r.Top, area.Top), Math.Min(r.Right, area.Right), Math.Min(r.Bottom, area.Bottom));

        // Create the window without showing it: the plate decides visibility (auto-hide, full screen).
        new WindowInteropHelper(this).EnsureHandle();
        bounds = r;
        SurfaceWindow.PlaceTopmost(hwnd, r); // also lifts it above the plate, which just moved to the top too
        Width = r.Width / scale;
        Height = r.Height / scale;
        plate = new Rect((plateBounds.Left - r.Left) / scale, (plateBounds.Top - r.Top) / scale, plateBounds.Width / scale, plateBounds.Height / scale);
        canvas.Width = Width;
        canvas.Height = Height;
        Canvas.SetLeft(hitArea, plate.Left);
        Canvas.SetTop(hitArea, plate.Top);
        hitArea.Width = plate.Width;
        hitArea.Height = plate.Height;
        Relayout();
    }

    /// <summary>Auto-hide slide: moves the window by that many pixels from where <see cref="Place"/> put it.</summary>
    public void Shift(int dx, int dy) =>
        SurfaceWindow.PlaceTopmost(hwnd, new PixelRect(bounds.Left + dx, bounds.Top + dy, bounds.Right + dx, bounds.Bottom + dy));

    /// <summary>Recreates the icon views for <see cref="DockWindow.Items"/>.</summary>
    public void Rebuild()
    {
        foreach (var v in cellViews.Concat(indicators.OfType<FrameworkElement>()))
            canvas.Children.Remove(v);
        cellViews.Clear();
        indicators.Clear();
        foreach (var item in owner.Items)
        {
            FrameworkElement view = item.IsSeparator
                ? new Rectangle { Fill = ThemeVisuals.Brush(Dock.Style.Border ?? Dock.Style.Foreground) ?? Brushes.Gray, Opacity = 0.6, IsHitTestVisible = false }
                : new Image { Source = DockIcons.For(owner.Theme, item, owner.Dpi, owner.TrashFull), Stretch = Stretch.Uniform, ToolTip = Dock.Label is null ? DockIcons.Name(item) : null };
            cellViews.Add(view);
            canvas.Children.Add(view);
            var indicator = item.Running is { } app ? Indicator(Dock.RunningIndicator.Count(app.Windows.Count)) : null;
            indicators.Add(indicator);
            if (indicator is not null)
                canvas.Children.Add(indicator);
        }

        Relayout();
    }

    // One mark, or a row of up to three (one per window) along the dock, a mark's size apart; lines share the length.
    FrameworkElement Indicator(int count)
    {
        var ind = Dock.RunningIndicator;
        var brush = ThemeVisuals.Brush(ind.Color ?? Dock.Style.Foreground) ?? Brushes.Black;
        bool line = ind.Shape == IndicatorShape.Line;
        double gap = ind.Size, along = line ? Math.Max(ind.Size, (Dock.IconSize * 0.4 - (count - 1) * gap) / count) : ind.Size;
        var row = new StackPanel { Orientation = Horizontal ? Orientation.Horizontal : Orientation.Vertical, IsHitTestVisible = false };
        for (int k = 0; k < count; k++)
        {
            Shape mark = line ? new Rectangle { RadiusX = ind.Size / 2, RadiusY = ind.Size / 2 } : new Ellipse();
            mark.Fill = brush;
            mark.Width = Horizontal ? along : ind.Size;
            mark.Height = Horizontal ? ind.Size : along;
            mark.Margin = k == 0 ? default : Horizontal ? new Thickness(gap, 0, 0, 0) : new Thickness(0, gap, 0, 0);
            row.Children.Add(mark);
        }

        double total = count * along + (count - 1) * gap;
        row.Width = Horizontal ? total : ind.Size;
        row.Height = Horizontal ? ind.Size : total;
        return row;
    }

    // ----- layout -----

    double Along(Point p) => (Horizontal ? p.X : p.Y) - RowStart;

    int IndexAt(double along)
    {
        for (int i = 0; i < layout.Length; i++)
        {
            if (along >= layout[i].Start && along <= layout[i].Start + layout[i].Length)
                return owner.Items[i].IsSeparator ? -1 : i;
        }

        return -1;
    }

    void Relayout()
    {
        var items = owner.Items;
        if (items.Count != cellViews.Count)
            return;
        var cells = owner.Cells(items);
        double effective = flat ? 1 : 1 + (MaxScale - 1) * strength * strength * (3 - 2 * strength); // smoothstep: soft start and stop
        layout = dragging ? DragLayout(cells) : Magnifier.Layout(cells, Dock.Style.Spacing, cursor, effective, Dock.Magnification.Radius);
        for (int i = 0; i < layout.Length; i++)
            Arrange(i, layout[i]);
        UpdateLabel();
        StretchPlate(cells);
    }

    // The plate follows the magnified row: as far before and after the base row as the outermost icons reach.
    void StretchPlate(List<(double Size, bool Scales)> cells)
    {
        if (layout.Length == 0 || dragging)
        {
            owner.StretchPlate(0, 0);
            return;
        }

        double baseRow = cells.Sum(c => c.Size) + Math.Max(0, cells.Count - 1) * Dock.Style.Spacing;
        double before = Math.Max(0, -layout.Min(c => c.Start));
        double after = Math.Max(0, layout.Max(c => c.Start + c.Length) - baseRow);
        owner.StretchPlate(before, after);
        Canvas.SetLeft(hitArea, Horizontal ? plate.Left - before : plate.Left);
        Canvas.SetTop(hitArea, Horizontal ? plate.Top : plate.Top - before);
        if (Horizontal)
            hitArea.Width = plate.Width + before + after;
        else
            hitArea.Height = plate.Height + before + after;
    }

    double LabelRoom => Dock.Label is { } l ? (l.Text.FontSize ?? 12) * 1.4 + 2 * l.Padding + 2 * LabelGap : 0;

    // The app name above the icon under the mouse, styled by the theme (macOS-like), instead of a Windows tooltip.
    void UpdateLabel()
    {
        if (Dock.Label is not { } style)
            return;
        if (label is null)
        {
            label = new Border
            {
                Background = ThemeVisuals.Brush(style.Background),
                BorderBrush = ThemeVisuals.BorderBrush(style.Border, style.BorderHighlight),
                BorderThickness = new Thickness(style.Border is null && style.BorderHighlight is null ? 0 : 1),
                CornerRadius = new CornerRadius(style.CornerRadius),
                Padding = new Thickness(style.Padding * 2, style.Padding, style.Padding * 2, style.Padding),
                IsHitTestVisible = false,
                Child = new TextBlock(),
            };
            if (style.Shadow)
                label.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1, Opacity = 0.25 };
            ThemeVisuals.ApplyText(label, owner.Theme, style.Text, style.Foreground);
            canvas.Children.Add(label);
        }

        int i = cursor is { } c && strength > 0.5 && !dragging && !flat ? IndexAt(c) : -1;
        if (i < 0)
        {
            label.Visibility = Visibility.Hidden;
            return;
        }

        ((TextBlock)label.Child).Text = DockIcons.Name(owner.Items[i]);
        label.Visibility = Visibility.Visible;
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = label.DesiredSize.Width, h = label.DesiredSize.Height;
        var cell = layout[i];
        double center = RowStart + cell.Start + cell.Length / 2, pad = Dock.Padding;
        var (left, top) = Dock.Edge switch
        {
            Edge.Left => (plate.Left + pad + cell.Length + LabelGap, center - h / 2),
            Edge.Right => (plate.Right - pad - cell.Length - LabelGap - w, center - h / 2),
            _ => (center - w / 2, plate.Bottom - pad - cell.Length - LabelGap - h),
        };
        Canvas.SetLeft(label, Math.Clamp(left, 0, Math.Max(0, Width - w)));
        Canvas.SetTop(label, Math.Max(0, top));
    }

    /// <summary>The launch bounce: a few hops of the icon at <paramref name="index"/>, fading out.</summary>
    public void Bounce(int index)
    {
        bounceIndex = index;
        bounceStart = Environment.TickCount64;
        Animate(targetStrength);
    }

    bool Bouncing => bounceIndex >= 0 && (Environment.TickCount64 - bounceStart) / 1000.0 < BounceSeconds;

    double Lift(int i)
    {
        if (i != bounceIndex || !Bouncing)
            return 0;
        double t = (Environment.TickCount64 - bounceStart) / 1000.0;
        return Dock.IconSize * 0.4 * Math.Abs(Math.Sin(Math.PI * t / BouncePeriod)) * (1 - t / BounceSeconds);
    }

    // Places one cell. Icons sit on the screen-edge side of the plate (inside its padding) and grow away from the edge.
    void Arrange(int i, MagnifiedCell cell)
    {
        double start = RowStart + cell.Start, len = cell.Length, pad = Dock.Padding, size = Dock.IconSize, lift = Lift(i);
        var view = cellViews[i];
        if (owner.Items[i].IsSeparator)
        {
            double inset = size * 0.15;
            if (Horizontal)
                Set(view, start + len / 2 - 0.5, plate.Bottom - pad - size + inset, 1, size - 2 * inset);
            else if (Dock.Edge == Edge.Left)
                Set(view, plate.Left + pad + inset, start + len / 2 - 0.5, size - 2 * inset, 1);
            else
                Set(view, plate.Right - pad - size + inset, start + len / 2 - 0.5, size - 2 * inset, 1);
            return;
        }

        switch (Dock.Edge)
        {
            case Edge.Left:
                Set(view, plate.Left + pad + lift, start, len, len);
                break;
            case Edge.Right:
                Set(view, plate.Right - pad - len - lift, start, len, len);
                break;
            default:
                Set(view, start, plate.Bottom - pad - len - lift, len, len);
                break;
        }

        if (indicators[i] is { } ind)
        {
            double center = start + len / 2;
            switch (Dock.Edge)
            {
                case Edge.Left:
                    Set(ind, plate.Left + (pad - ind.Width) / 2, center - ind.Height / 2, ind.Width, ind.Height);
                    break;
                case Edge.Right:
                    Set(ind, plate.Right - pad + (pad - ind.Width) / 2, center - ind.Height / 2, ind.Width, ind.Height);
                    break;
                default:
                    Set(ind, center - ind.Width / 2, plate.Bottom - pad + (pad - ind.Height) / 2, ind.Width, ind.Height);
                    break;
            }
        }
    }

    static void Set(FrameworkElement e, double left, double top, double width, double height)
    {
        Canvas.SetLeft(e, left);
        Canvas.SetTop(e, top);
        e.Width = width;
        e.Height = height;
    }

    // ----- hover magnification -----

    void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(canvas);
        if (pressIndex >= 0 && e.LeftButton == MouseButtonState.Pressed && !dragging && (p - pressPoint).Length > DragThreshold && pressIndex < owner.Pinned.Count)
        {
            dragging = true;
            CaptureMouse();
        }

        cursor = Along(p);
        if (dragging)
            Relayout();
        else if (strength < 1)
            Animate(1);
        else
            hoverDirty = true; // drawn at the next frame (HoverTick): a fast mouse sends several moves per frame
    }

    // While the mouse is on the dock: at most one hover layout per DWM frame.
    void HoverTick()
    {
        if (!hoverDirty || animating || dragging)
            return;
        hoverDirty = false;
        long work = Stopwatch.GetTimestamp();
        Relayout();
        FrameLog.Step("dock-hover", work);
    }

    void HoverTicks(bool on)
    {
        if (on == hoverTicking)
            return;
        hoverTicking = on;
        if (on)
            FrameTicker.Add(HoverTick);
        else
            FrameTicker.Remove(HoverTick);
    }

    void Animate(double target)
    {
        targetStrength = target;
        if (animating)
            return;
        animating = true;
        lastFrame = TimeSpan.Zero;
        FrameLog.Begin("dock-ramp");
        FrameTicker.Add(OnFrame); // only while animating: an idle dock costs nothing
    }

    // One step per DWM composition (FrameTicker, see SlideAnimation), by the time elapsed.
    void OnFrame()
    {
        var now = TimeSpan.FromTicks(System.Diagnostics.Stopwatch.GetElapsedTime(0).Ticks);
        double step = lastFrame == TimeSpan.Zero ? 0.25 : (now - lastFrame).TotalMilliseconds / Ramp.TotalMilliseconds;
        lastFrame = now;
        strength = targetStrength > strength ? Math.Min(targetStrength, strength + step) : Math.Max(targetStrength, strength - step);
        if (strength == 0)
            cursor = null;
        long work = Stopwatch.GetTimestamp();
        Relayout();
        FrameLog.Step("dock-ramp", work);
        if (strength == targetStrength && !Bouncing)
        {
            bounceIndex = -1;
            Relayout(); // final frame at rest
            StopAnimation();
        }
    }

    void StopAnimation()
    {
        if (!animating)
            return;
        animating = false;
        FrameTicker.Remove(OnFrame);
    }

    // ----- click, menu, drag -----

    void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        pressPoint = e.GetPosition(canvas);
        pressIndex = IndexAt(Along(pressPoint));
    }

    void OnLeftUp(object sender, MouseButtonEventArgs e)
    {
        int index = pressIndex;
        pressIndex = -1;
        if (dragging)
        {
            dragging = false;
            ReleaseMouseCapture();
            int to = DropIndex(Along(e.GetPosition(canvas)), index);
            if (to != index)
                owner.MovePinned(index, to);
            else
                Relayout();
            return;
        }

        if (index >= 0 && index == IndexAt(Along(e.GetPosition(canvas))))
            owner.Activate(owner.Items[index]);
    }

    // While dragging: the base layout with the dragged icon moved to where it would drop, and drawn at the cursor.
    MagnifiedCell[] DragLayout(List<(double Size, bool Scales)> cells)
    {
        int from = pressIndex, to = DropIndex(cursor ?? 0, from);
        var order = DockModel.DragOrder(cells.Count, from, to);
        var placed = Magnifier.Layout(order.Select(i => cells[i]).ToList(), Dock.Style.Spacing, null, 1, 0);
        var result = new MagnifiedCell[cells.Count];
        for (int k = 0; k < order.Length; k++)
            result[order[k]] = placed[k];
        result[from] = result[from] with { Start = (cursor ?? 0) - cells[from].Size / 2 };
        return result;
    }

    /// <summary>The pinned index the dragged icon would land on, from the cursor position in the base layout.</summary>
    int DropIndex(double along, int from) =>
        DockModel.DropIndex(owner.Cells(owner.Items).Select(c => c.Size).ToList(), Dock.Style.Spacing, owner.Pinned.Count, along, from);

    /// <summary>Auto-hide: start (or restart) the countdown that tucks the dock away when the mouse is not on it.</summary>
    public void StartConcealCountdown()
    {
        concealDelay.Stop();
        concealDelay.Start();
    }

    public void OpenMenu(int index)
    {
        var item = owner.Items[index];
        if (item.IsSeparator)
            return;
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = Modules.Plain(DockIcons.Name(item)), IsEnabled = false });
        menu.Items.Add(new Separator());
        switch (item.Extra)
        {
            case DockModel.Downloads:
                OpenDownloads(menu, index);
                return;
            case DockModel.Trash:
                menu.Items.Add(Modules.Item(Strings.DockOpen, RecycleBin.Open));
                menu.Items.Add(Modules.Item(Strings.DockEmptyTrash, DockWindow.EmptyTrash, owner.TrashFull)); // Windows asks first
                Modules.Open(menu, cellViews[index], Dock.Edge);
                return;
        }

        // The app's windows, most recently used first: a click brings that one to the front.
        foreach (nint w in item.Running?.Windows ?? [])
        {
            string title = WindowTools.TitleOf(w);
            menu.Items.Add(Modules.Item(Modules.Plain(title.Length > 60 ? title[..59] + "…" : title is "" ? DockIcons.Name(item) : title), () => WindowTools.Activate(w)));
        }

        if (item.IsRunning)
            menu.Items.Add(new Separator());
        if (item.Pinned is null)
            menu.Items.Add(Modules.Item(Strings.DockKeep, () => owner.KeepInDock(item)));
        else
            menu.Items.Add(Modules.Item(Strings.DockRemove, () => owner.RemoveFromDock(item)));
        if (item.IsRunning)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Modules.Item(item.Running!.Windows.Count > 1 ? Strings.DockCloseAll : Strings.DockClose, () => owner.CloseWindows(item)));
        }

        Modules.Open(menu, cellViews[index], Dock.Edge);
    }

    // The newest downloads, read off the UI thread; the menu opens when the list is ready.
    void OpenDownloads(ContextMenu menu, int index)
    {
        if (DockIcons.Downloads is not { } folder)
            return;
        var view = cellViews[index];
        Task.Run(() => DownloadsStack.Latest(folder, 10)).ContinueWith(t => Dispatcher.InvokeAsync(() =>
        {
            if (t.Status != TaskStatus.RanToCompletion || !IsLoaded || index >= cellViews.Count || cellViews[index] != view)
                return; // a failed read (already logged), or the dock was rebuilt meanwhile
            foreach (string path in t.Result)
                menu.Items.Add(Modules.Item(Modules.Plain(System.IO.Path.GetFileName(path)), () => SystemActions.Open(path)));
            if (t.Result.Count == 0)
                menu.Items.Add(Modules.Header(Strings.DockNoFiles));
            menu.Items.Add(new Separator());
            menu.Items.Add(Modules.Item(Strings.DockOpenFolder, () => SystemActions.Open(folder)));
            Modules.Open(menu, view, Dock.Edge);
        }), TaskScheduler.Default);
    }

    // ----- files dropped on the Recycle Bin -----

    int TrashIndexAt(DragEventArgs e) =>
        IndexAt(Along(e.GetPosition(canvas))) is >= 0 and var i && owner.Items[i].Extra == DockModel.Trash ? i : -1;

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = TrashIndexAt(e) >= 0 && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (TrashIndexAt(e) >= 0 && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
            DockWindow.MoveToTrash(paths);
        // Answer "nothing done": told "moved", Explorer may delete the source files itself, for good.
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Debug self-test: magnify as if the cursor were at <paramref name="fraction"/> of the row (null: stop).</summary>
    public void Hover(double? fraction)
    {
        var cells = owner.Cells(owner.Items);
        double row = cells.Sum(c => c.Size) + Math.Max(0, cells.Count - 1) * Dock.Style.Spacing;
        cursor = fraction * row;
        strength = fraction is null ? 0 : 1;
        Relayout();
    }

    /// <summary>
    /// Debug self-test: moves a virtual cursor across the dock for two seconds at full magnification, one step per
    /// DWM frame (FrameTicker, as the real animations), and logs the frame rate and the slowest frame.
    /// </summary>
    public void Sweep()
    {
        var cells = owner.Cells(owner.Items);
        double row = cells.Sum(c => c.Size) + Math.Max(0, cells.Count - 1) * Dock.Style.Spacing;
        var clock = Stopwatch.StartNew();
        var frames = new List<double>();
        double last = 0;
        strength = 1;
        Action? tick = null;
        tick = () =>
        {
            double t = clock.Elapsed.TotalMilliseconds;
            frames.Add(t - last);
            last = t;
            cursor = row * Math.Min(1, t / 2000);
            long work = Stopwatch.GetTimestamp();
            Relayout();
            FrameLog.Step("dock-sweep", work);
            if (t < 2000)
                return;
            FrameTicker.Remove(tick!);
            strength = 0;
            cursor = null;
            Relayout();
            var steady = frames.Skip(1).ToList();
            Log.Write($"dock sweep: {steady.Count} frames in {t:F0} ms = {steady.Count / (t / 1000):F1} fps, slowest {steady.DefaultIfEmpty(0).Max():F1} ms");
        };
        FrameTicker.Add(tick);
    }
}

using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Dock;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Interop;
using Veneer.Interop.Lens;

namespace Veneer.App;

/// <summary>
/// The dock, as two windows: this one is the blurred plate (it also reserves the screen strip), and a transparent
/// <see cref="DockIconsWindow"/> on top draws the icons. Magnified icons grow out of the plate, and the empty parts
/// of the icons window let clicks through to whatever is behind.
/// </summary>
sealed class DockWindow : Window
{
    readonly Theme theme;
    readonly DockSurface dock;
    readonly PixelRect area;
    readonly uint dpi;
    readonly AppWindowTracker tracker;
    readonly AppList apps;
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly DockIconsWindow icons;
    readonly DispatcherTimer trashCheck = new() { Interval = TimeSpan.FromMilliseconds(300) };
    uint[] trashWatch = [];
    EdgeTrigger? trigger;
    AppBar? appBar;
    GlassPlate? plate;
    readonly bool forLens;

    /// <summary>Null without a <see cref="GlassPlate"/>.</summary>
    internal ScreenLens? Lens { get; private set; }

    /// <summary>Whether this window can show, or not show, the lens: a dock whose corners Windows rounds needs another one.</summary>
    internal bool FitsLens(bool on) => !dock.Style.Blur || CornerRadiusPx > SurfaceWindow.MaxNativeCornerRadius || on == forLens;

    nint hwnd;
    bool revealed = true;
    bool fullScreen;
    bool closed;
    PixelRect? panel; // the widget catalog's panel fully out, while one stands on the plate
    bool grown; // a window Windows shapes itself has the catalog's size now
    PixelRect restWindow; // this window without it: the plate plus the room for magnification
    readonly SlideAnimation slide;
    PixelRect basePlate; // where the plate rests in the strip the shell granted
    PixelRect origin; // basePlate moved by the auto-hide slide; the plate stretches from here while icons are magnified
    int room; // extra window length on each side for the stretched glass (0: the window itself stretches)
    PixelRect? moving; // where the window goes once the glass values are committed (see MoveUnderPlate)
    int moves;
    Task resized = Task.CompletedTask;

    public DockWindow(Theme theme, DockSurface dock, PixelRect area, uint dpi, AppWindowTracker tracker, string? overridesPath, bool forLens = false)
    {
        this.theme = theme;
        this.dock = dock;
        this.forLens = forLens;
        this.area = area;
        this.dpi = dpi;
        this.tracker = tracker;
        slide = new SlideAnimation($"slide-{dock.Id}", ApplySlide, _ => ApplyVisibility());
        var extras = new List<string>();
        if (dock.Downloads)
            extras.Add(DockModel.Downloads);
        if (dock.Trash)
            extras.Add(DockModel.Trash);
        apps = new AppList(dock.Id, dock.DefaultPinned, tracker, overridesPath, dock.SeparateRunning, () => Refresh(force: true), extras);
        trashCheck.Tick += (_, _) =>
        {
            trashCheck.Stop();
            CheckTrash();
        };
        Title = $"Veneer {dock.Id}";
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        if (Layered)
        {
            // Per-pixel transparent, so the corners outside the rounded plate stay empty.
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow; // WS_CAPTION for the blurred backdrop, see SurfaceWindow
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                GlassFrameThickness = new Thickness(-1),
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                UseAeroCaptionButtons = false,
            });
        }

        // With a GlassPlate the plate is drawn by composition; this almost invisible shape only keeps the plate
        // clickable (a per-pixel transparent window lets clicks through where it is fully transparent).
        Content = Layered && dock.Style.Blur ? HitShape() : Plate();
        icons = new DockIconsWindow(this);

        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            Refresh();
        };
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(hwnd);
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            source.AddHook(Hook);
            if (Layered)
                SurfaceWindow.MakeOverlay(hwnd);
            else
                SurfaceWindow.Apply(hwnd, dock.Style.Blur, CornerRadiusPx);

            if (Layered && dock.Style.Blur)
            {
                try
                {
                    var style = dock.Style;
                    plate = new GlassPlate(hwnd, CornerRadiusPx, style.Background, style.Border, style.BorderHighlight, SurfaceLayout.ToPhysical(1, dpi));
                    Lens = new ScreenLens(plate, $"dock \"{dock.Id}\"", style, dock.CornerRadius, dpi, LensSides.All, () => [hwnd, new WindowInteropHelper(icons).Handle]);
                }
                catch (Exception e)
                {
                    // Keep a working dock: the WPF plate over a plain blur, with square blurred corners.
                    Log.Write($"dock: rounded glass not available, using the plain blur: {e.Message}");
                    Content = Plate();
                    SurfaceWindow.ApplyPopupBlur(hwnd, 0, round: false, acrylic: false);
                }
            }

            if (dock.Trash)
            {
                trashWatch = RecycleBin.Watch(hwnd);
                CheckTrash();
            }

            appBar = new AppBar(hwnd);
            appBar.FullScreenChanged += full => FullScreenChanged?.Invoke(full);
            appBar.Moved += FollowShell;
            // An owned window always stays above its owner: the icons can never fall behind the plate, even when
            // the shell moves the plate (which puts it back on top of the topmost band).
            icons.Owner = this;
        };
        tracker.Changed += OnWindowsChanged;
        Closed += (_, _) =>
        {
            // A rebuild closes this window: nothing queued may touch it afterwards (a pending debounce tick would
            // call Show on a closed window, which throws).
            closed = true;
            apps.Closed = true;
            debounce.Stop();
            trashCheck.Stop();
            slide.Stop();
            Lens?.Close();
            RecycleBin.Unwatch(trashWatch);
            tracker.Changed -= OnWindowsChanged;
            icons.Close();
            trigger?.Close();
        };
    }

    public Theme Theme => theme;

    public DockSurface Dock => dock;

    public uint Dpi => dpi;

    /// <summary>The pinned list in use: the theme's, with the user's changes from the overrides file.</summary>
    public List<string> Pinned => apps.Pinned;

    public List<DockItem> Items => apps.Items;

    public event Action<bool>? FullScreenChanged;

    int CornerRadiusPx => SurfaceLayout.ToPhysical(dock.CornerRadius, dpi);

    // Above the radius DWM can round, DWM's backdrop and frame would fill the square corners: the window is per-pixel
    // transparent instead, and the plate is drawn by WPF, or by a GlassPlate when it is blurred.
    bool Layered => CornerRadiusPx > SurfaceWindow.MaxNativeCornerRadius || forLens && dock.Style.Blur;

    System.Windows.Controls.Border Plate() => new()
    {
        Background = ThemeVisuals.Brush(dock.Style.Background),
        BorderBrush = ThemeVisuals.BorderBrush(dock.Style.Border, dock.Style.BorderHighlight),
        BorderThickness = new Thickness(dock.Style.Border is null && dock.Style.BorderHighlight is null ? 0 : 1),
        CornerRadius = new CornerRadius(dock.CornerRadius),
    };

    System.Windows.Controls.Border HitShape() => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
        CornerRadius = new CornerRadius(dock.CornerRadius),
    };

    int Thickness => SurfaceLayout.ToPhysical(dock.IconSize + 2 * dock.Padding, dpi);

    /// <summary>Length of a separator cell along the dock, in DIPs.</summary>
    public double SeparatorLength => 2 * dock.Style.Spacing + 1;

    /// <summary>Base (unmagnified) cell sizes along the dock, in DIPs.</summary>
    public List<(double Size, bool Scales)> Cells(IEnumerable<DockItem> items) =>
        items.Select(i => i.IsSeparator ? (SeparatorLength, false) : ((double)dock.IconSize, true)).ToList();

    void OnWindowsChanged() => debounce.Start(); // restarts the countdown on every event of a burst

    /// <summary>Builds the items for the current windows and places the dock. Call once after Show().</summary>
    public void Refresh(bool force = false)
    {
        if (closed)
            return;
        if (!apps.Update(force))
            return; // same icons; the items now carry the new window handles
        Place();
        icons.Rebuild();
    }

    /// <summary>Debug self-test "demo": ignore running apps, so public screenshots show only the theme's pinned apps.</summary>
    public static bool Demo { get; set; }

    void Place()
    {
        if (appBar is null)
            return;
        var cells = Cells(Items);
        double row = cells.Sum(c => c.Size) + Math.Max(0, cells.Count - 1) * dock.Style.Spacing;
        int length = SurfaceLayout.ToPhysical(Math.Max(row, dock.IconSize) + 2 * dock.Padding, dpi);
        int margin = SurfaceLayout.ToPhysical(dock.Margin, dpi);
        int strip = Thickness + margin;
        var desired = dock.Edge switch
        {
            Edge.Left => area with { Right = area.Left + strip },
            Edge.Right => area with { Left = area.Right - strip },
            _ => area with { Top = area.Bottom - strip },
        };
        // With composition glass the window is made long enough for the most magnified row once, and the glass is
        // stretched inside it: resizing this per-pixel transparent window on every frame cost ~10 ms (frame log).
        room = plate is not null && dock.Magnification.Enabled
            ? SurfaceLayout.ToPhysical(dock.IconSize * (dock.Magnification.MaxScale - 1) * (dock.Magnification.Radius + 1), dpi)
            : 0;
        if (room > 0)
            Content = null; // fully click-through: the icons window above takes the clicks on the plate
        // An auto-hidden dock never reserves space: it covers windows only while shown.
        appBar.Place(dock.Edge, desired, dock.ReserveSpace && !dock.AutoHide, granted =>
        {
            basePlate = DockModel.Place(granted, dock.Edge, length, Thickness, margin);
            restWindow = Along(basePlate, room, room, granted);
            return panel is { } full && (Layered || grown) ? Cover(restWindow, full) : restWindow;
        });
        FollowShell();
    }

    // The rest of the dock follows its window: after Place(), and when the shell moves the window by itself (the Windows
    // taskbar comes back under the dock).
    void FollowShell()
    {
        if (closed || basePlate.Width == 0)
            return;
        origin = basePlate;
        moving = null; // the shell placed the window: a move still waiting for its commit is void
        moves++;
        DrawPlate(basePlate);
        icons.Place(basePlate, area);
        if (dock.AutoHide)
        {
            trigger ??= new EdgeTrigger(() => SetRevealed(true));
            trigger.Place(basePlate, area, dock.Edge);
        }

        if (slide.Progress > 0)
            ApplySlide(slide.Progress);
        ApplyVisibility();
        PlateChanged?.Invoke();
    }

    // Auto-hide: plate (with its current stretch) and icons move together toward the screen edge.
    void ApplySlide(double progress)
    {
        if (appBar is null || closed || basePlate.Width == 0)
            return;
        var to = SurfaceLayout.Tucked(basePlate, area, dock.Edge, progress);
        int dx = to.Left - origin.Left, dy = to.Top - origin.Top;
        origin = to;
        var b = appBar.Bounds;
        appBar.MoveWindow(new PixelRect(b.Left + dx, b.Top + dy, b.Right + dx, b.Bottom + dy));
        icons.Shift(to.Left - basePlate.Left, to.Top - basePlate.Top);
        Lens?.Move(appBar.Bounds);

        // Fades as it slides. A DWM-drawn backdrop (radius up to 8) cannot fade: only the tint and icons do then.
        double opacity = 1 - progress;
        if (plate is not null)
            plate.Opacity = (float)opacity;
        if (Content is UIElement content)
            content.Opacity = opacity;
        icons.Opacity = opacity;
    }

    /// <summary>
    /// Stretches the plate along the dock by <paramref name="before"/> and <paramref name="after"/> DIPs so that it
    /// keeps holding the magnified icons (macOS does the same). Called on every magnification frame.
    /// </summary>
    public void StretchPlate(double before, double after)
    {
        if (appBar is null || closed || origin.Width == 0 || panel is not null)
            return;
        int b = SurfaceLayout.ToPhysical(before, dpi), a = SurfaceLayout.ToPhysical(after, dpi);
        long work = System.Diagnostics.Stopwatch.GetTimestamp();
        if (room > 0)
        {
            DrawPlate(Along(origin, b, a, appBar.Bounds)); // inside the window, which never resizes
        }
        else
        {
            var rect = Along(origin, b, a, null);
            if (rect == appBar.Bounds)
                return;
            appBar.MoveWindow(rect);
            plate?.Resize(rect.Width, rect.Height);
            Lens?.Place(rect, new PixelRect(0, 0, rect.Width, rect.Height));
        }

        FrameLog.Step("dock-plate", work);
    }

    // The plate rect grown along the dock by before/after pixels, kept inside limit when given.
    PixelRect Along(PixelRect r, int before, int after, PixelRect? limit)
    {
        var grown = dock.Edge is Edge.Left or Edge.Right
            ? r with { Top = r.Top - before, Bottom = r.Bottom + after }
            : r with { Left = r.Left - before, Right = r.Right + after };
        return limit is { } l
            ? new PixelRect(Math.Max(grown.Left, l.Left), Math.Max(grown.Top, l.Top), Math.Min(grown.Right, l.Right), Math.Min(grown.Bottom, l.Bottom))
            : grown;
    }

    /// <summary>Where the plate rests (shown, not magnified), in physical pixels.</summary>
    public PixelRect PlateRect => basePlate;

    /// <summary>The plate moved or changed length.</summary>
    public event Action? PlateChanged;

    /// <summary>
    /// The widget catalog comes out of the plate, up to <paramref name="full"/> (physical pixels): the plate itself is
    /// stretched around it (<see cref="Stretch"/>), so there is one shape and no joint. The window grows once to hold
    /// both, magnification stops and the dock stays shown. Call again when <paramref name="full"/> changes.
    /// </summary>
    public void Attach(PixelRect full)
    {
        if (closed || appBar is null || panel == full)
            return;
        bool first = panel is null;
        if (first && (!revealed || slide.Running))
        {
            revealed = true;
            slide.Run(hide: false, instant: true); // the panel stretches from where the plate rests
            ApplyVisibility();
        }

        panel = full;
        Lens?.Blocked = true;
        if (Layered)
            MoveUnderPlate(Cover(restWindow, full));
        DrawPlate(origin); // before the icons go flat: never an old shape under them
        if (!first)
            return;
        if (plate is not null && Content is UIElement hit)
            hit.Visibility = Visibility.Hidden; // the panel takes its own clicks: nothing else in the grown window may
        icons.Flat = true;
        // No blur under the text: the fill is made nearly opaque, as the catalog's own is elsewhere.
        if (plate is null && (Layered || !dock.Style.Blur) && Content is System.Windows.Controls.Border painted)
        {
            var tint = dock.Style.Background ?? new ThemeColor(0xFF, 0x20, 0x20, 0x20);
            painted.Background = ThemeVisuals.Brush(tint with { A = Math.Max(tint.A, (byte)0xF2) });
        }
    }

    /// <summary>
    /// Completes once the window has the size <see cref="Attach"/> asked for: a stretch started before that is cut off
    /// at the old window, and the glass then shows in one step.
    /// </summary>
    public async Task Resized()
    {
        while (!resized.IsCompleted)
            await resized; // a later Attach replaces it
    }

    /// <summary>The plate, with its tint and border, as this one rounded rectangle (physical pixels).</summary>
    public void Stretch(PixelRect shape)
    {
        if (closed || appBar is null || panel is not { } full)
            return;
        // Up to the native radius Windows shapes the window itself: it takes the final size in one step, not per frame.
        if (!Layered)
        {
            grown = shape != origin;
            appBar.MoveWindow(grown ? Cover(restWindow, full) : restWindow);
        }
        DrawPlate(shape);
    }

    /// <summary>
    /// The same from one shape to another, moved by DWM at the display's rate; false when only <see cref="Stretch"/>
    /// can do it (no composition glass). The next <see cref="Stretch"/> ends it.
    /// </summary>
    public bool Glide(PixelRect from, PixelRect to)
    {
        if (closed || appBar is null || panel is null || plate is null || !Layered)
            return false;
        var w = moving ?? appBar.Bounds;
        if (moving is null)
            plate.Settle();
        PixelRect Inside(PixelRect r) => new(r.Left - w.Left, r.Top - w.Top, r.Right - w.Left, r.Bottom - w.Top);
        plate.Glide(Inside(from), Inside(to), SlideAnimation.Duration);
        return true;
    }

    /// <summary>The catalog is gone: the plate and its window are the dock's alone again.</summary>
    public void Detach()
    {
        if (closed || appBar is null || panel is null)
            return;
        panel = null;
        grown = false;
        if (plate is null && Content is System.Windows.Controls.Border painted) // not the hit shape: its gaps stay clickable
            painted.Background = ThemeVisuals.Brush(dock.Style.Background);
        MoveUnderPlate(restWindow);
        DrawPlate(origin); // before the icons magnify again
        Lens?.Blocked = false;
        if (Content is UIElement hit)
            hit.Visibility = Visibility.Visible;
        icons.Flat = false;
        if (dock.AutoHide)
            icons.StartConcealCountdown(); // the mouse may never come back to it
    }

    static PixelRect Cover(PixelRect a, PixelRect b) =>
        new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

    // Resizes the window around composition glass. A window move shows on the next frame, the glass values only once
    // committed (on the UI thread's next pass, which can be long when opening the catalog): moved first, the glass
    // showed for ~80 ms at its old place in the grown window (a grey strip on top of the panel, frame capture). So the
    // glass is rebased on the new window first, and the window follows its commit. Call DrawPlate right after.
    void MoveUnderPlate(PixelRect to)
    {
        if (plate is null || appBar!.Bounds == to)
        {
            moving = null; // closed before it had grown: the move still waiting would grow it for good
            moves++;
            appBar!.MoveWindow(to);
            return;
        }

        plate.Rebase(appBar.Bounds, to);
        moving = to;
        int ticket = ++moves;
        long asked = System.Diagnostics.Stopwatch.GetTimestamp();
        resized = Follow();

        async Task Follow()
        {
            // A commit that never reports back must not leave the window small: then it moves anyway.
            await Task.WhenAny(GlassPlate.CommitAsync(), Task.Delay(250));
            if (closed || ticket != moves || appBar is null)
                return;
            appBar.MoveWindow(to);
            moving = null; // the next DrawPlate, a frame or more later, puts the glass back on the window's corner
            Log.Write($"dock: window resized {System.Diagnostics.Stopwatch.GetElapsedTime(asked).TotalMilliseconds:0} ms after its glass, once committed");
        }
    }

    // The glass at this screen rect, inside the plate window. Without composition glass WPF paints it: its margins.
    void DrawPlate(PixelRect r)
    {
        if (appBar is null)
            return;
        var w = moving ?? appBar.Bounds;
        if (plate is not null)
        {
            if (moving is null)
                plate.Settle();
            plate.SetBounds(r.Left - w.Left, r.Top - w.Top, r.Width, r.Height);
            Lens?.Place(w, new PixelRect(r.Left - w.Left, r.Top - w.Top, r.Right - w.Left, r.Bottom - w.Top));
        }
        else if (Layered && Content is FrameworkElement painted)
        {
            double dip = 96.0 / dpi;
            painted.Margin = new Thickness(Math.Max(0, r.Left - w.Left) * dip, Math.Max(0, r.Top - w.Top) * dip,
                Math.Max(0, w.Right - r.Right) * dip, Math.Max(0, w.Bottom - r.Bottom) * dip);
        }
    }

    /// <summary>Plate and icons are shown unless a full-screen app is in front or the auto-hidden dock is tucked away.</summary>
    public bool ShowsSurfaces => !closed && !fullScreen && (revealed || slide.Running || !dock.AutoHide);

    // The edge strip exists only while the dock is tucked away, so it never covers the dock's own bottom pixels.
    bool ShowsTrigger => !closed && !fullScreen && dock.AutoHide && !revealed;

    void ApplyVisibility()
    {
        if (closed)
            return;
        Lens?.Hidden = !ShowsSurfaces;
        if (ShowsSurfaces)
        {
            if (!IsVisible)
                Show();
            icons.Show();
        }
        else
        {
            Hide();
            icons.Hide(); // an owned window does not hide with its owner
        }

        if (trigger is not null)
            trigger.Visibility = ShowsTrigger ? Visibility.Visible : Visibility.Hidden;
    }

    /// <summary>Auto-hide: slides the plate and the icons in or out.</summary>
    public void SetRevealed(bool show)
    {
        if (show == revealed || !dock.AutoHide || closed || !show && panel is not null)
            return;
        revealed = show;
        if (show)
        {
            Place(); // shows them where the slide is now (tucked away, or halfway out)
            icons.StartConcealCountdown(); // hides again if the mouse leaves without ever reaching the icons
        }

        slide.Run(hide: !show); // before ApplyVisibility: a running slide keeps the surfaces shown
        ApplyVisibility();
    }

    /// <summary>A full-screen app (game, video) is in front: hide plate, icons and edge strip together.</summary>
    public void SetFullScreen(bool value)
    {
        fullScreen = value;
        ApplyVisibility();
    }

    /// <summary>Called once the dock is shown: an auto-hidden dock starts hidden.</summary>
    public void Start()
    {
        Refresh(force: true);
        if (dock.AutoHide)
        {
            revealed = false;
            slide.Run(hide: true, instant: true);
        }
    }

    /// <summary>
    /// The theme reloaded and only the pinned list changed (usually our own write to the overrides file): update in
    /// place, without rebuilding every surface.
    /// </summary>
    public void UpdatePinned(IReadOnlyList<string> pinned)
    {
        if (!closed && apps.SetPinned(pinned))
            Refresh(force: true);
    }

    public void RemoveAppBar() => appBar?.Remove();

    public void OnShellRestarted()
    {
        appBar?.OnShellRestarted();
        FollowShell(); // the shell may have given the dock another strip; it raises no Moved for this
        if (!dock.Trash || closed)
            return;
        // The notifications may have gone with the old Explorer: register again and ask once.
        RecycleBin.Unwatch(trashWatch);
        trashWatch = RecycleBin.Watch(hwnd);
        CheckTrash();
    }

    nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (SurfaceWindow.WndProc(hwnd, msg, wParam, lParam, out nint result))
        {
            handled = true;
            return result;
        }

        if (msg == RecycleBin.ChangedMessage)
        {
            trashCheck.Stop(); // emptying a full bin sends a burst: ask once it is over
            trashCheck.Start();
            handled = true;
            return 0;
        }

        if (appBar?.WndProc(msg, wParam, lParam) == true)
            handled = true;
        return 0;
    }

    // ----- Recycle Bin -----

    /// <summary>The Recycle Bin holds files: its dock item shows the full icon.</summary>
    public bool TrashFull { get; private set; }

    // The query asks every drive, so it runs off the UI thread; the icon changes when the answer arrives.
    void CheckTrash() => Task.Run(() =>
    {
        bool full = !RecycleBin.IsEmpty();
        Dispatcher.InvokeAsync(() =>
        {
            if (closed || full == TrashFull)
                return;
            Log.Write($"{dock.Id}: recycle bin {(full ? "full" : "empty")}");
            TrashFull = full;
            icons.Rebuild();
        });
    });

    /// <summary>Empties the Recycle Bin after Windows' own confirmation, which may take a while: off the UI thread.</summary>
    public static void EmptyTrash() => RunShellOperation(RecycleBin.Empty);

    /// <summary>Files dropped on the Recycle Bin item go to the bin through Windows, with its progress and undo.</summary>
    public static void MoveToTrash(IReadOnlyList<string> paths) => RunShellOperation(() => RecycleBin.Delete(paths));

    // Shell file operations show their own windows and want a single-threaded apartment.
    static void RunShellOperation(Action action)
    {
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Log.Write($"recycle bin: {e.Message}");
            }
        }) { IsBackground = true, Name = "Veneer shell operation" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    // ----- actions on items -----

    public void Activate(DockItem item)
    {
        switch (item.Extra)
        {
            case DockModel.Trash:
                RecycleBin.Open();
                return;
            case DockModel.Downloads:
                if (Items.IndexOf(item) is >= 0 and var i)
                    icons.OpenMenu(i);
                return;
        }

        if (apps.Activate(item) && dock.BounceOnLaunch && Items.IndexOf(item) is >= 0 and var index)
            icons.Bounce(index);
    }

    public void LaunchNew(DockItem item)
    {
        if (apps.LaunchNew(item) && dock.BounceOnLaunch && Items.IndexOf(item) is >= 0 and var index)
            icons.Bounce(index);
    }

    public void CloseWindows(DockItem item) => apps.CloseWindows(item);

    public void KeepInDock(DockItem item) => apps.Pin(item);

    public void RemoveFromDock(DockItem item) => apps.Unpin(item);

    public void MovePinned(int from, int to) => apps.Move(from, to);

    // ----- debug self-test hooks -----

    int Find(string text) => Items.FindIndex(i => i.Key.Contains(text, StringComparison.OrdinalIgnoreCase));

    public void ClickItem(string text)
    {
        if (Find(text) is >= 0 and var i)
            Activate(Items[i]);
    }

    public void CloseItem(string text)
    {
        if (Find(text) is >= 0 and var i)
            CloseWindows(Items[i]);
    }

    public void PinItem(string text)
    {
        if (Find(text) is >= 0 and var i)
            KeepInDock(Items[i]);
    }

    public void UnpinItem(string text)
    {
        if (Find(text) is >= 0 and var i)
            RemoveFromDock(Items[i]);
    }

    public void OpenMenu(string text)
    {
        if (Find(text) is >= 0 and var i)
            icons.OpenMenu(i);
    }

    public void Sweep() => icons.Sweep();

    public void Hover(double? fraction) => icons.Hover(fraction);

    public bool Revealed => revealed;

    /// <summary>Where the plate is, in physical pixels.</summary>
    public PixelRect Bounds => origin;

    /// <summary>The icons' drawing surface, for a WPF-only rendering in self-tests.</summary>
    public FrameworkElement? IconsView => icons.Content as FrameworkElement;
}

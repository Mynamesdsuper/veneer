using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Veneer.Core;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;
using Veneer.Interop;
using Veneer.Interop.Lens;

namespace Veneer.App;

/// <summary>
/// One bar from the theme: an edge window with start / center / end module zones. A bar with a <c>margin</c> floats
/// inside its screen strip; above the radius DWM can round, it is drawn like the dock's plate (per-pixel transparent
/// window, blur from a <see cref="GlassPlate"/>).
/// </summary>
sealed class BarWindow : Window
{
    BarSurface bar;
    ModuleContext ctx;
    readonly PixelRect strip;
    readonly int margin;
    readonly int radius;
    readonly uint dpi;
    readonly Border root;

    /// <summary>The bar's modules (debug renderings).</summary>
    internal Border ModulesView => root;
    AppBar? appBar;
    GlassPlate? plate;

    /// <summary>Null while this bar cannot show it: no glass, or (with corners DWM rounds) not switched on.</summary>
    internal ScreenLens? Lens { get; private set; }

    readonly SlideAnimation slide;
    readonly System.Windows.Threading.DispatcherTimer conceal = new() { Interval = TimeSpan.FromMilliseconds(600) };
    EdgeTrigger? trigger;
    PixelRect placed; // where Place() put the bar, before any auto-hide slide
    bool revealed = true;
    bool fullScreen;

    public BarWindow(Theme theme, BarSurface bar, PixelRect strip, uint dpi, AppWindowTracker? apps, string? overridesPath,
        Veneer.Core.Widgets.WidgetState? widgetState = null)
    {
        this.bar = bar;
        this.strip = strip;
        this.dpi = dpi;
        slide = new SlideAnimation($"slide-{bar.Id}", ApplySlide, _ => ApplyVisibility());
        conceal.Tick += (_, _) =>
        {
            // Still on the bar, or one of its menus is open: ask again at the next tick.
            if (IsMouseOver || modules?.IsMouseOver == true || Modules.MenuOpen || WidgetCatalog.IsOpen)
                return;
            conceal.Stop();
            SetRevealed(false);
        };
        if (bar.AutoHide)
        {
            MouseEnter += (_, _) => conceal.Stop();
            MouseLeave += (_, _) => conceal.Start();
        }

        Closed += (_, _) =>
        {
            slide.Stop();
            conceal.Stop();
            trigger?.Close();
            Lens?.Close();
        };
        margin = SurfaceLayout.ToPhysical(bar.Margin, dpi);
        radius = SurfaceLayout.ToPhysical(bar.CornerRadius, dpi);
        Title = $"Veneer {bar.Id}";
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Background = Brushes.Transparent;
        if (Layered)
        {
            // Per-pixel transparent, so the corners outside the rounded bar stay empty.
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
        }
        else
        {
            // WS_CAPTION is needed for the blurred backdrop; the WindowChrome hides the frame. See SurfaceWindow.
            WindowStyle = WindowStyle.SingleBorderWindow;
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                GlassFrameThickness = new Thickness(-1),
                CaptionHeight = 0,
                ResizeBorderThickness = new Thickness(0),
                UseAeroCaptionButtons = false,
            });
        }

        // Start where the bar goes (in DIPs) so it does not flash elsewhere before Place().
        var rect = SurfaceLayout.Float(strip, bar.Edge, margin);
        double scale = dpi / 96.0;
        Left = rect.Left / scale;
        Top = rect.Top / scale;
        Width = rect.Width / scale;
        Height = rect.Height / scale;

        // WPF lays out a captioned window at least as large as the system minimum it saw at creation (SM_CYMINTRACK,
        // 34 px here), whatever the real window size: pin the content to the bar's thickness, or a thin bar's modules
        // sit off-center and its edge line falls outside the window. The length still follows the window.
        ctx = new ModuleContext(theme, bar.Edge, bar, apps, overridesPath, dpi, widgetState);
        root = BuildContent(theme, bar, ctx);
        // A right click that no module answered (the bar itself, the clock, the volume...) offers the widget catalog.
        root.MouseRightButtonUp += OnRightClick;
        MouseRightButtonUp += OnRightClick;
        Paint(glass: Layered && bar.Style.Blur);
        if (bar.Edge is Edge.Top or Edge.Bottom)
        {
            root.Height = Height;
            root.VerticalAlignment = VerticalAlignment.Top;
        }
        else
        {
            root.Width = Width;
            root.HorizontalAlignment = HorizontalAlignment.Left;
        }

        if (Layered && bar.Style.Blur)
        {
            // A GlassPlate hides its window's WPF content, so the modules live in a transparent window on top (as the
            // dock's icons do); this window keeps only an almost invisible shape and reserves the screen strip.
            Content = new Border { Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), CornerRadius = new CornerRadius(bar.CornerRadius) };
            modules = CreateModulesWindow();
        }
        else
        {
            Content = root;
        }

        // An owned window does not hide with its owner (full-screen apps hide the bar).
        IsVisibleChanged += (_, _) =>
        {
            Lens?.Hidden = !IsVisible;
            if (!IsVisible)
                modules?.Hide();
            else if (modules is not null)
                Follow(); // shows it again where the bar is (before the first Place there is nowhere to show it)
        };
        Closed += (_, _) => modules?.Close();

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(hwnd);
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            source.AddHook(Hook);
            if (Layered)
            {
                SurfaceWindow.MakeOverlay(hwnd);
                if (bar.Style.Blur)
                    TryGlass(hwnd);
            }
            else
            {
                SurfaceWindow.Apply(hwnd, bar.Style.Blur, radius);
                // A bar on the edge casts no shadow (a forced-active window would darken the desktop); a floating one keeps it.
                if (!Floating)
                    SurfaceWindow.RemoveShadow(hwnd);
            }

            if (SwitchesApps)
                SurfaceWindow.AllowActivation(hwnd); // see DockIconsWindow: clicks on apps must bring them to the front

            appBar = new AppBar(hwnd);
            appBar.FullScreenChanged += full => FullScreenChanged?.Invoke(full);
            appBar.Moved += Follow;
            // An owned window always stays above its owner, even when the shell moves the bar.
            if (modules is not null)
                modules.Owner = this;
        };
    }

    BarModulesWindow? modules;

    bool Floating => margin > 0 || radius > 0;

    bool SwitchesApps => bar.Modules.Any(m => m.Module == "apps");

    // Above the radius DWM can round, DWM's backdrop and frame would fill the square corners (see DockWindow).
    // Without blur, DWM's extended frame would show its dark frame color through a see-through background.
    bool Layered => radius > SurfaceWindow.MaxNativeCornerRadius || !bar.Style.Blur;

    BarModulesWindow CreateModulesWindow()
    {
        var window = new BarModulesWindow(root, SwitchesApps);
        if (bar.AutoHide)
        {
            window.MouseEnter += (_, _) => conceal.Stop();
            window.MouseLeave += (_, _) => conceal.Start();
        }

        return window;
    }

    ScreenLens CreateLens(nint hwnd, GlassPlate over)
    {
        // A bar on the edge has a rim only where it faces the desktop.
        var sides = Floating ? LensSides.All : bar.Edge switch
        {
            Edge.Top => LensSides.Bottom,
            Edge.Bottom => LensSides.Top,
            Edge.Left => LensSides.Right,
            _ => LensSides.Left,
        };
        return new ScreenLens(over, $"bar \"{bar.Id}\"", bar.Style, bar.CornerRadius, dpi, sides, () => modules is { } m ? [hwnd, m.Handle] : [hwnd]);
    }

    /// <summary>
    /// The user's switch. A bar with a <see cref="GlassPlate"/> is always ready for the lens. One whose glass is DWM's gets
    /// a plate over it, and its modules move to a window on top; without rebuilding the bar, which would give its screen
    /// strip back for a moment and resize every maximized window.
    /// </summary>
    public void PrepareLens(bool on)
    {
        if (Layered || appBar is null || !bar.Style.Blur || on == Lens is not null)
            return;
        if (on)
        {
            nint hwnd = new WindowInteropHelper(this).Handle;
            try
            {
                plate = new GlassPlate(hwnd, radius, null, null, null, 0, blurred: false);
            }
            catch (Exception e)
            {
                Log.Write($"bar \"{bar.Id}\": no lens: {e.Message}");
                return;
            }

            Content = null;
            modules = CreateModulesWindow();
            modules.Owner = this;
            Lens = CreateLens(hwnd, plate);
            Lens.Hidden = !IsVisible; // an auto-hidden bar may be away already, and IsVisibleChanged came before the lens
            Lens.Changed += () => Paint(glass: Lens?.Showing == true); // the picture has the tint and the edge in it
            Follow();
            return;
        }

        var (lens, over) = (Lens!, modules!);
        (Lens, modules) = (null, null);
        lens.Close();
        plate!.Remove();
        plate = null;
        Paint(glass: false);
        over.Content = null;
        Content = root;
        over.Close();
    }

    void TryGlass(nint hwnd)
    {
        try
        {
            var style = bar.Style;
            plate = new GlassPlate(hwnd, radius, style.Background, style.Border, style.BorderHighlight, SurfaceLayout.ToPhysical(1, dpi));
            Lens = CreateLens(hwnd, plate);
        }
        catch (Exception e)
        {
            // Keep a working bar: the WPF background over a plain blur, with square blurred corners.
            Log.Write($"bar \"{bar.Id}\": rounded glass not available, using the plain blur: {e.Message}");
            Paint(glass: false);
            SurfaceWindow.ApplyPopupBlur(hwnd, 0, round: false, acrylic: false);
        }
    }

    /// <summary>
    /// The bar's background and border, drawn by WPF; with <paramref name="glass"/> the GlassPlate draws them and WPF
    /// keeps only an almost invisible shape, so the per-pixel transparent bar stays clickable everywhere.
    /// </summary>
    void Paint(bool glass)
    {
        var style = bar.Style;
        root.CornerRadius = new CornerRadius(bar.CornerRadius);
        if (glass)
        {
            root.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            root.BorderThickness = new Thickness(0);
            return;
        }

        // A fully transparent pixel of a per-pixel transparent window lets clicks through: keep alpha 1 at least.
        var background = style.Background ?? default;
        root.Background = background.A == 0 ? new SolidColorBrush(Color.FromArgb(1, background.R, background.G, background.B)) : ThemeVisuals.Brush(background);
        root.BorderBrush = ThemeVisuals.BorderBrush(style.Border, style.BorderHighlight);
        bool border = style.Border is not null || (Floating && style.BorderHighlight is not null);
        // A bar on the edge has one line, on the side facing the desktop; a floating bar is outlined all around.
        root.BorderThickness = !border ? new Thickness(0) : Floating ? new Thickness(1) : InnerEdge(bar.Edge);
    }

    public T? FindModule<T>() where T : FrameworkElement => FindAll<T>(root).FirstOrDefault();

    static IEnumerable<T> FindAll<T>(DependencyObject node) where T : FrameworkElement
    {
        if (node is T match)
            yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            foreach (var found in FindAll<T>(VisualTreeHelper.GetChild(node, i)))
                yield return found;
        }
    }

    public BarSurface Bar => bar;

    /// <summary>What the bar's modules are built with (the widget catalog builds its previews the same way).</summary>
    internal ModuleContext Context => ctx;

    internal uint Dpi => dpi;

    /// <summary>Where the bar is, in physical pixels (empty before the first Place()).</summary>
    public PixelRect Bounds => appBar?.Bounds ?? default;

    /// <summary>The theme reloaded and only the pinned list changed: the bar's <c>apps</c> modules update in place.</summary>
    void OnRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.Handled)
            return;
        var menu = new ContextMenu();
        Modules.AddEditWidgets(menu, ctx);
        if (Modules.CanEditWidgets?.Invoke() == true)
            menu.Items.Add(Modules.Item(Strings.EditDesktopWidgets, () => Modules.EditDesktop?.Invoke()));
        if (menu.Items.Count == 0)
            return;
        e.Handled = true;
        Modules.OpenAtMouse(menu);
    }

    /// <summary>
    /// The bar's module lists changed and nothing else (the widget catalog): rebuild the modules only. The window,
    /// its screen strip and the app bar stay as they are.
    /// </summary>
    public void UpdateModules(Theme theme, BarSurface updated, AppWindowTracker? apps)
    {
        bar = updated;
        ctx = ctx with { Theme = theme, Bar = updated, Apps = apps };
        if (SwitchesApps) // the catalog may have added it: see the constructor
        {
            SurfaceWindow.AllowActivation(new WindowInteropHelper(this).Handle);
            if (modules is not null)
                SurfaceWindow.AllowActivation(modules.Handle);
        }

        var fresh = BuildContent(theme, updated, ctx);
        var zones = fresh.Child;
        fresh.Child = null;
        root.Child = zones;
        ModulesChanged?.Invoke();
    }

    /// <summary>Raised after <see cref="UpdateModules"/> (the widget catalog redraws its drop marks).</summary>
    public event Action? ModulesChanged;

    public void UpdatePinned(IReadOnlyList<string> pinned)
    {
        foreach (var apps in FindAll<AppsModule>(root))
            apps.UpdatePinned(pinned);
    }

    public event Action<bool>? FullScreenChanged;

    public void Place()
    {
        if (appBar is null)
            return;
        // An auto-hidden bar never reserves space: it covers windows only while shown.
        appBar.Place(bar.Edge, strip, bar.ReserveSpace && !bar.AutoHide, margin > 0 ? granted => SurfaceLayout.Float(granted, bar.Edge, margin) : null);
        placed = appBar.Bounds;
        if (bar.AutoHide)
        {
            trigger ??= new EdgeTrigger(() => SetRevealed(true));
            trigger.Place(placed, strip, bar.Edge);
        }

        if (slide.Progress > 0)
            ApplySlide(slide.Progress);
        Follow();
        ApplyVisibility();
    }

    /// <summary>Called once after the first Place(): an auto-hidden bar starts tucked away.</summary>
    public void Start()
    {
        if (!bar.AutoHide)
            return;
        revealed = false;
        slide.Run(hide: true, instant: true);
    }

    /// <summary>A full-screen app (game, video) is in front: hide the bar and its edge strip.</summary>
    public void SetFullScreen(bool value)
    {
        fullScreen = value;
        ApplyVisibility();
    }

    /// <summary>Auto-hide: slides the bar in or out.</summary>
    public void SetRevealed(bool show)
    {
        if (show == revealed || !bar.AutoHide || !IsLoaded)
            return;
        revealed = show;
        if (show)
        {
            Place(); // back on top of the topmost band, where the slide is now
            conceal.Start(); // hides again if the mouse leaves without ever reaching the bar
        }

        slide.Run(hide: !show); // before ApplyVisibility: a running slide keeps the bar shown
        ApplyVisibility();
    }

    public bool Revealed => revealed;

    void ApplyVisibility()
    {
        Visibility = !fullScreen && (revealed || slide.Running || !bar.AutoHide) ? Visibility.Visible : Visibility.Hidden;
        if (trigger is not null)
            trigger.Visibility = !fullScreen && bar.AutoHide && !revealed ? Visibility.Visible : Visibility.Hidden;
    }

    void ApplySlide(double progress)
    {
        if (appBar is null || placed.Width == 0)
            return;
        appBar.MoveWindow(SurfaceLayout.Tucked(placed, strip, bar.Edge, progress));
        Follow();
        // Fades as it slides. A DWM-drawn backdrop (radius up to 8) cannot fade: only the tint and modules do then.
        if (plate is not null)
            plate.Opacity = (float)(1 - progress);
        root.Opacity = 1 - progress;
    }

    // The glass and the modules window follow the bar wherever the shell put it.
    void Follow()
    {
        if (appBar is null || appBar.Bounds.Width == 0)
            return;
        plate?.Resize(appBar.Bounds.Width, appBar.Bounds.Height);
        modules?.Place(appBar.Bounds, IsVisible, dpi);
        Lens?.Place(appBar.Bounds, new PixelRect(0, 0, appBar.Bounds.Width, appBar.Bounds.Height));
    }

    public void RemoveAppBar() => appBar?.Remove();

    /// <summary>
    /// The modules of a bar drawn by a <see cref="GlassPlate"/>: a per-pixel transparent window owned by the bar and
    /// laid exactly over it. Its almost invisible background keeps the whole bar clickable.
    /// </summary>
    sealed class BarModulesWindow : Window
    {
        nint hwnd;

        public nint Handle => hwnd;

        public BarModulesWindow(FrameworkElement content, bool activateOnClick)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Content = content;
            SourceInitialized += (_, _) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                SurfaceWindow.MakeOverlay(hwnd);
                if (activateOnClick)
                    SurfaceWindow.AllowActivation(hwnd);
            };
        }

        public void Place(PixelRect bounds, bool visible, uint dpi)
        {
            // Move first, show after: shown before its first move, it would flash at the default place and size.
            new WindowInteropHelper(this).EnsureHandle();
            SurfaceWindow.PlaceTopmost(hwnd, bounds);
            double scale = dpi / 96.0;
            Left = bounds.Left / scale;
            Top = bounds.Top / scale;
            Width = bounds.Width / scale;
            Height = bounds.Height / scale;
            if (visible && !IsVisible)
                Show();
        }
    }

    public void OnShellRestarted()
    {
        appBar?.OnShellRestarted();
        Follow(); // the shell may have given the bar another strip; it raises no Moved for this
    }

    nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (SurfaceWindow.WndProc(hwnd, msg, wParam, lParam, out nint result))
        {
            handled = true;
            return result;
        }

        if (appBar?.WndProc(msg, wParam, lParam) == true)
            handled = true;
        return 0;
    }

    static readonly FontFamily DefaultFont = new("Segoe UI Variable Text, Segoe UI");

    static Border BuildContent(Theme theme, BarSurface bar, ModuleContext ctx)
    {
        var style = bar.Style;
        bool horizontal = bar.Edge is Edge.Top or Edge.Bottom;
        var zones = new Grid
        {
            Margin = horizontal ? new Thickness(style.Padding, 0, style.Padding, 0) : new Thickness(0, style.Padding, 0, style.Padding),
        };
        // Three overlapping panels: the center zone stays centered on the whole bar whatever the sides hold.
        zones.Children.Add(Zone(theme, bar, ctx, bar.Start, BarGroup.Start, horizontal, HorizontalAlignment.Left, VerticalAlignment.Top));
        zones.Children.Add(Zone(theme, bar, ctx, bar.Center, BarGroup.Center, horizontal, HorizontalAlignment.Center, VerticalAlignment.Center));
        zones.Children.Add(Zone(theme, bar, ctx, bar.End, BarGroup.End, horizontal, HorizontalAlignment.Right, VerticalAlignment.Bottom));

        var root = new Border { Child = zones };
        // Windows 11 UI font unless the theme says otherwise. SystemFonts.MessageFontFamily can be an old
        // NONCLIENTMETRICS value (Tahoma on the test PC), so it is not used.
        TextElement.SetFontFamily(root, DefaultFont);
        TextElement.SetFontSize(root, 12);
        ThemeVisuals.ApplyText(root, theme, style.Text, style.Foreground ?? new ThemeColor(0xFF, 0, 0, 0));
        return root;
    }

    // A border line on the side that faces the desktop.
    static Thickness InnerEdge(Edge edge) => edge switch
    {
        Edge.Top => new Thickness(0, 0, 0, 1),
        Edge.Bottom => new Thickness(0, 1, 0, 0),
        Edge.Left => new Thickness(0, 0, 1, 0),
        _ => new Thickness(1, 0, 0, 0),
    };

    static StackPanel Zone(Theme theme, BarSurface bar, ModuleContext ctx, IReadOnlyList<ModuleSpec> modules, BarGroup group, bool horizontal, HorizontalAlignment h, VerticalAlignment v)
    {
        var panel = new StackPanel
        {
            Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical,
            HorizontalAlignment = horizontal ? h : HorizontalAlignment.Stretch,
            VerticalAlignment = horizontal ? VerticalAlignment.Stretch : v,
        };
        for (int index = 0; index < modules.Count; index++)
        {
            var spec = WidgetLook.Styled(modules[index], bar);
            if (Modules.Create(spec, ctx) is not { } element)
                continue;
            double pad = spec.Style.Padding ?? 0;
            double gap = panel.Children.Count == 0 ? 0 : bar.Style.Spacing;
            double inset = bar.Style.HighlightInset;
            if (element is ClickableModule clickable)
            {
                // Padding inside the highlight; the highlight spans the bar minus the inset.
                clickable.UseHighlight(bar.Style, horizontal ? new Thickness(pad, 0, pad, 0) : new Thickness(0, pad, 0, pad));
                element.Margin = horizontal ? new Thickness(gap, inset, 0, inset) : new Thickness(inset, gap, inset, 0);
                element.VerticalAlignment = horizontal ? VerticalAlignment.Stretch : VerticalAlignment.Top;
                element.HorizontalAlignment = horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                if (element is Border { Child: FrameworkElement content })
                    content.VerticalAlignment = VerticalAlignment.Center;
            }
            else
            {
                element.Margin = horizontal ? new Thickness(gap + pad, 0, pad, 0) : new Thickness(0, gap + pad, 0, pad);
                element.VerticalAlignment = horizontal ? VerticalAlignment.Center : VerticalAlignment.Top;
                element.HorizontalAlignment = horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            }

            ThemeVisuals.ApplyText(element, theme, spec.Style.Text, spec.Style.Foreground);
            var placed = spec.Style.Tiled ? Tile(element, spec, gap, pad, inset, horizontal) : element;
            if (WidgetLook.TileWidth(spec, ctx) is { } width)
                placed.Width = width; // the tile width from the theme; padding stays inside it
            BarDrop.SetEntry(placed, new BarEntry(group, index, spec.Module, spec.WidgetId));
            panel.Children.Add(placed);
        }

        return panel;
    }

    /// <summary>
    /// A module on its own tile (module <c>style.background</c> and/or <c>style.border</c>): the tile spans the bar minus
    /// the highlight inset and takes over the module's gap; a clickable module's highlight fills the tile, other modules
    /// keep their padding.
    /// </summary>
    static Border Tile(FrameworkElement element, ModuleSpec spec, double gap, double pad, double inset, bool horizontal)
    {
        bool clickable = element is ClickableModule;
        element.Margin = new Thickness(0);
        return new Border
        {
            Background = ThemeVisuals.Brush(spec.Style.Background),
            BorderBrush = ThemeVisuals.Brush(spec.Style.Border),
            BorderThickness = new Thickness(spec.Style.Border is null ? 0 : 1),
            CornerRadius = new CornerRadius(spec.Style.CornerRadius),
            Child = element,
            Margin = horizontal ? new Thickness(gap, inset, 0, inset) : new Thickness(inset, gap, inset, 0),
            Padding = clickable ? new Thickness(0) : horizontal ? new Thickness(pad, 0, pad, 0) : new Thickness(0, pad, 0, pad),
            VerticalAlignment = horizontal ? VerticalAlignment.Stretch : VerticalAlignment.Top,
            HorizontalAlignment = horizontal ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
        };
    }
}

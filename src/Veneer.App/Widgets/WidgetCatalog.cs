using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Veneer.Core;
using Veneer.Core.Desktop;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>The catalog's two lists: the widgets of its bar, and those of the desktop.</summary>
public enum CatalogTab
{
    Bar,
    Desktop,
}

/// <summary>
/// The widget catalog: a panel that stretches out of one bar, as wide as the bar and in its look (glass, tint, border,
/// corner radius); without a bar it stands at the bottom of the work area, for the desktop only. The Desktop tab is
/// edit mode: its cards are dragged onto the desktop, and closing the catalog ends editing (and the other way round).
/// On the Bar tab widgets are dragged into the bar; while it is open, the bar's modules can be dragged to a
/// new place or out of the bar (removed), and their right-click menu has the sizes and Remove. A row of chips does the
/// same with the keyboard. Every change writes the bar's lists to the profile's overrides (off the UI thread); the
/// theme reload then updates the bar in place. Esc, Done or a click outside Veneer closes it.
/// </summary>
sealed class WidgetCatalog : Window
{
    static WidgetCatalog? current;

    /// <summary>On a dock the panel is as long as the plate, but never narrower than its content needs (DIPs).</summary>
    const double MinDockWidth = 600;

    readonly App app;
    readonly BarWindow? bar; // null: on the dock or alone, Desktop tab only
    readonly DockWindow? dock; // the dock it stands on, when there is one
    CatalogTab? reopen; // the tab to open at its own place once this one has closed
    readonly Theme theme;
    readonly SurfaceStyle style;
    readonly BarWidgets widgets;
    readonly Edge edge; // the screen side it stretches from
    readonly JsonObject? themeSurface;
    readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly WrapPanel chips = new();
    readonly StackPanel sections = new();
    readonly Dictionary<string, WidgetSize> sizes = [];
    readonly string barId;
    readonly Border sheet;
    readonly StackPanel panel;
    readonly SlideAnimation slide;
    readonly double radius;
    readonly TextBlock note = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left };
    readonly StackPanel barRow = new();
    readonly CheckBox gridSwitch;
    readonly Button reset;
    RadioButton? barTab, desktopTab;
    CatalogTab tab;
    bool shown, focusPlaced;
    CatalogPlate? plate; // on a bar or alone; on the dock its own plate is the glass
    bool gliding; // DWM is moving the glass: the slide's steps leave it alone
    long openedAt; // cleared once the first stretch frame is logged
    PixelRect docked; // on the dock: the panel fully out, in physical pixels
    BarLists lists;
    InsertionMark? mark;
    Point? pressAt;
    (FrameworkElement Element, BarEntry Entry)? pressed;
    bool dragCancelled;
    bool leaving;
    static Task saves = Task.CompletedTask; // one queue for every catalog: a closed one may still be saving

    /// <summary>Ends when the edits made so far are saved.</summary>
    internal static Task Saves => saves;

    BarWindow Bar => bar!; // for the Bar tab's code, which only runs with a bar

    WidgetCatalog(App app, BarWindow? bar, DockWindow? dock, CatalogTab tab, JsonObject? themeSurface, JsonObject? userSurface)
    {
        this.app = app;
        this.bar = bar;
        this.dock = dock;
        this.themeSurface = themeSurface;
        barId = bar?.Bar.Id ?? "";
        lists = BarLayout.Current(themeSurface, userSurface);
        theme = bar?.Context.Theme ?? app.CurrentTheme;
        style = bar?.Bar.Style ?? Completed(dock?.Dock.Style ?? theme.Desktop!.Style, theme);
        widgets = bar?.Bar.Widgets ?? theme.Desktop!.Widgets;
        edge = bar?.Bar.Edge ?? dock?.Dock.Edge ?? Edge.Bottom;
        Title = Strings.CatalogTitle;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true; // a bar module dropped here is removed

        // The host's corners; one without rounding takes the theme's menu corners.
        double corner = bar?.Bar.CornerRadius ?? dock?.Dock.CornerRadius ?? theme.Desktop!.CornerRadius;
        radius = corner > 0 ? corner : theme.Menu?.CornerRadius ?? 8;
        SizeToContent = SizeToContent.Height;
        Width = dock is not null ? DockedWidth()
            : bar is null ? Math.Min(720, SystemParameters.WorkArea.Width)
            : edge is Edge.Top or Edge.Bottom ? Math.Max(480, bar.Bounds.Width / (bar.Dpi / 96.0)) : 560;

        var done = PanelButton(Strings.CatalogDone, Dismiss, strong: true);
        reset = PanelButton(Strings.CatalogReset, ResetBar);
        reset.Margin = new Thickness(0, 0, 8, 0);
        gridSwitch = new CheckBox
        {
            Content = Strings.CatalogGrid,
            IsChecked = app.Cards.Grid,
            Foreground = ThemeVisuals.Brush(style.Foreground) ?? Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0,
            Margin = new Thickness(0, 0, 12, 0),
        };
        gridSwitch.Checked += (_, _) => app.Cards.Grid = true; // not Click: a screen reader switches it without one
        gridSwitch.Unchecked += (_, _) => app.Cards.Grid = false;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { gridSwitch, reset, done } };

        var heading = new StackPanel();
        if (bar is null && (dock is null || !app.Bars.Any(b => b.Bar.Edge is Edge.Top or Edge.Bottom)))
        {
            heading.Children.Add(new TextBlock { Text = Strings.CatalogTitle, FontWeight = FontWeights.Bold, FontSize = (style.Text.FontSize ?? 12) * 1.35 });
        }
        else
        {
            barTab = TabButton(Strings.CatalogTabBar, CatalogTab.Bar);
            desktopTab = TabButton(Strings.CatalogTabDesktop, CatalogTab.Desktop);
            heading.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { barTab, desktopTab } });
        }

        heading.Children.Add(note);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(buttons);
        top.Children.Add(heading);

        panel = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
        panel.Children.Add(top);
        panel.Children.Add(new ScrollViewer
        {
            Content = sections,
            MaxHeight = SystemParameters.WorkArea.Height * 0.5,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        });
        barRow.Children.Add(new TextBlock { Text = Strings.CatalogInBar, FontWeight = FontWeights.Bold, Opacity = 0.7, Margin = new Thickness(0, 10, 0, 6) });
        barRow.Children.Add(chips);
        panel.Children.Add(barRow);
        panel.Children.Add(message);

        sheet = new Border { Child = panel, CornerRadius = Corners() };
        ThemeVisuals.ApplyText(sheet, theme, style.Text, style.Foreground);
        Content = sheet;

        slide = new SlideAnimation("catalog", ApplyStretch, hidden =>
        {
            if (hidden && leaving)
                Close();
            else if (!hidden)
                app.Cards.FadeDimIn(); // not while the glass moves: the dim makes DWM blur every card again on each frame
        }, SurfaceLayout.EaseSoft);
        slide.Run(hide: true, instant: true); // nothing shows until ContentRendered; the first Place comes before the window's source
        ShowTab(tab);
        if (bar is not null)
        {
            BuildChips();
            Hook(true);
            bar.Lens?.Blocked = true;
            bar.ModulesChanged += OnBarChanged;
            bar.Closed += OnBarClosed;
        }

        if (dock is not null)
            dock.PlateChanged += Place;
        app.Cards.EditingChanged += OnEditingChanged;
        app.Cards.Raised += Raise;
        app.Cards.KeyboardLeft += TakeKeyboard;
        app.Cards.Changed += OnCardsChanged;
        SizeChanged += (_, _) => Place();
        ContentRendered += async (_, _) =>
        {
            if (dock is not null)
                await dock.Resized();
            if (leaving)
                return;
            Slide(hide: false); // after the first layout, so it does not eat the animation's start
        };
        Deactivated += (_, _) => Dispatcher.BeginInvoke(DismissIfAway, System.Windows.Threading.DispatcherPriority.Background);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Dismiss();
            }
            else if (e.Key == Key.F6 && app.Cards.Editing)
            {
                e.Handled = true;
                app.Cards.FocusLayer();
            }
        };
        DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DesktopDrop.Format))
                return;
            e.Effects = DragDropEffects.None; // cards go on the desktop, not on this panel
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(BarDrop.Format) is DragPayload { From: { } from })
            {
                e.Effects = DragDropEffects.Move; // removed below, after the confirmation for a note
                e.Handled = true;
                Dispatcher.BeginInvoke(() => RemoveFromBar(from));
            }
        };
        Closed += (_, _) =>
        {
            slide.Stop();
            app.Cards.EditingChanged -= OnEditingChanged;
            app.Cards.Raised -= Raise;
            app.Cards.KeyboardLeft -= TakeKeyboard;
            app.Cards.Changed -= OnCardsChanged;
            if (!leaving && this.tab == CatalogTab.Desktop)
                app.Cards.EndEdit(); // closed without Dismiss
            leaving = true; // a queued DismissIfAway must not end the next catalog's editing
            app.Cards.FadeDimOut();
            plate?.Close();
            if (dock is not null)
            {
                dock.PlateChanged -= Place;
                dock.Detach();
            }

            if (reopen is { } next)
                app.Dispatcher.BeginInvoke(() => app.OpenWidgetCatalog(null, next));
            if (bar is not null)
            {
                Hook(false);
                bar.Lens?.Blocked = false;
                bar.ModulesChanged -= OnBarChanged;
                bar.Closed -= OnBarClosed;
            }

            if (current == this)
                current = null;
        };
    }

    /// <summary>The catalog is open: auto-hidden surfaces stay shown.</summary>
    public static bool IsOpen => current is { IsVisible: true };

    public static WidgetCatalog? Current => current;

    // A dock's style has no font, hover or pressed colors of its own: the theme's bar (else its menu) gives them.
    static SurfaceStyle Completed(SurfaceStyle style, Theme theme)
    {
        var from = theme.Surfaces.OfType<BarSurface>().FirstOrDefault()?.Style;
        return style with
        {
            Text = style.Text.FontSize is null && from is not null ? from.Text : style.Text,
            Foreground = style.Foreground ?? from?.Foreground,
            Hover = style.Hover ?? from?.Hover ?? theme.Menu?.Highlight,
            Pressed = style.Pressed ?? from?.Pressed ?? theme.Menu?.Highlight,
            HighlightRadius = style.HighlightRadius > 0 ? style.HighlightRadius : from?.HighlightRadius ?? 0,
        };
    }

    /// <summary>Whether it has no bar of its own (on the dock, or alone).</summary>
    public bool Standalone => bar is null;

    /// <summary>
    /// Opens on <paramref name="tab"/>, on a bar, on a dock or alone; without a <paramref name="bar"/> it shows the
    /// desktop's widgets only.
    /// </summary>
    public static void Open(App app, BarWindow? bar, CatalogTab tab, DockWindow? dock = null)
    {
        if (current is { } open)
        {
            open.reopen = null; // this call says where to be
            if (open.bar == bar && open.dock == dock && !open.leaving)
            {
                open.ShowTab(tab);
                open.Activate();
                return;
            }

            open.Close();
        }

        if (bar is null)
        {
            if (app.CurrentTheme.Desktop is not null)
                Present(new WidgetCatalog(app, null, dock, CatalogTab.Desktop, null, null));
            return;
        }

        string overrides = app.OverridesPath;
        var themeSurface = Surface(app.LastLoad?.Unresolved, bar.Bar.Id);
        // After the saves still under way: a catalog closed a moment ago may have one.
        _ = saves.ContinueWith(_ => OverridesFile.ReadSurfaces(overrides), TaskScheduler.Default).ContinueWith(t =>
            app.Dispatcher.BeginInvoke(() =>
            {
                if (!bar.IsLoaded || current is not null)
                    return;
                if (!t.IsCompletedSuccessfully || t.Result is not { } surfaces)
                {
                    // Never open on the theme's lists instead: the first edit would write them over the user's bar.
                    Log.Write("widget catalog: not opened, the customizations file cannot be read");
                    Modules.Notify?.Invoke("Veneer", Strings.CatalogNoRead);
                    return;
                }

                Present(new WidgetCatalog(app, bar, null, tab, themeSurface, surfaces.FirstOrDefault(s => s["id"]?.ToString() == bar.Bar.Id)));
            }), TaskScheduler.Default);
    }

    static void Present(WidgetCatalog catalog)
    {
        current = catalog;
        catalog.openedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (catalog.bar is { Bar.AutoHide: true } hidden)
            hidden.SetRevealed(true); // stays shown until the catalog closes
        // Edit mode first: its windows are built before anything of the catalog shows, and nothing heavy runs between
        // the catalog's first frame and its stretch. The dim and the cards come once the glass has arrived (the slide's end).
        if (catalog.tab == CatalogTab.Desktop)
            catalog.app.Cards.BeginEdit(dimLater: true);
        catalog.Show();
        catalog.shown = true;
        catalog.Activate();
        // Content opacity 0: nothing of the panel can show before the first stretch frame (a sandbox run reads it).
        Log.Write($"widget catalog: opened {(catalog.dock is not null ? "on the dock" : catalog.bar is null ? "alone" : $"for \"{catalog.barId}\"")}, {catalog.tab} tab ({(catalog.dock is not null ? "dock plate" : catalog.plate is null ? "no glass" : "glass")}), content opacity {catalog.panel.Opacity}");
    }

    /// <summary>On its way back into the bar or the dock: the edit mode's dim waits for it.</summary>
    public bool Leaving => leaving;

    /// <summary>Ends editing, lets the glass back into the bar, then closes.</summary>
    public void Dismiss()
    {
        if (leaving)
            return;
        leaving = true;
        if (tab == CatalogTab.Desktop)
            app.Cards.EndEdit();
        Slide(hide: true);
    }

    // DWM moves the glass, one even step per display refresh; the slide's own steps only bring the content along. Moved
    // by those steps the glass was uneven at 164 Hz (0, 27, 0, 28, 13 px): when a step reaches DWM varies by a refresh.
    void Slide(bool hide)
    {
        double to = hide ? 1 : 0;
        gliding = !SlideAnimation.Instant && slide.Progress != to && (dock is not null
            ? docked.Width > 0 && dock.Glide(DockShape(slide.Progress), DockShape(to))
            : plate is not null && plate.Glide(PanelGlass(slide.Progress), PanelGlass(to)));
        slide.Run(hide);
    }

    /// <summary>The Desktop tab edits the desktop; the Bar tab ends that, or the dim layer would cover the bar's work.</summary>
    public void ShowTab(CatalogTab next)
    {
        // With a dock the Desktop tab lives there and the Bar tab on a bar: the other one is a reopening.
        if (shown && (next == CatalogTab.Desktop ? bar is not null && app.FirstDock is not null : dock is not null))
        {
            reopen = next;
            Dismiss(); // ends editing when leaving the Desktop tab
            return;
        }

        tab = bar is null ? CatalogTab.Desktop : next; // set first: OnEditingChanged reads it
        bool desktop = tab == CatalogTab.Desktop;
        if (barTab is not null)
            (desktop ? desktopTab! : barTab).IsChecked = true;
        gridSwitch.Visibility = desktop ? Visibility.Visible : Visibility.Collapsed;
        reset.Visibility = barRow.Visibility = desktop ? Visibility.Collapsed : Visibility.Visible;
        note.Text = desktop ? Strings.CatalogDesktopNote : Strings.CatalogNote;
        message.Visibility = Visibility.Collapsed;
        BuildCards();
        if (!shown)
            return; // Present starts editing once the window is up
        if (desktop)
            app.Cards.BeginEdit();
        else
            app.Cards.EndEdit();
    }

    // Editing ended from the layer (click, Escape, another app): the catalog goes with it.
    void OnEditingChanged(bool editing)
    {
        if (editing || leaving || tab != CatalogTab.Desktop)
            return;
        if (OwnedWindows.Count > 0)
            ShowTab(CatalogTab.Bar); // a question is open (remove a note?): closing would take it away
        else
            Dismiss();
    }

    // Above the edit layer, which comes to the front whenever it is activated.
    void Raise()
    {
        if (bar is not null)
            SurfaceWindow.Raise(new WindowInteropHelper(bar).Handle); // its owned windows come along
        if (dock is not null)
            SurfaceWindow.Raise(new WindowInteropHelper(dock).Handle); // the same: its icons
        SurfaceWindow.Raise(new WindowInteropHelper((Window?)plate ?? this).Handle);
    }

    void TakeKeyboard() => Activate();

    // Focus is placed once: its card follows what is on the desktop (other reloads keep the keyboard where it is).
    void OnCardsChanged()
    {
        if (tab != CatalogTab.Desktop || focusPlaced == OnDesktop("focus"))
            return;
        bool keyboard = sections.IsKeyboardFocusWithin;
        BuildCards();
        if (keyboard) // the card that had it was rebuilt: the one next to Focus takes it
            Dispatcher.BeginInvoke(() => (sections.Children.OfType<WrapPanel>().FirstOrDefault()?.Children
                .OfType<Border>().LastOrDefault(c => c.Focusable))?.Focus());
    }

    bool OnDesktop(string module) =>
        WidgetModules.OnePerDesktop.Contains(module) && app.Cards.Windows.Any(w => w.Card.Spec.Module == module);

    // Closed by a click outside Veneer: another app or the desktop came to the front. Veneer's own windows (the bar
    // being edited, a confirmation) keep it open.
    void DismissIfAway()
    {
        if (!IsActive && !Application.Current.Windows.OfType<Window>().Any(w => w.IsActive))
            Dismiss();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (dock is not null)
        {
            Owner = dock; // always above the plate that is its glass
        }
        else if (style.Blur && !app.ReducedEffectsOn) // the desktop style is not reduced by the theme
        {
            // The bar's glass: a GlassPlate hides its own window's WPF content, so it lives in a window of its own
            // under this one (as the bar's and the dock's do).
            plate = CatalogPlate.TryCreate(style, (float)SurfaceLayout.ToPhysical(radius, Dpi), SurfaceLayout.ToPhysical(1, Dpi));
            if (plate is not null)
                Owner = plate; // an owned window stays above its owner
        }

        Paint();
        Place();
    }

    uint Dpi => bar?.Dpi ?? dock?.Dpi ?? Monitors.Primary().Dpi;

    double DockedWidth()
    {
        double scale = dock!.Dpi / 96.0;
        var r = dock.PlateRect;
        double along = dock.Dock.Edge is Edge.Top or Edge.Bottom ? r.Width / scale : 0;
        return Math.Min(Math.Max(along, MinDockWidth), Monitors.Primary().Bounds.Width / scale);
    }

    // With glass the plate draws the tint and the border; WPF keeps an almost invisible shape so the whole panel takes
    // clicks. Without it the panel paints the bar's tint, made nearly opaque: there is no blur to keep text readable.
    void Paint()
    {
        if (plate is not null || dock is not null)
        {
            sheet.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            sheet.BorderThickness = new Thickness(0);
            return;
        }

        var tint = style.Background ?? new ThemeColor(0xFF, 0x20, 0x20, 0x20);
        sheet.Background = ThemeVisuals.Brush(tint with { A = app.ReducedEffectsOn ? (byte)255 : Math.Max(tint.A, (byte)0xF2) });
        sheet.BorderBrush = ThemeVisuals.BorderBrush(style.Border, style.BorderHighlight);
        sheet.BorderThickness = new Thickness(sheet.BorderBrush is null ? 0 : 1);
    }

    // Square corners on the side against the bar.
    CornerRadius Corners()
    {
        double r = radius;
        return edge switch
        {
            Edge.Top => new CornerRadius(0, 0, r, r),
            Edge.Bottom => new CornerRadius(r, r, 0, 0),
            Edge.Left => new CornerRadius(0, r, r, 0),
            _ => new CornerRadius(r, 0, 0, r),
        };
    }

    // Against the bar, on its desktop side: centered along a horizontal bar (as wide as it), from the top of a vertical
    // one. On the dock: against its plate, centered on it. Alone: at the bottom of the work area. The windows are placed
    // at full size; the stretch moves only what they draw.
    void Place()
    {
        if (ActualHeight <= 0)
            return;
        double scale = Dpi / 96.0;
        if (dock is not null)
        {
            var p = dock.PlateRect;
            if (p.Width <= 0)
                return;
            Width = DockedWidth(); // the plate grows with the running apps
            var m = Monitors.Primary().Bounds;
            double x = Math.Clamp((p.Left + p.Width / 2.0) / scale - Width / 2, m.Left / scale, Math.Max(m.Left / scale, m.Right / scale - Width));
            double y = Math.Clamp((p.Top + p.Height / 2.0) / scale - ActualHeight / 2, m.Top / scale, Math.Max(m.Top / scale, m.Bottom / scale - ActualHeight));
            (Left, Top) = edge switch
            {
                Edge.Top => (x, p.Bottom / scale),
                Edge.Left => (p.Right / scale, y),
                Edge.Right => (p.Left / scale - Width, y),
                _ => (x, p.Top / scale - ActualHeight),
            };
        }
        else if (bar is null)
        {
            var w = Monitors.PrimaryWorkArea();
            (Left, Top) = ((w.Left + w.Width / 2.0) / scale - ActualWidth / 2, w.Bottom / scale - ActualHeight);
        }
        else
        {
            var b = bar.Bounds;
            if (b.Width <= 0)
                return;
            (Left, Top) = edge switch
            {
                Edge.Top => (b.Left / scale + (b.Width / scale - ActualWidth) / 2, b.Bottom / scale),
                Edge.Bottom => (b.Left / scale + (b.Width / scale - ActualWidth) / 2, b.Top / scale - ActualHeight),
                Edge.Left => (b.Right / scale, b.Top / scale),
                _ => (b.Left / scale - ActualWidth, b.Top / scale),
            };
        }

        if (plate is not null)
        {
            var at = new PixelRect(
                (int)Math.Round(Left * scale), (int)Math.Round(Top * scale),
                (int)Math.Round((Left + ActualWidth) * scale), (int)Math.Round((Top + ActualHeight) * scale));
            plate.Place(at, Dpi);
        }

        if (dock is not null)
        {
            docked = new PixelRect(
                (int)Math.Round(Left * scale), (int)Math.Round(Top * scale),
                (int)Math.Round((Left + ActualWidth) * scale), (int)Math.Round((Top + ActualHeight) * scale));
            dock.Attach(docked);
        }

        gliding = false; // the glass has another place to go now: the rest of the way in steps
        ApplyStretch(slide.Progress);
    }

    // 0 = out, 1 = back in the bar (see CatalogStretch): the glass and the panel's clip follow, the content fades.
    void ApplyStretch(double progress)
    {
        if (openedAt != 0 && progress < 1)
        {
            Log.Write($"widget catalog: first stretch frame after {System.Diagnostics.Stopwatch.GetElapsedTime(openedAt).TotalMilliseconds:0} ms, content opacity until then {panel.Opacity}");
            openedAt = 0;
        }

        double open = 1 - progress;
        double opacity = CatalogStretch.ContentOpacity(open);
        panel.Opacity = opacity;
        if (progress is <= 0 or >= 1)
            gliding = false; // arrived
        if (dock is not null)
        {
            StretchDockPlate(progress, opacity);
            return;
        }

        // With glass nothing of this window shows until the content does: leave it alone, a change repaints all of it.
        if (progress <= 0)
            sheet.Clip = null;
        else if (plate is null || opacity > 0)
        {
            // Past the bar side by the radius, as the glass: the far corners are round, the bar side square.
            var c = CatalogStretch.Glass(edge, ActualWidth, ActualHeight, open, radius);
            sheet.Clip = new RectangleGeometry(new Rect(c.X, c.Y, c.Width, c.Height), radius, radius);
        }

        if (plate is null || gliding)
            return;
        var g = PanelGlass(progress);
        plate.Glass((g.Left, g.Top, g.Width, g.Height), open > 0 ? 1 : 0);
    }

    // The glass of a panel on a bar or alone, inside its window (physical pixels).
    PixelRect PanelGlass(double progress) =>
        Rounded(CatalogStretch.Glass(edge, plate!.PixelWidth, plate.PixelHeight, 1 - progress, SurfaceLayout.ToPhysical(radius, Dpi)));

    static PixelRect Rounded((double X, double Y, double Width, double Height) r)
    {
        int left = (int)Math.Round(r.X), top = (int)Math.Round(r.Y);
        return new PixelRect(left, top, left + (int)Math.Round(r.Width), top + (int)Math.Round(r.Height));
    }

    (double X, double Y, double Width, double Height) Union(double progress)
    {
        static (double, double, double, double) Box(PixelRect r) => (r.Left, r.Top, r.Width, r.Height);
        return CatalogStretch.Union(edge, Box(dock!.PlateRect), Box(docked), 1 - progress);
    }

    PixelRect DockShape(double progress) => Rounded(Union(progress));

    // On the dock the glass is the dock's plate, stretched around the panel as one shape; the content is clipped to it.
    void StretchDockPlate(double progress, double opacity)
    {
        if (docked.Width == 0)
            return; // not placed yet
        var u = Union(progress);
        if (!gliding)
            dock!.Stretch(DockShape(progress));
        if (progress <= 0)
        {
            sheet.Clip = null;
        }
        else if (opacity > 0)
        {
            double dip = 96.0 / Dpi;
            sheet.Clip = new RectangleGeometry(
                new Rect((u.X - docked.Left) * dip, (u.Y - docked.Top) * dip, u.Width * dip, u.Height * dip), radius, radius);
        }
    }

    /// <summary>A button in the bar's colors: its highlight at rest, hover and pressed, the text color on focus.</summary>
    Button PanelButton(string text, Action? click, bool strong = false)
    {
        var rest = strong ? style.Pressed ?? style.Hover : widgets.Style?.Background ?? style.Hover;
        var button = new Button
        {
            Content = new TextBlock { Text = text, FontWeight = strong ? FontWeights.Bold : FontWeights.Normal },
            Padding = new Thickness(12, 5, 12, 5),
            Cursor = Cursors.Hand,
            Template = ButtonTemplate(style.HighlightRadius, style.Hover, style.Pressed ?? style.Hover, style.Foreground),
            Background = ThemeVisuals.Brush(rest) ?? Brushes.Transparent,
            Foreground = ThemeVisuals.Brush(style.Foreground) ?? Brushes.White, // the app's Fluent button style would set its own
            MinWidth = 0,
            MinHeight = 0,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            FocusVisualStyle = null, // the template outlines a focused button in the text color
        };
        AutomationName(button, text);
        if (click is not null)
            button.Click += (_, _) => click();
        return button;
    }

    // A tab: a radio button in the panel's button look; the chosen one looks pressed.
    RadioButton TabButton(string text, CatalogTab to)
    {
        var button = new RadioButton
        {
            Content = new TextBlock { Text = text, FontWeight = FontWeights.Bold },
            GroupName = "catalog-tab",
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand,
            Template = ButtonTemplate(style.HighlightRadius, style.Hover, style.Pressed ?? style.Hover, style.Foreground),
            Foreground = ThemeVisuals.Brush(style.Foreground) ?? Brushes.White,
            Background = Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            MinWidth = 0,
            MinHeight = 0,
            FocusVisualStyle = null,
        };
        AutomationName(button, text);
        button.Checked += (_, _) => button.Background = ThemeVisuals.Brush(style.Pressed ?? style.Hover) ?? Brushes.Transparent;
        button.Unchecked += (_, _) => button.Background = Brushes.Transparent;
        button.Checked += (_, _) =>
        {
            if (tab != to) // ShowTab checks the button itself too
                ShowTab(to);
        };
        return button;
    }

    static ControlTemplate ButtonTemplate(double radius, ThemeColor? hover, ThemeColor? pressed, ThemeColor? focus)
    {
        static string Hex(ThemeColor? c, string fallback) => c is { } v ? $"#{v.A:X2}{v.R:X2}{v.G:X2}{v.B:X2}" : fallback;
        string xaml = $"""
            <ControlTemplate TargetType="ButtonBase" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Border x:Name="b" Background="{"{"}TemplateBinding Background{"}"}" BorderBrush="{"{"}TemplateBinding BorderBrush{"}"}" BorderThickness="{"{"}TemplateBinding BorderThickness{"}"}" Padding="{"{"}TemplateBinding Padding{"}"}" CornerRadius="{radius.ToString(System.Globalization.CultureInfo.InvariantCulture)}">
                <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
              </Border>
              <ControlTemplate.Triggers>
                <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="b" Property="Background" Value="{Hex(hover, "#22808080")}"/></Trigger>
                <Trigger Property="IsPressed" Value="True"><Setter TargetName="b" Property="Background" Value="{Hex(pressed, "#33808080")}"/></Trigger>
                <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="b" Property="BorderBrush" Value="{Hex(focus, "#FF808080")}"/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """;
        return (ControlTemplate)XamlReader.Parse(xaml);
    }

    internal static JsonObject? Surface(JsonObject? root, string id) =>
        root?["surfaces"] is JsonArray surfaces
            ? surfaces.OfType<JsonObject>().FirstOrDefault(s => s["id"] is JsonValue v && v.TryGetValue(out string? text) && text == id)
            : null;

    // ---- edits (mouse, keyboard and the Debug self-test all come here) ----

    public void AddDesktop(string module, WidgetSize size)
    {
        if (OnDesktop(module))
        {
            Say(Strings.CatalogDesktopPlaced);
            return;
        }

        if (!WidgetModules.Desktop.Contains(module) || !WidgetModules.DesktopSizes(module).Contains(size))
        {
            Log.Write($"widget catalog: the desktop has no {size} {module}");
            return;
        }

        app.Cards.AddFirstFree(module, size, new DipRect(Left, Top, ActualWidth, ActualHeight));
    }

    public void AddWidget(BarGroup group, int index, string module, WidgetSize? size)
    {
        if (bar is null)
            return;
        if (WidgetModules.OnePerBar.Contains(module) && BarLayout.Has(lists, module))
        {
            Say(Strings.CatalogAlreadyThere(Strings.WidgetName(module)));
            return;
        }

        if (!Room(group, WidthOf(module, WidgetModules.Sizable.Contains(module) ? size : null) + Bar.Bar.Style.Spacing))
        {
            NoRoom(module);
            return;
        }

        var (bars, cards) = app.WidgetEntries(barId, lists); // one Focus timer per profile
        Apply(BarLayout.Insert(lists, group, index, module, WidgetModules.Sizable.Contains(module) ? size : null,
            WidgetModules.SharedFocusId(bars, cards)), $"added {module}");
    }

    public void MoveWidget(BarGroup from, int fromIndex, BarGroup to, int toIndex)
    {
        if (bar is null)
            return;
        if (from != to && PlacedWidth(from, fromIndex) is { } width && !Room(to, width + Bar.Bar.Style.Spacing, from))
        {
            NoRoom(ModuleAt(from, fromIndex));
            return;
        }

        Apply(BarLayout.Move(lists, from, fromIndex, to, toIndex), $"moved {from}[{fromIndex}] to {to}[{toIndex}]");
    }

    public void ResizeWidget(BarGroup group, int index, WidgetSize size)
    {
        if (bar is null)
            return;
        string module = ModuleAt(group, index);
        if (WidgetModules.Sizable.Contains(module) && PlacedWidth(group, index) is { } now && !Room(group, WidthOf(module, size) - now))
        {
            NoRoom(module);
            return;
        }

        Apply(BarLayout.Resize(lists, group, index, size), $"resized {group}[{index}] to {size}");
    }

    public void RemoveWidget(BarGroup group, int index)
    {
        if (bar is null || index < 0 || index >= lists[group].Count)
            return;
        var entry = lists[group][index] as JsonObject;
        if (NoteText(entry) is { } text && !VeneerDialog.Confirm(this, Strings.ConfirmRemoveNote(FirstLine(text)), Strings.RemoveYes, Strings.RemoveNo))
            return;
        var next = BarLayout.Remove(lists, group, index, out string? removedId);
        bool unused = removedId is not null && !app.WidgetIdUsedOutside(barId, removedId)
            && !WidgetModules.InUse(removedId, [next.Start, next.Center, next.End], []);
        Apply(next, $"removed {group}[{index}]", unused ? [removedId!] : []);
    }

    public void ResetBar()
    {
        if (bar is null)
            return;
        var theme = BarLayout.Current(themeSurface, null);
        var kept = Ids(theme);
        var lost = Entries(lists).Where(e => Id(e) is { } id && !kept.Contains(id)).ToList();
        var notes = lost.Select(NoteText).OfType<string>().Select(FirstLine).ToList();
        if (notes.Count > 0 && !VeneerDialog.Confirm(this, Strings.ConfirmResetNotes(string.Join(", ", notes)), Strings.ResetYes, Strings.RemoveNo))
            return;
        var unused = lost.Select(e => Id(e)!).Where(id => !app.WidgetIdUsedOutside(barId, id)).ToList();
        lists = theme;
        BuildChips();
        BuildCards();
        string path = app.OverridesPath;
        Save(() => (BarLayout.Reset(path, barId, out string? error), error), unused);
        Log.Write($"widget catalog: \"{barId}\" reset to the theme's bar");
    }

    void Apply(BarLists next, string what, IReadOnlyList<string>? unused = null)
    {
        lists = next;
        message.Visibility = Visibility.Collapsed;
        BuildChips();
        BuildCards();
        string path = app.OverridesPath;
        var snapshot = next.Copy();
        Save(() => (BarLayout.Save(path, barId, snapshot, out string? error), error), unused);
        Log.Write($"widget catalog: \"{barId}\" {what}");
    }

    // The saves run one after another off the UI thread, in the order the edits were made: a quick run of edits (a
    // held arrow key) always leaves the last layout in the file. The data of widgets no longer in use (a note's text)
    // goes only once the bar without them is saved.
    void Save(Func<(bool Ok, string? Error)> write, IReadOnlyList<string>? unused = null)
    {
        var state = app.Widgets;
        saves = saves.ContinueWith(_ =>
        {
            var (ok, error) = write();
            if (!ok)
                Dispatcher.BeginInvoke(() => Say(Strings.CatalogSaveFailed(error ?? "")));
            else
                foreach (string id in unused ?? [])
                    state?.Remove(id);
        }, TaskScheduler.Default);
    }

    // Whether `added` more width in `group` (taken from `from` when moving; spacing included by the caller) keeps the
    // bar's groups apart.
    bool Room(BarGroup group, double added, BarGroup? from = null)
    {
        if (added <= 0 || Bar.ModulesView.Child is not Grid zones || zones.ActualWidth <= 0)
            return true;
        var panels = zones.Children.OfType<StackPanel>().ToArray();
        double Width(BarGroup g) => panels[(int)g].ActualWidth - (g == from ? added : 0);
        return WidgetForm.Fits(zones.ActualWidth, Width(BarGroup.Start), Width(BarGroup.Center), Width(BarGroup.End), group, added, Bar.Bar.Style.Spacing);
    }

    // The width a module would take: its tile width, or what it measures as built.
    double WidthOf(string module, WidgetSize? size)
    {
        var spec = PreviewSpec(module, size);
        if (WidgetLook.TileWidth(spec, Bar.Context) is { } tile)
            return tile;
        var probe = Modules.Create(spec, Bar.Context);
        probe?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe?.DesiredSize.Width ?? 0;
    }

    // The width a placed module takes in the bar now (null when it is not drawn, e.g. no battery).
    double? PlacedWidth(BarGroup group, int index) =>
        Bar.ModulesView.Child is Grid zones && zones.Children.OfType<StackPanel>().ElementAtOrDefault((int)group) is { } panel
            ? panel.Children.OfType<FrameworkElement>().FirstOrDefault(c => BarDrop.GetEntry(c)?.Index == index)?.ActualWidth
            : null;

    string ModuleAt(BarGroup group, int index) => (lists[group].ElementAtOrDefault(index) as JsonObject)?["module"]?.ToString() ?? "?";

    void NoRoom(string module)
    {
        Say(Strings.CatalogFull);
        Log.Write($"widget catalog: no room for {module} in \"{barId}\"");
    }

    // ---- the catalog's cards and chips ----

    void BuildCards()
    {
        sections.Children.Clear();
        if (tab == CatalogTab.Desktop)
            BuildDesktopCards();
        else
            BuildBarCards();
    }

    void BuildDesktopCards()
    {
        focusPlaced = OnDesktop("focus");
        if (app.CurrentTheme.Desktop is not { } desktop)
            return;
        var row = new WrapPanel();
        foreach (string module in new[] { "date-time", "weather", "focus" }) // WidgetModules.Desktop, in this order
            row.Children.Add(DesktopCard(module, desktop));
        sections.Children.Add(row);
    }

    // A card: the widget as the desktop would draw it, at half size.
    FrameworkElement DesktopCard(string module, DesktopSurface desktop)
    {
        var offered = WidgetModules.DesktopSizes(module);
        var size = sizes.TryGetValue("desktop:" + module, out var s) ? s : WidgetSize.Medium;
        var card = desktop.Sizes.Of(size);
        var face = new Border
        {
            Width = card.Width,
            Height = card.Height,
            IsHitTestVisible = false,
            IsEnabled = false, // a picture: its buttons take no focus and no key
            ClipToBounds = true,
            CornerRadius = new CornerRadius(desktop.CornerRadius),
            Background = ThemeVisuals.Brush(desktop.Style.Background ?? style.Hover),
            BorderBrush = ThemeVisuals.Brush(desktop.Style.Border),
        };
        face.BorderThickness = new Thickness(face.BorderBrush is null ? 0 : 1);
        ThemeVisuals.ApplyText(face, app.CurrentTheme, desktop.Style.Text, desktop.Style.Foreground);
        // Weather has nothing to show without a city: its sky icon stands for it.
        face.Child = module == "weather"
            ? WidgetLook.Glyph(WeatherGlyphs.Of(Veneer.Core.Weather.WeatherKind.PartlyCloudy, true), card.Height * 0.4)
            : Modules.Create(new ModuleSpec(module, "catalog", null, new Dictionary<string, string>(), new ModuleStyle(null, new TextStyle(null, null, null), null), [], size),
                new ModuleContext(app.CurrentTheme, Edge.Top, Dpi: Dpi, Desktop: desktop, Card: size)); // no State: nothing it does is saved
        var preview = new Viewbox { Child = face, Height = card.Height / 2, HorizontalAlignment = HorizontalAlignment.Left };
        bool placed = OnDesktop(module);
        return Choice(module, preview, placed ? Strings.CatalogDesktopPlaced : null, Strings.CatalogDesktopDragHint,
            () => SizePicker("desktop:" + module, module, size, offered),
            () => new DataObject(DesktopDrop.Format, new DesktopDrop(module, size)),
            () => AddDesktop(module, size));
    }

    // One section per kind of module (WidgetModules.Groups): a caption, then the cards.
    void BuildBarCards()
    {
        bool compact = Bar.Bar.Thickness - 2 * Bar.Bar.Style.HighlightInset < 40;
        foreach (var (group, modules) in WidgetModules.Groups)
        {
            var cards = new WrapPanel();
            foreach (string module in modules)
            {
                if (module == "battery" && !Power.Battery().Present || module == "photo" && compact)
                    continue;
                cards.Children.Add(BarCard(module));
            }

            if (cards.Children.Count == 0)
                continue;
            sections.Children.Add(new TextBlock { Text = Strings.CatalogSection(group), FontWeight = FontWeights.Bold, Opacity = 0.6, Margin = new Thickness(0, 4, 0, 8) });
            sections.Children.Add(cards);
        }
    }

    // A card: the module as the bar would draw it, on a tile as tall as the bar's, its name under it, and the sizes.
    FrameworkElement BarCard(string module)
    {
        var size = sizes.TryGetValue(module, out var s) ? s : WidgetSize.Medium;
        bool sizable = WidgetModules.Sizable.Contains(module);
        bool placed = WidgetModules.OnePerBar.Contains(module) && BarLayout.Has(lists, module);
        var spec = PreviewSpec(module, sizable ? size : null);
        var widgetStyle = Bar.Bar.Widgets.Style;

        // Modules without a tile of their own sit on the widgets' tile here, else on the bar's highlight.
        var look = spec.Style.Tiled ? spec.Style : widgetStyle is { Tiled: true } ? widgetStyle : null;
        var tile = new Border
        {
            Height = Bar.Bar.Thickness - 2 * style.HighlightInset,
            MinWidth = 48,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false,
            IsEnabled = false, // a picture: its buttons take no focus and no key
            ClipToBounds = true,
            CornerRadius = new CornerRadius(look?.CornerRadius ?? style.HighlightRadius),
            Background = ThemeVisuals.Brush(look is null ? style.Hover : look.Background),
            BorderBrush = ThemeVisuals.Brush(look?.Border),
        };
        tile.BorderThickness = new Thickness(tile.BorderBrush is null ? 0 : 1);
        if (Modules.Create(spec, Bar.Context) is { } element)
        {
            ThemeVisuals.ApplyText(element, Bar.Context.Theme, spec.Style.Text, spec.Style.Foreground);
            double pad = spec.Style.Padding ?? 8;
            if (element is ClickableModule clickable)
                clickable.Padding = new Thickness(pad, 0, pad, 0);
            else
                element.Margin = new Thickness(pad, 0, pad, 0);
            element.VerticalAlignment = VerticalAlignment.Stretch;
            if (element is Border { Child: FrameworkElement content })
                content.VerticalAlignment = VerticalAlignment.Center;
            if (WidgetLook.TileWidth(spec, Bar.Context) is { } width)
                tile.Width = width;
            tile.Child = element;
        }

        return Choice(module, tile, placed ? Strings.CatalogPlaced : null, Strings.CatalogDragHint,
            sizable ? () => SizePicker(module, module, size, Enum.GetValues<WidgetSize>()) : null,
            () => new DataObject(BarDrop.Format, new DragPayload(barId, module, sizable ? size : null, null)),
            () => AddWidget(BarGroup.End, lists.End.Count, module, sizable ? size : null));
    }

    // What both tabs' cards share: the preview, the name, the sizes, drag and Enter. A placed one (<paramref
    // name="placedText"/>) is greyed and takes neither.
    FrameworkElement Choice(string module, FrameworkElement preview, string? placedText, string hint, Func<UIElement>? picker,
        Func<DataObject> data, Action add)
    {
        bool placed = placedText is not null;
        var name = new TextBlock { Text = Strings.WidgetName(module), FontWeight = FontWeights.Bold, Margin = new Thickness(2, 6, 0, 0) };
        var stack = new StackPanel { Children = { preview, name } };
        if (placed)
            stack.Children.Add(new TextBlock { Text = placedText, Opacity = 0.7, Margin = new Thickness(2, 0, 0, 0) });
        else if (picker is not null)
            stack.Children.Add(picker());

        var card = new Border
        {
            Child = stack,
            Padding = new Thickness(4),
            Margin = new Thickness(0, 0, 12, 12),
            MinWidth = 132,
            CornerRadius = new CornerRadius(style.HighlightRadius + 4),
            Background = Brushes.Transparent, // the whole card takes the press that starts a drag
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Focusable = !placed,
            FocusVisualStyle = null,
            Opacity = placed ? 0.5 : 1,
            ToolTip = placed ? null : hint,
            Cursor = placed ? null : Cursors.SizeAll,
        };
        AutomationName(card, Strings.WidgetName(module));
        if (placed)
            return card;

        // Keyboard focus: outlined in the text color, like the panel's buttons.
        card.GotKeyboardFocus += (_, _) => card.BorderBrush = ThemeVisuals.Brush(style.Foreground) ?? Brushes.Gray;
        card.LostKeyboardFocus += (_, _) => card.BorderBrush = Brushes.Transparent;
        card.MouseEnter += (_, _) => card.Background = ThemeVisuals.Brush(style.Hover) ?? Brushes.Transparent;
        card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && FindParent<ButtonBase>(o) is not null)
                return; // the size buttons
            pressAt = e.GetPosition(card);
        };
        card.PreviewMouseMove += (_, e) =>
        {
            if (pressAt is not { } start || e.LeftButton != MouseButtonState.Pressed)
                return;
            var p = e.GetPosition(card);
            if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            pressAt = null;
            DragDrop.DoDragDrop(card, data(), DragDropEffects.Copy);
            mark?.Hide();
        };
        card.PreviewMouseLeftButtonUp += (_, _) => pressAt = null;
        card.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space && !e.IsRepeat) // a held key must not add card after card
            {
                e.Handled = true;
                add();
            }
        };
        return card;
    }

    // Small, medium, large side by side; the chosen one looks pressed. The preview follows the size.
    UIElement SizePicker(string key, string module, WidgetSize current, IReadOnlyList<WidgetSize> offered)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var size in offered)
        {
            var button = PanelButton(Strings.SizeName(size), () =>
            {
                sizes[key] = size;
                Dispatcher.BeginInvoke(BuildCards);
            }, strong: size == current);
            button.Padding = new Thickness(8, 2, 8, 2);
            button.Margin = new Thickness(0, 0, 4, 0);
            System.Windows.Automation.AutomationProperties.SetName(button, $"{Strings.WidgetName(module)}: {Strings.SizeName(size)}");
            row.Children.Add(button);
        }

        return row;
    }

    void BuildChips()
    {
        chips.Children.Clear();
        foreach (var group in Enum.GetValues<BarGroup>())
        {
            chips.Children.Add(new TextBlock { Text = Strings.GroupName(group), Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) });
            var list = lists[group];
            for (int i = 0; i < list.Count; i++)
            {
                string module = (list[i] as JsonObject)?["module"]?.ToString() ?? "?";
                var chip = PanelButton(Strings.WidgetName(module), null);
                chip.Margin = new Thickness(0, 0, 6, 6);
                chip.Padding = new Thickness(10, 3, 10, 3);
                var (g, index) = (group, i);
                chip.ToolTip = Strings.CatalogChipHint;
                chip.PreviewKeyDown += (_, e) => ChipKey(e, g, index);
                chip.ContextMenu = EntryMenu(g, index, module);
                chips.Children.Add(chip);
            }

            if (group != BarGroup.End)
                chips.Children.Add(new Border { Width = 12 });
        }
    }

    void ChipKey(KeyEventArgs e, BarGroup group, int index)
    {
        var groups = Enum.GetValues<BarGroup>();
        switch (e.Key)
        {
            case Key.Left when index > 0:
                MoveWidget(group, index, group, index - 1);
                break;
            case Key.Left when group != BarGroup.Start:
                MoveWidget(group, index, groups[(int)group - 1], lists[groups[(int)group - 1]].Count);
                break;
            case Key.Right when index < lists[group].Count - 1:
                MoveWidget(group, index, group, index + 1);
                break;
            case Key.Right when group != BarGroup.End:
                MoveWidget(group, index, groups[(int)group + 1], 0);
                break;
            case Key.Delete or Key.Back:
                RemoveWidget(group, index);
                break;
            default:
                return;
        }

        e.Handled = true;
        FocusChip(e.Key == Key.Delete || e.Key == Key.Back ? null : (group, index, e.Key == Key.Left ? -1 : 1));
    }

    // Keeps the keyboard on the chip that moved (it is rebuilt).
    void FocusChip((BarGroup Group, int Index, int Step)? moved) => Dispatcher.BeginInvoke(() =>
    {
        var buttons = chips.Children.OfType<Button>().ToList();
        if (buttons.Count == 0)
            return;
        int flat = 0;
        if (moved is { } m)
        {
            foreach (var g in Enum.GetValues<BarGroup>().TakeWhile(g => g < m.Group))
                flat += lists[g].Count;
            flat = Math.Clamp(flat + m.Index + m.Step, 0, buttons.Count - 1);
        }

        buttons[flat].Focus();
    });

    ContextMenu EntryMenu(BarGroup group, int index, string module)
    {
        var menu = new ContextMenu();
        if (WidgetModules.Sizable.Contains(module))
        {
            foreach (var size in Enum.GetValues<WidgetSize>())
                menu.Items.Add(Modules.Item(Strings.SizeName(size), () => ResizeWidget(group, index, size)));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(Modules.Item(Strings.Remove, () => RemoveWidget(group, index)));
        return menu;
    }


    // ---- the bar while the catalog is open ----

    void Hook(bool on)
    {
        var root = Bar.ModulesView;
        if (on)
        {
            root.AllowDrop = true;
            root.DragOver += OnDragOver;
            root.DragLeave += OnDragLeave;
            root.Drop += OnDrop;
            root.PreviewMouseLeftButtonDown += OnBarPress;
            root.PreviewMouseMove += OnBarMove;
            root.PreviewMouseLeftButtonUp += OnBarRelease;
            root.PreviewMouseRightButtonUp += OnBarRightClick;
            if (AdornerLayer.GetAdornerLayer(root) is { } layer)
            {
                var brush = new SolidColorBrush(Colors.White);
                if (TryFindResource("AccentFillColorDefaultBrush") is SolidColorBrush accent)
                    brush = accent;
                mark = new InsertionMark(root, brush);
                layer.Add(mark);
            }
        }
        else
        {
            root.AllowDrop = false;
            root.DragOver -= OnDragOver;
            root.DragLeave -= OnDragLeave;
            root.Drop -= OnDrop;
            root.PreviewMouseLeftButtonDown -= OnBarPress;
            root.PreviewMouseMove -= OnBarMove;
            root.PreviewMouseLeftButtonUp -= OnBarRelease;
            root.PreviewMouseRightButtonUp -= OnBarRightClick;
            if (mark is not null)
                AdornerLayer.GetAdornerLayer(root)?.Remove(mark);
            mark = null;
        }
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(BarDrop.Format) is not DragPayload payload || payload.BarId != barId || Bar.ModulesView.Child is not Grid zones)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var target = BarDrop.Target(zones, e.GetPosition(zones).X);
        mark?.Show(zones.TranslatePoint(new Point(target.MarkX, 0), Bar.ModulesView).X);
        e.Effects = payload.From is null ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    void OnDragLeave(object sender, DragEventArgs e) => mark?.Hide();

    void OnDrop(object sender, DragEventArgs e)
    {
        mark?.Hide();
        if (e.Data.GetData(BarDrop.Format) is not DragPayload payload || payload.BarId != barId || Bar.ModulesView.Child is not Grid zones)
            return;
        var (group, anchor, after, _) = BarDrop.Target(zones, e.GetPosition(zones).X);
        e.Effects = payload.From is null ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
        int index;
        if (anchor is null)
            index = 0;
        else if (Resolve(anchor) is { } at)
            index = after ? at + 1 : at;
        else
            return;
        if (payload.From is { } entry)
        {
            if (Resolve(entry) is not { } from)
                return;
            if (entry.Group == group && from < index)
                index--; // the list closes up when the module leaves its place
            if (entry.Group != group || from != index)
                MoveWidget(entry.Group, from, group, index);
        }
        else
        {
            AddWidget(group, index, payload.Module, payload.Size);
        }
    }

    void OnBarPress(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // while editing, a click on a module does not run it
        pressed = BarDrop.EntryAt(e.OriginalSource as DependencyObject);
        pressAt = pressed is null ? null : e.GetPosition(Bar.ModulesView);
    }

    void OnBarMove(object sender, MouseEventArgs e)
    {
        if (pressed is not { } item || pressAt is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var p = e.GetPosition(Bar.ModulesView);
        if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        pressed = null;
        pressAt = null;
        dragCancelled = false;
        QueryContinueDragEventHandler escape = (_, q) =>
        {
            if (q.EscapePressed)
                dragCancelled = true;
        };
        item.Element.QueryContinueDrag += escape;
        var result = DragDrop.DoDragDrop(item.Element, new DataObject(BarDrop.Format, new DragPayload(barId, item.Entry.Module, null, item.Entry)), DragDropEffects.Move);
        item.Element.QueryContinueDrag -= escape;
        mark?.Hide();
        if (result == DragDropEffects.None && !dragCancelled)
            Dispatcher.BeginInvoke(() => RemoveFromBar(item.Entry)); // dropped outside every bar
    }

    void OnBarRelease(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        pressed = null;
        pressAt = null;
    }

    void OnBarRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (BarDrop.EntryAt(e.OriginalSource as DependencyObject) is { } item && Resolve(item.Entry) is { } index)
            Modules.Open(EntryMenu(item.Entry.Group, index, item.Entry.Module), item.Element, Bar.Bar.Edge);
    }

    void OnBarChanged() => mark?.Hide();

    // A module of the bar → its index in the list being edited (see BarLayout.Locate); null, with a message, when the
    // list no longer has exactly one such entry.
    int? Resolve(BarEntry entry)
    {
        if (BarLayout.Locate(lists, entry.Group, entry.Index, entry.Module, entry.WidgetId) is { } index)
            return index;
        Say(Strings.CatalogStale);
        Log.Write($"widget catalog: {entry.Module} at {entry.Group}[{entry.Index}] not found in the list");
        return null;
    }

    void RemoveFromBar(BarEntry entry)
    {
        if (Resolve(entry) is { } index)
            RemoveWidget(entry.Group, index);
    }

    void OnBarClosed(object? sender, EventArgs e) => Close(); // theme or profile switch: this bar is gone


    // ---- helpers ----

    void Say(string text)
    {
        message.Text = text;
        message.Visibility = Visibility.Visible;
    }

    ModuleSpec PreviewSpec(string module, WidgetSize? size) =>
        WidgetLook.Styled(new ModuleSpec(module, "catalog", null, new Dictionary<string, string>(), new ModuleStyle(null, new TextStyle(null, null, null), null), [], size), Bar.Bar);

    string? NoteText(JsonObject? entry) =>
        entry?["module"]?.ToString() == "note" && Id(entry) is { } id && WidgetValues.Text(app.Widgets?.Get(id)?["text"]) is { Length: > 0 } text ? text : null;

    static string? Id(JsonObject? entry) => entry?["id"] is JsonValue v && v.TryGetValue(out string? id) ? id : null;

    static IEnumerable<JsonObject> Entries(BarLists l) => l.Start.Concat(l.Center).Concat(l.End).OfType<JsonObject>();

    static HashSet<string> Ids(BarLists l) => Entries(l).Select(Id).OfType<string>().ToHashSet();

    static string FirstLine(string text) => text.Split('\n')[0].Trim() is { Length: > 0 } line ? (line.Length > 40 ? line[..40] + "…" : line) : Strings.NoteEmpty;

    static void AutomationName(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    static T? FindParent<T>(DependencyObject? node) where T : DependencyObject
    {
        for (; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is T found)
                return found;
        }

        return null;
    }
}

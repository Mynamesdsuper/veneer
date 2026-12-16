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
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// The widget catalog: a panel that comes out of one bar, as wide as the bar and in its look (glass, tint, border,
/// corner radius). Widgets are dragged from it into the bar; while it is open, the bar's modules can be dragged to a
/// new place or out of the bar (removed), and their right-click menu has the sizes and Remove. A row of chips does the
/// same with the keyboard. Every change writes the bar's lists to the profile's overrides (off the UI thread); the
/// theme reload then updates the bar in place. Esc, Done or a click outside Veneer closes it.
/// </summary>
sealed class WidgetCatalog : Window
{
    /// <summary>How far the panel travels out of the bar when it opens (DIPs).</summary>
    const double SlideBy = 24;

    static WidgetCatalog? current;

    readonly App app;
    readonly BarWindow bar;
    readonly JsonObject? themeSurface;
    readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly WrapPanel chips = new();
    readonly StackPanel sections = new();
    readonly Dictionary<string, WidgetSize> sizes = [];
    readonly string barId;
    readonly Border sheet;
    readonly TranslateTransform shift = new();
    readonly SlideAnimation slide;
    readonly double radius;
    readonly double gap;
    CatalogPlate? plate;
    BarLists lists;
    InsertionMark? mark;
    Point? pressAt;
    (FrameworkElement Element, BarEntry Entry)? pressed;
    bool dragCancelled;
    bool leaving;
    Task saves = Task.CompletedTask;

    WidgetCatalog(App app, BarWindow bar, JsonObject? themeSurface, JsonObject? userSurface)
    {
        this.app = app;
        this.bar = bar;
        this.themeSurface = themeSurface;
        barId = bar.Bar.Id;
        lists = BarLayout.Current(themeSurface, userSurface);
        var style = bar.Bar.Style;
        Title = Strings.CatalogTitle;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true; // a bar module dropped here is removed

        // The bar's corners; an edge bar without rounding takes the theme's menu corners. A floating bar keeps its
        // distance from the panel too; an edge bar touches it, and the panel's corners on that side stay square.
        radius = bar.Bar.CornerRadius > 0 ? bar.Bar.CornerRadius : bar.Context.Theme.Menu?.CornerRadius ?? 8;
        gap = bar.Bar.Margin;
        SizeToContent = SizeToContent.Height;
        Width = bar.Bar.Edge is Edge.Top or Edge.Bottom ? Math.Max(480, bar.Bounds.Width / (bar.Dpi / 96.0)) : 560;

        var done = PanelButton(Strings.CatalogDone, Dismiss, strong: true);
        var reset = PanelButton(Strings.CatalogReset, ResetBar);
        reset.Margin = new Thickness(0, 0, 8, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { reset, done } };
        var heading = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = Strings.CatalogTitle, FontWeight = FontWeights.Bold, FontSize = (style.Text.FontSize ?? 12) * 1.35 },
                new TextBlock { Text = Strings.CatalogNote, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0), MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left },
            },
        };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(buttons, Dock.Right);
        top.Children.Add(buttons);
        top.Children.Add(heading);

        var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
        panel.Children.Add(top);
        panel.Children.Add(new ScrollViewer
        {
            Content = sections,
            MaxHeight = SystemParameters.WorkArea.Height * 0.5,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        });
        panel.Children.Add(new TextBlock { Text = Strings.CatalogInBar, FontWeight = FontWeights.Bold, Opacity = 0.7, Margin = new Thickness(0, 10, 0, 6) });
        panel.Children.Add(chips);
        panel.Children.Add(message);

        sheet = new Border { Child = panel, CornerRadius = Corners(), RenderTransform = shift };
        ThemeVisuals.ApplyText(sheet, bar.Context.Theme, style.Text, style.Foreground);
        Content = sheet;

        slide = new SlideAnimation("catalog", ApplySlide, hidden =>
        {
            if (hidden && leaving)
                Close();
        });
        BuildCards();
        BuildChips();
        Hook(true);
        bar.ModulesChanged += OnBarChanged;
        bar.Closed += OnBarClosed;
        SizeChanged += (_, _) => Place();
        Deactivated += (_, _) => Dispatcher.BeginInvoke(DismissIfAway, System.Windows.Threading.DispatcherPriority.Background);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Dismiss();
            }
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
            plate?.Close();
            Hook(false);
            bar.ModulesChanged -= OnBarChanged;
            bar.Closed -= OnBarClosed;
            if (current == this)
                current = null;
        };
    }

    /// <summary>The catalog is open: auto-hidden surfaces stay shown.</summary>
    public static bool IsOpen => current is { IsVisible: true };

    public static WidgetCatalog? Current => current;

    public static void Open(App app, BarWindow bar)
    {
        if (current is { } open)
        {
            if (open.bar == bar && !open.leaving)
            {
                open.Activate();
                return;
            }

            open.Close();
        }

        string overrides = app.OverridesPath;
        var themeSurface = Surface(app.LastLoad?.Unresolved, bar.Bar.Id);
        _ = Task.Run(() => OverridesFile.ReadSurface(overrides, bar.Bar.Id)).ContinueWith(t =>
            app.Dispatcher.BeginInvoke(() =>
            {
                if (!bar.IsLoaded || current is not null)
                    return;
                // A read that failed in a way ReadSurface does not expect: open as if the user had no changes yet.
                var catalog = new WidgetCatalog(app, bar, themeSurface, t.IsCompletedSuccessfully ? t.Result : null);
                current = catalog;
                if (bar.Bar.AutoHide)
                    bar.SetRevealed(true); // stays shown until the catalog closes
                catalog.Show();
                catalog.Activate();
                Log.Write($"widget catalog: opened for \"{bar.Bar.Id}\" ({(catalog.plate is null ? "no glass" : "glass")})");
            }), TaskScheduler.Default);
    }

    /// <summary>Slides the panel back into the bar, then closes it.</summary>
    public void Dismiss()
    {
        if (leaving)
            return;
        leaving = true;
        slide.Run(hide: true);
    }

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
        var style = bar.Bar.Style;
        if (style.Blur)
        {
            // The bar's glass: a GlassPlate hides its own window's WPF content, so it lives in a window of its own
            // under this one (as the bar's and the dock's do).
            plate = CatalogPlate.TryCreate(style, (float)SurfaceLayout.ToPhysical(radius, bar.Dpi), SurfaceLayout.ToPhysical(1, bar.Dpi));
            if (plate is not null)
                Owner = plate; // an owned window stays above its owner
        }

        Paint();
        Place();
        slide.Run(hide: true, instant: true);
        slide.Run(hide: false);
    }

    // With glass the plate draws the tint and the border; WPF keeps an almost invisible shape so the whole panel takes
    // clicks. Without it the panel paints the bar's tint, made nearly opaque: there is no blur to keep text readable.
    void Paint()
    {
        var style = bar.Bar.Style;
        if (plate is not null)
        {
            sheet.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            sheet.BorderThickness = new Thickness(0);
            return;
        }

        var tint = style.Background ?? new ThemeColor(0xFF, 0x20, 0x20, 0x20);
        sheet.Background = ThemeVisuals.Brush(tint with { A = Math.Max(tint.A, (byte)0xF2) });
        sheet.BorderBrush = ThemeVisuals.BorderBrush(style.Border, style.BorderHighlight);
        sheet.BorderThickness = new Thickness(sheet.BorderBrush is null ? 0 : 1);
    }

    // Square corners on the side that touches an edge bar.
    CornerRadius Corners()
    {
        double r = radius;
        if (gap > 0)
            return new CornerRadius(r);
        return bar.Bar.Edge switch
        {
            Edge.Top => new CornerRadius(0, 0, r, r),
            Edge.Bottom => new CornerRadius(r, r, 0, 0),
            Edge.Left => new CornerRadius(0, r, r, 0),
            _ => new CornerRadius(r, 0, 0, r),
        };
    }

    // Next to the bar, on its desktop side: centered along a horizontal bar (as wide as it), from the top of a
    // vertical one.
    void Place()
    {
        var b = bar.Bounds;
        if (b.Width <= 0 || ActualHeight <= 0)
            return;
        double scale = bar.Dpi / 96.0;
        (Left, Top) = bar.Bar.Edge switch
        {
            Edge.Top => (b.Left / scale + (b.Width / scale - ActualWidth) / 2, b.Bottom / scale + gap),
            Edge.Bottom => (b.Left / scale + (b.Width / scale - ActualWidth) / 2, b.Top / scale - gap - ActualHeight),
            Edge.Left => (b.Right / scale + gap, b.Top / scale),
            _ => (b.Left / scale - gap - ActualWidth, b.Top / scale),
        };
        if (plate is not null)
        {
            var at = new PixelRect(
                (int)Math.Round(Left * scale), (int)Math.Round(Top * scale),
                (int)Math.Round((Left + ActualWidth) * scale), (int)Math.Round((Top + ActualHeight) * scale));
            plate.Place(at, bar.Dpi);
            ApplySlide(slide.Progress);
        }
    }

    // 0 = out, 1 = back in the bar: the panel moves toward the bar and fades. Both windows stay where they are; only
    // what they draw moves, so a step costs no window move.
    void ApplySlide(double progress)
    {
        double by = progress * SlideBy;
        (shift.X, shift.Y) = bar.Bar.Edge switch
        {
            Edge.Top => (0.0, -by),
            Edge.Bottom => (0.0, by),
            Edge.Left => (-by, 0.0),
            _ => (by, 0.0),
        };
        sheet.Opacity = 1 - progress;
        if (plate is null)
            return;
        double scale = bar.Dpi / 96.0;
        int dx = (int)Math.Round(shift.X * scale), dy = (int)Math.Round(shift.Y * scale);
        // An edge bar: the plate runs on under the bar by its radius, so its rounded corners on that side are cut
        // off by the window and the panel meets the bar square.
        int r = gap > 0 ? 0 : SurfaceLayout.ToPhysical(radius, bar.Dpi);
        var (w, h) = (plate.PixelWidth, plate.PixelHeight);
        var bounds = bar.Bar.Edge switch
        {
            Edge.Top => (dx, dy - r, w, h + r),
            Edge.Bottom => (dx, dy, w, h + r),
            Edge.Left => (dx - r, dy, w + r, h),
            _ => (dx, dy, w + r, h),
        };
        plate.Glass(bounds, (float)(1 - progress));
    }

    /// <summary>A button in the bar's colors: its highlight at rest, hover and pressed, the text color on focus.</summary>
    Button PanelButton(string text, Action? click, bool strong = false)
    {
        var style = bar.Bar.Style;
        var rest = strong ? style.Pressed ?? style.Hover : bar.Bar.Widgets.Style?.Background ?? style.Hover;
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

    static JsonObject? Surface(JsonObject? root, string id) =>
        root?["surfaces"] is JsonArray surfaces
            ? surfaces.OfType<JsonObject>().FirstOrDefault(s => s["id"] is JsonValue v && v.TryGetValue(out string? text) && text == id)
            : null;

    // ---- edits (mouse, keyboard and the Debug self-test all come here) ----

    public void AddWidget(BarGroup group, int index, string module, WidgetSize? size)
    {
        if (WidgetModules.OnePerBar.Contains(module) && BarLayout.Has(lists, module))
        {
            Say(Strings.CatalogAlreadyThere(Strings.WidgetName(module)));
            return;
        }

        if (!Room(group, WidthOf(module, WidgetModules.Sizable.Contains(module) ? size : null) + bar.Bar.Style.Spacing))
        {
            NoRoom(module);
            return;
        }

        Apply(BarLayout.Insert(lists, group, index, module, WidgetModules.Sizable.Contains(module) ? size : null), $"added {module}");
    }

    public void MoveWidget(BarGroup from, int fromIndex, BarGroup to, int toIndex)
    {
        if (from != to && PlacedWidth(from, fromIndex) is { } width && !Room(to, width + bar.Bar.Style.Spacing, from))
        {
            NoRoom(ModuleAt(from, fromIndex));
            return;
        }

        Apply(BarLayout.Move(lists, from, fromIndex, to, toIndex), $"moved {from}[{fromIndex}] to {to}[{toIndex}]");
    }

    public void ResizeWidget(BarGroup group, int index, WidgetSize size)
    {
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
        if (index < 0 || index >= lists[group].Count)
            return;
        var entry = lists[group][index] as JsonObject;
        if (NoteText(entry) is { } text && !VeneerDialog.Confirm(this, Strings.ConfirmRemoveNote(FirstLine(text)), Strings.RemoveYes, Strings.RemoveNo))
            return;
        var next = BarLayout.Remove(lists, group, index, out string? removedId);
        if (removedId is not null)
            app.Widgets?.Remove(removedId);
        Apply(next, $"removed {group}[{index}]");
    }

    public void ResetBar()
    {
        var theme = BarLayout.Current(themeSurface, null);
        var kept = Ids(theme);
        var lost = Entries(lists).Where(e => Id(e) is { } id && !kept.Contains(id)).ToList();
        var notes = lost.Select(NoteText).OfType<string>().Select(FirstLine).ToList();
        if (notes.Count > 0 && !VeneerDialog.Confirm(this, Strings.ConfirmResetNotes(string.Join(", ", notes)), Strings.ResetYes, Strings.RemoveNo))
            return;
        foreach (var e in lost)
            app.Widgets?.Remove(Id(e)!);
        lists = theme;
        BuildChips();
        BuildCards();
        string path = app.OverridesPath;
        Save(() => (BarLayout.Reset(path, barId, out string? error), error));
        Log.Write($"widget catalog: \"{barId}\" reset to the theme's bar");
    }

    void Apply(BarLists next, string what)
    {
        lists = next;
        message.Visibility = Visibility.Collapsed;
        BuildChips();
        BuildCards();
        string path = app.OverridesPath;
        var snapshot = next.Copy();
        Save(() => (BarLayout.Save(path, barId, snapshot, out string? error), error));
        Log.Write($"widget catalog: \"{barId}\" {what}");
    }

    // The saves run one after another off the UI thread, in the order the edits were made: a quick run of edits (a
    // held arrow key) always leaves the last layout in the file.
    void Save(Func<(bool Ok, string? Error)> write) =>
        saves = saves.ContinueWith(_ =>
        {
            var (ok, error) = write();
            if (!ok)
                Dispatcher.BeginInvoke(() => Say(Strings.CatalogSaveFailed(error ?? "")));
        }, TaskScheduler.Default);

    // Whether `added` more width in `group` (taken from `from` when moving; spacing included by the caller) keeps the
    // bar's groups apart.
    bool Room(BarGroup group, double added, BarGroup? from = null)
    {
        if (added <= 0 || bar.ModulesView.Child is not Grid zones || zones.ActualWidth <= 0)
            return true;
        var panels = zones.Children.OfType<StackPanel>().ToArray();
        double Width(BarGroup g) => panels[(int)g].ActualWidth - (g == from ? added : 0);
        return WidgetForm.Fits(zones.ActualWidth, Width(BarGroup.Start), Width(BarGroup.Center), Width(BarGroup.End), group, added, bar.Bar.Style.Spacing);
    }

    // The width a module would take: its tile width, or what it measures as built.
    double WidthOf(string module, WidgetSize? size)
    {
        var spec = PreviewSpec(module, size);
        if (WidgetLook.TileWidth(spec, bar.Context) is { } tile)
            return tile;
        var probe = Modules.Create(spec, bar.Context);
        probe?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe?.DesiredSize.Width ?? 0;
    }

    // The width a placed module takes in the bar now (null when it is not drawn, e.g. no battery).
    double? PlacedWidth(BarGroup group, int index) =>
        bar.ModulesView.Child is Grid zones && zones.Children.OfType<StackPanel>().ElementAtOrDefault((int)group) is { } panel
            ? panel.Children.OfType<FrameworkElement>().FirstOrDefault(c => BarDrop.GetEntry(c)?.Index == index)?.ActualWidth
            : null;

    string ModuleAt(BarGroup group, int index) => (lists[group].ElementAtOrDefault(index) as JsonObject)?["module"]?.ToString() ?? "?";

    void NoRoom(string module)
    {
        Say(Strings.CatalogFull);
        Log.Write($"widget catalog: no room for {module} in \"{barId}\"");
    }

    // ---- the catalog's cards and chips ----

    // One section per kind of module (WidgetModules.Groups): a caption, then the cards.
    void BuildCards()
    {
        sections.Children.Clear();
        bool compact = bar.Bar.Thickness - 2 * bar.Bar.Style.HighlightInset < 40;
        foreach (var (group, modules) in WidgetModules.Groups)
        {
            var cards = new WrapPanel();
            foreach (string module in modules)
            {
                if (module == "battery" && !Power.Battery().Present || module == "photo" && compact)
                    continue;
                cards.Children.Add(Card(module));
            }

            if (cards.Children.Count == 0)
                continue;
            sections.Children.Add(new TextBlock { Text = Strings.CatalogSection(group), FontWeight = FontWeights.Bold, Opacity = 0.6, Margin = new Thickness(0, 4, 0, 8) });
            sections.Children.Add(cards);
        }
    }

    // A card: the module as the bar would draw it, on a tile as tall as the bar's, its name under it, and the sizes.
    FrameworkElement Card(string module)
    {
        var size = sizes.TryGetValue(module, out var s) ? s : WidgetSize.Medium;
        bool sizable = WidgetModules.Sizable.Contains(module);
        bool placed = WidgetModules.OnePerBar.Contains(module) && BarLayout.Has(lists, module);
        var spec = PreviewSpec(module, sizable ? size : null);
        var style = bar.Bar.Style;
        var widgetStyle = bar.Bar.Widgets.Style;

        // Modules without a tile of their own sit on the widgets' tile here, else on the bar's highlight.
        var look = spec.Style.Tiled ? spec.Style : widgetStyle is { Tiled: true } ? widgetStyle : null;
        var tile = new Border
        {
            Height = bar.Bar.Thickness - 2 * style.HighlightInset,
            MinWidth = 48,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false,
            ClipToBounds = true,
            CornerRadius = new CornerRadius(look?.CornerRadius ?? style.HighlightRadius),
            Background = ThemeVisuals.Brush(look is null ? style.Hover : look.Background),
            BorderBrush = ThemeVisuals.Brush(look?.Border),
        };
        tile.BorderThickness = new Thickness(tile.BorderBrush is null ? 0 : 1);
        if (Modules.Create(spec, bar.Context) is { } element)
        {
            ThemeVisuals.ApplyText(element, bar.Context.Theme, spec.Style.Text, spec.Style.Foreground);
            double pad = spec.Style.Padding ?? 8;
            if (element is ClickableModule clickable)
                clickable.Padding = new Thickness(pad, 0, pad, 0);
            else
                element.Margin = new Thickness(pad, 0, pad, 0);
            element.VerticalAlignment = VerticalAlignment.Stretch;
            if (element is Border { Child: FrameworkElement content })
                content.VerticalAlignment = VerticalAlignment.Center;
            if (WidgetLook.TileWidth(spec, bar.Context) is { } width)
                tile.Width = width;
            tile.Child = element;
        }

        var name = new TextBlock { Text = Strings.WidgetName(module), FontWeight = FontWeights.Bold, Margin = new Thickness(2, 6, 0, 0) };
        var stack = new StackPanel { Children = { tile, name } };
        if (placed)
            stack.Children.Add(new TextBlock { Text = Strings.CatalogPlaced, Opacity = 0.7, Margin = new Thickness(2, 0, 0, 0) });
        if (sizable && !placed)
            stack.Children.Add(SizePicker(module, size));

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
            ToolTip = placed ? null : Strings.CatalogDragHint,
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
            DragDrop.DoDragDrop(card, new DataObject(BarDrop.Format, new DragPayload(barId, module, sizable ? size : null, null)), DragDropEffects.Copy);
            mark?.Hide();
        };
        card.PreviewMouseLeftButtonUp += (_, _) => pressAt = null;
        card.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                AddWidget(BarGroup.End, lists.End.Count, module, sizable ? size : null);
            }
        };
        return card;
    }

    // Small, medium, large side by side; the chosen one looks pressed. The preview follows the size.
    UIElement SizePicker(string module, WidgetSize current)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var size in Enum.GetValues<WidgetSize>())
        {
            var button = PanelButton(Strings.SizeName(size), () =>
            {
                sizes[module] = size;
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
        var root = bar.ModulesView;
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
        if (e.Data.GetData(BarDrop.Format) is not DragPayload payload || payload.BarId != barId || bar.ModulesView.Child is not Grid zones)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var target = BarDrop.Target(zones, e.GetPosition(zones).X);
        mark?.Show(zones.TranslatePoint(new Point(target.MarkX, 0), bar.ModulesView).X);
        e.Effects = payload.From is null ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    void OnDragLeave(object sender, DragEventArgs e) => mark?.Hide();

    void OnDrop(object sender, DragEventArgs e)
    {
        mark?.Hide();
        if (e.Data.GetData(BarDrop.Format) is not DragPayload payload || payload.BarId != barId || bar.ModulesView.Child is not Grid zones)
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
        pressAt = pressed is null ? null : e.GetPosition(bar.ModulesView);
    }

    void OnBarMove(object sender, MouseEventArgs e)
    {
        if (pressed is not { } item || pressAt is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var p = e.GetPosition(bar.ModulesView);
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
            Modules.Open(EntryMenu(item.Entry.Group, index, item.Entry.Module), item.Element, bar.Bar.Edge);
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
        WidgetLook.Styled(new ModuleSpec(module, "catalog", null, new Dictionary<string, string>(), new ModuleStyle(null, new TextStyle(null, null, null), null), [], size), bar.Bar);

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

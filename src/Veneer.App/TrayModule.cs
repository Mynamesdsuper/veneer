using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Veneer.Core.Dock;
using Veneer.Core.Themes;
using Veneer.Core.Tray;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// The background apps button: a chevron (or the theme's <c>icon</c>) that opens a panel with other apps'
/// notification-area icons, laid out as tiles, a list or a grid (bar field <c>trayLayout</c>). Clicks go to the apps
/// as if made on the Windows taskbar.
/// </summary>
sealed class TrayModule : ClickableModule
{
    readonly ModuleSpec spec;
    readonly ModuleContext ctx;

    public TrayModule(ModuleSpec spec, ModuleContext ctx)
    {
        this.spec = spec;
        this.ctx = ctx;
        var icon = new StateIcon(spec.Icon is { } path ? new Dictionary<string, string> { ["tray"] = path } : []);
        Child = icon;
        ToolTip = Strings.TrayButton;
        Loaded += (_, _) => icon.Show("tray", Chevron(ctx.Edge)); // after the bar applied the text size the glyph follows
    }

    // Segoe Fluent Icons chevrons, pointing away from the bar's edge: where the panel opens.
    static string Chevron(Edge edge) => edge switch
    {
        Edge.Top => "",
        Edge.Bottom => "",
        Edge.Left => "",
        _ => "",
    };

    protected override void OnClick() => OpenPanel();

    public void OpenPanel()
    {
        if (App.Tray is not { } service)
            return;
        var panel = new TrayPanel(spec, ctx, service);
        Modules.Open(panel.Menu, this, ctx.Edge);
    }
}

/// <summary>The panel itself: a theme-styled menu holding one view of the icons, rebuilt when the list changes.</summary>
sealed class TrayPanel
{
    const double SlideDistance = 6;
    const double MaxPanelHeight = 560;
    static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(150);
    // shortcut: Windows' default double-click time; read GetDoubleClickTime if users report a mismatch.
    static readonly TimeSpan DoubleClickTime = TimeSpan.FromMilliseconds(500);

    readonly ModuleContext ctx;
    readonly TrayService service;
    readonly TrayLayout layout;
    readonly int columns;
    readonly double iconSize;
    readonly Brush highlight;
    readonly Brush? highlightText;
    readonly double radius;
    readonly ContentControl host = new() { Focusable = false };
    readonly List<FrameworkElement> cells = [];
    readonly List<Action> paints = []; // per cell, same order
    readonly DispatcherTimer closeAfterClick;
    TextBlock? caption;
    bool keyboardUsed;

    public ContextMenu Menu { get; }

    public TrayPanel(ModuleSpec spec, ModuleContext ctx, TrayService service)
    {
        this.ctx = ctx;
        this.service = service;
        layout = ctx.Bar?.TrayLayout ?? TrayLayout.Tiles;
        columns = spec.Options["columns"]?.GetValue<int>() ?? (layout == TrayLayout.Grid ? 6 : 4);
        iconSize = spec.Options["iconSize"]?.GetValue<int>() ?? layout switch
        {
            TrayLayout.Tiles => 32,
            TrayLayout.List => 20,
            _ => 16,
        };
        var menuStyle = ctx.Theme.Menu;
        highlight = ThemeVisuals.Brush(menuStyle?.Highlight) ?? Frozen(Color.FromArgb(0x1F, 0x80, 0x80, 0x80));
        highlightText = menuStyle?.Highlight is null ? null : ThemeVisuals.Brush(menuStyle.HighlightForeground);
        radius = Math.Max(6, (menuStyle?.CornerRadius ?? 8) - (menuStyle?.Padding ?? 4));

        // One item whose own template is only its content: the menu's frame, blur and placement stay the theme's, and
        // the item style the theme gives menu items (a local Template wins over a style) does not apply.
        var item = new MenuItem { Header = host, Template = BareItem.Value, Focusable = false };
        Menu = new ContextMenu { Items = { item } };
        Menu.PreviewKeyDown += OnKey;
        Menu.Opened += (_, _) =>
        {
            Veneer.Core.Log.Write("background apps panel opened"); // with the close line: how long it stayed open
            service.Changed += Refresh;
            Animate();
            FocusCell(0);
        };
        Menu.Closed += (_, _) =>
        {
            // Why it closed, for "it sometimes closes by itself": the foreground changes are in the log already.
            Veneer.Core.Log.Write($"background apps panel closed (after a click: {closeAfterClick!.IsEnabled}, "
                + $"module shown: {Menu.PlacementTarget is UIElement { IsVisible: true }}, "
                + $"Veneer window active: {Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)})");
            service.Changed -= Refresh;
            closeAfterClick!.Stop();
        };
        closeAfterClick = new DispatcherTimer { Interval = DoubleClickTime };
        closeAfterClick.Tick += (_, _) =>
        {
            closeAfterClick.Stop();
            Menu.IsOpen = false;
        };
        Refresh();
    }

    static readonly Lazy<ControlTemplate> BareItem = new(() => (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='MenuItem'>"
        + "<ContentPresenter ContentSource='Header'/></ControlTemplate>"));

    static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    void Refresh()
    {
        int focused = cells.FindIndex(c => c.IsKeyboardFocusWithin);
        cells.Clear();
        paints.Clear();
        caption = null;
        var entries = service.Entries.Where(e => !e.Hidden).ToList();
        if (entries.Count == 0)
        {
            host.Content = new TextBlock
            {
                Text = service.Available ? Strings.TrayEmpty : Strings.TrayUnavailable,
                Margin = new Thickness(12, 8, 12, 8),
                Opacity = 0.75,
            };
            return;
        }

        host.Content = layout switch
        {
            TrayLayout.List => Scroll(ListView(entries)),
            TrayLayout.Grid => Scroll(GridView(entries)),
            _ => TilesView(entries),
        };
        if (focused >= 0 && Menu.IsOpen)
            FocusCell(Math.Min(focused, cells.Count - 1));
    }

    // Many apps: the panel scrolls instead of running off the screen.
    static ScrollViewer Scroll(FrameworkElement content) => new()
    {
        Content = content,
        MaxHeight = MaxPanelHeight,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Focusable = false,
    };

    // Large program icons in rounded tiles, the live tray icon in the corner when the app changed it; the name and the
    // app's own text of the tile under the mouse or the keyboard below the grid.
    FrameworkElement TilesView(List<TrayEntry> entries)
    {
        var grid = new UniformGrid { Columns = Math.Min(columns, entries.Count) };
        const double cellPadding = 12, cellMargin = 1, captionMargin = 6;
        caption = new TextBlock
        {
            Margin = new Thickness(captionMargin, 6, captionMargin, 2),
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            // As wide as the tiles row, so the panel keeps its size while the name under the mouse changes.
            Width = Math.Min(columns, entries.Count) * (iconSize + 2 * (cellPadding + cellMargin)) - 2 * captionMargin,
        };
        foreach (var entry in entries)
        {
            var face = new Grid { Width = iconSize, Height = iconSize };
            face.Children.Add(Picture(ProgramIcon(entry) ?? LiveIcon(entry), iconSize));
            if (entry.IconChanged && HasProgram(entry) && LiveIcon(entry) is { } live)
            {
                double badge = Math.Max(12, Math.Round(iconSize / 2));
                var corner = Picture(live, badge);
                corner.HorizontalAlignment = HorizontalAlignment.Right;
                corner.VerticalAlignment = VerticalAlignment.Bottom;
                corner.Margin = new Thickness(0, 0, -badge / 4, -badge / 4);
                face.Children.Add(corner);
            }

            var cell = Cell(entry, face, new Thickness(cellPadding));
            cell.Margin = new Thickness(cellMargin);
            string text = Describe(entry);
            cell.MouseEnter += (_, _) => caption.Text = text;
            cell.GotKeyboardFocus += (_, _) => caption.Text = text;
            grid.Children.Add(cell);
        }

        caption.Text = Describe(entries[0]);
        var stack = new StackPanel();
        stack.Children.Add(Scroll(grid));
        stack.Children.Add(caption);
        return stack;
    }

    // One row per app: its tray icon, its name, and its own text when that says more than the name.
    FrameworkElement ListView(List<TrayEntry> entries)
    {
        var stack = new StackPanel { MinWidth = 220 };
        foreach (var entry in entries)
        {
            var row = new DockPanel();
            var icon = Picture(LiveIcon(entry) ?? ProgramIcon(entry), iconSize);
            icon.Margin = new Thickness(0, 0, 10, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 320 };
            string name = Name(entry);
            texts.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (Tip(entry) is { } tip && !string.Equals(tip, name, StringComparison.OrdinalIgnoreCase))
                texts.Children.Add(new TextBlock { Text = tip, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(texts);
            stack.Children.Add(Cell(entry, row, new Thickness(8, 5, 12, 5)));
        }

        return stack;
    }

    // Tray icons only, like the Windows overflow; name and text as a tooltip.
    FrameworkElement GridView(List<TrayEntry> entries)
    {
        var grid = new UniformGrid { Columns = Math.Min(columns, entries.Count) };
        foreach (var entry in entries)
        {
            var cell = Cell(entry, Picture(LiveIcon(entry) ?? ProgramIcon(entry), iconSize), new Thickness(8));
            cell.ToolTip = Describe(entry);
            grid.Children.Add(cell);
        }

        return grid;
    }

    Border Cell(TrayEntry entry, UIElement content, Thickness padding)
    {
        var cell = new Border
        {
            Child = content,
            Padding = padding,
            CornerRadius = new CornerRadius(radius),
            Background = Brushes.Transparent,
            Focusable = true,
            FocusVisualStyle = null,
            Tag = entry,
        };
        System.Windows.Automation.AutomationProperties.SetName(cell, Describe(entry)); // screen readers read the name
        void Paint()
        {
            // The focus is on the first cell from the start, for the keyboard; it shows only once the keyboard is used,
            // so a panel opened with the mouse does not look hovered.
            bool on = cell.IsMouseOver || (keyboardUsed && cell.IsKeyboardFocused);
            cell.Background = on ? highlight : Brushes.Transparent;
            if (highlightText is not null)
                TextElement(cell, on ? highlightText : null);
        }

        cell.MouseEnter += (_, _) => Paint();
        cell.MouseLeave += (_, _) => Paint();
        cell.GotKeyboardFocus += (_, _) => Paint();
        cell.LostKeyboardFocus += (_, _) => Paint();
        cell.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                Click(cell, TrayClick.Double, e.GetPosition(cell));
                Menu.IsOpen = false;
            }
        };
        cell.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Click(cell, TrayClick.Left, e.GetPosition(cell));
            // Stay open for a moment: an older app may only answer a double click.
            closeAfterClick.Stop();
            closeAfterClick.Start();
        };
        cell.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Click(cell, TrayClick.Right, e.GetPosition(cell)); // the app's menu takes the focus and the panel closes
        };
        cells.Add(cell);
        paints.Add(Paint);
        return cell;
    }

    static void TextElement(DependencyObject element, Brush? foreground)
    {
        if (foreground is null)
            element.ClearValue(System.Windows.Documents.TextElement.ForegroundProperty);
        else
            System.Windows.Documents.TextElement.SetForeground(element, foreground);
    }

    void Click(FrameworkElement cell, TrayClick click, Point at)
    {
        if (cell.Tag is not TrayEntry entry || PresentationSource.FromVisual(cell) is null)
            return;
        var screen = cell.PointToScreen(at); // physical pixels, as the app expects
        if (!TrayActions.Click(entry, click, (int)screen.X, (int)screen.Y))
            Veneer.Core.Log.Write($"background apps: {Name(entry)} takes no clicks");
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        int at = cells.FindIndex(c => c.IsKeyboardFocused);
        if (at < 0)
            return;
        int across = layout == TrayLayout.List ? 1 : Math.Min(columns, cells.Count);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!keyboardUsed)
        {
            keyboardUsed = true;
            paints[at](); // the focused cell lights up now
        }

        switch (key)
        {
            case Key.Left when layout != TrayLayout.List:
                FocusCell(at - 1);
                break;
            case Key.Right when layout != TrayLayout.List:
                FocusCell(at + 1);
                break;
            case Key.Up:
                FocusCell(at - across);
                break;
            case Key.Down:
                FocusCell(at + across);
                break;
            case Key.Enter or Key.Space:
                Click(cells[at], TrayClick.Left, Center(cells[at]));
                Menu.IsOpen = false;
                break;
            case Key.Apps:
            case Key.F10 when Keyboard.Modifiers.HasFlag(ModifierKeys.Shift):
                Click(cells[at], TrayClick.Right, Center(cells[at]));
                break;
            default:
                return; // Esc and the rest: the menu's own handling
        }

        e.Handled = true;
    }

    static Point Center(FrameworkElement cell) => new(cell.ActualWidth / 2, cell.ActualHeight / 2);

    void FocusCell(int index)
    {
        if (cells.Count == 0)
            return;
        var cell = cells[Math.Clamp(index, 0, cells.Count - 1)];
        // The menu lays out after Opened: focus once the cells exist on screen.
        cell.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(cell));
    }

    // A short fade and slide away from the bar; none with reduced effects.
    void Animate()
    {
        if (SlideAnimation.Instant)
            return;
        double from = ctx.Edge switch
        {
            Edge.Top or Edge.Left => -SlideDistance,
            _ => SlideDistance,
        };
        var move = new TranslateTransform();
        host.RenderTransform = move;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        move.BeginAnimation(ctx.Horizontal ? TranslateTransform.YProperty : TranslateTransform.XProperty,
            new DoubleAnimation(from, 0, OpenDuration) { EasingFunction = ease });
        host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, OpenDuration) { EasingFunction = ease });
    }

    // In a box of the given size, never drawn larger than the picture is: a 16 px tray icon stretched to a 32 px tile
    // looks pixelated, so it stays sharp at its own size, centered.
    static Image Picture(ImageSource? source, double size) =>
        new() { Source = source, Width = size, Height = size, StretchDirection = StretchDirection.DownOnly };

    // The icon the app shows in the notification area now; its pixels are physical ones, at the bar's DPI.
    ImageSource? LiveIcon(TrayEntry entry)
    {
        if (entry.IconPixels is not { } pixels || entry.IconSize == 0)
            return null;
        double dpi = Math.Max(ctx.Dpi, 96u);
        var bitmap = BitmapSource.Create(entry.IconSize, entry.IconSize, dpi, dpi, PixelFormats.Pbgra32, null, pixels, entry.IconSize * 4);
        bitmap.Freeze();
        return bitmap;
    }

    // No window: the dock would name the app after its window's title, and a tray icon's window is a hidden one
    // ("QTrayIconMessageWindow").
    DockItem Item(TrayEntry entry) =>
        new(ItemKey(entry), null, new RunningApp(ItemKey(entry), entry.Aumid, entry.ExePath, []));

    // Icons Windows itself shows through Explorer (volume, "microphone in use"): Explorer's name and folder icon would
    // say nothing; their own text and icon do.
    static bool HasProgram(TrayEntry entry) =>
        (entry.ExePath is not null || entry.Aumid is not null)
        && !string.Equals(System.IO.Path.GetFileName(entry.ExePath), "explorer.exe", StringComparison.OrdinalIgnoreCase);

    // The dock's key form, so the theme's iconOverrides (aumid:/exe:) apply here too.
    static string ItemKey(TrayEntry entry) =>
        entry.Aumid is { } aumid ? "aumid:" + aumid.ToLowerInvariant()
        : entry.ExePath is { } exe ? "exe:" + exe.ToLowerInvariant()
        : "tray:" + entry.Key;

    ImageSource? ProgramIcon(TrayEntry entry) => HasProgram(entry) ? DockIcons.For(ctx.Theme, Item(entry), ctx.Dpi) : null;

    string Name(TrayEntry entry) => HasProgram(entry) ? DockIcons.Name(Item(entry)) : Tip(entry) ?? Strings.TrayButton;

    // Tooltips may hold several lines; one is shown.
    static string? Tip(TrayEntry entry) =>
        entry.Tip.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is [var first, ..] ? first : null;

    // Name, then the app's own text (often its state: "3 unread", "Up to date").
    string Describe(TrayEntry entry)
    {
        string name = Name(entry);
        return Tip(entry) is { } tip && !string.Equals(tip, name, StringComparison.OrdinalIgnoreCase) ? $"{name} — {tip}" : name;
    }
}

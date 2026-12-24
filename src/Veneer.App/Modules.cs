using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Veneer.Core;
using Veneer.Core.Modules;
using Veneer.Core.Themes;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Where a module lives: the theme (fonts) and the edge of its bar (menus open away from the edge). The <c>apps</c>
/// module also needs its bar, the window tracker, where the user's overrides go and the monitor DPI.
/// </summary>
sealed record ModuleContext(Theme Theme, Edge Edge, BarSurface? Bar = null, AppWindowTracker? Apps = null, string? OverridesPath = null, uint Dpi = 96,
    Veneer.Core.Widgets.WidgetState? State = null, DesktopSurface? Desktop = null, Veneer.Core.Themes.WidgetSize? Card = null,
    Action<ContextMenu>? CardMenu = null)
{
    public bool Horizontal => Edge is Edge.Top or Edge.Bottom;
}

/// <summary>
/// Module views by name. A new module adds one entry here (and its option checks in ThemeBinder.ModuleOptions);
/// the bar itself does not change.
/// </summary>
static class Modules
{
    static readonly Dictionary<string, Func<ModuleSpec, ModuleContext, FrameworkElement?>> Factories = new()
    {
        ["apps"] = (spec, ctx) => ctx is { Bar: { } bar, Apps: { } tracker } ? new AppsModule(spec, ctx, bar, tracker) : null,
        ["clock"] = (spec, ctx) => new ClockModule(spec, ctx),
        ["spacer"] = (spec, ctx) => Spacer(spec, ctx.Horizontal),
        ["logo-menu"] = (spec, ctx) => new LogoMenuModule(spec, ctx),
        ["active-app"] = (spec, ctx) => new ActiveAppModule(spec, ctx),
        ["volume"] = (spec, _) => new VolumeModule(spec),
        ["network"] = (spec, _) => new NetworkModule(spec),
        ["battery"] = (spec, ctx) => new BatteryModule(spec, ctx),
        ["date-time"] = (spec, ctx) => new DateTimeWidget(spec, ctx),
        ["focus"] = (spec, ctx) => new FocusWidget(spec, ctx),
        ["weather"] = (spec, ctx) => ctx.Card is null ? null : new WeatherWidget(spec, ctx),
        ["note"] = (spec, ctx) => new NoteWidget(spec, ctx),
        ["photo"] = (spec, ctx) => new PhotoWidget(spec, ctx),
        ["quick-toggles"] = (spec, ctx) => new QuickTogglesWidget(spec, ctx),
        ["show-desktop"] = (spec, _) => new ShowDesktopModule(spec),
        ["tray"] = (spec, ctx) => new TrayModule(spec, ctx),
    };

    // Shared by every module instance; created on first use, disposed at exit.
    static readonly Lazy<ForegroundWatcher> foreground = new(() => new ForegroundWatcher());
    static readonly Lazy<AudioEndpoint?> audio = new(() =>
    {
        try
        {
            return new AudioEndpoint();
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            Log.Write($"volume: Core Audio unavailable: {e.Message}");
            return null;
        }
    });

    public static ForegroundWatcher Foreground => foreground.Value;

    /// <summary>Shows a Veneer notification (title, text); set by the app once its notification-area icon exists.</summary>
    public static Action<string, string>? Notify { get; set; }

    /// <summary>Opens the widget catalog for a bar (its surface id); set by the app.</summary>
    public static Action<string>? EditWidgets { get; set; }

    /// <summary>Whether the widget catalog can open now (a theme from a folder, loaded without errors).</summary>
    public static Func<bool>? CanEditWidgets { get; set; }

    /// <summary>Opens desktop widget editing; set by the app.</summary>
    public static Action? EditDesktop { get; set; }

    /// <summary>
    /// Adds "Edit widgets…" at the end of a desktop card's menu or of a bar menu (horizontal bars only: widgets go in
    /// top and bottom bars).
    /// </summary>
    public static void AddEditWidgets(ContextMenu menu, ModuleContext ctx)
    {
        Action open;
        if (CanEditWidgets?.Invoke() != true)
            return;
        if (ctx.Card is not null)
            open = () => EditDesktop?.Invoke();
        else if (EditWidgets is { } edit && ctx.Bar is { } bar && ctx.Horizontal)
            open = () => edit(bar.Id);
        else
            return;
        if (menu.Items.Count > 0)
            menu.Items.Add(new Separator());
        menu.Items.Add(Item(Strings.EditWidgets, open));
    }

    /// <summary>The weather cards' data; set by the app at start.</summary>
    public static WeatherService? Weather { get; set; }

    /// <summary>Wi-Fi and Bluetooth for the quick toggles; set by the app at start.</summary>
    public static IRadios? Radios { get; set; }

    public static AudioEndpoint? Audio => audio.Value;

    public static FrameworkElement? Create(ModuleSpec spec, ModuleContext ctx)
    {
        if (Factories.TryGetValue(spec.Module, out var create))
            return create(spec, ctx) ?? LogSkipped(spec);
        Log.Write($"module \"{spec.Module}\" has no view, skipped");
        return null;
    }

    static FrameworkElement? LogSkipped(ModuleSpec spec)
    {
        Log.Write($"module \"{spec.Module}\" ({spec.Path}) cannot run here, skipped");
        return null;
    }

    public static void Shutdown()
    {
        if (foreground.IsValueCreated)
            foreground.Value.Dispose();
        if (audio.IsValueCreated)
            audio.Value?.Dispose();
    }

    static FrameworkElement Spacer(ModuleSpec spec, bool horizontal)
    {
        double size = spec.Options["size"]?.GetValue<double>() ?? 8;
        return horizontal ? new Border { Width = size } : new Border { Height = size };
    }

    /// <summary>Windows 11's Quick Settings flyout (Wi-Fi, volume, brightness), what Win+A opens. Checked on build 26300.</summary>
    public const string QuickSettings = "ms-controlcenter:";

    public static bool Flag(ModuleSpec spec, string name, bool fallback) => spec.Options[name]?.GetValue<bool>() ?? fallback;

    /// <summary>Opens a menu next to <paramref name="target"/>, on the side away from the bar's edge.</summary>
    public static void Open(ContextMenu menu, UIElement target, Edge edge)
    {
        LastMenu = menu;
        ThemeVisuals.StyleMenu(menu);
        if (target is ClickableModule module)
        {
            module.SetActive(true);
            // Not when another menu of the same module took over (logo menu → Veneer menu): it keeps the highlight.
            menu.Closed += (_, _) =>
            {
                if (LastMenu is not { IsOpen: true } next || next == menu || next.PlacementTarget != module)
                    module.SetActive(false);
                module.MenuClosedByPress();
            };
        }

        menu.PlacementTarget = target;
        menu.Placement = edge switch
        {
            Edge.Top => PlacementMode.Bottom,
            Edge.Bottom => PlacementMode.Top,
            Edge.Left => PlacementMode.Right,
            _ => PlacementMode.Left,
        };
        menu.IsOpen = true;
    }

    /// <summary>The menu opened most recently (used by the debug self-test to close it).</summary>
    public static ContextMenu? LastMenu { get; private set; }

    /// <summary>A bar or dock menu is open: auto-hidden surfaces stay out while it is.</summary>
    public static bool MenuOpen => LastMenu is { IsOpen: true };

    /// <summary>Closes the open menu, if any (see <c>App.Quit</c>).</summary>
    public static void CloseMenu()
    {
        if (LastMenu is { IsOpen: true } menu)
            menu.IsOpen = false;
    }

    /// <summary>Opens a menu at the mouse pointer (the notification-area icon).</summary>
    public static void OpenAtMouse(ContextMenu menu)
    {
        LastMenu = menu;
        ThemeVisuals.StyleMenu(menu);
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    /// <summary>Veneer's own menu (profiles, themes, quit...): the app builds it and hands it over to be opened.</summary>
    public static Action<Action<ContextMenu>>? OpenVeneerMenu { get; set; }

    /// <summary>
    /// Something Veneer wants the user to see, such as a newer release: a badge on the logo and the first item of the
    /// logo menu. Null when there is nothing.
    /// </summary>
    public static (string Text, Action Open)? Notice { get; private set; }

    public static event Action? NoticeChanged;

    public static void SetNotice((string Text, Action Open)? notice)
    {
        if (Notice?.Text == notice?.Text)
            return;
        Notice = notice;
        NoticeChanged?.Invoke();
    }

    /// <summary>A section title: a disabled item.</summary>
    public static MenuItem Header(string text) => new() { Header = text, IsEnabled = false };

    /// <summary>
    /// An item's text with a check mark when <paramref name="on"/>. Themed menus have no check column (their item
    /// template is only the text), so the mark is part of the text; spaces keep the names aligned.
    /// </summary>
    public static string Checked(string text, bool on) => (on ? "✓ " : "   ") + text;

    /// <summary>Text shown as is in a menu header: a "_" would otherwise mark an access key and vanish.</summary>
    public static string Plain(string text) => text.Replace("_", "__");

    public static MenuItem Item(string header, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>Destructive actions always go through here.</summary>
    public static bool Confirm(string question) =>
        MessageBox.Show(question, "Veneer", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
}

/// <summary>A module that reacts to clicks: transparent background so the whole area is hit-testable.</summary>
abstract class ClickableModule : Border
{
    Brush? hover;
    Brush? pressed;
    bool active;

    protected ClickableModule()
    {
        Background = Brushes.Transparent;
        MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (pressClosedMenu)
            {
                pressClosedMenu = false;
                return; // this click closed the module's menu: opening it again would make the button never close it
            }

            OnClick();
        };
        MouseEnter += (_, _) => Refresh();
        MouseLeave += (_, _) =>
        {
            pressClosedMenu = false; // the button was released elsewhere
            Refresh();
        };
    }

    bool pressClosedMenu;

    /// <summary>
    /// The module's menu closed. A press on the module itself closes an open menu (a click outside it); the release that
    /// follows must not open it again.
    /// </summary>
    public void MenuClosedByPress()
    {
        var at = Mouse.GetPosition(this);
        pressClosedMenu = Mouse.LeftButton == MouseButtonState.Pressed
            && at.X >= 0 && at.Y >= 0 && at.X < ActualWidth && at.Y < ActualHeight;
    }

    protected abstract void OnClick();

    /// <summary>The bar's highlight: a rounded background under the mouse, a stronger one while its menu is open.</summary>
    public void UseHighlight(SurfaceStyle style, Thickness padding)
    {
        hover = ThemeVisuals.Brush(style.Hover);
        pressed = ThemeVisuals.Brush(style.Pressed ?? style.Hover);
        CornerRadius = new CornerRadius(style.HighlightRadius);
        Padding = padding; // inside the highlight, so it frames the content
    }

    /// <summary>While this module's menu is open.</summary>
    public void SetActive(bool value)
    {
        active = value;
        Refresh();
    }

    void Refresh() => Background = (active ? pressed : IsMouseOver ? hover : null) ?? Brushes.Transparent;
}

/// <summary>
/// An icon that changes with a state: the theme's image for that state (module option <c>icons</c>), otherwise a
/// glyph from the Windows icon font in the text color.
/// </summary>
sealed class StateIcon : ContentControl
{
    static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    readonly IReadOnlyDictionary<string, string> images;
    string? state;

    public StateIcon(IReadOnlyDictionary<string, string> images)
    {
        this.images = images;
        Focusable = false;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public void Show(string newState, string glyph)
    {
        if (newState + glyph == state)
            return;
        state = newState + glyph;
        double size = TextElement.GetFontSize(this) * 1.15;
        // A theme image that fails to load (damaged file) falls back to the glyph instead of crashing the bar.
        if (images.TryGetValue(newState, out string? path) && ThemeVisuals.LoadImage(path) is { } image)
        {
            Content = new Image { Source = image, Height = size, Stretch = Stretch.Uniform };
        }
        else
        {
            Content = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        }
    }
}

/// <summary>
/// Current date/time in the theme's <c>format</c>. Wakes once per minute (per second if the format shows seconds).
/// A click opens Windows' notifications and calendar.
/// </summary>
sealed class ClockModule : ClickableModule
{
    readonly string format;
    readonly DispatcherTimer timer = new();
    readonly TextBlock text = new() { VerticalAlignment = VerticalAlignment.Center };

    public ClockModule(ModuleSpec spec, ModuleContext ctx)
    {
        format = spec.Options["format"]?.GetValue<string>() ?? "HH:mm";
        if (WidgetLook.LayoutOf(spec, ctx) == Veneer.Core.Widgets.WidgetLayout.Tile)
        {
            // The tile: the time large and centered, like the battery's percent.
            text.FontSize = WidgetLook.Figure(spec, ctx);
            text.FontWeight = FontWeights.Bold;
            text.HorizontalAlignment = HorizontalAlignment.Center;
        }

        Child = text;
        timer.Tick += (_, _) => Update();
        Loaded += (_, _) =>
        {
            SystemEvents.TimeChanged += OnSystemChange;
            SystemEvents.UserPreferenceChanged += OnSystemChange; // locale and regional format changes
            Update();
        };
        Unloaded += (_, _) =>
        {
            // SystemEvents is static: unsubscribe or the module leaks after a theme reload.
            SystemEvents.TimeChanged -= OnSystemChange;
            SystemEvents.UserPreferenceChanged -= OnSystemChange;
            timer.Stop();
        };
    }

    void OnSystemChange(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Update);

    protected override void OnClick() => SystemActions.Open("ms-actioncenter:");

    void Update()
    {
        if (!IsLoaded)
            return; // an update queued before Unloaded must not restart the timer of a removed clock
        var now = DateTime.Now;
        text.Text = now.ToString(format, CultureInfo.CurrentCulture);
        timer.Interval = ModuleStates.UntilNextTick(now, ModuleStates.ShowsSeconds(format));
        timer.Start();
    }
}

/// <summary>The theme's logo; a click opens the system menu.</summary>
sealed class LogoMenuModule : ClickableModule
{
    readonly ModuleContext ctx;

    readonly System.Windows.Shapes.Ellipse badge;

    public LogoMenuModule(ModuleSpec spec, ModuleContext ctx)
    {
        this.ctx = ctx;
        const double logoSize = 16;
        FrameworkElement logo = spec.Icon is not null && ThemeVisuals.LoadImage(spec.Icon) is { } image
            ? new Image { Source = image, Height = logoSize, Stretch = Stretch.Uniform }
            : new TextBlock { Text = "⊞", FontSize = logoSize }; // placeholder when the theme has no logo

        // The notice badge: the theme's badge.color and badge.size, else the Windows accent color at 3/8 of the logo
        // (Veneer's own default, not measured from a reference).
        var options = spec.Options["badge"] as System.Text.Json.Nodes.JsonObject;
        double size = options?["size"] is System.Text.Json.Nodes.JsonValue s && s.TryGetValue(out double d) ? d : logoSize * 3 / 8;
        badge = new System.Windows.Shapes.Ellipse
        {
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -size / 3, -size / 3, 0), // on the logo's corner, a little outside it
            IsHitTestVisible = false,
        };
        if (options?["color"] is System.Text.Json.Nodes.JsonValue c && c.TryGetValue(out string? text) && ThemeColor.TryParse(text, out var color))
            badge.Fill = ThemeVisuals.Brush(color);
        else
            badge.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AccentFillColorDefaultBrush");

        var grid = new Grid();
        grid.Children.Add(logo);
        grid.Children.Add(badge);
        Child = grid;
        ShowBadge();
        // The bar is rebuilt with each theme change: only the live module listens.
        Loaded += (_, _) => { Modules.NoticeChanged += ShowBadge; ShowBadge(); };
        Unloaded += (_, _) => Modules.NoticeChanged -= ShowBadge;
    }

    void ShowBadge()
    {
        badge.Visibility = Modules.Notice is null ? Visibility.Collapsed : Visibility.Visible;
        ToolTip = Modules.Notice?.Text;
    }

    protected override void OnClick() => Open();

    public void Open()
    {
        var menu = new ContextMenu();
        if (Modules.Notice is { } notice)
        {
            menu.Items.Add(Modules.Item(notice.Text, notice.Open));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(Modules.Item(Strings.LogoAbout, () => SystemActions.Open("ms-settings:about")));
        menu.Items.Add(Modules.Item(Strings.LogoSystemSettings, () => SystemActions.Open("ms-settings:")));
        menu.Items.Add(new Separator());
        menu.Items.Add(Modules.Item(Strings.LogoSleep, () => { if (Modules.Confirm(Strings.ConfirmSleep)) SystemActions.Sleep(); }));
        menu.Items.Add(Modules.Item(Strings.LogoRestart, () => { if (Modules.Confirm(Strings.ConfirmRestart)) SystemActions.Restart(); }));
        menu.Items.Add(Modules.Item(Strings.LogoShutDown, () => { if (Modules.Confirm(Strings.ConfirmShutDown)) SystemActions.ShutDown(); }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Modules.Item(Strings.LogoLock, SystemActions.Lock));
        if (Modules.OpenVeneerMenu is { } veneer)
        {
            // A second menu in the same place rather than a submenu: themed menus have no submenus.
            menu.Items.Add(new Separator());
            menu.Items.Add(Modules.Item(Strings.LogoVeneer, () => veneer(second =>
            {
                if (IsLoaded) // the bar may have been rebuilt meanwhile
                    Modules.Open(second, this, ctx.Edge);
            })));
        }

        Modules.Open(menu, this, ctx.Edge);
    }
}

/// <summary>Shows the desktop (what Win+D does); a second click brings the windows back. The theme's <c>icon</c>, or a glyph.</summary>
sealed class ShowDesktopModule : ClickableModule
{
    public ShowDesktopModule(ModuleSpec spec)
    {
        var icon = new StateIcon(spec.Icon is { } path ? new Dictionary<string, string> { ["desktop"] = path } : []);
        Child = icon;
        ToolTip = Strings.ShowDesktop;
        Loaded += (_, _) => icon.Show("desktop", ""); // after the bar applied the text size the glyph follows
    }

    protected override void OnClick() => ShowDesktop.Toggle();
}

/// <summary>Name of the foreground app; a click opens a fixed menu. The app's own menus are never read.</summary>
sealed class ActiveAppModule : ClickableModule
{
    readonly ModuleContext ctx;
    readonly string desktopName;
    readonly Dictionary<string, string> names;
    readonly TextBlock text = new();
    WindowDetails? target;

    public ActiveAppModule(ModuleSpec spec, ModuleContext ctx)
    {
        this.ctx = ctx;
        desktopName = spec.Options["desktopName"]?.GetValue<string>() ?? "Desktop";
        names = [];
        if (spec.Options["names"] is System.Text.Json.Nodes.JsonObject map)
        {
            foreach (var (exe, name) in map)
                names[exe.ToLowerInvariant()] = name!.GetValue<string>(); // indexer: "Explorer.exe" and "explorer.exe" may both appear
        }
        Child = text;
        Loaded += (_, _) =>
        {
            Modules.Foreground.Changed += OnForeground;
            Show(ForegroundWatcher.Current);
        };
        Unloaded += (_, _) => Modules.Foreground.Changed -= OnForeground;
    }

    void OnForeground(nint hwnd) => Show(hwnd);

    static readonly Dictionary<string, string?> PackagedNames = [];

    static string? PackagedName(string aumid)
    {
        if (!PackagedNames.TryGetValue(aumid, out string? name))
            PackagedNames[aumid] = name = ShellItems.DisplayName(@"shell:AppsFolder\" + aumid);
        return name;
    }

    void Show(nint hwnd)
    {
        if (hwnd == 0)
            return;
        if (DockWindow.Demo)
        {
            text.Text = desktopName; // public screenshots: never show the user's apps
            return;
        }

        var details = WindowTools.Describe(hwnd);
        if (details.ProcessId == Environment.ProcessId)
            return; // our own menus and dialogs: keep showing the app the user was in
        target = details;
        // Packaged apps (Terminal, Store apps) describe their exe as a host ("Windows Terminal Host"): use the name
        // Windows shows for the app instead.
        string? description = AppWindowTracker.AumidOf(hwnd) is { } aumid ? PackagedName(aumid) ?? details.Description : details.Description;
        text.Text = ModuleStates.ActiveAppName(details.ClassName, details.ExePath, description, details.Title, desktopName, names);
#if DEBUG
        Log.Write($"active-app: \"{text.Text}\" ({details.ClassName}, {details.ExePath})");
#endif
    }

    protected override void OnClick()
    {
        bool isApp = target is not null && text.Text != desktopName;
        var menu = new ContextMenu();
        menu.Items.Add(Modules.Item(Strings.AppCloseWindow, () => WindowTools.Close(target!.Handle), isApp));
        menu.Items.Add(Modules.Item(Strings.AppMinimize, () => WindowTools.Minimize(target!.Handle), isApp));
        menu.Items.Add(new Separator());
        menu.Items.Add(Modules.Item(Strings.AppQuit(text.Text), () => WindowTools.Quit(target!.ProcessId), isApp));
        Modules.Open(menu, this, ctx.Edge);
    }
}

/// <summary>Master volume: icon (and percent if <c>showPercent</c>). Click opens Quick Settings, mouse wheel changes the level.</summary>
sealed class VolumeModule : ClickableModule
{
    static readonly Dictionary<string, string> Glyphs = new()
    {
        ["muted"] = "", ["off"] = "", ["low"] = "", ["medium"] = "", ["high"] = "",
    };

    readonly StateIcon icon;
    readonly TextBlock percent = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };

    public VolumeModule(ModuleSpec spec)
    {
        icon = new StateIcon(spec.StateIcons);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(icon);
        if (Modules.Flag(spec, "showPercent", false))
            panel.Children.Add(percent);
        Child = panel;
        MouseWheel += (_, e) =>
        {
            if (Modules.Audio is { } audio)
                audio.SetLevel(audio.Level + 0.02f * e.Delta / 120);
        };
        Loaded += (_, _) =>
        {
            if (Modules.Audio is { } audio)
                audio.Changed += OnChanged;
            Update();
        };
        Unloaded += (_, _) =>
        {
            if (Modules.Audio is { } audio)
                audio.Changed -= OnChanged;
        };
    }

    protected override void OnClick() => SystemActions.Open(Modules.QuickSettings);

    void OnChanged() => Dispatcher.BeginInvoke(Update);

    void Update()
    {
        var audio = Modules.Audio;
        float level = audio?.Level ?? 0;
        string state = audio is { Available: true } ? ModuleStates.Volume(level, audio.Muted) : "off";
        icon.Show(state, Glyphs[state]);
        percent.Text = $"{Math.Round(level * 100)}%";
        ToolTip = audio?.Muted == true ? Strings.TipVolumeMuted(Math.Round(level * 100)) : Strings.TipVolume(Math.Round(level * 100));
    }
}

/// <summary>Connection state from .NET network events (no polling). Click opens Quick Settings.</summary>
sealed class NetworkModule : ClickableModule
{
    static readonly Dictionary<string, string> Glyphs = new() { ["wifi"] = "", ["ethernet"] = "", ["offline"] = "" };
    readonly StateIcon icon;

    public NetworkModule(ModuleSpec spec)
    {
        icon = new StateIcon(spec.StateIcons);
        Child = icon;
        Loaded += (_, _) =>
        {
            NetworkChange.NetworkAddressChanged += OnChanged;
            NetworkChange.NetworkAvailabilityChanged += OnChanged;
            Update();
        };
        Unloaded += (_, _) =>
        {
            // Static events: unsubscribe or the module leaks after a theme reload.
            NetworkChange.NetworkAddressChanged -= OnChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnChanged;
        };
    }

    protected override void OnClick() => SystemActions.Open(Modules.QuickSettings);

    void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Update);

    int updates;

    // Windows takes its time to list the adapters: off the UI thread. Of two updates under way the later one counts.
    async void Update()
    {
        int mine = ++updates;
        string state;
        try
        {
            state = await Task.Run(State);
        }
        catch (Exception e) // any: nobody awaits this method, so an exception would close Veneer
        {
            Log.Write($"network: state not read: {e.Message}");
            return;
        }

        if (mine != updates)
            return;
        icon.Show(state, Glyphs[state]);
        ToolTip = state switch { "wifi" => Strings.TipWiFi, "ethernet" => Strings.TipEthernet, _ => Strings.TipOffline };
    }

    static string State() =>
        ModuleStates.Network(NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => !IsVirtual(n))
            .Select(n => new ModuleStates.Adapter(
                n.OperationalStatus == OperationalStatus.Up,
                n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211,
                n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel,
                HasGateway(n))));

    static bool HasGateway(NetworkInterface n)
    {
        try
        {
            return n.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any));
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    static bool IsVirtual(NetworkInterface n) => ModuleStates.IsVirtualAdapter(n.Name, n.Description);
}

/// <summary>Battery level and charging state; hidden on PCs without a battery. Updates on power status events.</summary>
sealed class BatteryModule : ClickableModule
{
    readonly StateIcon icon;
    readonly TextBlock percent = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };

    public BatteryModule(ModuleSpec spec, ModuleContext ctx)
    {
        icon = new StateIcon(spec.StateIcons);
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(icon);
        bool tile = WidgetLook.LayoutOf(spec, ctx) == Veneer.Core.Widgets.WidgetLayout.Tile;
        if (tile)
        {
            // The tile: a large percent next to the battery glyph, centered.
            percent.FontSize = WidgetLook.Figure(spec, ctx);
            percent.FontWeight = FontWeights.Bold;
            percent.Margin = new Thickness(6, 0, 0, 0);
            panel.HorizontalAlignment = HorizontalAlignment.Center;
        }

        if (tile || Modules.Flag(spec, "showPercent", true))
            panel.Children.Add(percent);
        Child = panel;
        Loaded += (_, _) =>
        {
            SystemEvents.PowerModeChanged += OnChanged;
            Update();
        };
        Unloaded += (_, _) => SystemEvents.PowerModeChanged -= OnChanged;
    }

    protected override void OnClick() => SystemActions.Open(Modules.QuickSettings);

    void OnChanged(object? sender, PowerModeChangedEventArgs e) => Dispatcher.BeginInvoke(Update);

    void Update()
    {
        var battery = Power.Battery();
        Visibility = battery.Present ? Visibility.Visible : Visibility.Collapsed;
        if (!battery.Present)
            return;
        string state = ModuleStates.Battery(battery.Percent, battery.Charging);
        // Segoe Fluent Icons: Battery0..Battery9 are E850..E859, Battery10 is E83F, BatteryCharging is E83E (approximate levels).
        int level = ModuleStates.BatteryLevel(battery.Percent);
        string glyph = battery.Charging ? "" : level == 10 ? "" : ((char)(0xE850 + level)).ToString();
        icon.Show(state, glyph);
        percent.Text = $"{battery.Percent}%";
        ToolTip = battery.Charging ? Strings.TipBatteryCharging(battery.Percent) : Strings.TipBattery(battery.Percent);
    }
}

using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Veneer.Core;
using Veneer.Core.Dock;
using Veneer.Core.Identity;
using Veneer.Core.Layout;
using Veneer.Core.Profiles;
using Veneer.Core.Settings;
using Veneer.Core.Themes;
using Veneer.Core.Updates;
using Veneer.Core.Widgets;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>Owns the theme, the surface windows and the taskbar. Every exit path goes through <see cref="Cleanup"/>.</summary>
sealed class App : Application
{
    const int HotKeyQuit = 1, HotKeyReload = 2, HotKeyRestoreTaskbar = 3, HotKeyScreenshot = 4, HotKeyCrash = 5, HotKeyLogoMenu = 6, HotKeyNextProfile = 7;

    /// <summary>Where themes are found by name: the user's installed themes first, then the bundled ones.</summary>
    static readonly string[] ThemeRoots = [AppPaths.Themes, Path.Combine(AppContext.BaseDirectory, "themes")];

    /// <summary>
    /// What the surfaces are built from: the active profile's theme, overrides and Windows preferences. Profile is
    /// null when <c>--theme</c> on the command line turns profiles off; ThemeFolder is null for the built-in theme.
    /// </summary>
    sealed record Session(string? Profile, string? ThemeFolder, string OverridesPath, string PreferencesPath);

    readonly Options options;
    readonly ProfileStore profiles = new(AppPaths.Root);
    Session session = null!; // set in OnStartup
    TrayIcon? tray;
    readonly ITaskbar taskbar;
    readonly ThemeManager themes = new();
    readonly DesktopCards cards;
    Theme? cardsTheme; // what the desktop cards are built from: the applied theme, or the built-in one with the saved cards
    WidgetState? widgetState;
    string? widgetStatePath;

    /// <summary>The active profile's widget data (notes, photo folders, Focus timers).</summary>
    internal WidgetState? Widgets => widgetState;

    internal IRadios Radios { get; } = new Radios(); // the widgets' Wi-Fi and Bluetooth toggles, and the radio self-test steps
    readonly List<BarWindow> bars = [];
    readonly List<DockWindow> docks = [];
    AppWindowTracker? appWindows;
    bool fullScreen;
    bool fullScreenReported; // what Windows said last, also when it was ignored
    readonly System.Windows.Threading.DispatcherTimer rebuilt = new() { Interval = TimeSpan.FromSeconds(1) }; // since the last Rebuild
    Theme? applied; // the theme the surfaces were last built from
    bool fullLoad = true; // the next good load rebuilds everything and applies the Windows settings
    string? shownOverrides; // the overrides file the theme on screen was loaded with
    string? variant; // the variant the theme is loaded with
    readonly WindowsSettingsService windowsSettings = new();
    HwndSource? messages;
    nint explorerTray; // Explorer's Shell_TrayWnd: a TaskbarCreated that leaves it unchanged came from the tray host
    /// <summary>Other apps' notification-area icons, for the <c>tray</c> module (null before the message window exists).</summary>
    internal static TrayService? Tray { get; private set; }
    HotKeys? hotKeys;
    SystemEffects? effects;
    bool reducedEffects; // glass off: transparency effects off or energy saver on
    bool showDesktopCorner;
    IdentityStyle identityStyle;
    IdentityTone identityTone;
    DesktopCorner? corner;
    UpdateChecker updates = null!; // set in OnStartup
    internal WeatherService Weather { get; private set; } = null!; // set in OnStartup
    int cleanedUp;
    bool quitting;

    public App(Options options, ITaskbar taskbar)
    {
        this.options = options;
        this.taskbar = taskbar;
        Lens = new LensService(Dispatcher) { Switches = profiles.GlassSwitches };
        cards = new DesktopCards(this);
        Lens.Desktop.Changed += cards.RefreshEffects;
        Lens.Screen.Changed += RefreshLens;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
#pragma warning disable WPF0001 // Fluent theme is marked experimental; it gives menus the Windows 11 look.
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        DispatcherUnhandledException += (_, e) => Crash("dispatcher", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash("appdomain", e.ExceptionObject as Exception);
        // Give everything back, then really exit: if another app cancels the logoff, a half-cleaned Veneer (bars no
        // longer reserved, hotkeys gone) would be worse than none. The user can start it again.
        SessionEnding += (_, e) => { Log.Write($"session ending: {e.ReasonSessionEnding}"); Cleanup(); Quit(); };
        Exit += (_, _) => Cleanup();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // .NET keeps the time zone it read first. Before any clock is there: they ask for the time on the same event.
        SystemEvents.TimeChanged += (_, _) => TimeZoneInfo.ClearCachedData();
        rebuilt.Tick += (_, _) => CheckFullScreenAfterRebuild();
        StallWatch.Start(Dispatcher);
        if (options.FrameLog)
            FrameLog.Start();
        explorerTray = ExplorerTray.Find();
        CreateMessageWindow();
        updates = new UpdateChecker(profiles, AnnounceUpdate);
        tray!.NoticeClicked += OpenUpdatePage;
        updates.Changed += () => Modules.SetNotice(UpdateItem());
        _ = updates.Start();
        Modules.Weather = Weather = new WeatherService(profiles, () => widgetState);
        _ = Weather.Start();

        themes.Loaded += r => Dispatcher.BeginInvoke(() => OnThemeLoaded(r));
        Modules.OpenVeneerMenu = OpenVeneerMenu;
        Modules.Radios = Radios;
        Modules.EditWidgets = id => OpenWidgetCatalog(id, CatalogTab.Bar);
        Modules.CanEditWidgets = () => CanEditWidgets;
        Modules.EditDesktop = EditDesktopWidgets;
        cards.LoadGrid();
        Modules.Foreground.Changed += cards.OnForeground;
        Modules.Foreground.Changed += _ => RecheckFullScreen();
        showDesktopCorner = profiles.ShowDesktopCorner;
        identityStyle = profiles.IdentityStyle;
        identityTone = profiles.IdentityTone;
        LoadSession(rebuildBuiltIn: false); // the surfaces are built below, once the taskbar is hidden

        if (!options.KeepTaskbar)
        {
            Watchdog.Start();
            taskbar.Hide(); // before the bars register, so bottom bars sit on the screen edge
        }

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        // For tools/perf: a timed run that ends through the normal exit path (taskbar back, exit line in the log).
        if (options.QuitAfter is { } seconds)
            _ = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(seconds), System.Windows.Threading.DispatcherPriority.Normal,
                (t, _) => { ((System.Windows.Threading.DispatcherTimer)t!).Stop(); Log.Write("quit-after: time is up"); Quit(); }, Dispatcher);
#if DEBUG
        if (options.SelfTest is not null)
            SelfTest.Run(options.SelfTest, this);
#endif
        if (session.ThemeFolder is null)
            Rebuild(); // otherwise the Loaded event of Apply() above builds the surfaces
    }

    Session NewSession()
    {
        string active = profiles.Active;
        string overrides = options.Overrides ?? profiles.OverridesPath(active);
        if (options.Theme is not null)
            return new Session(null, options.Theme, overrides, profiles.PreferencesPath(active));

        var warnings = new List<string>();
        var profile = profiles.Load(active, warnings);
        foreach (string w in warnings)
            Log.Write($"profile \"{active}\": {w}");
        string? folder = ThemeFolders.Find(profile.Theme, ThemeRoots);
        if (folder is null)
        {
            Log.Write($"profile \"{active}\": theme \"{profile.Theme}\" not found; using \"{Profile.DefaultTheme}\"");
            folder = ThemeFolders.Find(Profile.DefaultTheme, ThemeRoots); // null: the built-in fallback theme
        }

        return new Session(active, folder, overrides, profiles.PreferencesPath(active));
    }

    // A flag of its own: a rebuild in between (a resolution change) sets `applied` again before the load is handled.
    void RebuildOnLoad()
    {
        applied = null;
        fullLoad = true;
    }

    /// <summary>Loads the active profile (or the command line's theme). The theme's Loaded event rebuilds the surfaces.</summary>
    void LoadSession(bool rebuildBuiltIn = true)
    {
        session = NewSession();
        // Widget data belongs to the profile (also under --theme: the active profile's file). The old profile's
        // pending writes finish in the background.
        string widgetsPath = profiles.WidgetsPath(profiles.Active);
        if (widgetState is null || widgetStatePath != widgetsPath)
        {
            _ = widgetState?.FlushAsync();
            widgetState = new WidgetState(widgetsPath);
            widgetStatePath = widgetsPath;
            var state = widgetState;
            Weather.Reload(); // the other profile's cities
            // Bars built before the file was read show empty widgets: redraw them with their data.
            state.Loaded += () => Dispatcher.BeginInvoke(() =>
            {
                if (state != widgetState)
                    return;
                Weather.Reload();
                foreach (var bar in bars)
                    bar.UpdateModules(applied ?? themes.Current, bar.Bar, appWindows);
                ApplyCards(); // cards built before the file was read show empty widgets
            });
            LoadWidgets(state);
        }

        Log.Write($"profile: {session.Profile ?? "(none: --theme)"}, theme: {session.ThemeFolder ?? "(built-in)"}");
        variant = options.Variant;
        RebuildOnLoad(); // rebuild everything and apply the profile's Windows settings, even if only the pins differ
        if (session.ThemeFolder is null)
        {
            // shortcut: the theme manager cannot go back to the built-in theme; the current theme stays on screen.
            if (rebuildBuiltIn)
            {
                Rebuild();
                Changed?.Invoke();
            }

            return;
        }

        // The folder must exist so the overrides file is watched even before it is first written.
        Directory.CreateDirectory(Path.GetDirectoryName(session.OverridesPath)!);
        themes.Apply(session.ThemeFolder, variant, session.OverridesPath);
    }

    /// <summary>Makes <paramref name="name"/> the active profile and switches to it.</summary>
    public void SwitchProfile(string name)
    {
        if (session.Profile is null)
            return; // --theme: profiles are off
        Try($"switch to profile \"{name}\"", () =>
        {
            profiles.SetActive(name);
            LoadSession();
        });
    }

    /// <summary>Gives the active profile another theme.</summary>
    public void SetTheme(string name)
    {
        if (session.Profile is not { } active)
            return;
        Try($"switch to theme \"{name}\"", () =>
        {
            profiles.Save(active, profiles.Load(active, []) with { Theme = name });
            LoadSession();
        });
    }

    // A menu action that writes files: a full disk or a locked file is logged, never fatal.
    static void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"could not {what}: {e.Message}");
        }
    }

    /// <summary>
    /// Veneer's own menu: in the bar (logo menu → Veneer) and on the notification-area icon. What it lists is read from
    /// the disk and the registry first, off the UI thread; <paramref name="open"/> then shows it.
    /// </summary>
    async void OpenVeneerMenu(Action<System.Windows.Controls.ContextMenu> open)
    {
        try
        {
            var (names, installed, autostart, hasSnapshot) =
                await Task.Run(() => (profiles.Names(), ThemeFolders.List(ThemeRoots), Autostart.IsEnabled, windowsSettings.HasSnapshot));
            if (!quitting) // an open menu would keep the shutdown from ending (see Quit)
                open(VeneerMenu(names, installed, autostart, hasSnapshot));
        }
        catch (Exception e) // any: nobody awaits this method, so an exception would close Veneer
        {
            Log.Write($"Veneer's menu not opened: {e}");
        }
    }

    System.Windows.Controls.ContextMenu VeneerMenu(IReadOnlyList<string> names, IReadOnlyList<ThemeEntry> installed, bool autostart, bool hasSnapshot)
    {
        var menu = new System.Windows.Controls.ContextMenu();
        if (UpdateItem() is var (text, open))
        {
            menu.Items.Add(Modules.Item(text, open));
            menu.Items.Add(new System.Windows.Controls.Separator());
        }

        bool profilesOn = session.Profile is not null;
        menu.Items.Add(Modules.Header(Strings.MenuProfile));
        foreach (string name in names)
            menu.Items.Add(Modules.Item(Modules.Checked(name, name == session.Profile), () => SwitchProfile(name), profilesOn));
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(Modules.Header(Strings.MenuTheme));
        foreach (var theme in installed)
        {
            bool current = string.Equals(theme.Folder, session.ThemeFolder, StringComparison.OrdinalIgnoreCase);
            menu.Items.Add(Modules.Item(Modules.Checked(theme.DisplayName, current), () => SetTheme(theme.Name), profilesOn));
        }

        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(Modules.Item(Modules.Checked(Strings.MenuStartWithWindows, autostart), () => Try("change autostart", () => Autostart.Set(!autostart))));
        menu.Items.Add(Modules.Item(Strings.MenuRestoreTaskbar, () => taskbar.Restore("menu")));
        menu.Items.Add(Modules.Item(Strings.MenuRestoreWindowsSettings, () => RestoreWindowsSettings(), hasSnapshot));
        menu.Items.Add(new System.Windows.Controls.Separator());
        if (CanEditWidgets)
            menu.Items.Add(Modules.Item(Strings.EditDesktopWidgets, EditDesktopWidgets));
        menu.Items.Add(Modules.Item(Strings.MenuSettings, () => OpenSettings()));
        menu.Items.Add(Modules.Item(Strings.MenuQuit, Quit));
        return menu;
    }

    SettingsWindow? settings;

    public SettingsWindow? Settings => settings;

    /// <summary>Opens the settings window on <paramref name="page"/>, or brings it to the front when it is already open.</summary>
    // Reads widgets.json in the background; a file held by another program (antivirus, sync at login) is tried again
    // every 5 s for a minute, then every 30 s; nothing can be typed or saved over it meanwhile.
    async void LoadWidgets(WidgetState state)
    {
        for (int attempt = 0; state == widgetState; attempt++)
        {
            await state.LoadAsync();
            if (state.IsLoaded)
                return;
            await Task.Delay(TimeSpan.FromSeconds(attempt < 12 ? 5 : 30));
        }
    }

    /// <summary>
    /// The catalog copies the theme's bar lists before the first edit: it needs a theme from a folder whose last load
    /// worked (the built-in fallback theme never reads the overrides, and a failed load has no lists to copy).
    /// </summary>
    internal bool CanEditWidgets => ThemeFolder is not null && LastLoad is { Success: true, Unresolved: not null };

    /// <summary>
    /// Opens the widget catalog on the bar with that surface id; null: the Desktop tab on the dock, else (and for the
    /// Bar tab) on the first horizontal bar, or alone when the theme has neither (Desktop tab only).
    /// </summary>
    internal void OpenWidgetCatalog(string? barId, CatalogTab tab)
    {
        if (!CanEditWidgets)
            return;
        if (tab == CatalogTab.Desktop && barId is null && docks.FirstOrDefault() is { } dock)
        {
            WidgetCatalog.Open(this, null, tab, dock);
            return;
        }

        var bar = bars.FirstOrDefault(b => barId is null ? b.Bar.Edge is Edge.Top or Edge.Bottom : b.Bar.Id == barId);
        if (bar is null && (barId is not null || tab == CatalogTab.Bar))
            return;
        WidgetCatalog.Open(this, bar, tab);
    }

    // After the menu that asked for it has closed, so the edit layer can take the keyboard.
    internal void EditDesktopWidgets() =>
        Dispatcher.BeginInvoke(() => OpenWidgetCatalog(null, CatalogTab.Desktop), System.Windows.Threading.DispatcherPriority.Background);

    public void OpenSettings(string? page = null)
    {
        using var mark = StallWatch.Doing("opening the settings window");
        if (settings is null)
        {
            settings = new SettingsWindow(this);
            settings.Closed += (_, _) => settings = null;
        }

        settings.ShowPage(page);
    }

    // What the settings window reads and calls.
    internal ProfileStore Profiles => profiles;

    internal string? ActiveProfile => session.Profile;

    internal string? ThemeFolder => session.ThemeFolder;

    internal string OverridesPath => session.OverridesPath;

    internal string PreferencesPath => session.PreferencesPath;

    internal Theme CurrentTheme => themes.Current;

    /// <summary>Glass and animations are off (transparency effects off, energy saver).</summary>
    internal bool ReducedEffectsOn => reducedEffects;

    internal bool FullScreenOn => fullScreen;

    internal DesktopCards Cards => cards;

    internal LensService Lens { get; }

    /// <summary>Whether a desktop card or a bar other than <paramref name="barId"/> uses this widget id's data.</summary>
    internal bool WidgetIdUsedOutside(string barId, string id) =>
        cardsTheme?.Desktop?.Cards.Any(c => c.Spec.WidgetId == id) == true
        || themes.Current.Surfaces.OfType<BarSurface>().Any(b => b.Id != barId && b.Modules.Any(m => m.WidgetId == id));

    /// <summary>
    /// Every widget entry in effect: the bars' lists in theme order (with <paramref name="edited"/> in place of bar
    /// <paramref name="barId"/>'s), and the desktop's cards.
    /// </summary>
    internal (List<JsonArray> Bars, JsonArray Cards) WidgetEntries(string? barId = null, BarLists? edited = null)
    {
        static JsonArray Options(IEnumerable<ModuleSpec> specs) => new([.. specs.Select(m => m.Options.DeepClone())]);
        var lists = themes.Current.Surfaces.OfType<BarSurface>()
            .SelectMany(b => b.Id == barId && edited is not null ? [edited.Start, edited.Center, edited.End] : new[] { Options(b.Modules) })
            .ToList();
        return (lists, Options((cardsTheme?.Desktop?.Cards ?? []).Select(c => c.Spec)));
    }

    internal ThemeLoadResult? LastLoad => themes.LastResult;

    internal bool HasWindowsSnapshot => windowsSettings.HasSnapshot;

    internal IReadOnlyList<ThemeEntry> InstalledThemes() => ThemeFolders.List(ThemeRoots);

    internal IReadOnlyList<BarWindow> Bars => bars;

    internal IReadOnlyList<DockWindow> Docks => docks;

    internal void RestoreTaskbar() => taskbar.Restore("settings");

    /// <summary>Raised on the UI thread after every theme load: the settings window refreshes.</summary>
    internal event Action? Changed;

    /// <summary>
    /// Renames a profile (its folder moves); the active one is loaded again from its new place. Returns the error for
    /// the user, or null. The widget and layout edits still being saved go first, or they would bring the old folder back.
    /// </summary>
    internal async Task<string?> RenameProfile(string old, string name)
    {
        if (old != session.Profile || widgetState is not { } state)
            return await Task.Run(() => profiles.Rename(old, name));
        await SavesDone();
        string? error = null;
        string path = profiles.WidgetsPath(name);
        await state.MoveAsync(path, () => (error = profiles.Rename(old, name)) is null);
        if (error is null && state == widgetState)
        {
            widgetStatePath = path;
            Try("reload the profile", () => LoadSession());
        }

        return error;
    }

    /// <summary>Copies a profile, with what was typed in its widgets a moment ago.</summary>
    internal async Task<string?> DuplicateProfile(string source, string name)
    {
        if (source == session.Profile)
        {
            await SavesDone();
            await (widgetState?.FlushAsync() ?? Task.CompletedTask);
        }

        return await Task.Run(() => profiles.Duplicate(source, name));
    }

    Task SavesDone() => Task.WhenAll(cards.Saves, WidgetCatalog.Saves);

    /// <summary>windows.json changed: apply the Windows settings again, giving back what is now left to Windows.</summary>
    internal void PreferencesChanged()
    {
        RebuildOnLoad();
        if (session.ThemeFolder is null)
        {
            Rebuild(); // the built-in theme: no Windows settings to apply
            Changed?.Invoke();
        }
        else
        {
            themes.Reload();
        }
    }

    /// <summary>A .zip was installed in <paramref name="folder"/>: if that theme is in use, show the new version.</summary>
    internal void ThemeInstalled(string folder)
    {
        if (!string.Equals(folder, session.ThemeFolder, StringComparison.OrdinalIgnoreCase))
            return;
        RebuildOnLoad(); // rebuild everything: its theme.json may be the same and only the images new
        themes.Reload();
    }

    // Changes to the Windows settings are slow (every app answers the change notification): off the UI thread, one after
    // another, so that the last profile picked is the one that stays.
    Task windowsWork = Task.CompletedTask;

    internal Task RestoreWindowsSettings() => windowsWork = windowsWork.ContinueWith(_ =>
    {
        try
        {
            windowsSettings.Restore();
        }
        catch (Exception e)
        {
            Log.Write($"windows settings not restored: {e}");
        }
    }, TaskScheduler.Default);

    void OnThemeLoaded(ThemeLoadResult result)
    {
        using var mark = StallWatch.Doing("applying a theme load");
        if (!ReferenceEquals(result, themes.LastResult))
            return; // a newer load (another profile) is on its way here
        var before = fullLoad ? null : applied;
        foreach (var d in result.Diagnostics)
            Log.Write($"theme: {d}");
        if (!result.Success)
            Log.Write($"theme not loaded, keeping \"{themes.Current.Id}\"");
        else if (ChooseVariant(result.Theme!))
            return; // reloading with the right light/dark variant; this handler runs again
        else if (before is not null && ThemeChanges.OnlyPinnedChanged(before, result.Theme!))
        {
            // Pinning, unpinning or reordering in the dock reloads the theme through the overrides file. Rebuilding
            // every surface would release and reserve the screen strips and resize every maximized window twice.
            applied = result.Theme!;
            foreach (var dock in docks)
            {
                if (applied.Surfaces.OfType<DockSurface>().FirstOrDefault(d => d.Id == dock.Dock.Id) is { } updated)
                    dock.UpdatePinned(updated.DefaultPinned);
            }

            foreach (var bar in bars)
            {
                if (applied.Surfaces.OfType<BarSurface>().FirstOrDefault(b => b.Id == bar.Bar.Id) is { } updated)
                    bar.UpdatePinned(updated.DefaultPinned ?? []);
            }

            Changed?.Invoke();
            return;
        }
        else if (before is not null && ThemeChanges.OnlyBarModulesChanged(before, result.Theme!))
        {
            // The widget catalog changed some bars' modules: rebuild their content only (no strip, no work area).
            applied = result.Theme!;
            ServeModules(applied);
            foreach (var bar in bars)
            {
                if (applied.Surfaces.OfType<BarSurface>().FirstOrDefault(b => b.Id == bar.Bar.Id) is { } updated)
                    bar.UpdateModules(applied, updated, appWindows);
            }

            Log.Write("bars: modules updated in place");
            Changed?.Invoke();
            return;
        }
        else if (before is not null && ThemeChanges.OnlyGlassChanged(before, result.Theme!))
        {
            cardsTheme = applied = result.Theme!;
            glassPreview = null;
            ApplyCards();
            RefreshLens();
            Changed?.Invoke();
            return;
        }
        else if (before is not null && ThemeChanges.OnlyDesktopCardsChanged(before, result.Theme!))
        {
            // A card added, resized or removed: no bar or dock is rebuilt and no screen strip released.
            cardsTheme = applied = result.Theme!;
            ApplyCards();
            Changed?.Invoke();
            return;
        }

        if (result.Success)
        {
            fullLoad = false;
            shownOverrides = session.OverridesPath;
            ApplyWindowsSettings(result.Theme!);
        }

        // Also when another profile's theme does not load: the old bars would go on writing to the old profile.
        if (result.Success || bars.Count == 0 || shownOverrides != session.OverridesPath)
            Rebuild();
        Changed?.Invoke(); // after a failed load too: the settings window lists its problems
        if (result.Success && !pinOfferChecked)
            Dispatcher.BeginInvoke(OfferPinImportOnFirstRun, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    bool pinOfferChecked;
    PinImportWindow? pinImport;

    internal PinImportWindow? PinImportOffer => pinImport;

    /// <summary>The first time Veneer runs with a dock or an apps bar: offer the Windows taskbar's pinned apps, once.</summary>
    void OfferPinImportOnFirstRun()
    {
        if (pinOfferChecked)
            return;
        pinOfferChecked = true;
        // Not with --theme (profiles off) nor in self-tests (a window waiting for a click would hold them up).
        if (session.Profile is null || session.ThemeFolder is null || !PinnedSurfaces(themes.Current).Any() || options.SelfTest is not null || profiles.PinImportOffered)
            return;
        if (!OfferPinImport(firstRun: true))
            Try("save the first-run flag", () => profiles.PinImportOffered = true); // nothing to offer: do not look again
    }

    /// <summary>
    /// Shows the offer to replace the dock's pinned apps with the Windows taskbar's. False when the taskbar has no app
    /// the dock can use (nothing is shown then).
    /// </summary>
    internal bool OfferPinImport(bool firstRun = false)
    {
        if (pinImport is not null)
        {
            pinImport.Activate();
            return true;
        }

        var entries = PinImport.Entries(TaskbarPins.Read().Select(p => (p.Aumid, p.TargetPath, p.Arguments)));
        Log.Write($"taskbar pins: {entries.Count} app(s) the dock can use");
        if (entries.Count == 0 || session.ThemeFolder is null || !PinnedSurfaces(themes.Current).Any())
            return false;
        pinImport = new PinImportWindow(themes.Current, entries, () => ImportPins(entries));
        pinImport.Closed += (_, _) =>
        {
            pinImport = null;
            // Quitting Veneer closes it too; that is no answer, so the offer comes back next time.
            if (firstRun && !Dispatcher.HasShutdownStarted)
                Try("save the first-run flag", () => profiles.PinImportOffered = true);
        };
        pinImport.Show();
        pinImport.Activate();
        return true;
    }

    /// <summary>Raised after an import: the number of apps, and the first save error (null when all was saved).</summary>
    internal event Action<int, string?>? PinsImported;

    /// <summary>The surfaces that show pinned apps: docks, and bars with an <c>apps</c> module.</summary>
    internal static IEnumerable<Surface> PinnedSurfaces(Theme theme) =>
        theme.Surfaces.Where(s => s is DockSurface || (s is BarSurface b && b.Modules.Any(m => m.Module == "apps")));

    // Replaces the pinned list of every dock and apps bar in the user's overrides; hot reload then updates them.
    void ImportPins(IReadOnlyList<string> entries)
    {
        string? failure = null;
        foreach (var surface in PinnedSurfaces(themes.Current))
        {
            var json = new JsonArray(entries.Select(e => (JsonNode?)JsonValue.Create(e)).ToArray());
            if (!OverridesFile.TrySetSurfaceValue(session.OverridesPath, surface.Id, "defaultPinned", json, out string? error))
            {
                Log.Write($"surface \"{surface.Id}\": imported apps not saved: {error}");
                failure ??= error ?? "?";
            }
        }

        Log.Write($"dock: {entries.Count} app(s) imported from the Windows taskbar{(failure is null ? "" : " (not all saved)")}");
        PinsImported?.Invoke(entries.Count, failure);
    }

    internal WindowsPreferences Preferences()
    {
        var warnings = new List<string>();
        string? json = null;
        try
        {
            if (File.Exists(session.PreferencesPath))
                json = File.ReadAllText(session.PreferencesPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"{WindowsPreferences.FileName}: {e.Message}");
        }

        var preferences = WindowsPreferences.Parse(json, warnings);
        foreach (string w in warnings)
            Log.Write(w);
        return preferences;
    }

    /// <summary>
    /// Light or dark variant: the mode the preferences or the theme ask for, or Windows' own mode. Returns true when
    /// the theme is being reloaded with another variant. --variant on the command line wins.
    /// </summary>
    bool ChooseVariant(Theme theme)
    {
        if (options.Variant is not null || session.ThemeFolder is null)
            return false;
        bool? desired = WindowsSettingsPlan.DesiredDark(theme.Windows.Appearance, Preferences().Appearance);
        string wanted = WindowsSettingsPlan.Variant(desired, WindowsSettingsService.WindowsIsDark);
        if (wanted == variant)
            return false;
        variant = wanted;
        Log.Write($"theme variant: {variant}");
        themes.Apply(session.ThemeFolder, variant, session.OverridesPath);
        return true;
    }

    // Wallpaper, accent, light/dark from the theme, as the preferences allow. Never fatal: a failure is logged and
    // the shell keeps running with Windows as it is.
    void ApplyWindowsSettings(Theme theme)
    {
        var plan = WindowsSettingsPlan.For(theme, Preferences());
        windowsWork = windowsWork.ContinueWith(_ =>
        {
            try
            {
                windowsSettings.Apply(plan);
            }
            catch (Exception e)
            {
                Log.Write($"windows settings not applied: {e}");
            }
        }, TaskScheduler.Default);
    }

    void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        Rebuild();
        Lens.Kick();
    });

    /// <summary>Closes every surface and builds them again from the current theme.</summary>
    void Rebuild()
    {
        using var mark = StallWatch.Doing("rebuilding the surfaces");
        if (WidgetCatalog.Current is { Standalone: true } alone)
            alone.Close(); // a bar's catalog closes with its bar
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var bar in bars)
        {
            bar.RemoveAppBar();
            bar.Close();
        }

        bars.Clear();
        foreach (var dock in docks)
        {
            dock.RemoveAppBar();
            dock.Close();
        }

        docks.Clear();

        var loaded = themes.Current;
        if (!ReferenceEquals(loaded, applied))
        {
            DockIcons.Clear(); // a reloaded theme may have new image files: no stale ones
            ThemeVisuals.ClearImages();
        }

        applied = loaded;
        glassPreview = null;
        var theme = reducedEffects ? ReducedEffects.Apply(loaded) : loaded;
        ThemeVisuals.Current = theme;
        var monitor = Monitors.Primary();
        var barSurfaces = theme.Surfaces.OfType<BarSurface>().ToList();
        var edgeItems = barSurfaces.Select(b => new EdgeItem(b.Id, b.Edge, SurfaceLayout.ToPhysical(b.Strip, monitor.Dpi))).ToList();
        var rects = SurfaceLayout.Compute(monitor.Bounds, edgeItems);
        ServeModules(theme);
        // No pin edits on a theme that is not this profile's: they would start from the other profile's list.
        string? overrides = session.ThemeFolder is null || shownOverrides != session.OverridesPath ? null : session.OverridesPath;
        foreach (var surface in barSurfaces)
        {
            var window = new BarWindow(theme, surface, rects[surface.Id], monitor.Dpi, appWindows, overrides, widgetState);
            window.FullScreenChanged += OnFullScreenChanged;
            window.Show();
            window.Place();
            window.Start();
            window.SetFullScreen(fullScreen); // a resolution change during a game must not bring the bars back
            bars.Add(window);
        }

        var remaining = SurfaceLayout.Remaining(monitor.Bounds, edgeItems);
        foreach (var surface in theme.Surfaces.OfType<DockSurface>())
        {
            var window = new DockWindow(theme, surface, remaining, monitor.Dpi, appWindows!, overrides, Lens.Switches.Dock);
            window.FullScreenChanged += OnFullScreenChanged;
            window.Show();
            window.Start();
            window.SetFullScreen(fullScreen);
            docks.Add(window);
        }

        RefreshLens();
        PlaceCorner();
        if (ReferenceEquals(loaded, BuiltInTheme.Theme))
            ShowSavedCards(loaded);
        else
        {
            cardsTheme = loaded;
            ApplyCards();
        }

        // The reserved strips may have changed (a bar turned auto-hide, another theme): maximized windows follow.
        if (WindowTools.RefitMaximizedWindows() is > 0 and var refitted)
            Log.Write($"re-maximized {refitted} window(s) to the new work area");

        Log.Write($"theme \"{theme.Id}\": {bars.Count} bar(s), {docks.Count} dock(s) on a {monitor.Bounds.Width}x{monitor.Bounds.Height} monitor at {monitor.Dpi} dpi, built in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:0} ms");
        UpdateHelper.SignalStarted(); // after an update: this version works, the old one can go
        rebuilt.Stop();
        rebuilt.Start();
    }

    /// <summary>What the <c>apps</c> and <c>tray</c> modules need, only while a surface has them.</summary>
    void ServeModules(Theme theme)
    {
        if (PinnedSurfaces(theme).Any())
            appWindows ??= new AppWindowTracker();
        else
        {
            // No dock and no apps bar: drop the system-wide window hooks, they would only cost CPU.
            appWindows?.Dispose();
            appWindows = null;
        }

        Tray?.SetWanted(theme.Surfaces.OfType<BarSurface>().Any(b => b.Modules.Any(m => m.Module == "tray")));
    }

    // The screen is captured only while a bar or dock can show it: the user's switch is on and the surface has glass.
    internal void RefreshLens()
    {
        foreach (var bar in bars)
            bar.PrepareLens(Lens.Switches.Bars);
        bool windows = false;
        foreach (var window in Windows.OfType<VeneerWindow>())
            windows |= window.PrepareLens(Lens.Switches.Windows && !reducedEffects);
        Lens.Screen.Want(Lens.Switches.Bars && bars.Any(b => b.Lens is not null) || Lens.Switches.Dock && docks.Any(d => d.Lens is not null) || windows);
        foreach (var bar in bars)
            bar.Lens?.Paint(Lens.Switches.Bars ? Lens.Screen.Source : null, GlassValues);
        foreach (var dock in docks)
            dock.Lens?.Paint(Lens.Switches.Dock ? Lens.Screen.Source : null, GlassValues);
        foreach (var window in Windows.OfType<VeneerWindow>())
            window.PaintLens(Lens.Switches.Windows && !reducedEffects ? Lens.Screen.Source : null, GlassValues);
    }

    void ApplyCards()
    {
        if (cardsTheme is not { } theme)
            return;
        cards.Apply(theme, widgetState);
        cards.RefreshEffects(); // cards that did not change stay as they are, but the glass values may be new
    }

    // The built-in theme never reads the overrides: show the user's saved cards on it all the same (no editing).
    async void ShowSavedCards(Theme fallback)
    {
        string path = session.OverridesPath;
        var theme = await Task.Run(() => OverridesFile.ReadSurface(path, "desktop") is { } user
            ? ThemeLoader.LoadFromJson(BuiltInTheme.Json, AppContext.BaseDirectory,
                overridesJson: new JsonObject { ["surfaces"] = new JsonArray(user) }.ToJsonString()).Theme
            : null);
        if (!ReferenceEquals(applied, fallback) || path != session.OverridesPath)
            return; // another theme or profile came in meanwhile
        cardsTheme = theme ?? fallback;
        ApplyCards();
    }

    // A hidden top-level window: it receives the shell's TaskbarCreated broadcast (message-only windows do not) and hotkeys.
    void CreateMessageWindow()
    {
        messages = new HwndSource(new HwndSourceParameters("Veneer") { Width = 0, Height = 0, WindowStyle = 0 });
        messages.AddHook(MessageHook);
        PointerWatch.Attach(messages);
        hotKeys = new HotKeys(messages.Handle);
        hotKeys.Pressed += OnHotKey;
        RegisterHotKey(HotKeyQuit, 'Q');
        RegisterHotKey(HotKeyReload, 'R');
        RegisterHotKey(HotKeyRestoreTaskbar, 'T');
        RegisterHotKey(HotKeyNextProfile, 'P');
        effects = new SystemEffects(() => Dispatcher.BeginInvoke(OnEffectsChanged));
        effects.Watch(messages.Handle);
        Tray = new TrayService(messages.Handle, Dispatcher);
        tray = new TrayIcon(messages.Handle, "Veneer");
        Modules.Notify = (title, text) => tray?.Notify(title, text);
        tray.Clicked += OpenVeneerMenu;
        RefreshIdentity(); // the tray icon in the user's tone
#if DEBUG
        RegisterHotKey(HotKeyScreenshot, 'S');
        RegisterHotKey(HotKeyCrash, 'X'); // tests the crash path: the taskbar must come back
        RegisterHotKey(HotKeyLogoMenu, 'M'); // opens the first logo menu, for tests without the mouse
#endif
    }

    void RegisterHotKey(int id, char key)
    {
        if (!hotKeys!.Register(id, key))
            Log.Write($"hotkey Ctrl+Alt+Shift+{key} is taken by another app");
    }

    nint MessageHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        const int WM_SETTINGCHANGE = 0x001A;
        const int SPI_SETWORKAREA = 0x002F;
        if (msg == WM_SETTINGCHANGE && wParam == SPI_SETWORKAREA)
        {
            Dispatcher.BeginInvoke(() => cards.OnWorkAreaChanged()); // a bar or the taskbar changed its strip
        }
        else if (msg == WM_SETTINGCHANGE && lParam != 0 && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
        {
            // Light/dark or the accent changed in Windows (or by us): when following Windows, switch the theme variant;
            // Veneer's own windows and tray icon follow both.
            if (themes.LastResult?.Theme is { } loaded)
                Dispatcher.BeginInvoke(() => ChooseVariant(loaded));
            Dispatcher.BeginInvoke(RefreshIdentity);
        }
        else if (msg == Taskbar.TaskbarCreatedMessage)
        {
            // The tray host broadcasts TaskbarCreated so apps re-send their icons; that is not an Explorer restart.
            nint current = ExplorerTray.Find();
            if (current == explorerTray)
            {
                Log.Write("TaskbarCreated without an Explorer restart (tray host)");
                return 0;
            }

            explorerTray = current;
            Log.Write("Explorer restarted");
            taskbar.OnShellRestarted();
            tray?.OnShellRestarted();
            Tray?.OnShellRestarted();
            foreach (var bar in bars)
                bar.OnShellRestarted();
            foreach (var dock in docks)
                dock.OnShellRestarted();
            cards.Resettle();
            Lens.Desktop.Kick(replace: true); // the desktop window it captured is gone
        }
        else if (effects?.WndProc(msg, wParam, lParam) == true)
        {
            // energy saver changed; OnEffectsChanged follows
        }
        else if (hotKeys!.WndProc(msg, wParam) || tray?.WndProc(msg, lParam) == true || Tray?.WndProc(msg, wParam, lParam) == true)
        {
            handled = true;
        }

        return 0;
    }

    void OnHotKey(int id)
    {
        switch (id)
        {
            case HotKeyQuit:
                Quit();
                break;
            case HotKeyReload:
                if (themes.Reload() is null)
                    Rebuild();
                break;
            case HotKeyRestoreTaskbar:
                taskbar.Restore("hotkey");
                break;
            case HotKeyNextProfile:
                if (session.Profile is { } current)
                    SwitchProfile(profiles.Next(current));
                break;
            case HotKeyScreenshot:
                SaveScreenshot();
                break;
            case HotKeyLogoMenu:
                OpenLogoMenu();
                break;
            case HotKeyCrash:
                throw new InvalidOperationException("simulated crash (debug hotkey)");
        }
    }

    /// <summary>
    /// Every way out goes through here. An open menu is closed first, and the shutdown waits until WPF has finished
    /// closing it: a blurred (acrylic) menu still open while WPF shuts down its dispatcher keeps <c>Run</c> from ever
    /// returning, and the process hangs.
    /// </summary>
    public async void Quit()
    {
        quitting = true;
        Modules.CloseMenu();
        // "Restore original Windows settings" and then Quit: ended halfway, it would leave a mix. Here and not in
        // Cleanup, because Windows' change notification waits for our own windows to answer.
        if (!windowsWork.IsCompleted)
            await Task.WhenAny(windowsWork, Task.Delay(TimeSpan.FromSeconds(10)));
        _ = Dispatcher.BeginInvoke(() => Shutdown(), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    public DockWindow? FirstDock => docks.FirstOrDefault();

    // A full-screen app (game, video) is in front: get out of its way, and come back when it closes.
    void OnFullScreenChanged(bool isFullScreen)
    {
        fullScreenReported = isFullScreen;
        if (isFullScreen == fullScreen)
            return; // every registered surface reports it: act once
        nint front = ForegroundWatcher.Current;
        // While editing the desktop, what covers the screen is the edit layer (another app in front ends editing).
        if (isFullScreen && (cards.Editing || FullScreen.Ignored(WindowTools.ExePathOf(front), WindowTools.ClassOf(front), Environment.ProcessPath, WindowTools.CoversScreen(front))))
        {
            // a screenshot overlay, "show desktop", a click on our own surfaces: the bars and dock would hide for nothing.
            // Looked at again when another window comes to the front (RecheckFullScreen).
            Log.Write($"full-screen app: ignored (in front: {WindowTools.ClassOf(front)})");
            return;
        }
        fullScreen = isFullScreen;
        // the class only: a title can hold personal text, and the log goes into the diagnostics report
        Log.Write($"full-screen app: {fullScreen} (in front: {WindowTools.ClassOf(ForegroundWatcher.Current)})");
        foreach (var bar in bars)
            bar.SetFullScreen(fullScreen); // bar and auto-hide strip together
        foreach (var dock in docks)
            dock.SetFullScreen(fullScreen); // plate, icons and auto-hide strip together
        cards.RefreshEffects();
        PlaceCorner();
    }

    // Windows reports a full-screen app once. If the report came before the app was in front it was ignored, and the bars
    // would stay over a game. Not for a maximized window: with every surface on auto-hide it covers the screen too, and
    // the report it would be measured against is an old one.
    internal void RecheckFullScreen()
    {
        nint front = ForegroundWatcher.Current;
        if (fullScreenReported && !fullScreen && WindowTools.CoversScreen(front) && !WindowTools.IsMaximized(front))
            OnFullScreenChanged(true);
    }

    // Windows tells only the app bars that are registered at that moment, and a game that changes the resolution makes us
    // build new ones just then. A second later, when the game has settled.
    void CheckFullScreenAfterRebuild()
    {
        rebuilt.Stop();
        nint front = ForegroundWatcher.Current;
        if (!quitting && front != 0 && WindowTools.OnPrimary(front) && FullScreen.AfterRebuild(fullScreen, WindowTools.ExePathOf(front),
            WindowTools.ClassOf(front), Environment.ProcessPath, WindowTools.CoversScreen(front), WindowTools.IsMaximized(front)) is { } now)
            OnFullScreenChanged(now);
    }

    /// <summary>A click on the bottom-right screen corner shows the desktop (Settings › General).</summary>
    internal bool ShowDesktopCorner
    {
        get => showDesktopCorner;
        set
        {
            profiles.ShowDesktopCorner = value;
            showDesktopCorner = value;
            PlaceCorner();
        }
    }

    internal DesktopCorner? Corner => corner;

    // ----- identity: the look of Veneer's own windows and icons (Settings › General › Appearance) -----

    internal IdentityStyle IdentityStyle
    {
        get => identityStyle;
        set
        {
            profiles.IdentityStyle = value;
            identityStyle = value;
            RefreshIdentity();
        }
    }

    internal IdentityTone IdentityTone
    {
        get => identityTone;
        set
        {
            profiles.IdentityTone = value;
            identityTone = value;
            RefreshIdentity();
        }
    }

    /// <summary>Where the lens goes (Settings › Customize › Glass); saved for every profile.</summary>
    internal GlassSwitches GlassSwitches
    {
        get => Lens.Switches;
        set
        {
            profiles.GlassSwitches = value;
            Lens.Switches = value;
            cards.RefreshEffects();
            // A dock's small corners are Windows' own, and the lens cannot be drawn there: it needs another window.
            if (docks.Any(d => !d.FitsLens(value.Dock)))
                Rebuild();
            else
                Dispatcher.BeginInvoke(RefreshLens); // later: it moves the content of the window whose switch this is
        }
    }

    GlassStyle? glassPreview;

    /// <summary>How the lens looks now.</summary>
    internal GlassStyle GlassValues => glassPreview ?? applied?.Glass ?? GlassStyle.Default;

    /// <summary>A slider under the mouse: shown at once, not saved. Null, or the next theme load: the saved values again.</summary>
    internal void PreviewGlass(GlassStyle? values)
    {
        if (glassPreview == values)
            return;
        glassPreview = values;
        RefreshLens();
        cards.RefreshEffects();
    }

    internal IdentityColors Identity(bool dark) => IdentityPalette.Resolve(identityStyle, identityTone, dark, WindowsAccent);

    internal ThemeColor WindowsAccent => effects?.Accent ?? new ThemeColor(255, 0x00, 0x67, 0xC0);

    internal bool AppsDark => effects?.AppsDark ?? true;

    // Later, not now: the lens moves the window's content, which may be handling a click on the switch itself.
    internal void ApplyIdentityTo(VeneerWindow window)
    {
        window.ApplyIdentity(Identity(window.OwnDarkMode ?? AppsDark), reducedEffects);
        Dispatcher.BeginInvoke(RefreshLens);
    }

    /// <summary>Re-applies the identity everywhere it shows: after a preference, accent, mode or effects change.</summary>
    internal void RefreshIdentity()
    {
        foreach (var window in Windows.OfType<VeneerWindow>())
            ApplyIdentityTo(window);
        if (tray is not null)
        {
            // shortcut: the size is read here, so a DPI change alone keeps the old size until the next refresh.
            int px = tray.IconSize;
            tray.SetIcon(BrandMark.Png(Identity(AppsDark), px), px);
        }
    }

    // Created after the surfaces, so it is above them in the topmost band; never while a full-screen app is in front.
    void PlaceCorner()
    {
        corner?.Close();
        corner = showDesktopCorner && !fullScreen ? new DesktopCorner(Monitors.Primary()) : null;
    }

    // Transparency effects or energy saver changed: glass surfaces switch between blur and their solid tint.
    void OnEffectsChanged()
    {
        bool reduced = effects is { } e && ReducedEffects.Active(e.Transparency, e.EnergySaver);
        if (reduced == reducedEffects)
            return;
        reducedEffects = reduced;
        SlideAnimation.Instant = reduced;
        RefreshIdentity();
        cards.RefreshEffects();
        Log.Write($"effects: {(reduced ? "reduced" : "full")} (transparency {(effects!.Transparency ? "on" : "off")}, energy saver {(effects.EnergySaver ? "on" : "off")})");
        if (applied is not null)
            Rebuild(); // otherwise the theme load under way builds the surfaces with the new look
    }

    internal UpdateChecker Updates => updates;

    // Once per new release: a notice from the notification-area icon; the Veneer menu and Settings keep showing it.
    void AnnounceUpdate(UpdateInfo update) =>
        tray?.Notify(Strings.UpdateNoticeTitle(update.Version.ToString()), updates.Ready is not null ? Strings.UpdateReadyNoticeText : Strings.UpdateNoticeText);

    // The Veneer menu's first item and the bar logo's notice: restart into a downloaded release, or open its page.
    (string Text, Action Open)? UpdateItem() =>
        updates.Ready is { } ready ? (Strings.UpdateReadyMenu(ready.Version.ToString()), ApplyUpdate)
        : updates.Available is { } update ? (Strings.UpdateMenu(update.Version.ToString()), OpenUpdatePage)
        : null;

    internal void ApplyUpdate() => _ = updates.Apply(Quit);

    internal void OpenUpdatePage()
    {
        if (updates.Available is { } update)
            SystemActions.Open(update.PageUrl);
    }

    public void OpenVeneerMenu() => OpenVeneerMenu(Modules.OpenAtMouse);

    public void OpenLogoMenu() => bars.Select(b => b.FindModule<LogoMenuModule>()).FirstOrDefault(m => m is not null)?.Open();

    /// <summary>Debug aid: the whole primary monitor as composed by DWM (blur included), for comparison with references/.</summary>
    public void SaveScreenshot(PixelRect? only = null, string suffix = "")
    {
        var area = only ?? Monitors.Primary().Bounds;
        var pixels = ScreenCapture.Capture(area);
        SaveImage(BitmapSource.Create(area.Width, area.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, pixels, area.Width * 4), suffix);
    }

    /// <summary>Debug aid: an element drawn by WPF alone, never the screen, so no other window can be in the picture.</summary>
    public void SaveRendering(FrameworkElement element, System.Windows.Media.Brush? under = null, string suffix = "")
    {
        var scale = PresentationSource.FromVisual(element)?.CompositionTarget?.TransformToDevice ?? System.Windows.Media.Matrix.Identity;
        var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale.M11), (int)Math.Ceiling(element.ActualHeight * scale.M22),
            96 * scale.M11, 96 * scale.M22, System.Windows.Media.PixelFormats.Pbgra32);
        if (under is not null)
        {
            // Painted in the picture, not on the element: a hidden window (locked screen) does not redraw a changed background.
            var bounds = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
            var plate = new System.Windows.Media.DrawingVisual();
            using (var dc = plate.RenderOpen())
                dc.DrawRectangle(under, null, bounds);
            image.Render(plate);
        }

        image.Render(element);
        SaveImage(image, suffix);
    }

    void SaveImage(BitmapSource image, string suffix = "")
    {
        string folder = ScreenshotFolder();
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"veneer-{DateTime.Now:yyyyMMdd-HHmmss}{suffix}.png");
        using (var file = File.Create(path))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(file);
        }

        Log.Write($"screenshot saved: {path}");
    }

    // artifacts/screenshots in the repository when running from a checkout, otherwise next to the logs.
    static string ScreenshotFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Veneer.slnx")))
                return Path.Combine(dir.FullName, "artifacts", "screenshots");
        }

        return Path.Combine(AppPaths.Root, "screenshots");
    }

    void Crash(string source, Exception? e)
    {
        Log.Write($"unhandled exception ({source}): {e}");
        Cleanup();
    }

    /// <summary>Unregisters the bars and gives the taskbar back. Runs once, from whichever exit path comes first.</summary>
    void Cleanup()
    {
        if (Interlocked.Exchange(ref cleanedUp, 1) == 1)
            return;
        // Each step on its own: a failure in one (this can run from a crashing thread while the UI is mid-rebuild)
        // must never skip the taskbar restore, which runs last, in finally.
        try
        {
            Step(() => SystemEvents.DisplaySettingsChanged -= OnDisplayChanged);
            Step(() => Weather?.Dispose());
            Step(Lens.Dispose);
            foreach (var bar in bars.ToArray())
                Step(bar.RemoveAppBar);
            foreach (var dock in docks.ToArray())
                Step(dock.RemoveAppBar);
            // Widgets moved and notes typed in the last half second. The edits first: they may drop a removed widget's data.
            Step(() => SavesDone().ContinueWith(_ => widgetState?.FlushAsync() ?? Task.CompletedTask, TaskScheduler.Default).Unwrap().Wait(TimeSpan.FromSeconds(2)));
            Step(() => appWindows?.Dispose());
            Step(Modules.Shutdown);
            Step(() => hotKeys?.Dispose());
            Step(() => effects?.Dispose());
            Step(() => tray?.Dispose());
            // The tray host is not stopped here: the restore below and the bars' app bar removal reach Explorer
            // through it (SHAppBarMessage goes to the first Shell_TrayWnd). It leaves by itself when Veneer ends.
            Step(() => Tray?.Detach());
            Step(themes.Dispose);
        }
        finally
        {
            taskbar.Restore("exit");
            Step(() => windowsWork.Wait(TimeSpan.FromSeconds(2))); // sign-out, crash: Quit did not wait for it
            Step(FrameLog.Finish); // after the restore: summing up a long frame log must not delay the taskbar
            Log.Write($"exit ({StallWatch.Summary})");
            Log.Flush(); // a crash may end the process before the log thread runs again
        }

        static void Step(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Log.Write($"cleanup step failed: {e.Message}");
            }
        }
    }
}

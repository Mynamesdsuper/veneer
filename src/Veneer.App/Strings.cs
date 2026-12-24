using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;

namespace Veneer.App;

/// <summary>
/// Every text the app shows, in the Windows display language: <c>Strings.resx</c> (English) and <c>Strings.it.resx</c>
/// (Italian). Each property is named after its key; a new language is one more <c>Strings.&lt;culture&gt;.resx</c>.
/// </summary>
static class Strings
{
    static readonly ResourceManager Resources = new("Veneer.App.Strings", typeof(Strings).Assembly);
    public static string MenuProfile => Get();

    public static string MenuTheme => Get();

    public static string MenuStartWithWindows => Get();

    public static string MenuRestoreTaskbar => Get();

    public static string MenuRestoreWindowsSettings => Get();

    public static string MenuSettings => Get();

    public static string MenuQuit => Get();

    public static string LogoAbout => Get();

    public static string LogoSystemSettings => Get();

    public static string LogoSleep => Get();

    public static string LogoRestart => Get();

    public static string LogoShutDown => Get();

    public static string LogoLock => Get();

    public static string LogoVeneer => Get();

    public static string ConfirmSleep => Get();

    public static string ConfirmRestart => Get();

    public static string ConfirmShutDown => Get();

    public static string AppCloseWindow => Get();

    public static string AppMinimize => Get();

    public static string AppQuit(string app) => Format(app);

    public static string TipVolume(double percent) => Format(percent);

    public static string TipVolumeMuted(double percent) => Format(percent);

    public static string TipWiFi => Get();

    public static string TipEthernet => Get();

    public static string TipOffline => Get();

    public static string TipBattery(int percent) => Format(percent);

    public static string TipBatteryCharging(int percent) => Format(percent);

    public static string DockKeep => Get();

    public static string DockRemove => Get();

    public static string DockClose => Get();

    public static string DockCloseAll => Get();

    public static string DockOpen => Get();

    public static string DockOpenFolder => Get();

    public static string DockEmptyTrash => Get();

    public static string DockNoFiles => Get();

    public static string AppsPin => Get();

    public static string AppsUnpin => Get();

    public static string SettingsTitle => Get();

    public static string PageGeneral => Get();

    public static string PageProfiles => Get();

    public static string PageTheme => Get();

    public static string PageCustomize => Get();

    public static string PageWindows => Get();

    public static string PageDiagnostics => Get();

    public static string StartWithWindows => Get();

    public static string HideTopBar => Get();

    public static string HideTopBarNone => Get();

    public static string ShowDesktopCorner => Get();

    public static string ShowDesktop => Get();

    public static string AppearanceSection => Get();
    public static string AppearanceStyle => Get();
    public static string StyleNeutral => Get();
    public static string StyleTone => Get();
    public static string StyleLayers => Get();
    public static string AppearanceTone => Get();
    public static string ToneSage => Get();
    public static string ToneMist => Get();
    public static string ToneLavender => Get();
    public static string ToneSlate => Get();
    public static string ToneWindows => Get();
    public static string TaskbarSection => Get();

    public static string TaskbarNote => Get();

    public static string TaskbarShow => Get();

    public static string WindowsSettingsSection => Get();

    public static string WindowsSettingsNote => Get();

    public static string WindowsSettingsNothing => Get();

    public static string ShortcutsSection => Get();

    public static string ShortcutQuit => Get();

    public static string ShortcutTaskbar => Get();

    public static string ShortcutProfile => Get();

    public static string ShortcutEmergency => Get();

    public static string ProfilesNote => Get();

    public static string ProfilesOff => Get();

    public static string ProfileActive(string name) => Format(name);

    public static string ProfileUse => Get();

    public static string ProfileNew => Get();

    public static string ProfileDuplicate => Get();

    public static string ProfileRename => Get();

    public static string ProfileDelete => Get();

    public static string ProfileNewTitle => Get();

    public static string ProfileDuplicateTitle => Get();

    public static string ProfileRenameTitle => Get();

    public static string ProfileNamePrompt => Get();

    public static string ProfileCopyName(string name) => Format(name);

    public static string ProfileDeleteConfirm(string name) => Format(name);

    public static string Ok => Get();

    public static string Cancel => Get();

    public static string ThemeNote(string profile) => Format(profile);

    public static string ThemeInstall => Get();

    public static string ThemeZipFilter => Get();

    public static string ThemeInstalling => Get();

    public static string ThemeInstalled(string name) => Format(name);

    public static string ThemeNotInstalled => Get();

    public static string ThemeProblems => Get();

    public static string ThemeProblemsNote => Get();

    public static string ThemeNoProblems => Get();

    public static string ThemeNotLoaded => Get();

    public static string SeverityError => Get();

    public static string SeverityWarning => Get();

    public static string CustomizeNote(string profile) => Format(profile);

    public static string CustomizeBuiltIn => Get();

    public static string SurfaceBar(string id) => Format(id);

    public static string SurfaceDock(string id) => Format(id);

    public static string SettingEdge => Get();

    public static string SettingThickness => Get();

    public static string SettingReserveSpace => Get();

    public static string SettingIconSize => Get();

    public static string SettingMagnification => Get();

    public static string SettingMagnificationScale => Get();

    public static string SettingAutoHide => Get();

    public static string SettingDownloads => Get();

    public static string SettingTrash => Get();
    public static string SettingTrayLayout => Get();

    public static string GlassSection => Get();

    public static string GlassNote => Get();

    public static string GlassWidgets => Get();

    public static string GlassBars => Get();

    public static string GlassDock => Get();

    public static string GlassWindows => Get();

    public static string GlassCaptureNote => Get();

    public static string GlassAllOn => Get();

    public static string GlassAllOff => Get();

    public static string GlassStrength => Get();

    public static string GlassRim => Get();

    public static string GlassBlur => Get();

    public static string GlassTint => Get();

    public static string GlassSaturation => Get();

    public static string GlassRainbow => Get();

    public static string GlassEdgeLight => Get();

    public static string GlassPointerLight => Get();

    public static string GlassElasticity => Get();

    public static string GlassShadow => Get();

    public static string TrayLayoutTiles => Get();
    public static string TrayLayoutList => Get();
    public static string TrayLayoutGrid => Get();
    public static string TrayEmpty => Get();
    public static string TrayUnavailable => Get();
    public static string TrayButton => Get();

    public static string EdgeTop => Get();

    public static string EdgeBottom => Get();

    public static string EdgeLeft => Get();

    public static string EdgeRight => Get();

    public static string OriginTheme => Get();

    public static string OriginYours => Get();

    public static string OriginDefault => Get();

    public static string CaptionMinimize => Get();

    public static string CaptionMaximize => Get();

    public static string CaptionRestore => Get();

    public static string CaptionClose => Get();

    public static string Reset => Get();

    public static string ResetTip => Get();

    public static string OrphansSection => Get();

    public static string OrphansNote => Get();

    public static string OrphanRemove => Get();

    public static string NotSaved(string error) => Format(error);

    public static string WindowsNote => Get();

    public static string WindowsWallpaper => Get();

    public static string WindowsAccent => Get();

    public static string WindowsAppearance => Get();

    public static string ChoiceFromTheme => Get();

    public static string ChoiceLeave => Get();

    public static string ChoiceLight => Get();

    public static string ChoiceDark => Get();

    public static string ChoiceFollow => Get();

    public static string ThemeSets(string value) => Format(value);

    public static string ThemeSetsNothing => Get();

    public static string AppearanceLight => Get();

    public static string AppearanceDark => Get();

    public static string AppearanceSystem => Get();

    public static string WindowsRestoreNote => Get();

    public static string DiagnosticsNote => Get();

    public static string Copy => Get();

    public static string Copied => Get();

    public static string Refresh => Get();

    public static string PinImportTitle => Get();

    public static string PinImportHeading => Get();

    public static string PinImportNote => Get();

    public static string PinImportImport => Get();

    public static string PinImportNotNow => Get();

    public static string PinImportSection => Get();

    public static string PinImportSettingsNote => Get();

    public static string PinImportButton => Get();

    public static string PinImportNothing => Get();

    public static string PinImportDone(int count) => Format(count);

    public static string UpdatesSection => Get();

    public static string UpdatesCheck => Get();

    public static string UpdatesCheckNote => Get();

    public static string UpdatesCheckNow => Get();

    public static string UpdatesChecking => Get();

    public static string UpdatesVersion(string version) => Format(version);

    public static string UpdatesLatest(string version) => Format(version);

    public static string UpdatesAvailable(string version) => Format(version);

    public static string UpdatesFailed(string error) => Format(error);

    public static string UpdatesOpenPage => Get();

    public static string UpdateMenu(string version) => Format(version);

    public static string UpdateNoticeTitle(string version) => Format(version);

    public static string UpdateNoticeText => Get();
    public static string UpdatesPreparing(string version) => Format(version);
    public static string UpdatesReady(string version) => Format(version);
    public static string UpdatesRestart => Get();
    public static string UpdatesManual(string reason) => Format(reason);
    public static string UpdateReadyMenu(string version) => Format(version);
    public static string UpdateReadyNoticeText => Get();

    // A missing key shows its name instead of crashing; the resource tests catch it first.
    static string Get([CallerMemberName] string key = "") => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    static string Format(object arg, [CallerMemberName] string key = "") => string.Format(CultureInfo.CurrentCulture, Get(key), arg);

    static string Format(object first, object second, [CallerMemberName] string key = "") => string.Format(CultureInfo.CurrentCulture, Get(key), first, second);

    public static string FocusLabel(int round, int rounds) => Format(round, rounds);

    public static string FocusBreakLabel => Get();

    public static string FocusPreset(int focus, int pause) => Format(focus, pause);

    public static string FocusReset => Get();

    public static string FocusBreakTitle => Get();

    public static string FocusBreakText(int round, int rounds) => Format(round, rounds);

    public static string FocusBreakOverTitle => Get();

    public static string FocusBreakOverText => Get();

    public static string FocusAllDoneTitle => Get();

    public static string FocusAllDoneText(int rounds) => Format(rounds);

    public static string NoteEmpty => Get();

    public static string NoteEditorTitle => Get();

    public static string WidgetDataBusy => Get();

    public static string PhotoChooseFolder => Get();

    public static string PhotoNext => Get();

    public static string ToggleWifi => Get();

    public static string ToggleBluetooth => Get();

    public static string ToggleAirplane => Get();

    public static string EditWidgets => Get();

    public static string EditWidgetsNote => Get();

    public static string EditDesktopWidgets => Get();

    public static string CatalogTitle => Get();
    public static string CatalogDone => Get();
    public static string CatalogTabBar => Get();
    public static string CatalogTabDesktop => Get();
    public static string CatalogGrid => Get();
    public static string CatalogDesktopNote => Get();
    public static string CatalogDesktopDragHint => Get();
    public static string CatalogDesktopPlaced => Get();
    public static string CatalogReset => Get();
    public static string CatalogNote => Get();
    public static string CatalogInBar => Get();
    public static string CatalogFull => Get();
    public static string CatalogPlaced => Get();
    public static string CatalogDragHint => Get();
    public static string CatalogChipHint => Get();
    public static string RemoveYes => Get();
    public static string RemoveNo => Get();
    public static string ResetYes => Get();
    public static string Remove => Get();
    public static string CatalogAlreadyThere(string name) => Format(name);
    public static string ConfirmRemoveNote(string title) => Format(title);
    public static string ConfirmResetNotes(string titles) => Format(titles);
    public static string CatalogSaveFailed(string error) => Format(error);
    public static string CatalogNoRead => Get();

    internal static string SizeName(Veneer.Core.Themes.WidgetSize size) => Get("Size" + size);

    internal static string GroupName(Veneer.Core.Widgets.BarGroup group) => Get("Group" + group);

    internal static string CatalogSection(string group) => Get("CatalogSection_" + group);

    /// <summary>A module's name for people; a module without one shows its key.</summary>
    internal static string WidgetName(string module)
    {
        string key = "Widget_" + module.Replace('-', '_');
        string name = Get(key);
        return name == key ? module : name;
    }

    // Read by name through SizeName, GroupName, CatalogSection and WidgetName.
    public static string CatalogSection_time => Get();
    public static string CatalogSection_notes => Get();
    public static string CatalogSection_system => Get();
    public static string CatalogSection_bar => Get();
    public static string SizeSmall => Get();
    public static string SizeMedium => Get();
    public static string SizeLarge => Get();
    public static string GroupStart => Get();
    public static string GroupCenter => Get();
    public static string GroupEnd => Get();
    public static string Widget_logo_menu => Get();
    public static string Widget_active_app => Get();
    public static string Widget_apps => Get();
    public static string Widget_tray => Get();
    public static string Widget_clock => Get();
    public static string Widget_battery => Get();
    public static string Widget_network => Get();
    public static string Widget_volume => Get();
    public static string Widget_date_time => Get();
    public static string Widget_focus => Get();
    public static string Widget_weather => Get();
    public static string Widget_note => Get();
    public static string Widget_quick_toggles => Get();
    public static string Widget_photo => Get();
    public static string Widget_show_desktop => Get();

    public static string CatalogStale => Get();

    public static string WeatherOff => Get();
    public static string WeatherTurnOn => Get();
    public static string WeatherNoCity => Get();
    public static string WeatherChooseCity => Get();
    public static string WeatherChangeCity => Get();
    public static string WeatherWaiting => Get();
    public static string WeatherNoAnswer => Get();
    public static string WeatherUpdated(string time) => Format(time);
    public static string CityTitle => Get();
    public static string CityBox => Get();
    public static string CitySearch => Get();
    public static string CitySearching => Get();
    public static string CityNone => Get();
    public static string CityFailed => Get();
    public static string CityNotSaved => Get();
    public static string CityPrivacy => Get();
    public static string FocusPlay => Get();
    public static string FocusPause => Get();
    public static string FocusSkip => Get();
    public static string FocusBreakIn(int minutes) => Format(minutes);
    public static string FocusBreakEndsIn(int minutes) => Format(minutes);
    public static string FocusEndsIn(int minutes) => Format(minutes);
    public static string FocusAllDoneLabel => Get();
    public static string WeatherSection => Get();
    public static string WeatherCheck => Get();
    public static string WeatherCheckNote => Get();

    internal static string WeatherName(Veneer.Core.Weather.WeatherKind kind) => Get("Weather_" + kind);

    // Read by name through WeatherName.
    public static string Weather_Clear => Get();
    public static string Weather_PartlyCloudy => Get();
    public static string Weather_Cloudy => Get();
    public static string Weather_Fog => Get();
    public static string Weather_Drizzle => Get();
    public static string Weather_Rain => Get();
    public static string Weather_Snow => Get();
    public static string Weather_Showers => Get();
    public static string Weather_Thunder => Get();
    public static string Weather_Unknown => Get();
}

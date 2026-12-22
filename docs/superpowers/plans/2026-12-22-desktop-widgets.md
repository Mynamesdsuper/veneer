# Desktop widgets Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Date and time, weather and Focus as cards the user places freely on the desktop (snap guides or a grid),
added from the widget catalog, which now grows out of the bar's glass; saved per profile, styled by the theme.

**Architecture:** One small window pair per card (a glass backing window owning a transparent content window, the
pattern `CatalogPlate` already uses), kept above the shell's desktop window and raised to topmost while the desktop is
in front (spike 12a). A `desktop` surface in the theme carries the card style; the user's cards are overrides of it.
While editing, one full-screen layer of ours draws guides/grid, takes drops and dims the apps. Weather comes from
Open-Meteo (opt-in) through an `HttpClient` built like the update check's; parsing and all geometry live in
`Veneer.Core` with tests.

**Tech Stack:** C# / WPF on .NET 10, CsWin32, xUnit. No new package.

**Spec:** `docs/superpowers/specs/2026-12-22-desktop-widgets-design.md` (spike facts: `docs/decisions.md`,
"2026-12-22: Desktop widgets, spike 12a"; reference code: `spikes/DesktopWidgets/Program.cs`).

## Global Constraints

- `CLAUDE.md` rules: P/Invoke only in `Veneer.Interop` (CsWin32 via `NativeMethods.txt`); testable logic in
  `Veneer.Core` + xUnit (`tests/Veneer.Core.Tests`); the UI thread never waits on the disk, the registry, the network
  or another process; no polling; idle CPU ~0%; reduced effects → plain backgrounds and no animation.
- No code in other processes, no `SetParent`/owner into Explorer's windows, nothing added to the desktop's
  right-click menu.
- Network: only Open-Meteo, only after the user turned weather on; user agent `Veneer/<version>`, timeout 20 s,
  response buffer 1 MiB. Nothing else in this block touches the network.
- Spike facts: rest = `hwndInsertAfter` = the window just above `GetShellWindow()` in `WM_WINDOWPOSCHANGING`;
  desktop in front (foreground class `Progman` or `WorkerW`) → `HWND_TOPMOST`; any other foreground window that is
  **not one of Veneer's own** → back to rest (placing after a non-topmost window drops topmost); re-settle on
  `TaskbarCreated`. `Shell.Application.ToggleDesktop()` is not a Win+D stand-in: Win+D checks need the author.
- Card sizes in bundled themes and the fallback: small 150×150, medium 316×150, large 316×316 DIP, gap 16 DIP
  (author saw them in the mockup). Date and time: small and medium only.
- Weather: refresh every 30 min and on resume; °F when `RegionInfo.CurrentRegion.IsMetric` is false, else °C;
  Open-Meteo credit shown as its terms ask (check the terms page in Task 5 and copy the exact wording into
  `decisions.md`).
- Strings in `Strings.resx` + `Strings.it.resx` with the hand-written `Strings.cs` accessor; Identity voice (calm,
  short). Text on glass: contrast measured over a white and a black wallpaper, ≥ 4.5:1 body, ≥ 3:1 large figures,
  table in `decisions.md`.
- Overrides are never deleted by Veneer except by an explicit user action (remove, reset).
- Plan decisions (not in the spec):
  - `Theme` gains `DesktopSurface? Desktop` (not in `Surfaces`: it has no edge). The loader adds an empty
    `{ "type": "desktop", "id": "desktop" }` to the theme layer when the theme has none, so the user's cards are
    never orphans after a theme switch.
  - Position = `anchor` (`top-left` | `top-right` | `bottom-left` | `bottom-right`, the corner of the primary work
    area nearest the card's center) + `x`, `y` DIP from that corner's two edges; clamped into the work area on load
    and on work-area or DPI change, never written back by a clamp.
  - Snap distance 8 DIP; grid step = (small width + gap) / 2 (83 DIP with bundled values); arrow keys move one grid
    step with the grid on, else 8 DIP.
  - The grid toggle and the weather switch are Veneer-wide settings in `settings.json` (`desktopGrid`,
    `weatherEnabled`, both default false), next to `checkForUpdates`; the spec's "profile's settings" for the grid is
    simplified to Veneer-wide.
  - Catalog stretch: windows are sized once at full height; only the glass bounds (`CatalogPlate.Glass`) and a clip
    on the panel content change per frame (resizing a window per frame cost ~10 ms in the dock, 9d).
- **One commit for the whole block, at the end (Task 10). No push without the author's yes.**
- Real runs: sandbox `VENEER_HOME` in the scratchpad, theme copies without `windows` sections, `--keep-taskbar`;
  ask the author before runs that change the screen; Wallpaper Engine closed by the author before screen copies.

## Review Focus

1. **Resolution, scaling or work area changes** (a second monitor unplugged, DPI 125%, the bar thickness changes) →
   every card stays fully on screen, its saved position untouched (Task 3 tests `Clamp_keeps_card_inside_smaller_work_area`,
   `Anchor_keeps_distance_to_nearest_corner`; Task 7 self-test `desktop-workarea:<w>x<h>`).
2. **Open-Meteo slow, down, rate-limited or returning junk / a city with no match** → widget keeps the last data with
   its time or shows a calm message; nothing blocks the UI; no retry storm (Task 5 tests `Junk_or_truncated_json_parses_to_null`,
   `No_results_is_an_empty_list`; Task 6 test of `WeatherSchedule.Next` with failures backing off to 30 min).
3. **Win+D, then clicking a bar, the dock or a Veneer menu** → cards stay visible (Veneer's own windows never lower
   them) (Task 1 unit test of `DesktopOrder.Decide`; Task 1 author check).
4. **Two Focus views running, Veneer restarted mid-round, or one view removed** → both show the same time; the round
   resumes from its stored end; removing one view keeps the timer data (Task 4 tests
   `Removing_one_focus_view_keeps_data_while_another_uses_it`; Task 6 self-test `focus-both`).
5. **Theme switch or broken desktop entries in overrides** (unknown module, missing id, size `large` on date-time,
   position out of range) → readable warning, that entry skipped, the rest kept (Task 2 tests).

---

### Task 1: Desktop z-order (check first)

**Files:**
- Create: `src/Veneer.Interop/DesktopOrder.cs`
- Create: `src/Veneer.Core/Desktop/DesktopLevel.cs`
- Modify: `src/Veneer.App/SelfTest.cs` (Debug step), `src/Veneer.Interop/NativeMethods.txt` (if `GetShellWindow` is missing)
- Test: `tests/Veneer.Core.Tests/Desktop/DesktopLevelTests.cs`

**Interfaces:**
- Produces (Core): `public enum DesktopLevel { Rest, Raised }`; `public static class DesktopLevelRule { public static DesktopLevel? Decide(string foregroundClass, bool foregroundIsOwn, DesktopLevel current); }` → `Raised` for `Progman`/`WorkerW`, `null` (no change) when `foregroundIsOwn` or the class is empty, else `Rest`.
- Produces (Interop): `public static class DesktopOrder { public static void Settle(nint hwnd, DesktopLevel level); public static bool WndProc(nint hwnd, int msg, nint lParam, DesktopLevel level); }` (`WndProc` rewrites `WINDOWPOS.hwndInsertAfter` when `SWP_NOZORDER` is clear; `Settle` uses `SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE`).

- [ ] **Step 1: Failing tests** `Desktop_in_front_raises` (`Progman`, `WorkerW`), `Own_window_in_front_changes_nothing`, `Other_app_in_front_rests`, `Empty_class_changes_nothing`.
- [ ] **Step 2:** `dotnet test --filter DesktopLevelTests` → FAIL. **Step 3:** Implement both files. **Step 4:** → PASS.
- [ ] **Step 5:** Debug self-test step `desktop-probe:<seconds>`: opens one card-sized window pair (a `CatalogPlate`-style glass window owning a WPF content window that says "probe"), applies `DesktopOrder` to the **owner**, logs on every foreground change: level, whether the owned window is still directly above the owner, `WindowFromPoint` at its center.
- [ ] **Step 6: Real check** (ask the author first; they press Win+D): run `desktop-probe:40` in the sandbox. Expected log: resting under apps; on Win+D `Raised` and on top at center on every press; back to rest when an app comes to the front; owned window stays above its owner throughout. If the owned window falls behind: stop and tell the author (fallback: one window per card with DWM rounding ≤ 8 px).

### Task 2: Theme format: the `desktop` surface

**Files:**
- Modify: `src/Veneer.Core/Themes/ThemeModel.cs`, `src/Veneer.Core/Themes/ThemeBinder.cs`, `src/Veneer.Core/Themes/ThemeLoader.cs`, `src/Veneer.Core/Themes/BuiltInTheme.cs`, `docs/theme-format.md`
- Test: `tests/Veneer.Core.Tests/Themes/DesktopFormatTests.cs`

**Interfaces:**
- Produces:
  - `public enum CardAnchor { TopLeft, TopRight, BottomLeft, BottomRight }` (JSON `top-left` …)
  - `public sealed record CardSize(double Width, double Height)`; `public sealed record CardSizes(CardSize Small, CardSize Medium, CardSize Large) { public CardSize Of(WidgetSize s); public static readonly CardSizes Default; }` (values from Global Constraints)
  - `public sealed record DesktopCard(ModuleSpec Spec, CardAnchor Anchor, double X, double Y)`
  - `public sealed record DesktopSurface(string Id, SurfaceStyle Style, BarWidgets Widgets, CardSizes Sizes, double Gap, IReadOnlyList<DesktopCard> Cards, double CornerRadius)`
  - `Theme` gains `DesktopSurface? Desktop = null` (last parameter)
  - `public static readonly IReadOnlySet<string> WidgetModules.Desktop = { "date-time", "weather", "focus" }`; `"weather"` joins `New`, `Stateful`, `Sizable` and `ThemeBinder.KnownModules`
- JSON: `{ "type": "desktop", "id": "desktop", "style": {…surface style…}, "cornerRadius": 0–100, "widgets": {…as bars…}, "sizes": { "small": { "width", "height" }, … } (16–1000), "gap": 0–200, "cards": [ { "module", "size", "id", "anchor", "x", "y" } ] }`; `x`, `y` 0–10000; `edge`, `monitor` not used (a `monitor` other than `primary` → warning).

- [ ] **Step 1: Failing tests**
  - `Desktop_surface_binds_style_sizes_gap_cards`
  - `Theme_without_desktop_surface_keeps_user_cards` (theme has no `desktop`; overrides add `{ "id":"desktop","cards":[…] }` → `Theme.Desktop.Cards.Count == 1`, no orphan)
  - `Card_with_unknown_or_bar_only_module_is_skipped_with_warning` (`note`, `apps`)
  - `Stateful_card_without_id_is_skipped_with_warning`
  - `Large_date_time_card_is_a_warning_and_becomes_medium`
  - `Card_position_out_of_range_is_skipped_with_warning`
  - `Second_desktop_surface_is_an_error_and_ignored`
  - `Missing_style_falls_back_to_dock_glass_then_bar` (theme with a dock → card `Style` = dock style, `CornerRadius` = dock's radius; no dock → first horizontal bar's style and `cornerRadius`; card text styles from that bar's `widgets`)
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement: binder branch for `type == "desktop"` before the edge check; loader inserts the empty desktop surface into the theme layer before merging; `BuiltInTheme` gets a desktop surface with fallback values. **Step 4:** Run → PASS; full `dotnet test` green.
- [ ] **Step 5:** `docs/theme-format.md`: new `desktop` section (fields, ranges, fallbacks, that cards are the user's).

### Task 3: Card geometry

**Files:**
- Create: `src/Veneer.Core/Desktop/CardGeometry.cs`
- Test: `tests/Veneer.Core.Tests/Desktop/CardGeometryTests.cs`

**Interfaces:**
- Consumes: `CardAnchor`, `CardSize` (Task 2). Uses `Veneer.Core.Layout` rect type already used by `SurfaceLayout` (DIP doubles).
- Produces: `public static class CardGeometry {`
  - `Rect Place(CardAnchor anchor, double x, double y, CardSize size, Rect workArea)` (clamped inside)
  - `(CardAnchor Anchor, double X, double Y) Store(Rect card, Rect workArea)` (nearest corner to the card's center)
  - `Rect FirstFree(CardSize size, IReadOnlyList<Rect> taken, Rect workArea, double gap)` (scan from top right, rows top to bottom, step = gap)
  - `SnapResult Snap(Rect moving, IReadOnlyList<Rect> others, Rect workArea, double distance)` with `public sealed record SnapResult(Rect Rect, double? GuideX, double? GuideY)` (edges and center lines of others and of the work area)
  - `Rect SnapToGrid(Rect moving, Rect workArea, double step)` (top-left corner to the nearest step from the work area's top left)
  - `double GridStep(CardSizes sizes, double gap)` = `(sizes.Small.Width + gap) / 2` `}`

- [ ] **Step 1: Failing tests** `Store_then_place_round_trips`, `Anchor_keeps_distance_to_nearest_corner` (work area grows: a bottom-right card stays 20 DIP from the bottom-right), `Clamp_keeps_card_inside_smaller_work_area`, `FirstFree_skips_taken_and_starts_top_right`, `Snap_aligns_left_edges_within_distance`, `Snap_aligns_centers`, `Snap_beyond_distance_leaves_rect`, `Grid_snaps_to_nearest_step`, `Grid_step_with_bundled_values_is_83`.
- [ ] **Step 2:** → FAIL. **Step 3:** Implement. **Step 4:** → PASS.

### Task 4: Desktop edits and the shared Focus id

**Files:**
- Create: `src/Veneer.Core/Widgets/DesktopLayout.cs`
- Modify: `src/Veneer.Core/Widgets/BarLayout.cs` (`Insert` takes the shared Focus id), `src/Veneer.Core/Widgets/WidgetModules.cs`
- Test: `tests/Veneer.Core.Tests/Widgets/DesktopLayoutTests.cs`, `tests/Veneer.Core.Tests/Widgets/BarLayoutTests.cs`

**Interfaces:**
- Consumes: `CardAnchor` (Task 2), `OverridesFile` (existing), `WidgetId.New()`.
- Produces:
  - `public static class DesktopLayout { JsonArray Current(JsonObject? userDesktopSurface); JsonArray Add(JsonArray cards, string module, WidgetSize size, CardAnchor anchor, double x, double y, string? focusId); JsonArray Move(JsonArray cards, string id, CardAnchor anchor, double x, double y); JsonArray Resize(JsonArray cards, string id, WidgetSize size); JsonArray Remove(JsonArray cards, string id); bool Save(string overridesPath, JsonArray cards, out string? error); }` — every card carries an `id` (also date-time, so cards can be addressed); `Add` for `focus` uses `focusId` when given.
  - `public static string? WidgetModules.SharedFocusId(IEnumerable<JsonArray> barLists, JsonArray desktopCards)` → first Focus `id` in bar lists (in order), then the desktop.
  - `public static bool WidgetModules.InUse(string id, IEnumerable<JsonArray> barLists, JsonArray desktopCards)`
  - `BarLayout.Insert(BarLists lists, BarGroup group, int index, string module, WidgetSize? size, string? focusId = null)`
- [ ] **Step 1: Failing tests** `Add_places_card_with_id_and_position`, `Move_resize_remove_address_by_id`, `Second_focus_takes_the_existing_id` (bar has focus `abc123` → desktop `Add` with `SharedFocusId` gets `abc123`; and the reverse for `BarLayout.Insert`), `Removing_one_focus_view_keeps_data_while_another_uses_it` (`InUse` true), `Different_existing_focus_ids_are_left_alone`, `Save_writes_only_the_desktop_cards` (other overrides unchanged).
- [ ] **Step 2:** → FAIL. **Step 3:** Implement. **Step 4:** → PASS; existing `BarLayoutTests` still green.

### Task 5: Weather data (Open-Meteo)

**Files:**
- Create: `src/Veneer.Core/Weather/OpenMeteo.cs`, `src/Veneer.Core/Weather/WeatherCodes.cs`, `src/Veneer.Core/Weather/WeatherData.cs`
- Test: `tests/Veneer.Core.Tests/Weather/OpenMeteoTests.cs` (+ two canned JSON strings in the test file, trimmed from real answers fetched once by hand in the sandbox)

**Interfaces:**
- Produces:
  - `public sealed record Place(string Name, string? Region, string? Country, double Latitude, double Longitude)`
  - `public sealed record HourForecast(DateTimeOffset Time, double Temperature, int Code)`; `public sealed record DayForecast(DateOnly Day, int Code, double Max, double Min)`; `public sealed record Forecast(double Temperature, int Code, bool IsDay, double TodayMax, double TodayMin, IReadOnlyList<HourForecast> Hours, IReadOnlyList<DayForecast> Days)`
  - `public static class OpenMeteo { Uri GeocodeUri(string city, string language); IReadOnlyList<Place> ParsePlaces(string json); Uri ForecastUri(double latitude, double longitude, bool fahrenheit); Forecast? ParseForecast(string json, DateTimeOffset now); }` — forecast query: `current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5` (+ `&temperature_unit=fahrenheit`); geocoding: `geocoding-api.open-meteo.com/v1/search?name=<escaped>&count=5&language=<two letters>&format=json`; `Hours` = the next 6 hours from `now`, `Days` = the 4 days after today.
  - `public enum WeatherKind { Clear, PartlyCloudy, Cloudy, Fog, Drizzle, Rain, Snow, Showers, Thunder, Unknown }`; `public static WeatherKind WeatherCodes.Kind(int wmo)` (0 → Clear; 1, 2 → PartlyCloudy; 3 → Cloudy; 45, 48 → Fog; 51–57 → Drizzle; 61–67 → Rain; 71–77, 85, 86 → Snow; 80–82 → Showers; 95–99 → Thunder; else Unknown)
  - `public sealed record WeatherData(Place Place, Forecast? Last, DateTimeOffset? FetchedAt) { JsonObject Save(); static WeatherData? Load(JsonObject? saved); bool IsStale(DateTimeOffset now); }` (stale after 30 min)
- [ ] **Step 1: Failing tests** `Forecast_uri_has_all_fields_and_unit`, `City_is_escaped_in_geocode_uri` (`"São Paulo & co"`), `Parses_canned_forecast` (temperature, code, 6 hours, 4 days), `Parses_canned_places`, `No_results_is_an_empty_list`, `Junk_or_truncated_json_parses_to_null`, `Codes_map_to_kinds`, `Save_load_round_trips`, `Stale_after_30_minutes`.
- [ ] **Step 2:** → FAIL. **Step 3:** Implement with `System.Text.Json` (`JsonNode`), invariant culture. **Step 4:** → PASS.
- [ ] **Step 5:** Read Open-Meteo's terms (open-meteo.com, "Terms" and "License"), confirm free non-commercial use without a key and the required credit; write the exact credit text and the date read into `docs/decisions.md` (new entry "2026-12-22: Desktop widgets (12)").

### Task 6: Widget views: card forms, shared Focus, weather

**Files:**
- Create: `src/Veneer.App/Widgets/WeatherWidget.cs`, `src/Veneer.App/Widgets/WeatherService.cs`, `src/Veneer.App/Widgets/CityPanel.cs`, `src/Veneer.App/Widgets/FocusSessions.cs`, `src/Veneer.App/VeneerHttp.cs`, `src/Veneer.Core/Weather/WeatherSchedule.cs`
- Modify: `src/Veneer.App/Widgets/WidgetHost.cs` (card form), `src/Veneer.App/Widgets/DateTimeWidget.cs`, `src/Veneer.App/Widgets/FocusWidget.cs`, `src/Veneer.App/UpdateChecker.cs` (uses `VeneerHttp`), `src/Veneer.App/Modules.cs` (factory `weather`), `src/Veneer.Core/Profiles/ProfileStore.cs` (`WeatherEnabled`, `DesktopGrid`), `src/Veneer.App/SettingsWindow.cs` (General: weather switch next to updates), `src/Veneer.App/Strings*.{cs,resx}`, `src/Veneer.App/SelfTest.cs`
- Test: `tests/Veneer.Core.Tests/Weather/WeatherScheduleTests.cs`, `tests/Veneer.Core.Tests/Profiles/ProfileStoreTests.cs`

**Interfaces:**
- Consumes: Tasks 2, 4, 5.
- Produces:
  - `ModuleContext` gains `DesktopSurface? Desktop = null` and `WidgetSize? Card = null`; `WidgetLook.LayoutOf` returns the new `WidgetLayout.Card` when `ctx.Card` is set (add `Card` to `WidgetLayout` in `Veneer.Core/Widgets/WidgetForm.cs`). Card text styles, `active`, `label`, `figureSize` read from `ctx.Desktop.Widgets`.
  - `WidgetHost`: `protected virtual FrameworkElement BuildCard(WidgetSize size)`; `Build()` picks it for `Card`. Contents per size: the spec's table.
  - `static class FocusSessions { public static FocusSession Get(WidgetState state, string id, FocusSettings settings); }`; `sealed class FocusSession { FocusTimer Timer; event Action Changed; void Change(Action<FocusTimer> edit); }` — one ticker and one notification per id; `FocusWidget` subscribes instead of owning a timer.
  - `static class VeneerHttp { public static HttpClient Create(TimeSpan? timeout = null, long buffer = 1 << 20); }` (moved from `UpdateChecker.CreateClient`, same headers).
  - `sealed class WeatherService` (one per App): `Task<IReadOnlyList<Place>> FindAsync(string city)`; `void Watch(string id)`/`Unwatch(string id)`; `event Action<string>? Updated`; refreshes per `WeatherSchedule`, resumes on `SystemEvents.PowerModeChanged` resume; does nothing while `ProfileStore.WeatherEnabled` is false.
  - `public static class WeatherSchedule { public static TimeSpan Next(DateTimeOffset? lastSuccess, int failures, DateTimeOffset now); }` → due now when never fetched or stale; after a failure 1, 5, then 30 min.
  - `ProfileStore.WeatherEnabled`, `ProfileStore.DesktopGrid` (bool, default false, same pattern as `CheckForUpdates`).
- [ ] **Step 1: Failing tests** `Next_is_now_when_never_fetched`, `Next_waits_until_30_minutes_after_success`, `Failures_back_off_1_5_30`, `Weather_and_grid_settings_default_off_and_round_trip`.
- [ ] **Step 2:** → FAIL. **Step 3:** Implement Core parts. **Step 4:** → PASS.
- [ ] **Step 5:** Implement the views: `DateTimeWidget.BuildCard` (small, medium), `FocusWidget` on `FocusSessions` + `BuildCard` (small, medium with progress bar and round dots, large with ring), `WeatherWidget` (compact/tile forms not offered: the module is desktop-only; card S/M/L, "updated at", off state with a button, menu "Change city…"), `CityPanel` (activatable small window in the Identity look: text box, results list, the plain line "Uses Open-Meteo. Sends the city's position, nothing else." and the credit from Task 5; Enter/Escape). Icons: `WeatherGlyphs.Of(WeatherKind, bool isDay)` with Segoe Fluent Icons code points (implementer checks each renders on build 26300); theme `iconOverrides` keys `weather:<kind>` may give images.
- [ ] **Step 6:** Debug self-test steps `weather-canned:<path to json>` (feeds `ParseForecast` output to every weather widget, no network) and `focus-both` (adds a bar Focus and a desktop Focus with the shared id, plays one, logs both times after 2 s).

### Task 7: Desktop card windows

**Files:**
- Create: `src/Veneer.App/Desktop/DesktopCardWindow.cs`, `src/Veneer.App/Desktop/DesktopCards.cs`
- Modify: `src/Veneer.App/Widgets/CatalogPlate.cs` (constructor flag `topmost`, default true), `src/Veneer.App/App.cs` (create/rebuild/dispose `DesktopCards`; forward foreground changes, `TaskbarCreated`, work-area/DPI changes, effects), `src/Veneer.App/SelfTest.cs`

**Interfaces:**
- Consumes: `DesktopOrder`, `DesktopLevelRule` (Task 1), `DesktopSurface` (Task 2), `CardGeometry` (Task 3), views (Task 6).
- Produces:
  - `sealed class DesktopCards { DesktopCards(App app); void Apply(Theme theme, WidgetState state); void OnForeground(nint hwnd); void Resettle(); void OnWorkAreaChanged(); IReadOnlyList<DesktopCardWindow> Windows; event Action? Changed; }`
  - `sealed class DesktopCardWindow { string Id; DesktopCard Card; Rect Bounds (DIP); void Place(Rect bounds); void SetLevel(DesktopLevel level); void SetEditing(bool on); }` — backing `CatalogPlate(topmost: false)` with the card glass (`DesktopSurface.Style`, `CornerRadius`), owned transparent content window hosting the widget view with `ModuleContext { Desktop, Card }`; under reduced effects the card paints its style background instead of glass; `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`.
  - Right-click menu on a card: Small / Medium / Large (only the sizes the module offers), Remove, the widget's own items, "Edit widgets…".
- [ ] **Step 1:** Implement. Rebuild only cards whose entry changed (by id); a theme switch rebuilds all.
- [ ] **Step 2:** Debug self-test steps `desktop-add:<module>:<size>:<anchor>:<x>:<y>`, `desktop-shot` (renders each card with `RenderTargetBitmap` into `artifacts/screenshots/`), `desktop-workarea:<w>x<h>` (feeds a fake work area to `OnWorkAreaChanged`, logs bounds).
- [ ] **Step 3:** Sandbox run: add the three widgets in all sizes, `desktop-shot`, `desktop-workarea:1280x720` → all bounds inside; `--frame-log` idle 60 s → no frames while nothing changes; CPU ~0%.

### Task 8: Edit mode

**Files:**
- Create: `src/Veneer.App/Desktop/DesktopEditLayer.cs`
- Modify: `src/Veneer.App/Desktop/DesktopCards.cs`, `src/Veneer.App/Modules.cs` (Veneer menu item "Edit desktop widgets…"), `src/Veneer.App/TrayService.cs` or the tray menu builder (same item), `src/Veneer.App/Strings*.{cs,resx}`, `src/Veneer.App/SelfTest.cs`

**Interfaces:**
- Consumes: Tasks 3, 4, 7; `BarDrop.Format`-style data format.
- Produces:
  - `sealed class DesktopEditLayer : Window` — full primary-monitor, per-pixel transparent, below the raised cards and above apps; dim wash (alpha measured so the cards keep the contrast of Global Constraints); draws a guide line (theme `widgets.active`, else accent) from `SnapResult`, grid dots when `DesktopGrid`; accepts drops of `DesktopDrop.Format` payloads (`public sealed record DesktopDrop(string Module, WidgetSize Size)`, `public const string Format = "Veneer.DesktopWidget"`); a plain click on empty layer ends editing.
  - `DesktopCards.BeginEdit()` / `EndEdit()` / `bool Editing` / `event Action<bool>? EditingChanged`: cards → `Raised` + × + draggable (drag moves the window pair live, snaps per `CardGeometry`, Alt = no snap; writes `DesktopLayout.Move` once on release); keyboard: Tab between cards, arrows (grid step or 8 DIP), Delete removes; Escape ends.
  - Remove: `DesktopLayout.Remove`, then `WidgetState.Remove(id)` only when `WidgetModules.InUse` is false.
- [ ] **Step 1:** Implement layer and edit behavior.
- [ ] **Step 2:** Debug self-test steps `desktop-edit:on|off`, `desktop-drag:<id>:<dx>:<dy>[:alt]` (synthesizes the move through the same code path as the mouse, logs the stored anchor/x/y and any guide), `desktop-remove:<id>`.
- [ ] **Step 3:** Sandbox run: two cards, drag the second near the first's left edge → guide logged and x aligned; with `alt` no snap; grid on → positions multiples of the step; remove a focus card while a bar focus uses its id → `widgets.json` keeps the entry.

### Task 9: Catalog: Desktop tab, standalone panel, glass stretch

**Files:**
- Modify: `src/Veneer.App/Widgets/WidgetCatalog.cs`, `src/Veneer.App/App.cs` (`OpenWidgetCatalog(string? barId, CatalogTab tab)`), `src/Veneer.App/Strings*.{cs,resx}`, `src/Veneer.App/SelfTest.cs`

**Interfaces:**
- Consumes: Tasks 4, 6, 8.
- Produces: `public enum CatalogTab { Bar, Desktop }`; `WidgetCatalog.Open(App app, BarWindow? bar, CatalogTab tab)` — `bar` null → panel alone at the bottom of the primary work area, Desktop tab only; header: tabs, "Grid" switch (Desktop tab; writes `ProfileStore.DesktopGrid`), Reset (Bar tab), Done. Opening the catalog with the Desktop tab calls `DesktopCards.BeginEdit()`; closing calls `EndEdit()`.
- Desktop editing follows `App.CanEditWidgets` (no catalog under the built-in fallback theme; saved cards still
  show). The bar's "Edit widgets…" opens the Bar tab, a card's opens the Desktop tab; both tabs are always there
  when a bar is.
- Desktop tab cards: the three widgets with their size choice (date-time: small, medium); drag gives a `DesktopDrop`; Enter adds via `CardGeometry.FirstFree`; adding the first weather card when `WeatherEnabled` is false opens `CityPanel`, which turns it on only when the user confirms.
- Stretch (replaces `ApplySlide`): panel touches the bar (no gap); the side against the bar has square corners; per frame the glass height = full × eased progress, anchored at the bar edge, and the panel content is clipped to the same rect; content opacity = 0 until progress 0.5, then linear to 1; closing reverses. Same `SlideAnimation` (300 ms, `FrameTicker`); `SlideAnimation.Instant` → no animation.
- [ ] **Step 1:** Implement tabs and standalone placement. **Step 2:** Implement the stretch.
- [ ] **Step 3:** Debug self-test steps `catalog:desktop`, `catalog-add-desktop:<module>:<size>`, `catalog-frames` (opens/closes once with `--frame-log`, logs the slowest frame).
- [ ] **Step 4:** Sandbox run on Aqua (top bar), Strip (floating bottom bar) and a theme copy with only a dock: catalog opens, stretch slowest frame below one refresh at 164 Hz (6.1 ms) or as fast as the bar slide measured in 9d; reduced effects → instant.

### Task 10: Themes, docs, review, commit

**Files:**
- Modify: `themes/aqua/theme.json`, `themes/strip/theme.json`, `docs/decisions.md`, `docs/roadmap.md`, `README.md`, local `%APPDATA%\Veneer\themes\golden-gate\theme.json` (backup `theme.json.bak-12` first; never in the repo)

- [ ] **Step 1:** Bundled `desktop` surfaces: card glass copied from Aqua's dock glass and from Strip's bar glass (values already measured; cite the earlier decisions), sizes and gap from Global Constraints. Golden Gate: same from its dock.
- [ ] **Step 2:** Measure text contrast of every card text over white and black wallpapers (pixel diagnosis recipe from the screenshot procedure); adjust theme values (not code) until ≥ 4.5:1 / 3:1; table in `docs/decisions.md`.
- [ ] **Step 3:** `docs/decisions.md` entry "2026-12-22: Desktop widgets (12)": plan decisions above, Open-Meteo credit and terms date, contrast table, frame numbers. `docs/roadmap.md`: tick "Desktop widgets" (note: date-time, weather, Focus; others later). README: status row, "Is it safe?" (the only connections: update check and weather, both off until turned on), Open-Meteo credit.
- [ ] **Step 4:** `dotnet build` and `dotnet test` green.
- [ ] **Step 5:** Code review of the whole diff (fresh reviewer), fix the real problems, re-run tests.
- [ ] **Step 6:** Author hand list, asked in one message: Win+D with cards (3 presses), drag feel and guides, grid toggle, city panel, weather after a sleep, Focus in bar and on desktop together, Explorer restart with cards, DPI 125%.
- [ ] **Step 7:** Update memory (status, carried-over items). One commit "Add desktop widgets (block 12)". Ask the author before pushing.

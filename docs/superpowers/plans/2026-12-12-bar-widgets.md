# Bar widgets Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Users build their bars from a widget catalog (drag and drop), with six local widgets (date-time, focus,
note, quick toggles, photo, battery tile), the layout saved in the profile's overrides.

**Architecture:** Widgets are bar modules (`Modules.Factories`). The catalog edits the bar's `start`/`center`/`end`
lists in `overrides.json` through pure list operations in `Veneer.Core/Widgets`; the theme reload rebuilds only the
bars' content when nothing but module lists changed. Widget state (notes, photo folder, Focus) lives in
`profiles\<name>\widgets.json`, keyed by widget id.

**Tech Stack:** C# / WPF on .NET 10, CsWin32, WinRT `Windows.Devices.Radios` (already reachable: target
`net10.0-windows10.0.22621.0`), xUnit. No new package.

**Spec:** `docs/superpowers/specs/2026-12-12-bar-widgets-design.md`

## Global Constraints

- `CLAUDE.md` rules: P/Invoke and WinRT system calls only in `Veneer.Interop`; testable logic in `Veneer.Core` + xUnit
  (`tests/Veneer.Core.Tests`); the UI thread never waits on the disk, the registry or another process; no polling;
  idle CPU ~0%; reduced effects → no animation.
- No network call anywhere in this block.
- Themes stay data only. Look values (tile color, radius, widths per size, active color) come from the theme's
  `widgets` object; fallbacks documented in `docs/theme-format.md`.
- Entries **without `size` keep today's look exactly**. Tile form and `widgets.style` apply only to sized entries.
- Widgets only in horizontal bars (`Edge.Top`, `Edge.Bottom`).
- Radios: no snapshot, no restore (author, 2026-12-12).
- Strings in `Strings.resx` + `Strings.it.resx` with a `Strings.cs` accessor (hand-written, existing pattern); Italian
  in plain words; Identity voice (calm, short).
- Overrides are never deleted by Veneer except by an explicit user reset.
- **One commit for the whole block, at the end (Task 10). No push without the author's yes.**
- Real runs: sandbox `VENEER_HOME` in the scratchpad, theme copies without `windows` sections, `--keep-taskbar`.
  The author may be connected **through Remote Control over the network**: never turn off the network adapter that
  carries the connection (check `Get-NetAdapter` first; test Wi-Fi off only if the PC is on Ethernet, or ask).

## Review Focus

1. **A theme update drops a token a copied entry uses** → only that entry's style/option is dropped with a warning;
   every other customization still applies (Task 3 test `Unknown_token_in_user_module_entry_drops_only_that_value`).
2. **Note text lost**: removing a note with text, or "Reset" over one, without the user agreeing; or a crash while
   saving → confirmation first; atomic write (Task 5 test `Save_is_atomic_and_keeps_other_widgets`, Task 9 check).
3. **Photo folder with thousands of files, huge images, a broken file, or a folder that vanished** → listing capped
   at 500, decode at tile size off the UI thread, broken files skipped, missing folder shows an empty tile with "Choose
   folder…" (Task 5 test `Picker_caps_and_filters`, Task 7 sandbox run with a scratch folder of 600 files + 1 broken).
4. **Focus running across a restart, a sleep, or a clock change** → the round ends at its stored end time; a round that
   ended while Veneer was closed shows as finished, no notification storm (Task 5 tests
   `Running_round_resumes_from_end_time`, `Round_finished_while_closed_notifies_once`).
5. **Dragging onto a full bar, or the catalog open while the theme switches** → drop refused with a message; the
   catalog closes when its bar disappears (Task 9 self-test steps `widget-add` on a full bar, `theme:` while open).

---

### Task 1: Radios (check first)

**Files:**
- Create: `src/Veneer.Interop/Radios.cs`
- Modify: `src/Veneer.App/SelfTest.cs` (Debug step)

**Interfaces:**
- Produces: `public enum RadioKind { WiFi, Bluetooth }`; `public interface IRadios { Task<bool?> GetAsync(RadioKind kind); Task<bool> SetAsync(RadioKind kind, bool on); event Action? Changed; }`; `public sealed class Radios : IRadios` (null from `GetAsync` = no such radio or access denied).

- [ ] **Step 1:** Implement `Radios` with `Windows.Devices.Radios.Radio.RequestAccessAsync()` once, `Radio.GetRadiosAsync()`, `Radio.SetStateAsync(RadioState.On|Off)`, `Radio.StateChanged` → `Changed`. All calls awaited off the UI thread by the caller; exceptions → log + null/false.
- [ ] **Step 2:** Debug self-test steps `radio:<wifi|bluetooth>` (logs state) and `radio:<wifi|bluetooth>:<on|off>`.
- [ ] **Step 3: Real check.** `Get-NetAdapter | ? Status -eq Up` first. Run `radio:bluetooth:off`, `radio:bluetooth`, `radio:bluetooth:on`. Wi-Fi only if the PC is not on Wi-Fi for its connection (else skip and note it). Expected log: access `Allowed`, states follow. If access is denied: stop, tell the author, and switch Task 7's toggles to open settings pages only.
- [ ] **Step 4:** Record the result in `docs/decisions.md` (new entry "2026-12-12: Bar widgets (11)").

### Task 2: Theme format: `widgets`, `size`, `id`, new modules

**Files:**
- Modify: `src/Veneer.Core/Themes/ThemeModel.cs`, `src/Veneer.Core/Themes/ThemeBinder.cs`
- Test: `tests/Veneer.Core.Tests/Themes/WidgetFormatTests.cs`

**Interfaces:**
- Produces:
  - `public enum WidgetSize { Small, Medium, Large }`
  - `public sealed record WidgetSizes(double Small, double Medium, double Large)` with `double Of(WidgetSize s)`
  - `public sealed record BarWidgets(ModuleStyle? Style, WidgetSizes Sizes, ThemeColor? Active)`; `BarSurface` gains `BarWidgets Widgets` (last parameter, default fallback instance `BarWidgets.Default`)
  - `ModuleSpec` gains `WidgetSize? Size = null, string? WidgetId = null`
  - `public static class WidgetModules { IReadOnlySet<string> New = {"date-time","focus","note","quick-toggles","photo"}; IReadOnlySet<string> Stateful = {"focus","note","photo"}; IReadOnlySet<string> Sizable (New + "battery","clock"); IReadOnlySet<string> OnePerBar = {"logo-menu","active-app","apps","tray"}; bool IsValidId(string id) }` in `Veneer.Core/Widgets/WidgetModules.cs`
- Values: `sizes` range 16–1000; fallback sizes `Small 48, Medium 160, Large 240` (document as fallback, not a look match); id pattern `^[a-z0-9]{6,16}$`.

- [ ] **Step 1: Write failing tests**
  - `Bar_widgets_object_binds_style_sizes_active`
  - `Missing_widgets_object_uses_fallback`
  - `Size_on_a_module_that_has_no_sizes_is_a_warning_and_ignored` (e.g. `apps`)
  - `Stateful_widget_without_id_is_skipped_with_warning`
  - `Sized_entry_on_a_vertical_bar_is_skipped_with_warning`
  - `New_modules_are_known` (`date-time`, `focus`, `note`, `quick-toggles`, `photo` load without warnings)
  - `Focus_options_validated` (`focusMinutes` 1–180, `breakMinutes` 1–60, `rounds` 1–12), `Photo_interval_validated` (`intervalMinutes` 1–1440), `Date_time_formats_validated` (`dateFormat`, `timeFormat` as `clock.format`)
- [ ] **Step 2:** Run `dotnet test --filter WidgetFormatTests` → FAIL.
- [ ] **Step 3:** Implement in `ThemeBinder.Modules` / `ModuleOptions` / `Bar`.
- [ ] **Step 4:** Run → PASS; full `dotnet test` green.

### Task 3: Lenient tokens in the user's module entries

**Files:**
- Modify: `src/Veneer.Core/Themes/ThemeLayers.cs` (`ResolveTokens`), `src/Veneer.Core/Themes/ThemeLoader.cs`, `src/Veneer.Core/Themes/Diagnostics.cs` (`ThemeLoadResult`)
- Test: `tests/Veneer.Core.Tests/Themes/UserModuleTokenTests.cs`

**Interfaces:**
- Produces: `ThemeLayers.ResolveTokens(JsonObject root, List<Diagnostic> diagnostics, Func<string, bool>? lenient = null)`: an unknown token at a path where `lenient(path)` is true becomes a **warning** and the property holding it is removed. `ThemeLoader` passes a predicate true inside `surfaces[...].start|center|end` lists whose origin is `ThemeLayer.User`.
- Produces: `ThemeLoadResult` gains `JsonObject? Unresolved`: the root after theme + variant merge, **before** overrides and tokens (a deep clone). Task 4 copies bar lists from it.

- [ ] **Step 1: Failing tests**
  - `Unknown_token_in_user_module_entry_drops_only_that_value` (overrides: bar `start` with `{ "module":"clock", "style": { "background":"$gone" } }` plus a dock `iconSize` override → theme loads, clock without background, dock override applied, one warning)
  - `Unknown_token_elsewhere_in_overrides_still_falls_back_as_today`
  - `Unresolved_keeps_tokens_and_variant` (Strip-like theme with `dark` variant: `Unresolved` surface entry still has `"$logo"`)
- [ ] **Step 2:** Run → FAIL. **Step 3:** Implement. **Step 4:** Run → PASS.

### Task 4: Layout edits

**Files:**
- Create: `src/Veneer.Core/Widgets/BarLayout.cs`
- Modify: `src/Veneer.Core/OverridesFile.cs` (one write for several keys)
- Test: `tests/Veneer.Core.Tests/Widgets/BarLayoutTests.cs`, `tests/Veneer.Core.Tests/OverridesFileTests.cs`

**Interfaces:**
- Consumes: `ThemeLoadResult.Unresolved` (Task 3), `WidgetModules` (Task 2).
- Produces:
  - `OverridesFile.TrySetSurfaceValues(string path, string surfaceId, IReadOnlyDictionary<string, JsonNode?> values, out string? error)` (null value removes the key; one atomic write)
  - `public enum BarGroup { Start, Center, End }`
  - `public sealed record BarLists(JsonArray Start, JsonArray Center, JsonArray End)` with `JsonArray this[BarGroup g]`, `BarLists Clone()`
  - `public static class BarLayout`:
    - `BarLists Current(JsonObject? unresolvedSurface, JsonObject? userSurface)`: the user's lists if any key is set (missing groups from the theme), else the theme's (deep clones, tokens kept)
    - `BarLists Insert(BarLists l, BarGroup g, int index, string module, WidgetSize? size)` (adds `"id"` from `WidgetId.New()` for stateful modules; index clamped)
    - `BarLists Move(BarLists l, BarGroup from, int fromIndex, BarGroup to, int toIndex)`
    - `BarLists Remove(BarLists l, BarGroup g, int index, out string? removedId)`
    - `BarLists Resize(BarLists l, BarGroup g, int index, WidgetSize size)` (ignored for modules not in `Sizable`)
    - `bool Has(BarLists l, string module)` (for `OnePerBar`)
    - `bool Save(string overridesPath, string surfaceId, BarLists l, out string? error)` / `bool Reset(string overridesPath, string surfaceId, out string? error)` (removes `start`, `center`, `end`)
  - `public static class WidgetId { string New(); }` (8 chars `[a-z0-9]`, `RandomNumberGenerator`)

- [ ] **Step 1: Failing tests:** `First_edit_copies_theme_lists_with_tokens`, `Insert_gives_stateful_widgets_an_id`, `Insert_clamps_index`, `Move_between_groups`, `Remove_returns_widget_id`, `Resize_ignored_for_apps`, `Save_writes_three_keys_in_one_write_and_keeps_other_overrides`, `Reset_removes_only_the_lists`, `Current_mixes_user_and_theme_groups`, `Ids_are_unique_over_10000`.
- [ ] **Step 2–4:** FAIL → implement → PASS.

### Task 5: Widget state, Focus timer, photo picker

**Files:**
- Create: `src/Veneer.Core/Widgets/WidgetState.cs`, `src/Veneer.Core/Widgets/FocusTimer.cs`, `src/Veneer.Core/Widgets/PhotoPicker.cs`
- Modify: `src/Veneer.Core/Profiles/ProfileStore.cs` (`public string WidgetsPath(string name)` → `<folder>\widgets.json`)
- Test: `tests/Veneer.Core.Tests/Widgets/WidgetStateTests.cs`, `FocusTimerTests.cs`, `PhotoPickerTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class WidgetState(string path)`: `JsonObject? Get(string id)`, `void Set(string id, JsonObject value)`, `void Remove(string id)`, `Task FlushAsync()`. Reads once (lazy, caller off UI thread); writes debounced 500 ms on a background task with `AtomicFile.Write`; a broken file → logged, renamed `widgets.json.bad`, start empty (never thrown). Note text capped at 64 KiB (`WidgetState.MaxNoteChars = 65536`).
  - `public sealed record FocusSettings(int FocusMinutes = 25, int BreakMinutes = 5, int Rounds = 4)`
  - `public enum FocusPhase { Idle, Focus, Break, Paused, Done }`
  - `public sealed class FocusTimer(FocusSettings settings, Func<DateTimeOffset> now)`: `FocusPhase Phase`, `int Round` (1-based), `TimeSpan Left`, `void Play()`, `void Pause()`, `void Skip()`, `bool Tick()` (true once when a phase ends → caller notifies), `JsonObject Save()`, `static FocusTimer Load(JsonObject?, FocusSettings, Func<DateTimeOffset>)`. Running state stored as the phase **end time** (UTC), so restarts, sleep and clock changes resolve against `now()`.
  - `public static class PhotoPicker`: `IReadOnlyList<string> List(IEnumerable<string> files)` (extensions `.jpg .jpeg .png .bmp`, case-insensitive, at most 500, sorted), `int Next(int count, int previous, Random random)` (no immediate repeat when count > 1).

- [ ] **Step 1: Failing tests:** `Save_is_atomic_and_keeps_other_widgets`, `Broken_file_is_set_aside`, `Note_capped_at_64k`; `Play_counts_down_focus_then_break`, `Skip_moves_to_next_phase`, `Rounds_end_in_done`, `Running_round_resumes_from_end_time`, `Round_finished_while_closed_notifies_once`, `Pause_keeps_left`; `Picker_caps_and_filters`, `Next_never_repeats`.
- [ ] **Step 2–4:** FAIL → implement → PASS.

### Task 6: Widget base, compact/tile form, date-time, battery tile, focus

**Files:**
- Create: `src/Veneer.Core/Widgets/WidgetForm.cs`, `src/Veneer.App/Widgets/WidgetHost.cs`, `src/Veneer.App/Widgets/DateTimeWidget.cs`, `src/Veneer.App/Widgets/FocusWidget.cs`
- Modify: `src/Veneer.App/Modules.cs` (factories; `BatteryModule` tile form; `ModuleContext` gains `WidgetState? State`), `src/Veneer.App/BarWindow.cs`
- Test: `tests/Veneer.Core.Tests/Widgets/WidgetFormTests.cs`

**Interfaces:**
- Produces:
  - `public enum WidgetLayout { Compact, Tile }`; `WidgetForm.Choose(double barThickness, double barPadding, double lineHeight) → WidgetLayout` (Tile when `thickness - 2*padding >= 2*lineHeight + 4`)
  - `abstract class WidgetHost : ClickableModule` (App): ctor `(ModuleSpec spec, ModuleContext ctx)`; sets `Width = ctx.Bar.Widgets.Sizes.Of(size)` in tile form; applies `spec.Style` or else `ctx.Bar.Widgets.Style`; `protected abstract FrameworkElement BuildTile()`, `protected abstract FrameworkElement BuildCompact()`; no dependency on `BarWindow` (desktop widgets reuse it).
- Behavior: `date-time` tile = weekday in `widgets.active` color (or accent), date, large time; compact `ddd d MMM HH:mm`; click = `clock`'s action; timer aligned to the next minute. `focus` per spec table; `DispatcherTimer` 1 s only while `Phase` is Focus/Break; on `Tick() == true` → `TrayIcon.Notify` via an `App` hook (`Modules.Notify(string title, string text)`); border `widgets.active` while running. Battery: sized entry → tile (large percent, charging glyph); not created when no battery (as today).

- [ ] **Step 1:** Tests `Thin_bar_is_compact`, `Tall_bar_is_tile`, `Boundary_is_tile` → FAIL → implement `WidgetForm` → PASS.
- [ ] **Step 2:** Implement views; register factories.
- [ ] **Step 3: Sandbox check:** Strip copy with `end` gaining `{ "module":"date-time","size":"medium" }`, `{ "module":"focus","size":"medium","id":"focus01" }`; Aqua copy (28 px) with the same. Debug self-test `bar-shot` → tile in Strip, compact in Aqua; both themes' existing modules pixel-identical to a `bar-shot` taken before the change (compare the PNGs).

### Task 7: Note, photo, quick toggles

**Files:**
- Create: `src/Veneer.App/Widgets/NoteWidget.cs`, `src/Veneer.App/Widgets/PhotoWidget.cs`, `src/Veneer.App/Widgets/QuickTogglesWidget.cs`
- Modify: `src/Veneer.App/Modules.cs` (factories), `src/Veneer.App/App.cs` (one `Radios` instance, `WidgetState` per active profile, flushed on profile switch and exit)

**Interfaces:**
- Consumes: `IRadios` (Task 1), `WidgetState`, `PhotoPicker` (Task 5), `WidgetHost` (Task 6).
- Behavior: per spec table. Note panel = a `Popup` with a `TextBox` (AcceptsReturn, `MaxLength = WidgetState.MaxNoteChars`), themed with the `menu` pop-up style; text saved on every change through `WidgetState.Set` (debounced there). Photo: folder via `Microsoft.Win32.OpenFolderDialog`; listing and `BitmapImage` decode (`DecodePixelWidth` = tile width × DPI scale, `CacheOption.OnLoad`, `Freeze()`) on `Task.Run`; broken file → skip to next; missing folder → empty tile with the "Choose folder…" text; interval timer only while the bar is visible; click opens the file with the shell; not offered in compact form. Quick toggles: Wi-Fi/Bluetooth buttons hidden when `GetAsync` returns null; airplane → `ms-settings:network-airplanemode`; right click → `ms-settings:network-wifi` / `ms-settings:bluetooth`; state from `IRadios.Changed`.

- [ ] **Step 1:** Implement the three widgets.
- [ ] **Step 2: Sandbox check:** photo widget on a scratch folder with 600 small generated PNGs + one 0-byte `.jpg` → log shows 500 listed, no exception, UI responsive (`stall` line in the exit log under 100 ms). Note: type through self-test step `widget-note:<id>:<text>` (Debug) → `widgets.json` holds it after exit.

### Task 8: Bars update in place; "Edit widgets…" entry points

**Files:**
- Modify: `src/Veneer.Core/Themes/ThemeChanges.cs`, `src/Veneer.App/App.cs` (`OnThemeLoaded`), `src/Veneer.App/BarWindow.cs`, `src/Veneer.App/SettingsWindow.cs` (Customize button), `src/Veneer.App/Modules.cs` (bar context menu)
- Test: `tests/Veneer.Core.Tests/Themes/ThemeChangesTests.cs`

**Interfaces:**
- Produces: `ThemeChanges.OnlyBarModulesChanged(Theme before, Theme after) → bool` (same shape as `OnlyPinnedChanged`, ignoring `Start/Center/End`); `BarWindow.UpdateModules(BarSurface bar)` (rebuilds `root` content only; strip, window and app bar untouched); `App.OpenWidgetCatalog(string barId)`.
- Right-click on the bar background and on every module of a horizontal bar adds "Edit widgets…" at the end of its menu (modules without a menu get a menu with just that item).

- [ ] **Step 1:** Tests `Module_list_change_only`, `Thickness_change_is_not_only_modules` → FAIL → implement → PASS.
- [ ] **Step 2:** Wire `OnThemeLoaded`: when `OnlyBarModulesChanged`, call `UpdateModules` on each bar and return (no `Rebuild`).
- [ ] **Step 3: Sandbox check:** `settings-set` on a bar's `end` list → log has no "built in N ms" rebuild line, the work area does not change (`surfaces` step before/after).

### Task 9: The catalog

**Files:**
- Create: `src/Veneer.App/Widgets/WidgetCatalog.cs` (a `VeneerWindow`), `src/Veneer.App/Widgets/BarDrop.cs` (drop zones + insertion mark on `BarWindow`/`BarModulesWindow`), `src/Veneer.App/VeneerDialog.cs` (`static bool Confirm(Window? owner, string text)` in the Identity look)
- Modify: `src/Veneer.App/BarWindow.cs`, `src/Veneer.App/AutoHide.cs` (stay shown while `WidgetCatalog.IsOpen`), `src/Veneer.App/SelfTest.cs`, `src/Veneer.App/Strings*.{cs,resx}`

**Interfaces:**
- Consumes: `BarLayout`, `WidgetId`, `WidgetModules` (Tasks 2, 4), `WidgetState.Remove` (Task 5), `BarWindow.UpdateModules`, `App.OpenWidgetCatalog` (Task 8).
- Behavior (spec "The catalog"): lists every module in `ThemeBinder.KnownModules` (new widgets first), except
  `battery` on a PC without a battery and `photo` on a bar in compact form; placed above a bottom bar / below a top bar, same monitor; previews built with the target bar's `ModuleContext` (theme look), each with a Small/Medium/Large choice where `Sizable`; `DragDrop.DoDragDrop` with a private data format `Veneer.Widget` (`module`, `size`, or `group`+`index` for moves); drop zones per group, insertion mark; drop on a full bar refused (measured: bar length minus the sum of the group panels' `DesiredSize` + the new widget's width) with a message line in the catalog; drag of a bar item outside every bar = remove; bar items get Small/Medium/Large/Remove in their menu while the catalog is open; one-instance modules shown "already in the bar"; "Reset to the theme's bar"; removing a note with text or resetting over one → `VeneerDialog.Confirm` naming the note's first line, then `WidgetState.Remove(id)`; chips row: focusable, Left/Right move, Delete removes, Enter on a catalog item adds at the end of `End`; Escape and "Done" close; closes when its bar disappears (theme switch, profile switch). Open/close animation: 150 ms fade, instant under reduced effects.
- Debug self-test steps: `widget-catalog:<barId>`, `widget-add:<barId>:<group>:<index>:<module>[:<size>]`, `widget-move:<barId>:<group>:<i>:<group>:<j>`, `widget-remove:<barId>:<group>:<i>`, `widget-size:<barId>:<group>:<i>:<size>`, `widget-reset:<barId>`, `widget-catalog-shot`, `widget-catalog-close`. They go through the same code as the mouse path (not around it).

- [ ] **Step 1:** Implement `VeneerDialog`, catalog, drop zones, menus, strings (en + it).
- [ ] **Step 2: Sandbox checks** (Strip and Aqua copies): add each widget, move between groups, resize, remove, reset; `widget-add` on a bar already full → refused, log line; `theme:` step with the catalog open → catalog closed, no exception; `widget-catalog-shot` in light and dark (`settings-mode`); reduced effects on → no fade.
- [ ] **Step 3:** Full `dotnet build` + `dotnet test` green.

### Task 10: Themes, docs, review, commit

**Files:**
- Modify: `themes/aqua/theme.json`, `themes/strip/theme.json`, `docs/theme-format.md`, `docs/decisions.md`, `docs/roadmap.md`, `README.md`

- [ ] **Step 1:** Aqua and Strip get a `widgets` object built on their existing `$tile`, radius and text values (record which existing value each one reuses in `docs/decisions.md`). No widgets added to their default layouts (users add them).
- [ ] **Step 2:** `docs/theme-format.md`: `widgets` object, `size`, `id`, the five new modules and their options, fallbacks, horizontal-only rule, lenient tokens in user module lists.
- [ ] **Step 3:** Code review of the block's diff (fresh reviewer on the whole diff); fix the real problems.
- [ ] **Step 4:** Tick `docs/roadmap.md` ("Widget modules for bars" and the local part of "Local widgets first"), README status row, decisions entry complete.
- [ ] **Step 5:** Update memory (status, carried-over items). Author hand tests listed in the spec's Testing section are asked for, not assumed.
- [ ] **Step 6:** One commit: `Add bar widgets and the widget catalog (block 11)`. Ask the author before pushing.

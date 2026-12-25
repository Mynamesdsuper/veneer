# Roadmap

The full plan, phase by phase, with every feature as a checklist. The status table in the
[README](../README.md#project-status) summarizes it. Technical results and the reasons behind each choice are
in [decisions.md](decisions.md).

Legend:

- `[x]` done and tested.
- `[~]` proven in a Phase 0 spike, not yet in the app.
- Each Phase 3 item is tagged (3a) or (3b).
- `[ ]` planned.

Every phase ends with `dotnet build` and `dotnet test` green and one commit.

## Contents

- [Phase 1: repository skeleton](#phase-1-repository-skeleton): ✅ done
- [Phase 0: technical spikes](#phase-0-technical-spikes): ✅ done
- [Phase 2: theme engine and personalization layers](#phase-2-theme-engine-and-personalization-layers): ✅ done
- [Phase 3: layout engine and bars](#phase-3-layout-engine-and-bars): ✅ done
- [Phase 4: dock](#phase-4-dock): ✅ done
- [Phase 5: Windows settings from themes](#phase-5-windows-settings-from-themes): ✅ done
- [Phase 6: look and feel](#phase-6-look-and-feel): ✅ done
- [Phase 7: profiles, settings, tray, install, autostart](#phase-7-profiles-settings-tray-install-autostart): ✅ done
- [Phase 8: bundled themes](#phase-8-bundled-themes): ✅ done
- [Phase 9: polish and first release](#phase-9-polish-and-first-release)
- [After the first release](#after-the-first-release)
- [Not verified yet](#not-verified-yet)
- [Ideas from FluidWin](#ideas-from-fluidwin)
- [Ideas from WacOS](#ideas-from-wacos) (look only)
- [Ideas from Glassline](#ideas-from-glassline) (look only)

---

## Phase 1: repository skeleton

- [x] Solution with `Veneer.Core`, `Veneer.Interop` and `Veneer.App`, plus `Veneer.Core.Tests` (xUnit).
- [x] .NET 10, pinned SDK (`global.json`), `.editorconfig`, `.gitignore` (references, artifacts and user themes
  stay local).
- [x] MIT license, README, `CLAUDE.md` with the project rules.
- [x] GitHub Actions on `windows-latest`: build and test.

## Phase 0: technical spikes

Throwaway code in [`spikes/`](../spikes). The results are in [decisions.md](decisions.md#2026-11-23-phase-0-spikes).

**Blurred overlay window**
- [x] Borderless, topmost, hidden from Alt+Tab, never steals focus.
- [x] Real blur with the documented DWM acrylic backdrop.
- [x] Blur stays when other windows take focus.
- [x] Idle CPU at 0%.
- [x] Rounded corners: native up to 8 px, window region for larger radii.
- [x] Fallback found: `SetWindowCompositionAttribute`.

**App bars**
- [x] Two app bars at once (top and bottom), registered with `SHAppBarMessage`.
- [x] The work area shrinks with the bars and comes back after exit.
- [x] Bar position pinned against the system moving it.

**Taskbar**
- [x] Hidden: auto-hide, `SW_HIDE`, and an event hook that hides it again when Explorer shows it.
- [x] Restored on normal exit.
- [x] Restored after an unhandled exception.
- [x] Restored after `FailFast` and `taskkill /f`, by the watchdog process.
- [x] Restored at next start when the state file is dirty.
- [x] Explorer restart: hide again and re-register the app bars.

**Accent color**
- [x] Working API found: `SetUserColorPreference`.
- [x] Snapshot and restore, byte for byte.

## Phase 2: theme engine and personalization layers

Code: [`src/Veneer.Core/Themes`](../src/Veneer.Core/Themes). Format: [theme-format.md](theme-format.md).

**Theme model and parser**
- [x] Typed theme model: metadata, Windows settings, fonts, tokens, surfaces (bar, dock), modules, icons.
- [x] JSON with comments and trailing commas; size limit on `theme.json`.
- [x] `schemaVersion` check with a clear message.

**Layers**
- [x] Theme → variant (e.g. `dark`) → user overrides, merged in that order.
- [x] Surfaces matched by `id`; other arrays replaced as a whole; `null` resets to the default.
- [x] Origin of every value (theme, variant or user), for "reset to theme value".
- [x] Orphaned overrides kept, not applied, and reported.
- [x] `$token` references, `$$` for a literal `$`, errors for unknown tokens.

**Validation**
- [x] Types, ranges, enums, colors, unique surface ids, dock edges.
- [x] Unknown surface types and modules skipped with a warning (forward compatibility).
- [x] Readable error paths, e.g. `surfaces[id=dock].iconSize`.
- [x] Never throws on bad input.

**Safe files**
- [x] Asset paths: relative only, no `..`, drives, streams, symlinks or junctions; allowed extensions per field.
- [x] `.zip` install: zip-slip, links, file types, 100 MB / 30 MB / 2,000-file limits.
- [x] Validated before install; replaces the old version only on success.

**Runtime**
- [x] `ThemeManager`: keeps the previous theme when a load fails.
- [x] Built-in fallback theme.
- [x] Hot reload of the theme folder and the overrides file (debounced).

## Phase 3: layout engine and bars

Split in two steps: **3a** (foundations and the first visible bars) and **3b** (the remaining modules). Both are done.

**Interop: spike code moved into [`Veneer.Interop`](../src/Veneer.Interop)** (3a)
- [x] `AppBar`: register, position, pin the rect, `ABN_POSCHANGED`, remove on exit, re-register after an Explorer restart.
- [x] `Taskbar` (`ITaskbar`): snapshot, hide, re-hide hook, restore. Dirty state file in `%APPDATA%\Veneer\state\`.
- [x] `Watchdog` process (`--watchdog <pid>`), started before any window.
- [x] `TaskbarCreated`: hide again and re-register the bars.
- [x] `SurfaceWindow`: blurred surface window (DWM acrylic recipe) and corner rounding (DWM up to 8 px, window
      region above).
- [x] `ForegroundWatcher`: foreground window via a WinEvent hook (used by `active-app` in 3b).
- [x] Primary monitor bounds and DPI, global hotkeys, screen capture.
- [x] Per-monitor DPI awareness v2 (`app.manifest`).
- [x] CsWin32 for P/Invoke, x64 platform target. ARM64 build: later.

**Layout (`Veneer.Core`, tested)** (3a)
- [x] Surface rectangles per edge, stacked in theme order; side bars fit between top and bottom bars.
- [x] Primary monitor only, without assuming a single monitor (monitor offsets tested).
- [x] DIP → physical pixel conversion per monitor DPI.
- [x] Module options checked by name (`clock.format`, `spacer.size`); one place per module.

**Bars (`Veneer.App`)** (3a)
- [x] Bar windows built from the theme, rebuilt on hot reload and on display changes.
- [x] Bars on any edge, with optional reserved space.
- [x] Start / center / end module zones (center stays centered on the whole bar).
- [x] Theme text style (font from the theme or the system, size, weight), padding, spacing, per-module style.
- [x] Command line until profiles exist: `--theme`, `--variant`, `--overrides`, `--keep-taskbar`, `--restore-taskbar`.

**Modules**
- [x] `clock`: format from the theme; wakes once per minute (per second if the format shows seconds). (3a)
- [x] `spacer`. (3a)
- [x] `logo-menu`: theme icon and a system menu (About this PC, Settings, Sleep, Restart, Shut Down, Lock).
      Sleep, Restart and Shut Down ask for confirmation. (3b)
- [x] `active-app`: name of the foreground app (WinEvent hook), theme name overrides, and a fixed menu (Close
      Window, Minimize, Quit; Quit asks the app's windows to close, never kills). Real app menus are never read. (3b)
- [x] `volume`: level and mute through Core Audio callbacks (no polling), follows the default device; click
      mutes, wheel changes the level. (3b)
- [x] `network`: Wi-Fi / Ethernet / offline from .NET network events. (3b)
- [x] `battery`: level and charging from power events, hidden without a battery. Untested on real battery
      hardware (the test PC has none). (3b)
- [x] Per-state images from the theme (`icons`), with Windows icon-font glyphs as the fallback. (3b)
- [x] Menus with the Windows 11 look (WPF Fluent theme, follows light/dark). (3b)

**Safety, verified in the app** (3a)
- [x] Taskbar restored on normal exit (hotkey), unhandled exception (debug hotkey), `taskkill /f` (watchdog),
      next start (dirty state); hidden again after an Explorer restart.
- [x] Idle CPU 0.04% with two bars and a clock.

**Tools** (3a)
- [x] Hotkeys (Ctrl+Alt+Shift): **Q** quit, **R** reload theme, **T** restore taskbar; debug builds also **S**
      screenshot to `artifacts/screenshots/` and **X** simulated crash.
- [x] Debug `--self-test "<steps>"`: drives the app (open/close menus, change the foreground app, screenshot,
      quit) without simulated input. (3b)
- [x] Visual comparison with the reference screenshots: the remaining gaps are listed under Phase 8. (3b)

## Phase 4: dock

Split like Phase 3: **4a** (a working dock) and **4b** (magnification, menus, drag, persistence). Both are done.

**Placement and look**
- [x] Dock on the bottom, left or right edge, centered, with a margin from the edge; blurred plate, border,
      corner radius (window region above 8 px), padding, spacing. (4a)
- [x] Reserved space, so maximized windows stay clear; the window resizes as apps open and close. (4a)
- [x] Placed after the bars (a bottom bar and a bottom dock stack). (4a)
- [x] Separators: `"---"` in the pinned list, and one before the running apps (`separateRunning`). (4b)
- [x] Optional auto-hide: an edge strip brings it back, it hides 0.6 s after the mouse leaves; no reserved space. (4b)
- [x] Bars and dock step aside while a full-screen app is in front (`ABN_FULLSCREENAPP`; needs a surface that
      reserves space). Not tested with a real full-screen app yet. (4b)

**Apps and windows**
- [x] Pinned apps: exe names (resolved like the Run dialog), full paths, AppUserModelIDs, `ms-settings:`. (4a)
- [x] Running apps: the taskbar's filter (visible, unowned or `WS_EX_APPWINDOW`, not tool windows, not cloaked);
      grouped by AppUserModelID (window property, then the packaged process), else by exe. (4a)
- [x] Live updates from WinEvent hooks (create, destroy, show, hide, cloak, foreground), debounced; no polling.
      Idle CPU 0.00% with a bar and a dock. (4a)
- [x] Running indicator (dot or line) in the theme's color. (4a)
- [x] Click: launch, or bring the most recently used window to the front, restoring it if minimized. (4a)
- [x] Store apps launched through `shell:AppsFolder\<AUMID>`. (4a)

**Icons**
- [x] High-resolution icons from the shell (`IShellItemImageFactory`) for exe files and AppUserModelIDs, with a
      fallback to the exe when an id is not in the Apps folder (Steam). (4a)
- [x] Store apps use their unplated package icon (as the taskbar does). (4a)
- [x] Clean edges: straight or premultiplied alpha detected per icon, high-quality downscaling. (4a)
- [x] Theme `iconOverrides` and `iconFolder` take priority over system icons. (4a)

**Interaction** (4b)
- [x] Hover magnification: intensity and radius from the theme, cosine falloff, the point under the cursor stays
      put; the math is in `Veneer.Core.Dock.Magnifier` with tests. Icons are drawn in a transparent window owned by
      the plate, so they grow out of the dock and empty pixels let clicks through.
- [x] Context menu: app name, Keep in Dock / Remove from Dock, Close (Close All Windows).
- [x] Drag to reorder pinned apps. Logic tested in Core; the mouse gesture itself still needs a hand test.
- [x] Pinned apps and their order saved to the user's overrides (`defaultPinned`), written safely (temp file and
      swap, never over a file it cannot read); the theme hot-reloads from it.

**Performance** (4b)
- [x] Magnification measured with a scripted sweep: 63 fps over 2 s, one 33 ms frame. Rendering work capped at
      about 120 updates per second; no work at all while idle.
- [x] The plate stretches with the magnified icons, as on macOS. (Phase 6a)

## Phase 5: Windows settings from themes

**Settings**
- [x] Wallpaper (`IDesktopWallpaper`), on every monitor, position Fill.
- [x] Light/dark mode: `AppsUseLightTheme` / `SystemUsesLightTheme`, then broadcast `ImmersiveColorSet`.
- [x] Accent color with `SetUserColorPreference` (Windows rebuilds the palette apps see).
- [x] Ordinal check, with "not supported on this Windows build" as the fallback.
- [x] `ColorizationColor` (title bars with "show accent color") written too, and saved in the snapshot.
- [x] The theme's light or dark variant follows the mode Veneer sets, or Windows' own mode when following the
      system, and switches when the mode changes.

**Safety and control**
- [x] One choice per setting, all "from the theme" by default: wallpaper and accent from the theme or the system;
      light/dark from the theme, light, dark or the system. In `profiles\default\windows.json` until the settings
      window (Phase 7).
- [x] Snapshot of the originals before the first change of each setting, never overwritten while it exists.
- [x] "Restore original Windows settings": `Veneer.App --restore-windows-settings` (a button in Phase 7).
      Tested on the real PC: accent, palette and light/dark come back byte for byte; the wallpaper too.
- [x] Changes stay after Veneer exits; the wallpaper does not jump back.
- [x] Applied off the UI thread: the change notification waits for every app (seconds), the bars do not.

**Hardening** (ideas from [FluidWin](#ideas-from-fluidwin))
- [x] Emergency exit hotkey registered by the **watchdog** (Ctrl+Alt+Shift+F12): it ends a hung Veneer and
      restores the taskbar. Tested.
- [x] "End process tree" from Task Manager: check that it does not take the watchdog down too, and fix it if it
      does (the taskbar must come back).
- [x] Calls to other apps' windows (close, titles, activation) never block: `SendMessageTimeout` or async, so a hung
      app cannot freeze the bars or the dock.
      Done in the code review of 2026-11-24: the watchdog is started through a short-lived launcher, so it is not
      in Veneer's process tree (tested with `taskkill /T /F`); window close uses `PostMessage`, restore and minimize
      use `ShowWindowAsync`, titles are read without sending messages to other processes.
- [x] RunOnce safety net: a `HKCU\...\RunOnce` entry restores the taskbar at the next sign-in after a power loss
      or a crash of both processes; removed after every restore. (Code review, 2026-11-24.)

## Phase 6: look and feel

Added on 2026-11-25 at the author's request: the default look was too bare. **6a** teaches the engine to draw a
polished, macOS-like interface; **6b** ships a real default theme built on it.

**6a: what the engine can draw** (all from the theme)
- [x] Rounded highlight behind bar modules: on hover, and stronger while their menu is open (`style.hover`,
      `pressed`, `highlightRadius`, `highlightInset`).
- [x] Menus in the theme's style (`menu`): background, border, corner radius, font, item highlight, separators,
      optional blur (acrylic through `SetWindowCompositionAttribute`, since WPF menus are per-pixel transparent).
      Without `menu` the Windows 11 look stays. A style WPF cannot use never takes the shell down.
- [x] The dock's name label above the hovered icon (`label`), instead of a Windows tooltip.
- [x] Launch bounce of a dock icon (`bounceOnLaunch`).
- [x] The dock plate stretches with the magnified icons (72 fps in the scripted sweep).
- [ ] Animated dock auto-hide (slide) and fades for the label.

**6b: the default theme** (style chosen by the author: macOS-like, original artwork)
- [x] `themes/aqua` in the repository: glass menu bar on top, magnifying dock at the bottom, themed menus and dock
      label, launch bounce; light and `dark` variants following Windows' mode. Tested to load with no diagnostics.
- [x] Original artwork only: wallpapers (dawn and dusk) and logo generated by `tools/theme-art/make-art.ps1`, MIT;
      status icons from Windows' Segoe Fluent Icons at run time.
- [x] Used when no theme is chosen (copied next to the executable); the built-in theme stays only as the emergency
      fallback.
- [x] Screenshots in light and dark; Windows settings restored byte for byte afterwards.
- [x] Packaged apps show their Windows name in the bar ("Terminal", not "Windows Terminal Host").
- [x] Restyled after the author's reference image (`references/referenceestetica.png`, aesthetic only): smoked
      slate glass, light-catching gradient edges (`borderHighlight`), larger radii, monochrome highlights, new
      silky slate / ice wallpapers. The widgets in that image stay in "After the first release".

**Fixes before Phase 7** (2026-11-24)
- [x] No shadow band under the top bar, and the bar exactly as thick as the theme says.
- [x] Truly rounded dock glass at any radius (composition), with or without blur; no square corners.
- [x] Quitting while a bar menu is open hung the process after its cleanup: fixed in 7a.

## Phase 7: profiles, settings, tray, install, autostart

**7a: profiles, Veneer menu, autostart** (2026-11-24)
- [x] A profile holds the theme (`profile.json`), the overrides (`overrides.json`) and the Windows choices, light/dark
      included (`windows.json`). Stored in `%APPDATA%\Veneer\profiles\<name>\`; the active one in `settings.json`.
- [x] Create, rename, duplicate and delete profiles: logic and tests (the buttons come with the settings window).
- [x] Switch hot from the Veneer menu or Ctrl+Alt+Shift+P (next profile). A switch gives back the Windows settings
      the new profile leaves to Windows.
- [x] Veneer menu (profiles, themes, start with Windows, restore taskbar, restore Windows settings, quit): in the bar
      (logo menu → Veneer) and on a notification-area icon, which is only visible while the Windows taskbar is.
- [x] Start with Windows (`HKCU\...\Run`), off by default; the previous value is saved and given back.
- [x] Quitting with a menu open no longer hangs.

**7b: settings window** (2026-11-24)
- [x] Settings window (Windows 11 Fluent style, built in code), opened from "Veneer Settings…" in the Veneer menu.
      Pages: General, Profiles, Theme, Customize, Windows, Diagnostics.
- [x] Profiles page: use, create, rename (the active one too), duplicate, delete.
- [x] Customize page: the main values of each bar and dock (position, thickness, reserved space, icon size,
      magnification, auto-hide), each with its origin (theme, yours, Veneer default) and "reset to theme value".
      Nested values (`magnification.maxScale`) override only that value.
- [x] Theme page: pick the profile's theme, install from a `.zip` (also over the active theme), and the current
      theme's errors and warnings. Orphaned overrides are listed on the Customize page, with "remove".
- [x] Windows page: wallpaper, accent color and light/dark from the theme or left to Windows, applied at once.
- [x] Diagnostics report: version, Windows build, monitors and DPI, profile, theme, theme-load diagnostics and the
      last 40 log lines, with "copy". The user folder, user name and PC name are hidden. (FluidWin)
- [x] All UI strings in resource files (`Strings.resx`, `Strings.it.resx`), the existing menus and tooltips too.
      English and Italian ship; the language follows Windows. A test checks every key is translated and used.
      (FluidWin)

**7c: first run** (2026-11-25)
- [x] Offer to import the Windows taskbar's pinned apps into the dock (user overrides), Store apps included,
      deduplicated by AppUserModelID (Discord changes its exe folder on every update). (FluidWin)
      Read from the taskbar's own record (`Taskband\FavoritesResolve`), in taskbar order; the import replaces the
      dock's list. Offered once on first run, and any time from Settings › Customize.
- [x] Squirrel apps (Discord) pinned by their stub exe, which matches the running versioned copy; "Keep in Dock"
      on apps whose id has no `!` (Zen, Steam) pins the exe instead of an id the dock could not read back.

**7d: settings polish** (done 2026-11-25, at the author's request)
- [x] Polish the settings window: layout, spacing, controls, page by page. Navigation with icons and a Windows 11
      selection; every page on cards; "Reset" only on the values you changed, with where each value comes from under
      its name; keyboard shortcuts in two columns.
- [x] Replace the native Windows window frame (title bar, borders) with Veneer's own, drawn in the app's style
      (`VeneerWindow`: settings, the taskbar import offer, the profile name dialog). Keeps move, resize, snap layouts
      (checked by hit test), minimize/maximize/close, Alt+Space, Win+arrows, rounded corners and the shadow.
- [x] By hand (no simulated input here; the author, 2026-12-03): the snap layouts flyout over Maximize, dragging
      the title bar, resizing from the edges, a monitor above 100% scaling.
- [ ] Later, if wanted: the window frame styled by the theme (for example Aqua-style buttons). Needs a theme format
      section; the frame now has one fixed Veneer style.

## Phase 8: bundled themes

Split in three blocks: 8a (`strip` and the engine parts it needs), 8b (icon tool and the local fidelity theme),
8c (dock items).

**Bundled themes** (8a)
- [x] `aqua-like`: done as the default theme `aqua` in Phase 6b.
- [x] `strip`: a single floating bottom bar with apps, clock and status, no dock. Original art from
      `tools/theme-art/make-art.ps1 -Theme strip`.
- [x] A `LICENSE` / `CREDITS` file for each bundled theme.
- [x] Engine parts for it: the `apps` bar module (pinned + running apps, shared with the dock), floating bars
      (`margin`, `cornerRadius`, glass like the dock's), module tiles (`style.background`, `style.cornerRadius`),
      the taskbar import also fills an apps bar.
- [ ] Carried over: drag to reorder in the `apps` module; one indicator style for the app in front.

**Fidelity and tools** (8b)
- [x] Tool in `tools/`: convert chosen SVG icons to PNG, with an editable exe → icon map (`tools/svg-icons`).
- [x] Visual fidelity pass against private reference screenshots, with the remaining differences listed. Themes
      that use non-redistributable assets stay local and never enter the repository.
- [x] Fix found on the way: a bar without blur showed DWM's dark frame through a see-through background.
- [ ] Carried over: a pinned app and its running window with a different AppUserModelID (Steam: `steam.exe` vs
      `Valve.Steam.Client`) show as two dock items.
- [x] Theme styling for module hover and pressed states, and for menus: done in Phase 6a.

**Dock items the reference themes need** (FluidWin, 8c)
- [x] One dot per window (up to 3, theme setting `runningIndicator.mode`) and the app's window list in the dock
      menu.
- [x] Downloads stack: a dock item that shows the latest downloaded files on click (theme `downloads`, a toggle in Settings).
- [x] Recycle Bin: a dock item that shows empty/full and accepts dropped files (theme `trash`, a toggle in Settings).

## Phase 9: polish and first release

- [x] Performance pass: idle CPU about 0%, no stutter. Publish the measured numbers (CPU at rest, memory, PC used)
      in the README. (WacOS)
- [x] Reduced effects: glass falls back to its tint when Windows "Transparency effects" is off, on battery saver,
      and while a full-screen game or app is in front; everything comes back afterwards. (WacOS)
- [x] Stall watch: a background thread pings the UI thread; when it does not answer for 1 s, the log gets what it
      was doing. The UI thread never waits for the disk, the registry or another process. (WacOS)
- [x] Stress test (15 min): windows open, minimize and close non-stop while the dock follows; sample memory,
      handles and GDI/USER objects. They must stay flat. (WacOS)
- [x] Complete [theme-format.md](theme-format.md) (schema version 1).
- [x] Self-contained release build: a win-x64 zip and its SHA-256, built by GitHub Actions on a `v*` tag as a draft
      release (a pre-release until 0.2.0).
- [x] Tests run in a temp `VENEER_HOME`: they never write the real log or settings.
- [x] Auto-hide for every surface (bars too), a per-surface user toggle, a slide animation (instant with reduced
      effects). A hidden bar reserves no space.
- [x] Show desktop: click the bottom-right screen corner (user setting, on by default) and a `show-desktop` bar
      module.
- [x] Clock click opens Windows notifications and calendar; volume, network and battery open Quick Settings.
- [x] Dock and `apps` module: click on the app in front minimizes it; middle click opens a new window.
- [x] First release: [v0.1.0](https://github.com/Mynamesdsuper/veneer/releases/tag/v0.1.0), published 2026-12-03 after the hand
      tests in [Not verified yet](#not-verified-yet).

## After the first release

Not built yet. The theme format already leaves room for these.

**Order** (author, 2026-12-22): desktop widgets (block 12) → an audit of the whole code (report only) → a block that
fixes the findings the author picks → polish of the look, with the glass material below → the stable release.

- [x] Audit of the whole code (2026-12-23, report only).
- [x] Fixes after the audit (2026-12-23): an update keeps the user's own files; renaming a profile keeps the last words
      of a note; bars and dock stay after "show desktop"; a note cannot be typed while its file is held by another
      program; a broken `settings.json` is kept and no longer stops the start; damaged theme fonts fall back; no names
      of the user's pictures in the log ([decision](decisions.md#2026-12-23-fixes-after-the-audit)).
- [x] More fixes from the audit (2026-12-24): updating the theme in use, a game starting while widgets are edited, disk
      reads off the UI thread, quick profile switches, the volume wheel while a device goes away, oversized theme images, the
      last widget edit at exit ([decision](decisions.md#2026-12-24-more-fixes-from-the-audit-before-the-stable-release)).
- [x] Fixes after a second review (2026-12-24): stricter theme values, no lost widget data or slider changes, the user's own
      wallpaper and accent, full screen after a rebuild, the lens after a graphics reset
      ([decision](decisions.md#2026-12-24-fixes-after-a-second-review-before-the-stable-release)).
- [x] "Show desktop" with an administrator's window, tested live (2026-12-25): the other windows come back.
- [x] The dock when the taskbar is restored by hand: glass and icons parted, fixed and run live again (2026-12-25).
- [ ] Live tests left from the second review: shutdown after an Explorer restart, the fixes above in the running app, and
      the order of the windows after "show desktop"
      ([decision](decisions.md#2026-12-25-two-fixes-from-the-live-tests)).

**Identity** (author, 2026-12-03)
- [x] Give Veneer an identity of its own: logo and app icon, colors, type and voice, used the same way in the
      Settings window, menus, tray, first start, README and the GitHub page. The identity belongs to Veneer's own UI;
      themes still decide how the desktop looks. Done 2026-12-04: glass with a calm tone (Sage), five tones and three
      styles in Settings › General › Appearance, logo, Nunito ([decision](decisions.md#2026-12-04-identity-veneers-own-look)).
- [ ] First start: an animated, guided setup in Veneer's own look (author, 2026-12-04). A few short steps: pick a
      theme with a live preview, light/dark, which Windows settings the theme may change, Veneer's style and tone,
      taskbar pins import, start with Windows. Every step can be skipped; it can be opened again from Settings.
      Animations follow the reduced-effects rules.

**Background apps** (author, 2026-12-04)
- [x] A way to reach the apps that run in the background, like the Windows notification area overflow: a bar module
      (chevron) that opens a panel with their icons; click, right click and double click reach the app as on the
      taskbar. While Veneer hides the taskbar these icons are otherwise out of reach. Needs a spike first: there is no
      public API to list other apps' notification icons (candidates: UI Automation on the hidden taskbar, or receiving
      the icons as a shell does). Never load code into other processes.
      Done (2026-12-09): spike 10a, then the `tray` module with tiles, list and grid
      ([details](decisions.md#2026-12-09-background-apps-panel-10b)). Checked by the author by hand. Fixed in 10c
      (2026-12-10): the panel "closing by itself" (a click on the button reopened it), the Snipping Tool counted as a
      full-screen app, "show desktop" hiding the bars, a Windows title bar painted over the bar ([details](decisions.md#2026-12-10-fixes-after-10b-10c)).

**Desktop**
- [x] Desktop widgets, first set (block 12): date and time, weather (Open-Meteo, off until turned on) and Focus. The user
      places, sizes and removes them on the desktop, saved per profile; the theme styles them. (Wanted by the author,
      2026-12-03.) ([decision](decisions.md#2026-12-22-desktop-widgets-12),
      [spike](decisions.md#2026-12-22-desktop-widgets-spike-12a))
- [ ] More desktop widgets: calendar, battery, photos, note, quick toggles.

**Bar widgets** (a taskbar the user builds from widgets)
- [x] Widget modules for bars, shown as tiles: the user picks which widgets, their order and size, and saves
      setups per profile. Widgets are built-in Veneer modules; a theme only places and styles them. (Block 11: sized
      entries, the bar's `widgets` object, and the widget catalog to drag widgets in, move, resize and remove.)
- [x] Local widgets, first set (block 11): date and time, Focus (Pomodoro), note, quick toggles (Wi-Fi, Bluetooth,
      Airplane mode), photo; battery and clock as tiles.
- [x] Widget look and catalog panel (block 11b): tiles with a thin border, a caption color and a figure size from the
      theme; Strip remade after the author's reference bar (measured, see decisions); the catalog is a panel that comes
      out of its bar in the bar's glass, with sections and previews at the bar's size.
- [ ] More local widgets: weather line, next calendar event with countdown, todos, screen time, a folder tile
      (2x2 app grid).
- [ ] Online widgets later, each opt-in: AI plan usage, GitHub/Linear activity, revenue, follower counts. Keys and
      sign-ins stored with Windows Credential Manager or DPAPI (never plain JSON), network on a timer, no tight
      polling. No third-party logos shipped: system app icon, neutral glyph, or user-supplied.
- [ ] Launcher / search: apps, files and folders (Windows Search index), settings, quick math. (FluidWin)
- [ ] Full multi-monitor support; the dock can follow the mouse to another monitor. (FluidWin)

**New surface types** (FluidWin)
- [ ] Island (`"type": "island"`): a small pill that grows on events (volume, notifications, music, timer, file
      shelf, microphone/camera in use). The theme decides whether there is one and how it looks.
- [ ] Volume OSD drawn by the theme, replacing the Windows volume popup.
- [ ] Control center panel, opened from a bar or dock module: Wi-Fi, Bluetooth, dark mode, keep awake, volume mixer,
      clipboard history, calendar. Online services (weather, news) optional.

**Glass material** (WacOS idea; [spike 13a](decisions.md#2026-12-23-glass-material-spike-13a) done 2026-12-23)
- Level 1 (extra blur, color boost and highlights on the frosted glass) is dropped: the lens has all of it, and with the
  lens off the author wants the frosted glass exactly as it was.
- [x] Level 2, the lens: clear glass that bends what is behind it at the edges, with a light that follows the pointer.
      The user switches it per place: desktop widgets (on at first), bars, dock and Veneer's own windows (off at first).
      Glass on glass shows the glass below. ([Design](superpowers/specs/2026-12-23-glass-design.md).)
- [x] Glass values the user can change in Settings (lens, rim, rainbow, lights, blur, colors, tint), with the theme's as
      the starting point and a reset. (Author, 2026-12-23.)
- [x] A glass logo, drawn by the app alone; the exe icon is a picture of it.
- [ ] Continuous ("smoothed") corners as a theme option for glass, tiles and menus.

**Dock** (FluidWin)
- [ ] Dock widgets, to make the dock far more customizable (author, 2026-12-03): widget tiles next to the app icons
      (the same built-in widgets as the bars, such as clock, weather, now playing, a folder stack), plus user choices
      for what the dock holds, in which order and at which size, saved per profile. The theme styles them.
- [ ] Downloads stack views beyond the menu list: a fan and a grid, chosen by the theme or the user. (WacOS)
- [ ] Live window previews on hover (`DwmRegisterThumbnail`), styled by the theme.
- [ ] Jump lists (new window, recent files) in the dock menu. Needs a spike first: there is no simple public API to
      read other apps' jump lists.
- [ ] Notification badges on dock icons (`UserNotificationListener`; Windows asks the user for permission).
- [ ] Minimize and restore animate toward the dock icon. Windows' own animation cannot be pointed there without a
      hook DLL (spike 2026-12-03, see decisions), so: our own animation with a DWM thumbnail (no pixel reading) while
      Windows' animation is off (snapshot and restore). Postponed from 0.1.0 (author, 2026-12-03).

**Updates**
- [x] Update check (0.2), off by default: at most once a day, GitHub's releases API, no data sent; a newer version
      only shows a notice with a link to the release page. Not in 0.1.0 (author, 2026-12-01). Done 2026-12-03.
- [x] Automatic install, signed (author, 2026-12-03: "first the notice, then install"; key on the author's PC, 2026-12-04):
      a newer release is downloaded only with a valid signature from our own key (public half in the exe), installed only
      when the user picks "Restart to update": Veneer quits and gives the taskbar back, a helper swaps the folder, and the
      old version comes back if the new one does not start. Done 2026-12-04. (FluidWin)
- [x] Release 0.2: [v0.2.0](https://github.com/Mynamesdsuper/veneer/releases/tag/v0.2.0), published 2026-12-04, the first
      release signed with the author's key (`tools/release-signing/sign-release.ps1`). 0.1.0 users install it by hand once.
- [x] Release 0.2.1: [v0.2.1](https://github.com/Mynamesdsuper/veneer/releases/tag/v0.2.1), published 2026-12-04. The first
      real automatic update: 0.2.0 updated itself to 0.2.1 on the author's PC. The workflow now makes plain drafts, not
      pre-releases, so the update check (`releases/latest`) sees them once published.

**Themes**
- [ ] Theme editor with live preview: change colors, sizes, fonts and images, and save the result as a new theme
      (data only, like every theme). Wanted by the author, 2026-12-03.
- [ ] Theme store: browse, preview and install themes from inside the app, from an index on GitHub. Installs go through
      the same checks as a `.zip` install. Wanted by the author, 2026-12-03.
- [ ] More official themes.
- [ ] A bundled theme in the Frutiger Aero style, after the stable release (author, 2026-12-22): glossy glass, water
      and sky, original art only (nothing from Windows Vista or 7) and a name of its own (Frutiger is a commercial
      font, Aero was Microsoft's design name). Needs a gradient fill and a gloss effect in the theme format.

**From Glassline** (look only, see [Ideas from Glassline](#ideas-from-glassline))
- [ ] Step aside for games: hide the bars and the dock on the display where a game from a list runs; offer the games
      found in Steam, Epic and Xbox libraries for that list.
- [ ] Today panel: calendar and weather; Google or Outlook calendars added by pasting their calendar address (read
      only, the user's choice).
- [ ] Per-app volume and a quick switch of the audio output, in the control center panel.
- [ ] Backup: save and load all Veneer settings (profiles, overrides, widget data) as one local file.
- [ ] Launchpad: a full-screen grid of apps with folders.
- [ ] Multi-monitor choices: a bar on every display; the dock on one display, on all, or following the active one.

**Automation**
- [ ] Automatic profile switching by time of day, power state or running apps.
- [ ] Accent color taken from the wallpaper.

## Not verified yet

These need hardware or conditions the test PC lacks. They are checked as soon as possible.

- [ ] More than one monitor (`Shell_SecondaryTrayWnd`, per-monitor work areas).
- [ ] Display scaling other than 100%.
- [ ] Logoff and shutdown while the taskbar is hidden.
- [ ] ARM64 build.

By hand before v0.1.0 (all done by the author, 2026-12-01 to 2026-12-03, on the dev build):

- [x] Recycle Bin: "Empty Recycle Bin…" (Windows' confirmation, both answers) and a real drag of a file from
      Explorer onto the dock's bin.
- [x] Explorer restart (Task Manager › Windows Explorer › Restart): bars and dock come back, taskbar stays hidden,
      the Recycle Bin item still follows the bin.
- [x] Settings window: snap layouts flyout over Maximize, title bar drag, resize from the edges.
- [x] Display scaling above 100% (for example 125%): bars, dock and Settings sharp and in place.
- [x] Energy saver on: the log says "effects: reduced" and the glass turns solid; off again: glass comes back.

## Ideas from FluidWin

Source: https://github.com/clooudfn/FluidWin (read on 2026-11-24, version 1.3.1). A single-person C++ project
that sits on top of Windows 11: a dock instead of the taskbar, a "notch", a control center, window animations, its
own snapping, right-click menu, search, Alt+Tab overview and custom cursors. It restores Windows when it quits,
crashes or is killed.

**License: MIT.** Ideas are free to use. If Veneer ever ports non-trivial logic from it (not just the idea or a
documented Windows API call), its copyright notice goes into `THIRD-PARTY-NOTICES.md`.

**Main difference:** FluidWin is one fixed design with settings. Veneer is an engine where themes decide layout and
look, so every idea taken from it is shown by the theme and can be turned off by the user.

**Picked by the author on 2026-11-24** (all candidates), tagged "FluidWin" in the phases above:

| Where | Items |
|-------|-------|
| Phase 5 | Emergency exit in the watchdog, "End process tree" test, non-blocking calls to other apps' windows. |
| Phase 7 | Diagnostics report, UI strings in resources (English + Italian), import of the taskbar's pinned apps. |
| Phase 8 | One dot per window and window list, Downloads stack, Recycle Bin. |
| After the first release | Island, volume OSD, control center, launcher/search, dock following the mouse across monitors, live window previews, jump lists, notification badges, update check. |

**Design notes (not separate items):**
- Load icons only for visible dock items; keep idle memory low (FluidWin loads its app list lazily).
- Full-screen detection: `SHQueryUserNotificationState` (`QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`,
  `QUNS_PRESENTATION_MODE`) as a second signal next to `ABN_FULLSCREENAPP`.
- A code review at the end of every phase (FluidWin found more than 150 problems in one review). Already a rule in
  `CLAUDE.md`.

**Not for Veneer** (they conflict with settled decisions):
- Window animations (genie, jelly, bounce), its own snapping, a replacement right-click menu in File Explorer: they
  restyle or take over other apps' windows, which is a non-goal, and they break most easily with Windows updates.
- Custom cursors: a theme may change only wallpaper, accent color and light/dark mode.
- Turning off Windows notification banners: it stays off until the user signs out, so it cannot be undone at once.

## Ideas from WacOS

Source: https://github.com/renzyxx/WacOS (read on 2026-11-26). A single-person native C++ project (Win32,
Direct2D, DirectComposition) that turns Windows 11 into a close copy of macOS: menu bar, dock, a file manager,
search, control center, widgets, about twenty built-in apps and title bars on other apps' windows.

**License: source-available, reuse forbidden.** It forbids copying or adapting its code, algorithms, shaders,
assets or configuration. So Veneer takes from it **only** product ideas and the names of public Windows APIs, which
are documented by Microsoft anyway. Every value Veneer uses comes from its own measurements of its own references,
never from WacOS's constants. Nothing from it is ever pasted, translated or paraphrased into this repository.

**How it gets so close to macOS** (what we learned):

1. **Measure, then match.** Sizes, radii, blur and colors are measured from real screenshots and design references,
   and each value says where it was measured. Every change is logged with how it was checked and what was not.
2. **Glass in layers.** The base is the same idea as Veneer's dock glass: Windows' blurred backdrop clipped to a
   smooth rounded shape on the compositor. On top: extra blur and a color boost through Direct2D effects that the
   compositor runs on the GPU, then a hairline edge and a specular highlight drawn with gradients.
3. **"Real" glass costs a lot.** Windows' backdrop cannot be distorted, so the refracting glass captures the windows
   behind it (Windows Graphics Capture), rebuilds that picture on the GPU and bends it near the edges. It needs a
   capture per window (tens of MB of video memory each), workarounds for black captures, and must be turned off in
   games, on battery and on weak PCs.
4. **Fallbacks everywhere.** A "light mode" (battery, weak PC), a "game mode" (full-screen game in front: costly
   effects and mouse hooks off, lower priority) and "reduce transparency" all fall back to plain frosted glass.
5. **Details people notice:** continuous corners instead of circular ones, large soft shadows, animations timed to
   the display refresh instead of timers.
6. **Reliability work:** a thread that logs when the UI stops answering, stress tests that watch memory and handle
   counts, and a README that lists every network host the app contacts and what it sends.

**Taken into Veneer** (tagged "WacOS" in the phases above):

| Where | Items |
|-------|-------|
| Phase 9 | Measured performance numbers in the README, reduced effects (transparency off, battery saver, full-screen game), stall watch, stress test. |
| After the first release | Glass material (level 1 frosted, level 2 refraction after a spike), continuous corners, Downloads stack fan and grid. |
| README | Badges, a contents line, screenshots in a grid with captions, "Is it safe?" and "Testing and stability" sections. |

**Spike notes for the glass material** (public APIs only):
- Level 1 fits what Veneer already has: `GlassPlate` uses a composition host backdrop, and composition effect brushes
  (Gaussian blur, saturation, color matrix) can be chained on it without Win2D.
- Level 2 needs Windows Graphics Capture of the windows behind the glass. Open questions: the yellow capture border
  and its opt-out, video memory per captured window, the privacy of reading other windows' pixels, GPU cost with an
  animated wallpaper (the author runs Wallpaper Engine), and laptops with two GPUs (use the adapter that drives the
  screen).

**Not for Veneer** (they conflict with settled decisions or hard rules):
- Reading other apps' real menus: the bar shows the active app's name and a fixed menu.
- Loading code (title bar DLLs) into other processes: unsafe, breaks with updates, and trips anti-cheat.
- Replacement apps (file manager, notes, calendar, settings clones): Veneer is a shell skin, not an app suite.
- Shipping Apple's fonts, sounds, cursors, icons or wallpapers, even only in release packages.
- Custom cursors and lock screen mods: a theme may change only wallpaper, accent color and light/dark mode.

## Ideas from Glassline

Source: the author's notes from glasslineapp.com (read 2026-12-16), kept locally in `references/`. Glassline is a paid,
closed-source Windows 11 utility (macOS-style menu bar, dock and search). **Look only:** Veneer takes product ideas,
never its artwork, texts or behavior details, and builds everything from Microsoft's documentation and its own
measurements.

Already in Veneer or in the roadmap: dock magnification and folder stacks, menu bar with the front app and a logo menu,
pinnable tray icons (background apps panel), live window previews, launcher/search, control center, accent from the
wallpaper, multi-monitor, the taskbar coming back on exit.

New items are listed under "From Glassline" in [After the first release](#after-the-first-release). Left out on purpose:
Quick Look in File Explorer and moving the Windows notifications (both need code inside other processes, which Veneer
never loads), Mac screenshot shortcuts (Windows has its own), live wallpapers.

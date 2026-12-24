<div align="center">

<img src="docs/logo.png" width="96" alt="Veneer logo">

# Veneer

**A themeable desktop shell for Windows 11: themes decide which bars and docks you get, where they sit and how they
look.**

[![CI](https://github.com/Mynamesdsuper/veneer/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Mynamesdsuper/veneer/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-green?style=flat)](LICENSE)
![Windows 11](https://img.shields.io/badge/Windows-11_22H2+-0078D4?style=flat&logo=windows11&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat&logo=dotnet&logoColor=white)
[![Release](https://img.shields.io/github/v/release/Mynamesdsuper/veneer?style=flat)](https://github.com/Mynamesdsuper/veneer/releases/latest)
![Status](https://img.shields.io/badge/status-early_preview-orange?style=flat)

[Screenshots](#screenshots) · [Status](#project-status) · [Why Veneer](#why-veneer) · [Is it safe?](#is-it-safe) ·
[Testing](#testing-and-stability) · [Performance](#performance) · [Install](#install) · [Build](#build) · [Themes](#themes) ·
[Roadmap](docs/roadmap.md) · [Decisions](docs/decisions.md) · [License](#license)

</div>

Veneer replaces the Windows taskbar with its own bars and dock, and lets *themes* decide everything about them:
which pieces exist, which screen edge they sit on, which modules they show and how they look. Your own tweaks sit on
top of the theme, and the Windows taskbar always comes back when Veneer quits.

Written in C# and WPF on .NET 10, with a thin Win32 layer. No Electron, no web views, no code inside other apps.

![The Aqua theme, dark](docs/screenshots/aqua-dark.png)

## Screenshots

### Aqua, the default theme

A glass menu bar on top and a magnifying dock at the bottom, with original artwork, in dark and light.

The pictures of Aqua, Strip and Settings have the glass lens on for bars, dock and windows. It is not in a release yet, and it
starts switched off there: the glass is then frosted.

| | |
|---|---|
| ![Aqua, light](docs/screenshots/aqua-light.png) **Light** variant: it follows the Windows mode | ![Aqua details](docs/screenshots/aqua-details.png) **Logo menu** and the **dock** magnifying under the cursor, with its label |

### Strip

The same engine with a completely different layout: one floating, taskbar-like bar and no dock. Shown with two widget
tiles, Focus and date and time.

| | |
|---|---|
| ![Strip, dark](docs/screenshots/strip-dark.png) **Dark** | ![Strip, light](docs/screenshots/strip-light.png) **Light** |

![Widget catalog](docs/screenshots/widget-catalog.png)
**Widget catalog**: a panel that comes out of the bar, in the bar's glass. Drag a widget into the bar, pick its size,
or drag the bar's items to move or remove them. Its Desktop tab adds widgets to the desktop; with a dock, it comes out
of the dock.

### A personal theme

What a local theme can look like: a macOS-like setup built with `tools/svg-icons`. It is **not part of Veneer** and
is not distributed here: its wallpapers and its icons (MacTahoe, GPL-3.0) belong to their owners.

| | |
|---|---|
| ![Local macOS-like theme, dark](docs/screenshots/golden-gate-dark.png) **Dark** | ![Local macOS-like theme, light](docs/screenshots/golden-gate-light.png) **Light** |

### Settings

The settings window in Veneer's own look: glass with one calm tone (Sage here; also Mist, Lavender, Slate or
the Windows accent, or neutral glass), the Nunito typeface, English and Italian. Every value shows whether it comes from
the theme or from you, with "reset to theme value". Shown over Aqua's wallpapers.

![Veneer settings, dark and light](docs/screenshots/settings.png)

## Project status

**Early preview: [0.2.1](https://github.com/Mynamesdsuper/veneer/releases/tag/v0.2.1) is the newest release, tested on one PC.** The theme engine works and is tested. The app draws blurred bars
from a theme with all their modules and a dock with magnification, hides the taskbar and always gives it back.
Themes also set the wallpaper, accent color and light/dark mode, with a full restore. Profiles switch theme,
overrides and Windows settings together, and a settings window changes the main values, installs themes and copies
a diagnostics report. Every feature has its checkbox in [docs/roadmap.md](docs/roadmap.md).

| What | Status |
|---|---|
| Repository, CI (build + tests on `windows-latest`) | ✅ Done |
| Code review of the theme engine, bars and dock (2026-11-24) | ✅ Done: findings fixed and tested ([details](docs/decisions.md#2026-11-24-code-review-of-phases-24)) |
| Real blur behind bars | ✅ In the app: DWM acrylic on a non-activating window ([details](docs/decisions.md#blurred-overlay-windows-spikesoverlayblur)). Rounded dock glass at any radius |
| Bars on any edge, several at once, with reserved screen space | ✅ In the app, built from the theme and rebuilt on hot reload |
| Hide the taskbar, always bring it back | ✅ In the app: normal exit, unhandled exception, crash or kill (a watchdog outside Veneer's process tree, so "End process tree" is covered too), next start, Explorer restart, and a RunOnce entry for power loss. One Veneer at a time. Logoff is wired but untested |
| Theme engine: parse, validate, tokens, light/dark variants | ✅ Done, unit-tested |
| Your overrides on top of a theme, with value origins and orphans | ✅ Done, unit-tested |
| Safe theme files and `.zip` install (path, link, type and size checks) | ✅ Done, unit-tested |
| Hot reload, fallback to the previous theme on errors | ✅ Done, unit-tested |
| Bar modules: logo menu, active app, clock, volume, network, battery, spacer, show desktop | ✅ Done. Status icons use Windows glyphs unless the theme gives its own images |
| Dock: pinned and running apps, live updates, system or theme icons, click to open or switch | ✅ Done |
| Dock: hover magnification, context menu, drag to reorder, separators, auto-hide, saved pinned apps | ✅ Done (drag still to be tried by hand) |
| Wallpaper, accent color, light/dark from the theme, with restore | ✅ Done: each one from the theme or the system, snapshot before the first change, byte-for-byte restore tested |
| A polished look: highlights, themed menus, dock labels, launch bounce, stretching dock | ✅ Done (Phase 6a) |
| A real default theme, **Aqua** (macOS-like, original artwork, light and dark) | ✅ Done, used when no theme is chosen |
| Profiles, Veneer menu (bar and notification area), start with Windows | ✅ Done (Phase 7a) |
| Settings window: profiles, theme install, your values with "reset to theme value", Windows choices, diagnostics; English and Italian | ✅ Done (Phase 7b) |
| First-run import of the taskbar's pinned apps (Store apps included, no duplicates) | ✅ Done (Phase 7c) |
| Settings window polish and Veneer's own window frame (title bar, caption buttons, snap layouts kept) | ✅ Done (Phase 7d) |
| Two bundled themes with very different layouts: Aqua (menu bar + dock) and Strip (one floating taskbar-like bar) | ✅ Done (Phase 8a) |
| Icon conversion tool (SVG → PNG with an exe map) and visual fidelity pass | ✅ Done (Phase 8b) |
| More dock items: Downloads, Recycle Bin (empty/full, drop files on it), one dot per window and a window list | ✅ Done (Phase 8c) |
| Reduced effects (no blur while Windows transparency effects are off or energy saver is on) and a stall watch in the log | ✅ Done (Phase 9a) |
| Stress test, measured performance (see [Performance](#performance)) | ✅ Done (Phase 9b) |
| Taskbar habits: auto-hide with a slide for bars and dock, show desktop (screen corner and a bar module), clock → notifications and calendar, status icons → Quick Settings, click the app in front to minimize it, middle click for a new window | ✅ Done (Phase 9d) |
| First release: a self-contained zip built by GitHub Actions from a version tag | ✅ [v0.1.0](https://github.com/Mynamesdsuper/veneer/releases/tag/v0.1.0), 2026-12-03; [v0.2.0](https://github.com/Mynamesdsuper/veneer/releases/tag/v0.2.0), 2026-12-04; [v0.2.1](https://github.com/Mynamesdsuper/veneer/releases/tag/v0.2.1), 2026-12-04 |
| Update check (off by default, once a day) and signed automatic install (only on "Restart to update", the old version comes back if the new one fails) | ✅ In 0.2.0 (signed with the author's key). Checked for real: 0.2.0 updated itself to 0.2.1 on the author's PC; the way back (old version restored) only in a sandbox. 0.1.0 has no updater: install 0.2.x by hand once |
| Background apps: a bar module that opens the apps' notification-area icons as tiles, a list or a grid, and passes clicks to them | ✅ Done (block 10b): a separate tray host process, no code in other apps. Taskbar restore checked with the host running (exit, kill, host killed, Explorer restart) |
| Identity: Veneer's own look for its windows and icons (glass with a calm tone, logo, Nunito), chosen in Settings › General › Appearance | ✅ Done. Text contrast checked by unit tests for every style, tone and mode |
| Bar widgets: date and time, Focus timer, note, quick toggles, photo, and battery or clock as tiles; a widget catalog, a panel that comes out of the bar in its glass, to drag them into a bar, move, resize and remove them, saved per profile | ✅ In the app (blocks 11 and 11b). The catalog's edits, the saved layout and the in-place bar update are checked by self-tests; the panel was checked on screen; dragging with the mouse still to be tried by hand |
| Desktop widgets: date and time, weather and Focus as glass cards on the desktop, dragged, sized and removed by the user (snap guides or a grid, mouse or keyboard), saved per profile | ✅ In the app (block 12), not released yet. Primary monitor only. Dragging, the grid, Win+D, the weather city and Focus tried by hand; the weather after sleep, an Explorer restart and 125% scaling with cards still to be tried |
| Glass lens: clear glass that bends what is behind it, with a light that follows the pointer, for desktop widgets, bars, the dock and Veneer's own windows. Each has its switch, and ten values can be changed live in Settings | ✅ In the app (block 13), not released yet. On the primary monitor. Tried on one PC with one graphics card; HDR, two graphics cards and Windows before 24H2 are not verified |
| Multi-monitor, ARM64 | ❔ Not verified yet (display scaling checked at 125%) |

✅ done · ⚠️ partly done · 🧪 proven in a spike, not in the app yet · ⏳ planned · ❔ not verified

## Why Veneer

Most Windows customization tools either restyle one piece (a dock, a bar) or ship a single fixed look.
Veneer is built around a different idea:

- **Themes control layout, not just colors.** A theme can be a top menu bar plus a bottom dock, one
  slim bar on the left, or anything in between, all without touching code.
- **Your tweaks live on top of the theme.** Change the icon size, pin apps, recolor a bar: your
  changes are stored separately, so switching or updating a theme never wipes them.
- **Profiles.** Save a whole setup (theme, variant, your tweaks, which Windows settings to apply) and
  switch between setups in one click, for example *Work* and *Gaming*.
- **Themes are data, never code.** A theme is a `theme.json` plus images and fonts. Installing a theme
  from a stranger cannot run anything on your PC.
- **Always reversible.** The Windows taskbar comes back when Veneer exits, even after a crash. Every
  Windows setting a theme changes (wallpaper, accent color, light/dark mode) can be restored to what you had.

## Is it safe?

A fair question for anything that hides your taskbar. You do not have to trust the author: the code is MIT and
every claim below can be checked in it.

- **No network unless you turn it on.** No telemetry, no accounts. There are only two connections, the update check and
  the weather, both off by default (Settings › General).
- **The update check:** at most once a day, or when you press "Check now", Veneer asks
  `api.github.com/repos/Mynamesdsuper/veneer/releases/latest` for the newest release. The request carries nothing but
  the User-Agent `Veneer/<version>` (GitHub sees your IP address, as with any web request). A newer version only
  shows a notice. If the release is signed with the author's key, Veneer then downloads it from GitHub (the zip and its
  `.sig`) and checks the signature before unpacking anything; it installs only when you pick "Restart to update", and
  puts the old version back if the new one does not start. An unsigned or changed release is never installed.
- **The weather**, only after you turn it on for a weather card: Veneer sends the city name you type and the app's
  language to `geocoding-api.open-meteo.com`, then every 30 minutes, and when the PC wakes up, that place's position and
  °C or °F to `api.open-meteo.com`. Nothing else but the User-Agent `Veneer/<version>` (Open-Meteo sees your IP address, as with any
  web request). [Weather data by Open-Meteo.com](https://open-meteo.com/), licensed under
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/); temperatures are rounded.
- **No administrator rights.** Veneer runs as your user. No services, no drivers, no scheduled tasks.
- **Nothing inside other apps.** Veneer never loads code into other processes and never reads other apps' menus.
  It only lists their windows and reads the apps' names, icons and window titles, to show them in the dock and the bar.
- **The glass lens needs a picture of what is behind it.** Desktop widgets (on at first, once you add one) take it from the
  desktop only: wallpaper and icons, no app windows. Bars, the dock and Veneer's own windows (off until you turn them on in
  Settings › Customize) take it from the primary screen, so with whatever is open there. The picture stays on the
  graphics card, is replaced by the next one, and is never saved or sent. While a lens shows, Veneer also follows
  where the mouse pointer is, for the light on the rim. Bars, the dock and Veneer's windows with the lens on do not appear in
  screenshots, recordings and shared screens, except a window that lies under other Veneer glass.
- **Your files stay where they are.** The dock's Downloads item reads the names of the newest files only when you
  click it. The Recycle Bin item empties the bin only through Windows' own confirmation, and files dropped on it go
  to the bin, never deleted for good.
- **Themes cannot run code.** A theme is JSON plus images and fonts. Paths must stay inside the theme folder (no
  `..`, absolute paths or links), only known file types are read, and `.zip` installs are checked for size and
  zip-slip.
- **What it changes, and how it gives it back:**
  - The taskbar: auto-hide plus hidden, restored on exit, crash, kill (by a watchdog process), Explorer restart,
    next start and power loss. **Ctrl+Alt+Shift+F12** ends Veneer and restores the taskbar if it ever hangs.
  - Wallpaper, accent color and light/dark mode, only if the theme asks and you allow each one: a snapshot is saved
    before the first change, and "Restore original Windows settings" puts back exactly what you had.
  - Start with Windows: one entry under `HKCU\...\Run`, off by default.
  - Only your user's registry hive (`HKCU`) is written. Veneer's own files live in `%APPDATA%\Veneer`.

## Testing and stability

- **858 unit tests** for the theme engine, overrides, profiles, layout, dock logic, widgets, glass, weather and file safety, run by CI on
  every push.
- **Every exit path of the taskbar** was tested on a real PC: normal exit, unhandled exception, `FailFast`,
  `taskkill /f`, "End process tree", Explorer restart. The results are in [docs/decisions.md](docs/decisions.md).
- **Windows settings restore** is checked value by value against a record taken before each real run (0 differences
  expected).
- **A self-test mode** drives the real app (menus, dock hover, profile and theme switches, settings pages,
  screenshots) without simulated input, so visual checks can be repeated.
- **A 15-minute stress test** opens, minimizes, restores and closes 1,350 windows while the dock follows, and checks
  that memory, handles and GDI/USER objects stay flat ([tools/perf](tools/perf/README.md)).
- **A code review at the end of every phase**, with the fixes listed in [docs/decisions.md](docs/decisions.md).
- **Known gaps:** multi-monitor, ARM64 and logoff with the taskbar hidden are not verified yet; display scaling
  was checked at 125% only. Drag to reorder still needs a test by hand.

## Performance

Measured with [tools/perf](tools/perf/README.md) on a Release build, Aqua theme, taskbar hidden, on one PC: AMD Ryzen
5 5600X (12 logical processors), 32 GB RAM, Windows 11 26H2 build 26300, one 1920×1080 display at 100%. CPU is the
share of the whole machine, as Task Manager shows it. Start-up (the first 10 seconds) is left out of the CPU figures.

| | At rest (10 min) | Stress (15 min, 1,350 windows) |
|---|---|---|
| CPU, average | 0.006% | 0.023% |
| CPU, highest one-second sample | 0.52% | 1.83% |
| Private memory | 86–89 MB | 93–106 MB |
| Handles / GDI objects / USER objects | about 1,040 / 78 / 50, flat | about 1,020 / 78 / 49, flat |
| UI thread stalls (1 s or more) | 0 | 0 |
| Watchdog process | 0.00% CPU, 8.5 MB private | same |

- **Memory under stress** rose from 93 to 106 MB in 15 minutes. That is .NET garbage not collected yet, not a leak:
  in a Debug run with a full collection forced at minutes 2, 7 and 11, the managed heap stayed at 3 MB and the
  private memory at 91–92 MB.
- **First use costs memory once**: the first dock magnification adds about 50 MB and the first menu about 16 MB
  (WPF builds its drawing resources). After that, 90 more magnifications and menus kept it within 160–168 MB.
- **Dock magnification** draws at 77–79 frames per second; the slowest frame took 27–38 ms (Debug build).
- Working set (what Task Manager shows as "Memory") is larger, about 150–175 MB, because it counts shared WPF and
  .NET libraries.
## Roadmap

| Phase | Scope | Status |
|---|---|---|
| 1 | Repository skeleton, CI | ✅ |
| 0 | Technical spikes: blur, app bars, taskbar safety, accent API | ✅ |
| 2 | Theme engine and personalization layers | ✅ |
| 3 | Layout engine, bars and their modules | ✅ |
| 4 | Dock | ✅ |
| 5 | Windows settings from themes (wallpaper, accent, light/dark) with restore | ✅ |
| 6 | Look and feel: what the engine can draw, and a real default theme | ✅ |
| 7 | Profiles, settings window, tray, theme install, start with Windows | ✅ |
| 8 | Bundled themes | ✅ |
| 9 | Polish, reduced effects, stability checks, documentation, first release | ✅ |

**Later:** more widgets for the desktop (calendar, battery, photos) and the bars, a launcher,
live window previews, a live theme editor, an in-app theme gallery, automatic profile switching, accent color from
the wallpaper, full multi-monitor support. Every feature, phase by phase, with its checkbox:
[docs/roadmap.md](docs/roadmap.md).

## Install

1. Download `Veneer-<version>-win-x64.zip` from the [latest release](https://github.com/Mynamesdsuper/veneer/releases/latest).
   Nothing else is needed: the .NET runtime is inside the zip.
2. Optional: check the file. `Get-FileHash Veneer-<version>-win-x64.zip -Algorithm SHA256` in PowerShell must print
   the same hash as the `.sha256` file next to the zip on the release page.
3. Unzip it anywhere (for example `%LOCALAPPDATA%\Programs\Veneer`) and run `Veneer.App.exe`. An automatic update
   keeps files of your own in that folder, but replaces Veneer's: to change a bundled theme, work on a copy of it.

The exe is not code-signed, so the first start shows Windows SmartScreen ("Windows protected your PC"). Choose
**More info › Run anyway**, or build it yourself (see [Build](#build)).

To remove Veneer: if you let a theme change the wallpaper, accent color or light/dark mode, use **Settings ›
General › Restore original Windows settings** first; turn off "Start with Windows" on the same page; quit; then
delete the folder and `%APPDATA%\Veneer`.

## Requirements

- Windows 11 (22H2 or later). Windows 10 is not supported.
- To build: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

## Build

```powershell
git clone https://github.com/Mynamesdsuper/veneer.git
cd veneer
dotnet build
dotnet test
dotnet run --project src/Veneer.App                          # the active profile (Aqua at first)
dotnet run --project src/Veneer.App -- --theme <theme folder>  # one theme, profiles off
```

While Veneer runs, **Ctrl+Alt+Shift+Q** quits and gives the taskbar back. **Ctrl+Alt+Shift+T** restores the
taskbar without quitting, and **Ctrl+Alt+Shift+P** switches to the next profile. The logo menu's **Veneer ›**
item (or Veneer's icon in the notification area) switches profile and theme, opens **Veneer Settings…**, turns on
starting with Windows, and quits. If Veneer ever hangs, **Ctrl+Alt+Shift+F12** ends it and restores the taskbar. By hand:
`Veneer.App --restore-taskbar`, and `Veneer.App --restore-windows-settings` for the wallpaper, accent color and
light/dark mode.

## Repository layout

```
src/
  Veneer.Core/      Theme model, parser and validator, personalization merge, profiles, layout logic.
                    No WPF or Win32 dependencies, fully unit-tested.
  Veneer.Interop/   Thin Win32 layer: window tracking, app bars, taskbar, wallpaper, accent, light/dark.
  Veneer.App/       WPF application: bars, dock, modules, settings window, tray icon.
tests/
  Veneer.Core.Tests/
themes/             Themes shipped with Veneer (original assets only).
tools/              Developer tools (icon conversion, theme art). Never used by the theme loader.
docs/
  theme-format.md   How to write a theme.
  roadmap.md        Full plan with a checklist of every feature.
  decisions.md      Technical decisions and spike results.
spikes/             Phase 0 throwaway code (not in the solution, not built by CI).
```

## Themes

A theme is a folder (or `.zip`) with a `theme.json` and an `assets/` folder. See
[docs/theme-format.md](docs/theme-format.md) (schema version 1).

Community themes must respect the licenses of the assets they use. Veneer only ships original assets
or assets with a compatible, declared license.

## Contributing

The project is not ready for contributions yet. Issues with ideas and feedback are welcome.

## License

[MIT](LICENSE): use, change and share the code freely, keeping the copyright notice.

The bundled themes use original assets only. Assets in your own themes (icons, fonts, wallpapers) keep their own
licenses.

Veneer is an independent project. It is not affiliated with, endorsed by or sponsored by Microsoft or
Apple. Windows is a trademark of Microsoft Corporation; macOS is a trademark of Apple Inc.

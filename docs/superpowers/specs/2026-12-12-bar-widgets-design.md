# Bar widgets: design

Date: 2026-12-12. Roadmap section "Bar widgets" (first part: local widgets and the user-built bar). Desktop widgets are
the next block and reuse what this block builds.

## Intent

Until now the theme decides everything that is in a bar. The author wants every user to be able to build Veneer the
way they like ("vorrei che ognuno potesse personalizzare veneer come meglio crede"). This block gives users a widget
catalog: a window that opens above the bar, from which they drag widgets into their bars and arrange them, like the
author's reference picture of a bottom bar made of rounded tiles (battery, note, Focus timer, quick toggles, date and
clock, photo). The picture is inspiration for the result, not a look to copy.

## Goals

- **Widget catalog** (author's choice): a window above the bar listing the available widgets. The user drags a widget
  into a bar, where they want it. While the catalog is open the user can also move widgets inside the bars and drag
  one out to remove it.
- Every bar accepts widgets: the top bar and bottom bars. The dock does not (dock widgets are a later block).
- The catalog holds the new widgets **and the existing modules** (clock, volume, network, battery, tray, show desktop,
  apps, active app, logo menu, spacer), so a user can rebuild a theme's bar completely.
- New local widgets (author, 2026-12-12: "iniziamo con i locali"):
  - **Date and time**: weekday, date, time, as one tile.
  - **Focus** (Pomodoro): round counter (`1/4`), time left, skip and play/pause; marked while running.
  - **Note**: a Veneer note, edited in a small panel from the widget.
  - **Quick toggles**: Wi-Fi and Bluetooth on/off, airplane mode.
  - **Photo**: pictures from a folder the user picks, changing every so often.
  - **Battery**: the existing module gets the tile form; not offered on PCs without a battery.
- Each widget has sizes (small, medium, large where it makes sense), picked in the catalog and changeable later.
- Thin bars (the 28 px top bar) show each widget in a **compact one-line form** (`▶ 25:00`); tall bars show the
  **tile form**.
- The user's layout is saved in the profile, like the other user overrides. "Reset to the theme's bar" brings the
  theme's own layout back.

## Non-goals (this block)

- Desktop widgets (next block).
- Online widgets: weather, AI plan usage, GitHub, finance, social counts, anything that needs the network or an
  account. Veneer makes no new network call in this block.
- Calendar events (Windows' appointment API needs package identity), todos, screen time, folder tiles: later, through
  the same catalog.
- Dock widgets, widgets made by third parties, widgets inside themes as code.

## Anti-goals

- A theme switch or update that wipes a user's layout. Overrides are never deleted (existing rule).
- Widgets that cost CPU while nothing changes. Idle stays ~0%: no timer runs unless a widget is showing something
  that moves (a running Focus timer, the minute of the clock, the photo interval).
- A widget that reads other apps' data (their notes, their files) or pixels.
- A squeezed, unreadable bar: a widget that does not fit is refused, not crushed.
- The UI thread waiting on the disk (note saves, photo folder scans and image decoding run off the UI thread).

## Constraints

- Themes stay data only; widgets are built into Veneer. A theme only places widgets and styles them.
- Values that make a theme look like something (tile color, radius, widths per size) come from the theme, with
  documented fallbacks for themes that set none.
- Layers stay theme → variant → user overrides; surfaces match by `id`. Module lists in overrides are replaced as a
  whole (`docs/theme-format.md`, merge rules).
- Veneer's own windows (the catalog) use the Identity look (`VeneerWindow`, glass + tone). What lands in the bar uses
  the theme's look.
- Cheap fallback for costly effects: the catalog's open/close animation is instant under reduced effects.
- Texts in English and Italian (`Strings.resx`, `Strings.it.resx`); the voice rules from the Identity block.

## Approaches

1. **Widgets are bar modules** (chosen by the author, 2026-12-12). New modules next to the existing ones in
   `Modules.Factories`; the catalog writes the user's module lists of a bar into the profile's `overrides.json`.
   Reuses theme layering, profiles, Settings and the tile style (`ModuleStyle.background`/`cornerRadius`, from Strip).
   Cost: once the user edits a bar, that bar's module lists are the user's; a later theme update that adds a module
   to that bar is not seen until "Reset to the theme's bar".
2. A new surface type only for widgets. Rejected: duplicates most of the bar, widgets could not go in the top bar,
   every theme would need to add it.
3. Editing in place without a catalog (iPhone-style jiggle and "+"). Not what the author asked for: they want the
   catalog window.

## Design

### Where a layout lives

- A user layout is the bar's `start`, `center` and `end` lists in the profile's `overrides.json`, under the bar's
  surface `id`, written with `OverridesFile.TrySetSurfaceValue`. On the first edit of a bar, all three lists are
  copied from the theme with its variant applied, **before token resolution** (raw entries with their `$tokens`,
  styles and options), and edited from then on. Raw tokens keep the user's bar following light/dark (Strip's `$logo`
  and `$tile` change per variant). *(Builder-check call.)*
- Today an unknown token in the overrides makes the loader drop the **whole** overrides file
  (`ThemeLoader`: "when the overrides break the load, the theme loads without them"). A copied entry whose token a
  later theme version no longer has would lose every customization. So the loader gets a narrower fallback for module
  entries that come from overrides: an unknown token there is a warning, and that entry's `style` (or the option
  holding the token) is dropped; the rest of the overrides still apply. *(Builder-check call.)*
- "Reset to the theme's bar" removes the three keys for that surface; the theme's lists apply again.
- Switching theme keeps the layout in the file. It applies again whenever a theme with the same surface `id` is used
  (the existing orphan rule; Settings already lists orphaned overrides).
- New entries carry `"module"`, `"size"` and an `"id"` made when the widget is added (short random string, unique in
  the profile), so two notes or two photo widgets keep separate state.

### Widget state

- `profiles\<name>\widgets.json`, keyed by widget `id`: note text, photo folder, Focus durations and the end time of
  a running round (so a restart continues it). Written with `AtomicFile`, off the UI thread, after a short debounce.
- Not part of the theme and not in `overrides.json`: it is user data, and the photo folder is an absolute path,
  which theme files must never contain.
- When a widget is removed, its state is removed too. Removing a `note` that has text, and "Reset to the theme's
  bar" when it would remove such a note, first ask for confirmation (Veneer's own dialog), naming what is lost.
  Photo folder and Focus settings go without asking. *(Builder-check call.)*
- Stateful widgets (`note`, `photo`, `focus`) placed by a **theme** must carry an `id` in the entry (same pattern as
  user ids); without one the binder warns and skips the entry. *(Builder-check call.)*

### Theme format

A bar gets an optional `widgets` object:

- `style`: a module style (background, cornerRadius, padding, foreground, text) applied to widgets whose entry has no
  `style` of its own.
- `sizes`: tile widths `small`, `medium`, `large` in device-independent pixels.
- `active`: the color that marks a running Focus timer (and later other "on" states).

All optional. Fallbacks are documented in `docs/theme-format.md`. Aqua and Strip get their own values, recorded in
`docs/decisions.md` (they extend each theme's existing `$tile` and radius).

The tile height is the bar's thickness minus its padding. The compact one-line form is used when two text lines do not
fit in that height at the widget's font size: computed from the text, not a fixed number.

The tile form and `widgets.style` apply **only to entries that have a `size`** (the new widgets, and `battery` or
`clock` when the user picked a size for them). Entries without `size`, which is every module in today's themes, keep
exactly today's look, so no existing theme changes on update. Variable-width modules (`apps`, `tray`, `active-app`,
`logo-menu`, `spacer`) have no sizes. *(Builder-check call.)*

Widgets go only in **horizontal bars** (top and bottom) in this block. On left and right bars the catalog is not
offered and a sized entry is skipped with a warning. *(Builder-check call.)*

Overflow: the fit check at drop time counts the bar's current content (running apps included). If the bar overflows
later (more apps start), the existing bar behavior applies unchanged; this block does not add a runtime overflow rule.
*(Builder-check call.)*

### The catalog

- Opens from: the bar's right-click menu ("Edit widgets…", on the bar background and on every module) and Settings ›
  Customize. Closes with its close button, Escape, or a click on "Done".
- A `VeneerWindow` placed just above (or below, for a top bar) the bar it was opened from, on the same monitor.
- Content: widget previews drawn with the target bar's theme style, so they look as they will in the bar; a size
  choice per widget (small, medium, large); "Reset to the theme's bar".
- Drag and drop with WPF `DragDrop` between Veneer's own windows (same process; the dock's file drop already shows bar
  and dock windows accept drops despite `WS_EX_NOACTIVATE`). Drop zones are each bar's start, center and end groups;
  an insertion mark shows where the widget will land.
- While the catalog is open, widgets in the bars can be dragged to a new place or out of the bar (removed), and their
  right-click menu has Small / Medium / Large and Remove (flat items: themed menus have no submenus).
- A drop that does not fit in the bar is refused with a short message in the catalog.
- One-instance modules (logo menu, active app, apps, tray) are offered once per bar: shown as already placed when
  the bar has one.
- Auto-hiding bars stay shown while the catalog is open (as they do while a menu is open).
- Keyboard: catalog items are focusable; Enter adds the widget at the end of the bar. The catalog also lists the
  bar's current items as a row of chips; arrow keys move the focused chip, Delete removes it. No mouse is needed to
  build a bar.
- A drop is visible in the bar within about one second (a rebuild of that bar from the reloaded theme is fine if it
  does not flash).

### The widgets

| Widget | Tile form | Compact form | Click | Notes |
|---|---|---|---|---|
| `date-time` | weekday (accent color), date, large time | `ven 2 ott 21:50` | Windows notifications and calendar (as `clock`) | Formats from options; minute timer only. |
| `focus` | `Focus 1/4`, `25:00`, skip, play/pause; marked with `active` while running | `▶ 25:00` | play/pause | Defaults 25 min focus, 5 short break, 4 rounds; presets in its menu (25/5, 50/10). Ticks once a second only while running. At the end of a round: a Veneer notification (`TrayIcon.Notify`). |
| `note` | first line bold, next lines | first line | opens a small panel with a text box | Saved per widget `id`; plain text; size limit (64 KiB). |
| `quick-toggles` | Wi-Fi, Bluetooth, airplane buttons | icons only | toggles the radio | Wi-Fi and Bluetooth through `Windows.Devices.Radios` (check first, see Testing). Airplane mode has no public API: the button opens `ms-settings:network-airplanemode`. Right click opens the matching Windows settings page. |
| `photo` | the picture, cropped to fill | not offered in thin bars | opens the picture in the Windows viewer | Folder chosen by the user (right click › "Choose folder…"). Top folder only, `.jpg .jpeg .png .bmp`, at most 500 files listed; decoded at tile size off the UI thread; changes every 10 minutes by default. |
| `battery` | large percent, charging mark | as today | Quick Settings | Existing module, tile form added. |

Existing modules keep their current look in compact form; in the tile form they use the bar's `widgets.style`.

### Placement in the code

- `Veneer.Core`: layout edits (insert, move, remove, size change on the three lists, first-edit copy, reset), the
  widget id, the Focus timer state machine (pure, with an injected clock), photo list ordering, the compact-or-tile
  decision, the `widgets` theme options in `ThemeBinder` / `ThemeModel`, `widgets.json` read/write. All with xUnit
  tests.
- `Veneer.Interop`: radios (Wi-Fi, Bluetooth) behind an interface.
- `Veneer.App`: the widget views (each a plain `FrameworkElement` that takes a size and a style, not tied to
  `BarWindow`, so desktop widgets can reuse it), the catalog window, drag and drop, menus, strings.

### Radios are the user's choice

A click on Wi-Fi or Bluetooth in `quick-toggles` is the user's own action, like the same button in Windows' Quick
Settings. Veneer does **not** snapshot or restore radio state, on exit or through "Restore original Windows
settings" (author, 2026-12-12). The snapshot-and-restore rule keeps applying to changes Veneer makes on its own for
a theme (wallpaper, accent, light/dark, taskbar, autostart).

## Testing

- Core tests for everything listed above.
- First task: check that `Windows.Devices.Radios` can turn Wi-Fi and Bluetooth on and off from Veneer (unpackaged
  desktop app) on the author's PC, and that the previous state comes back. If it cannot, the toggles open the Windows
  settings pages instead, and the author is told.
- Debug self-test steps for the catalog (open, add, move, remove, size, reset, screenshot) so it can be checked in the
  sandbox (`VENEER_HOME`) without real input.
- Hand tests by the author: drag and drop feel, the look in Aqua and Strip, Focus notification, toggles, a photo
  folder, a theme switch and back keeping the layout.

## Left to the builder

- Exact catalog layout and the look of the insertion mark, within the Identity rules.
- How the bar rebuild after a drop avoids flashing.
- Fallback values for `widgets` when a theme sets none (documented in `docs/theme-format.md`).
- How the photo widget picks the next picture (random without repeats is fine).
- The widget id format.

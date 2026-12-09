# Background apps panel: design

Date: 2026-12-09. Block 10 of the roadmap ("Background apps"). Spike 10a results: `docs/decisions.md`,
"2026-12-09: Background apps, spike 10a", code in `spikes/TrayHost`.

## Intent

While Veneer runs, the Windows taskbar is hidden, so the icons that background apps put in the notification area
(WhatsApp, Discord, Steam, PowerToys, Everything...) are out of reach. The author wants them back inside Veneer, in a
panel that looks better than Windows' own overflow ("still bland" was the verdict on the spike's plain panel).

## Goals

- A bar module `tray`: a chevron that opens a panel with the visible notification icons of all apps.
- Left click, right click and double click reach the app exactly as from the taskbar (sequences measured in 10a).
- Three panel layouts, all built: **tiles**, **list**, **grid**. The theme picks the default, the user can change it
  in Settings › Customize (author, 2026-12-09).
- Tiles show the **program's large icon** (sharp, like the dock); when the app changes its small icon (unread dot,
  recording mark), that live small icon is shown in the tile's corner (author, 2026-12-09).
- Styled by the theme with the existing pop-up style (`menu`), like Veneer's other menus.
- Nothing is lost if Veneer or the host quits or crashes: Explorer always has every icon.

## Non-goals (this block)

- Icons shown directly in the bar (Windows' "promoted" icons). Later.
- Reading the apps' menus, drawing balloons or toasts (Explorer keeps showing notifications), hover cards
  (`NIN_POPUPOPEN`), reordering or hiding single icons, multi-monitor.

## Anti-goals

- Code in other processes, hooks inside other apps, reading other apps' pixels.
- Breaking Explorer's taskbar, app bars or notifications; making apps retry (Everything did, in 10a).
- Anything that could stop the Windows taskbar from coming back.
- Veneer's UI thread waiting on the host, the disk or another process.

## Constraints from the spike

- The `Shell_TrayWnd` that receives the icons must live in a **separate process**: app bar answers come back empty
  when the caller is the process that owns it, and Veneer's bars use `SHAppBarMessage`.
- Veneer's taskbar code (`Veneer.Interop/Taskbar.cs`: hide, re-hide on show, restore, auto-hide state) finds
  `Shell_TrayWnd` with `FindWindow`, which would now return the host's window. It must find **Explorer's** window.
- The host's `TaskbarCreated` broadcast must not look like an Explorer restart to Veneer.
- An add that Explorer refuses must be answered "yes". GUID icons send `hWnd` 0 in later calls: keep the known one.
- Apps send icons of mixed sizes (16, 32, 51 px): copy at once, draw at one size.
- First place in z-order is retaken on WinEvents, never by polling.

## Approaches

1. **A second `Shell_TrayWnd` in a separate host process** (chosen). Proven by 10a: full icons, real clicks, Explorer
   untouched, nothing lost on a crash. Costs a second process and a small message protocol.
2. The same window inside Veneer. Rejected: breaks Veneer's own app bar calls (10a).
3. UI Automation on Explorer's hidden taskbar. Rejected: no icon images without reading pixels, and clicks would be
   aimed at a taskbar that is not on screen.

## Design

### Processes

- **Host**: `Veneer.App.exe --tray-host <veneer pid> <veneer message hwnd>`. No WPF, a plain message loop. Owns the
  hidden topmost `Shell_TrayWnd`, forwards every `WM_COPYDATA` to Explorer with `SendMessageTimeout` (4 s,
  `SMTO_ABORTIFHUNG`), keeps the icon list, broadcasts `TaskbarCreated` once at start, retakes first place on
  WinEvents (foreground changes; show/hide/reorder events of Explorer's process). It quits when Veneer's process ends
  (a wait on the process handle, no polling) or when Veneer tells it to.
- **Veneer** starts the host only while at least one bar has a `tray` module, and stops it when none has. If the host
  exits unexpectedly, Veneer restarts it, at most 3 times in 10 minutes; after that the panel says the background
  apps are not available. Veneer never waits for the host on the UI thread.

### Host → Veneer

- The host sends Veneer `WM_COPYDATA` with its own small, versioned format: per icon a key (GUID, or window + id),
  the app's window, id, callback message, version, tooltip text, hidden flag, process id, and the small icon as
  BGRA pixels at one size (the system small-icon size at Veneer's DPI). Updates are coalesced (100 ms) and an icon's
  pixels travel only when they change (some apps resend the same icon every second).
- Veneer accepts these messages only from the host's process (checked from the sender window), parses them with
  hard limits (icon count, text length, pixel size) and never throws into native code.

### Icons and names

- **Small icon** (list, grid, tile corner): the app's own tray icon, as received.
- **Large icon** (tiles): theme `iconOverrides` (`exe:` / `aumid:`) and `iconFolder` first, then the program's icon from
  its process (exe path, or the package for Store apps) through the same loader as the dock; the small icon only when
  neither exists.
- **Live mark** (tiles): the corner shows the small icon when its pixels differ from the first small icon the app sent
  for that entry. An app that resends the same image shows no mark.
- **Name**: the program's name, as the dock names apps. **Second line**: the tooltip text, when it says more than the
  name.

### The module and the panel

- Module `tray` in a bar: a chevron glyph in the text color, or the theme's `icon`. A click opens or closes the panel.
  The panel opens away from the bar's screen edge, aligned to the chevron, kept on screen.
- The panel uses the theme's `menu` pop-up style (background, border, blur, corner radius, padding, highlight, font);
  without one, colors like Windows 11's menus in the current light/dark mode (builder's call: the panel is a Veneer
  window, not a native menu, so it imitates that look).
- Layouts: **tiles** (tiles of large icons, name and tooltip of the hovered tile under the grid), **list** (one row per
  app: small icon, name, tooltip line), **grid** (small icons only, the name as a tooltip). Hidden icons
  (`NIS_HIDDEN`) are left out. An empty list shows one quiet line.
- Clicks: left click, double click and right click post the measured sequences after
  `AllowSetForegroundWindow(app pid)`. The panel closes after a left or double click, and when it loses activation
  (the app's menu or window taking over closes it).
- Keyboard: arrows move, Enter = left click, Shift+F10 or the Menu key = right click, Esc closes.
- Opens with a short fade and slide; with reduced effects it simply appears.

### Theme and settings

- Module options: `layout` (`tiles` | `list` | `grid`, default `tiles`), `columns` (tiles 4, grid 6),
  `iconSize` (tiles 32, list 20, grid 16), `icon` (chevron image).
- The user's choice is a bar field, `trayLayout`, written to the profile's overrides like other bar values, so it
  survives theme switches and shows its origin with a reset in Settings › Customize ("Background apps panel").
- The module goes into Aqua, Strip, the built-in fallback theme and the author's local Golden Gate theme, next to the
  status modules.

### Taskbar safety

- One helper in Interop finds Explorer's `Shell_TrayWnd`: the window of that class owned by the shell's process
  (`GetShellWindow`'s process), never the host's. Every `Shell_TrayWnd` lookup in `Taskbar.cs` goes through it, the
  watchdog and the start-up restore included.
- Veneer treats `TaskbarCreated` as an Explorer restart only when Explorer's `Shell_TrayWnd` handle changed.
- Hand and real-system checks before the commit: restore with the host running, Explorer restart with the host
  running, host killed, Veneer killed.

## Testing

- Core unit tests: payload parsing (offsets, sizes, bad input), the icon list rules (add, modify, delete, version,
  GUID with `hWnd` 0, hidden, refused adds), click sequences per version, the host→Veneer format (round trip, limits),
  the live-mark rule.
- Self-test steps (sandbox): open the panel, switch layout, screenshot the panel, count icons.
- The author by hand: clicks in each layout, an app run as administrator, a notification balloon, the look.

## Left to the builder

- Exact defaults for sizes and columns, the chevron glyph, animation timings within the existing ones.
- The wire format's details, within the limits above.
- Where the panel sits on a bar at the left or right screen edge.

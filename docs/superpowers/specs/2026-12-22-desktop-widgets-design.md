# Desktop widgets: design

Date: 2026-12-22. Block 12 (roadmap "Desktop" › "Desktop widgets"). Spike 12a proved the window recipe
([decision](../../decisions.md#2026-12-22-desktop-widgets-spike-12a)). Designed with the author over browser mockups
(local, `.superpowers/brainstorm/24-1797974334`, not committed).

## Intent

The author wants a glance at the PC when it starts: **the time, the weather and the Focus timer**, on the desktop,
before any app covers it ("Quando accendo il PC, per vedere ora, meteo e timer Focus"). Later the apps cover the
desktop and that is fine; Win+D shows the widgets again.

Every user builds their own desktop: there is **no preset layout**. Each widget is its own card, placed wherever the
user drops it ("vorrei che le posizioni fossero personalizzabili come si vuole senza averne una settata").

## Goals

- Desktop widgets, one card per widget, each placed, sized and removed by the user, saved per profile.
- Three widgets in this block: **date and time**, **weather** (new), **Focus**.
- Sizes: **small** (square), **medium** (twice as wide), **large** (big square), with the contents below. Date and
  time has small and medium only.
- Free placement with **snap guides** (default) and an **invisible grid** the user can turn on instead.
- Widgets are added from the **same widget catalog as the bars**, which gets a "Desktop" tab.
- The catalog opens as the **bar's glass stretching out of the bar** (for bar editing too).
- The look comes from the theme. Bundled themes (Aqua, Strip, the built-in fallback) style the desktop widgets.

## Non-goals (this block)

- Note, photo, quick toggles, battery on the desktop (the catalog's Desktop tab offers only the three widgets).
- Weather in the bars (a later "weather line").
- More than the primary monitor; virtual desktops.
- Calendar and the Glassline-style today panel.
- Liquid glass (the author has new references; they go into the Identity polish block, which upgrades the shared
  glass for bars, dock and widgets at once).
- A Frutiger Aero-style bundled theme: after the stable release (author, 2026-12-22). It will need a gradient fill and
  a gloss effect in the theme format, original art and a name of its own.

## Anti-goals (a failure even if it works)

- Widgets covering apps outside edit mode and Win+D.
- Any code in Explorer or in another process, or `SetParent` into Explorer's windows. (So: no item in the desktop's
  right-click menu, which belongs to Explorer.)
- Network traffic the user did not turn on. The README promises "no network unless you turn it on".
- Idle CPU above ~0%: no polling; the clock repaints once a minute, Focus once a second only while it runs.
- A preset arrangement that the user has to undo.

## Constraints (from CLAUDE.md and earlier blocks)

- Themes are data only; values that make a theme look like something go in the theme.
- The UI thread never waits for the disk, the registry, the network or another process.
- Reduced effects (transparency off, energy saver, a full-screen app in front): plain backgrounds, no animations.
- Per-monitor DPI v2. Text on glass needs measured contrast (Identity rule): measure, note it in `decisions.md`.
- `Veneer.Core` holds all testable logic (parsing, geometry, snapping) with xUnit tests; Win32 only in
  `Veneer.Interop`.

## Approaches

1. **One window per widget, plus a transparent layer only while editing** (picked by the author). Each widget is a
   small top-level window with the spike's z-order recipe and its own `GlassPlate` (as the dock). Clicks between
   widgets reach the desktop as before. While editing, one full-screen transparent window of ours draws the guides
   and the grid and takes drops; it is gone when editing ends. Cheap at rest (a few still windows).
2. One full-screen transparent window holding every widget. Easy guides and dragging, but the whole screen
   repaints when the clock ticks, clicks need a window region cut to the widget shapes, and `GlassPlate` clips to one
   rounded rect per window. Wastes power at rest. Rejected.
3. Like 1, with each widget drawing the guides itself and no editing layer. The grid cannot be seen whole and guides
   stop at the widget's edge. Rejected.

## How it works (decided with the author)

### Placement on the desktop

- Desktop empty until the user adds widgets. Nothing comes from the theme but the style.
- Each widget window follows the spike: `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, rests directly above
  `GetShellWindow()` (answer `WM_WINDOWPOSCHANGING`); while Progman/WorkerW is the foreground window (Win+D, a
  click on the desktop) it is `HWND_TOPMOST`; when another window comes to the front it goes back to rest. It must
  **not** go back to rest when one of Veneer's own windows (bar, dock, menus, catalog) takes the foreground.
  Event-driven (`EVENT_SYSTEM_FOREGROUND`, already watched by Veneer). Re-settle on `TaskbarCreated`.
- Veneer's show desktop already skips tool windows: no change needed there.

### Editing

- Enter edit mode from the bar's right-click menu "Edit widgets…" (Desktop tab), from a desktop widget's
  right-click menu "Edit widgets…", or from the Veneer menu (logo menu › Veneer, and the notification-area menu)
  "Edit desktop widgets…" (Claude's call), so the first widget can be added even when the theme has no horizontal
  bar.
- Under the built-in fallback theme (no theme folder: something failed to load) desktop editing is not offered, as
  bar editing is not today; widgets already saved still show.
- In edit mode:
  - The catalog is open (Desktop tab). Desktop widgets go `HWND_TOPMOST` (as with Win+D) so they can be edited
    even when apps cover the desktop; the editing layer sits under them and above the apps, with a dim wash
    (builder: amount, measured for contrast) so the scene reads as "editing".
  - Each widget shows a × to remove it and can be dragged. Drags from the catalog drop onto the editing layer.
  - **Snap guides** (default): near the edge or center line of another widget or of the work area, a guide line
    shows and the widget aligns. Holding Alt turns snapping off for that drag.
  - **Grid** (toggle in the catalog header, next to Done; remembered in the profile's settings): the widget snaps to
    an invisible grid, shown as dots while editing. Grid on replaces the guides.
  - The widget's right-click menu: Small / Medium / Large (flat items: themed menus have no submenus), Remove, and for
    the weather "Change city…".
  - Keyboard: Tab moves between widgets, arrow keys move the focused one (one grid step, or a few DIP without the
    grid), Delete removes it. No mouse needed.
  - Esc, Done, or a plain click on the empty dimmed layer ends editing (the layer covers the apps, so "outside
    Veneer" cannot be clicked): widgets go back to rest, the layer closes.
- A new widget lands where it is dropped; with Enter on a catalog item it lands in the first free place from the top
  right of the work area (builder: the search).
- Positions are written when a drag ends, never during it.

### The catalog

> Changed by the author while building (2026-12-23): on the Desktop tab the panel comes out of the **dock** when the
> theme has one, as one glass with the dock's plate. The rest below holds for the Bar tab and for themes without a dock.

- The existing widget catalog (block 11/11b) gets two tabs: **Bar** (today's content) and **Desktop** (date and time,
  weather, Focus, with their size choice).
- **Opening animation** (author's request): the panel grows out of the bar's edge as if the bar's glass stretched:
  same width as the bar, touching it (no gap; this replaces the 11b gap and slide), the side against the bar square,
  height from 0 to full, then the content fades in; closing reverses it. Reduced effects: instant.
- Opened from a desktop widget when the theme has no horizontal bar: the panel stands alone at the bottom of the
  primary work area, with the same animation from the bottom edge.

### Sizes and contents

| Widget | Small (square) | Medium (wide) | Large (big square) |
|---|---|---|---|
| Date and time | weekday (accent), date, time | time large, weekday + day + month at the side | not offered |
| Weather | city, temperature, sky icon, condition + max/min | + next 6 hours (hour, icon, temperature) | + next 4 days (day, icon, max/min) + "updated at" |
| Focus | round `1/4`, time left, play/pause, skip | + progress bar, round dots | progress ring with time and "break in N min", larger controls |

The mockup used 150×150, 316×150 and 316×316 DIP with a 16 DIP gap: these become the bundled themes' values.

### Weather

- Source: **Open-Meteo** (free, no account, no key). The user types a city; geocoding by Open-Meteo's geocoding API,
  the forecast by its forecast API (current, hourly, daily; `timezone=auto`). Not Windows location.
- Opt-in: the first time a weather widget is added, a small panel asks for the city and says plainly that the widget
  connects to Open-Meteo; nothing is sent until the user confirms. A profile-wide setting turns weather off again
  (Settings › General, next to the update check). Off: the widget says so and offers a button to turn it on.
- Refresh every 30 minutes and after the PC wakes up; off the UI thread; same hardening as the update check (user
  agent `Veneer/<version>`, 20 s timeout, response size limit). Offline: keep the last data with its time.
- Units: Celsius or Fahrenheit from the Windows region settings.
- Icons: Windows glyphs by default; a theme may give its own images (as for the bar's status icons).
- Data per widget `id` in the profile's `widgets.json` (city name, coordinates, last forecast and its time).
- Attribution as Open-Meteo's terms ask (builder: check the current terms and place the credit, at least in the city
  panel and the README).
- README "Is it safe?": the only connections become the update check and the weather, both off until turned on.

### Focus

- The same timer as the bar's Focus widget: one timer per profile. Both views show the same state live; play, pause
  or skip on one shows on the other within a second.
- Ids (Claude's call): a new Focus entry, in a bar or on the desktop, takes the `id` of the first existing Focus
  entry anywhere in the profile (bars first, then the desktop); only when there is none does it get a new id. So a
  second independent timer is no longer offered. Existing overrides with different Focus ids are left as they are
  (no merge, no migration). A Focus entry's data in `widgets.json` is deleted only when no entry, bar or desktop,
  uses that id any more.

### Theme format

- A new surface type `desktop` (one per theme, id `desktop`, primary monitor). It carries a `style` for the card's
  own glass (background, border, `borderHighlight`, blur, corner radius, as a surface style: a card stands alone on
  the wallpaper, unlike bar tiles that sit on the bar's glass), a `widgets` object like the bars' (`style`, `label`,
  `figureSize`, `active`), plus `sizes` for the three card sizes (width and height each) and `gap`.
- Bundled values (Claude's call, no new reference needed): each card's glass copies values the theme already
  measured: Aqua from its dock glass (the dock is also glass standing alone on the wallpaper), Strip from its bar
  glass; text styles from the theme's bar `widgets`. Noted in `decisions.md`; the author judges from screenshots.
- A theme without a `desktop` surface: the cards take the theme's dock glass, else its first horizontal bar's, and
  the bar's `widgets` text styles; then the built-in fallback.
- The user's widgets are user overrides of the `desktop` surface: a list of entries `{ module, size, id, position }`.
  Switching or updating a theme keeps them (settled rule). Bad values: readable warning, entry skipped, never a crash.
- `docs/theme-format.md` documents all of it.

## Left to the builder

- How the `desktop` surface fits the current `Surface` record (it has no edge) and the binder.
- How a position is stored so a change of resolution or DPI keeps widgets on screen (proposal: DIP offset from the
  nearest corner of the work area, clamped into it on load and on work-area or DPI change).
- Snap distance, grid step (proposal: half of small size + gap, so a small card spans two steps), guide color (from
  the theme, else the accent).
- The animation curve and duration (in line with the bars' slide), the dim wash amount.
- Open-Meteo request details and the WMO weather code → condition text and glyph table (Core, tested).
- Self-test steps (add, move, size, edit on/off, shot, weather from a canned response) so it all runs in the sandbox.
- Tests in `Veneer.Core`: forecast parsing, code mapping, staleness, position anchor/clamp, snapping, grid, theme
  binding of the `desktop` surface.

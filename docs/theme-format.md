# Theme format

> Schema version **1**, read by Veneer 0.1. New optional fields can be added without a new version, and older
> Veneer versions ignore them. A change that would break existing themes bumps `schemaVersion`.

A theme is a folder, or a `.zip` with the same structure:

```
my-theme/
  theme.json
  LICENSE        # or CREDITS: required for bundled themes, recommended for all
  assets/        # images, fonts, wallpapers
```

Themes are **data only**. A theme cannot run code, and every path must stay inside the theme folder.

## Where themes live

- Your themes: `%APPDATA%\Veneer\themes\<folder>\`. Settings › Theme installs a `.zip` there (see
  [Installing from a `.zip`](#installing-from-a-zip)).
- Bundled themes: the `themes\` folder next to `Veneer.App.exe` (`aqua`, `strip`; their sources are in
  [`themes/`](../themes)). A theme of yours with the same folder name comes first.

## Making a theme

1. Copy a bundled theme folder into `%APPDATA%\Veneer\themes\` under a new name, and give it a new `id` and `name`.
2. Pick it in Settings › Theme (or start Veneer with `--theme <path to the folder>`; profile switching is off while it runs).
3. Edit `theme.json` and its images. Veneer reloads the theme a moment after a file is saved. If the new
   version has an error, the previous one stays on screen and Settings › Theme lists the problem with its path.

## Example

```jsonc
{
  "schemaVersion": 1,
  "id": "com.example.my-theme",
  "name": "My Theme",
  "author": "someone",
  "version": "1.0.0",
  "license": "CC-BY-4.0",

  "windows": {
    "wallpaper": "assets/wallpaper.jpg",
    "appearance": "light",
    "accentColor": "#FF0A84FF"
  },

  "fonts": { "ui": "assets/Inter-Regular.ttf", "uiBold": "assets/Inter-Bold.ttf" },
  "tokens": { "glass": "#99F5F5F5", "text": "#FF1D1D1F" },

  "surfaces": [
    {
      "id": "menubar",
      "type": "bar",
      "edge": "top",
      "thickness": 24,
      "reserveSpace": true,
      "style": { "background": "$glass", "foreground": "$text", "blur": true,
                 "font": "ui", "fontSize": 13, "padding": 12, "spacing": 14 },
      "start":  [ { "module": "logo-menu", "icon": "assets/logo.png" }, { "module": "active-app", "style": { "fontWeight": "bold" } } ],
      "center": [],
      "end":    [ { "module": "volume" }, { "module": "clock", "format": "ddd d MMM HH:mm" } ]
    },
    {
      "id": "dock",
      "type": "dock",
      "edge": "bottom",
      "iconSize": 48,
      "magnification": { "enabled": true, "maxScale": 1.6, "radius": 3 },
      "cornerRadius": 18,
      "padding": 6,
      "style": { "background": "#66FFFFFF", "border": "#33FFFFFF", "blur": true },
      "runningIndicator": { "shape": "dot", "color": "$text", "size": 4 },
      "autoHide": false,
      "defaultPinned": [ "explorer.exe", "msedge.exe", "ms-settings:" ]
    }
  ],

  "iconOverrides": { "exe:code.exe": "assets/icons/vscode.png" },
  "iconFolder": "assets/icons",

  "variants": {
    "dark": {
      "tokens": { "glass": "#99202022", "text": "#FFFFFFFF" },
      "windows": { "wallpaper": "assets/wallpaper-dark.jpg" }
    }
  }
}
```

Comments (`//`, `/* */`) and trailing commas are allowed. `theme.json` can be at most 1 MB.

## Reference

Every field is optional unless marked **required**. Defaults are listed in parentheses.

### Metadata

| Field | Type | Notes |
|-------|------|-------|
| `schemaVersion` | number | **Required.** Must be `1`. |
| `id` | string | **Required.** Lowercase letters, digits, `.` and `-`; starts and ends with a letter or digit. It is also the install folder name. |
| `name` | string | **Required.** |
| `author`, `version`, `license` | string | |

### `windows`

The Windows settings a theme may change. The user decides, for each one, whether it comes from the theme (the
default) or stays as Windows has it; light/dark can also be forced to light or dark.

| Field | Type | Notes |
|-------|------|-------|
| `wallpaper` | path | `.png`, `.jpg`, `.jpeg`. Set on every monitor, filling the screen. |
| `appearance` | `light` \| `dark` \| `system` | `system` leaves Windows' mode alone. |
| `accentColor` | color | The alpha byte is ignored. Title bars follow it when "show accent color" is on. |

**Light and dark variants.** Veneer loads the variant named `dark` in dark mode and `light` in light mode (a
theme without a `light` variant uses its base in light mode). The mode is the one Veneer sets, or Windows' own
mode when Veneer follows the system, and the variant switches when that mode changes.

The changes stay when Veneer exits. Before the first change Veneer saves the user's own values, and "Restore
original Windows settings" puts them back.

### `fonts`, `tokens`

- `fonts`: a name → font file (`.ttf`, `.otf`) map.
- `tokens`: a name → value (string, number or boolean) map. Anywhere else in the theme, the string
  `"$name"` is replaced by the token. Tokens cannot reference other tokens. Write `"$$text"` for a literal
  `"$text"`. An unknown token is an error.

### `surfaces`

Surfaces hide while a full-screen app or game is in front, and come back after it. Each surface has:

| Field | Type | Notes |
|-------|------|-------|
| `id` | string | **Required**, unique. Your overrides and variants find the surface by this id. |
| `type` | `bar` \| `dock` \| `desktop` | **Required.** Unknown types are skipped with a warning, so newer themes still load. |
| `edge` | `top` \| `bottom` \| `left` \| `right` | **Required** for a bar or dock (not used by `desktop`). A dock cannot use `top`. |
| `monitor` | string | Only `primary` for now. |
| `style.background`, `style.foreground`, `style.border` | color | On a bar, the border is a 1 px line on the side facing the desktop (all around a floating bar). |
| `style.blur` | boolean (`false`) | Real blur behind the surface. Without blur, a translucent background shows the desktop unblurred; a fully transparent bar (`#00000000`) still takes clicks. When Windows "Transparency effects" is off or energy saver is on, blur is turned off and the background is drawn without its transparency (`#66FFFFFF` becomes `#FFFFFFFF`); it comes back when they change back. |
| `style.font` | string | A key of `fonts` (a font file in the theme) or an installed font family; a path or an address is an error. Default: the Windows 11 UI font. |
| `style.fontSize` | number 4–200 (`12`) | In device-independent pixels. |
| `style.fontWeight` | `thin` \| `extralight` \| `light` \| `regular` \| `medium` \| `semibold` \| `bold` \| `extrabold` \| `black` | |
| `style.padding` | number 0–200 (`0`) | Space at both ends of a bar. |
| `style.spacing` | number 0–200 (`0`) | Gap between modules. |
| `style.hover`, `style.pressed` | color | Background of a clickable module under the mouse, and while its menu is open (`pressed` defaults to `hover`). |
| `style.highlightRadius` | number 0–100 (`0`) | Corner radius of that background. |
| `style.highlightInset` | number 0–50 (`2`) | Space between that background and the bar's edges. |
| `style.borderHighlight` | color | Makes the border a vertical gradient: this color at the top, `border` at the bottom, like light on the edge of glass. Pop-up styles accept it too. |

**Bar** (`"type": "bar"`):

| Field | Type | Notes |
|-------|------|-------|
| `thickness` | integer 8–200 (`28`) | Height for top/bottom bars, width for left/right bars. |
| `reserveSpace` | boolean (`true`) | Maximized windows stay clear of the bar. |
| `autoHide` | boolean (`false`) | Hidden until the mouse touches the screen edge, then it slides and fades in (0.3 s); it slides out 0.6 s after the mouse leaves it and no bar menu is open. An auto-hidden bar never reserves space. With reduced effects it appears and goes without sliding. |
| `margin` | number 0–200 (`0`) | Above 0 the bar floats: it keeps this distance from the screen edge and from both ends of its edge. The space it reserves is `thickness` + `margin`. A floating bar is outlined all around and keeps its window shadow. |
| `cornerRadius` | number 0–100 (`0`) | Up to 8 physical pixels (8 at 100% scaling) uses native Windows rounding, which rounds to 4 or 8 px only. Larger values draw the bar like the dock's plate, blur included (no shadow). |
| `defaultPinned` | array of strings | The pinned apps of the bar's `apps` modules. Same entries and user changes as a dock's (see below). |
| `trayLayout` | `"tiles"`, `"list"` or `"grid"` (`"tiles"`) | How the `tray` module's panel shows background apps. Also a user setting (Settings › Customize), shown only for bars with a `tray` module. |
| `start`, `center`, `end` | array of modules | Each module is `{ "module": "<name>", ...options }`. |
| `widgets` | object | How the bar's **sized** entries look (see Widgets below): `style` (a module style, used by sized entries that have no `style` of their own), `sizes` (`small`, `medium`, `large`: widths, numbers 16–1000, default `48`, `160`, `240`), `active` (color of a running Focus timer and of switched-on toggles; default: the Windows accent color), `label` (color of a tile's small caption line: the weekday, "Focus 1/4"; default: the `active` color), `figureSize` (font size of a tile's large figure: the time, a percent; number 6–200; default: computed from the bar's thickness). |

Modules: `logo-menu`, `active-app`, `clock`, `volume`, `network`, `battery`, `spacer`, `apps`, `show-desktop`, `tray`, and the
widgets `date-time`, `focus`, `note`, `quick-toggles`, `photo` (`weather` goes only on the desktop; in a bar it is skipped with a warning). Unknown
modules are skipped with a warning. A module's `icon` option is a theme path (`.png`, `.ico`, `.jpg`, `.jpeg`).
Images that Veneer draws (logo, icons) can be at most 2048 pixels per side; a larger one is not shown and the log says
why. The wallpaper has no such limit.

`logo-menu` shows a badge (a dot on the logo's top-right corner) while Veneer has something to tell, such as a newer
release; the message is then the first item of the logo menu. `"badge": { "color": "#FF3B30", "size": 6 }` styles it
(`size` 2–32); without it the dot uses the Windows accent color at 3/8 of the logo's 16 px.

Every module accepts a `style` with `foreground`, `font`, `fontSize`, `fontWeight` and `padding` (space on
both sides of the module). Missing values come from the bar's `style`. A `style.background` puts the module on a
tile of that color (`style.cornerRadius`, number 0–100, rounds it), and a `style.border` color outlines the tile with a
1 px line (a border alone makes a tile too); the tile spans the bar minus `highlightInset`, and a clickable module's
hover background fills it.

| Module | Options |
|--------|---------|
| `logo-menu` | `icon`: theme image. A click opens the system menu: About this PC, Settings, Sleep, Restart, Shut Down (these three ask for confirmation), Lock Screen. |
| `active-app` | `desktopName` (`"Desktop"`): shown when the desktop or the taskbar is in front. `names`: exe → display name, e.g. `{ "explorer.exe": "Files" }`. A click opens Close Window, Minimize, Quit. The app's own menus are never read. |
| `clock` | `format`: a .NET date/time format (`"HH:mm"`). Uses the Windows regional language. A click opens Windows' notifications and calendar. |
| `volume` | `showPercent` (`false`). Click opens Windows' Quick Settings, the mouse wheel changes the level. `icons` states: `muted`, `off`, `low`, `medium`, `high`. |
| `network` | Click opens Windows' Quick Settings. `icons` states: `wifi`, `ethernet`, `offline`. |
| `battery` | `showPercent` (`true`). Hidden on PCs without a battery. Click opens Windows' Quick Settings. `icons` states: `empty`, `low`, `medium`, `high`, `full`, `charging`. |
| `spacer` | `size`: number 0–1000 (`8`), empty space along the bar. |
| `show-desktop` | A click minimizes the app windows to show the desktop; a second click brings the same windows back, unless one of them was opened again in between. `icon`: an image, otherwise a monitor glyph in the text color. |
| `tray` | Background apps: the icons other apps put in the Windows notification area. A click opens a panel in the theme's `menu` style (Windows 11 menu colors without one), laid out by the bar's `trayLayout`: `tiles` (the program's icon, with the app's live icon in the corner when the app changed it, and the name and the app's text of the tile under the mouse), `list` (icon, name and the app's text) or `grid` (the apps' own icons, name as a tooltip). `columns`: integer 1–12 (tiles `4`, grid `6`). `iconSize`: integer 12–64 (tiles `32`, list `20`, grid `16`). `icon`: an image for the button, otherwise a chevron in the text color pointing away from the bar's edge. Left click, double click and right click go to the app as on the Windows taskbar; arrow keys, Enter and Shift+F10 work too. Icons the app hides are left out. Themes recolor or replace the program icons with `iconOverrides` and `iconFolder`, as for the dock. |
| `date-time` | `dateFormat` (`"d MMM"`), `timeFormat` (`"HH:mm"`): .NET date/time formats. The tile shows the weekday (in `widgets.label`) over the date, a thin divider, and the time; a small tile shows the short weekday over the day number; one line otherwise. A click opens Windows' notifications and calendar. |
| `focus` | A Pomodoro-style timer. `focusMinutes` integer 1–180 (`25`), `breakMinutes` 1–60 (`5`), `rounds` 1–12 (`4`). Play and pause, skip; a break starts by itself after a focus round and the next round waits for Play; a Windows notification marks each end. The right-click menu has 25/5, 50/10 and Start over. The timer survives a restart: a running round ends at its stored end time. **Needs an `id`.** |
| `note` | A short note: the first line is the title. A click opens a small editor next to the bar; typing saves (at most 65,536 characters). **Needs an `id`.** |
| `quick-toggles` | Wi-Fi, Bluetooth and Airplane mode buttons. Wi-Fi and Bluetooth switch the radio (a missing radio is hidden); Airplane mode opens its Windows Settings page, which does the switching. Right click opens the Wi-Fi or Bluetooth Settings page. A small tile has room for one button: Wi-Fi, or Bluetooth without Wi-Fi. |
| `photo` | Pictures from a folder the user picks (`.jpg`, `.jpeg`, `.png`, `.bmp`; the first 500 by name), a new one every `intervalMinutes` (integer 1–1440, `10`) while the bar is visible, never the same twice in a row. A click opens the picture; the menu has Choose folder… and Next picture. **Needs an `id`.** |
| `apps` | Pinned apps (the bar's `defaultPinned`) and running apps, like a taskbar. `iconSize`: integer 12–64 (`24`). `itemPadding`: number 0–50 (`6`), space on both sides of each icon. `runningIndicator`: `shape`, `color`, `size` as on a dock (default: a 3 px dot in the text color), on the screen-edge side. `separateRunning` (`false`). A click shows the app's last used window or starts it; a right click opens Pin to Bar / Unpin from Bar / Close. Not reorderable by dragging yet. |

**Widgets.** Any entry of `date-time`, `focus`, `note`, `quick-toggles`, `photo`, `battery` or `clock` may have
`"size": "small" | "medium" | "large"`. A sized entry is as wide as the bar's `widgets.sizes` says, takes the bar's
`widgets.style` when it has no `style` of its own, and shows its **tile** form when two text lines fit in the bar's
thickness minus `highlightInset` (on thinner bars: one line). Entries without `size`, which is every module of older
themes, look as before. `size` on another module is ignored with a warning (`spacer` keeps its numeric `size`).
Sized entries go only in top and bottom bars; on left and right bars they are skipped with a warning.

`focus`, `note` and `photo` keep data (the timer, the text, the folder) in `widgets.json` next to the profile's
overrides, under the entry's `"id"`: 6–16 lowercase letters and digits. Two entries with the same id share their data. An
entry without a valid id is skipped with a warning. The widget catalog (right click on a bar › Edit widgets…, or Settings › Customize) writes
ids by itself; a theme that ships one of these widgets writes its own.

The user arranges a bar's modules in the widget catalog, a panel that comes out of the bar in the bar's own look (its
`background`, `border`, `borderHighlight`, `blur` and `cornerRadius`; an edge bar without rounding takes the `menu`
corners, and the panel touches it): drag widgets in, drag modules to move them or out of the bar to remove them, pick
sizes, or reset to the theme's bar. The changed lists go to the user's overrides (see below).

Status modules show a glyph from the Windows icon font in the text color. A theme can replace it with its own
image per state: `"icons": { "muted": "assets/volume-muted.png", "high": "assets/volume-high.png" }`. Unknown
state names are ignored with a warning; missing states keep the glyph.

**Dock** (`"type": "dock"`):

| Field | Type | Notes |
|-------|------|-------|
| `iconSize` | integer 16–256 (`48`) | |
| `magnification.enabled` | boolean (`true` when the object is present) | Icons grow under the mouse and spill out of the dock. |
| `magnification.maxScale` | number 1–3 (`1.5`) | Scale of the icon right under the mouse. |
| `magnification.radius` | integer 0–10 (`3`) | How many icons on each side grow (cosine falloff). |
| `cornerRadius` | number 0–100 (`0`) | Up to 8 uses native Windows rounding. Larger values draw the plate with smooth rounded corners of that radius, blur included (no shadow). |
| `padding` | number 0–100 (`0`) | Space around the icons. The running indicator sits in the padding on the screen-edge side. |
| `margin` | number 0–200 (`0`) | Distance from the screen edge. |
| `reserveSpace` | boolean (`true`) | Maximized windows stay clear of the dock. |
| `style.spacing` | number 0–200 (`0`) | Gap between icons. |
| `runningIndicator.shape` | `dot` \| `line` (`dot`) | |
| `runningIndicator.color` | color | |
| `runningIndicator.size` | number 1–20 (`4`) | |
| `runningIndicator.mode` | `app` \| `window` (`app`) | `window`: one mark per open window, up to three, a mark's size apart (lines share the length). |
| `autoHide` | boolean (`false`) | Hidden until the mouse touches the screen edge, then it slides and fades in (0.3 s); it slides out 0.6 s after the mouse leaves it and no dock menu is open. An auto-hidden dock never reserves space. With reduced effects it appears and goes without sliding. |
| `separateRunning` | boolean (`true`) | A separator between the pinned apps and the other running apps. |
| `defaultPinned` | array of strings | See below. |
| `label` | pop-up style | The app name shown above the icon under the mouse. Without it, Windows tooltips. |
| `bounceOnLaunch` | boolean (`false`) | The icon hops a few times when its app is started from the dock. |
| `downloads` | boolean (`false`) | A Downloads item at the end of the dock, after a separator. A click lists the 10 newest files and folders of the Windows Downloads folder (unfinished downloads, hidden and system files left out) and "Open Folder". The user can turn it on or off in Settings. |
| `trash` | boolean (`false`) | A Recycle Bin item at the very end of the dock. Its icon shows empty or full (the shell tells Veneer, no polling). A click opens the bin; the menu has "Empty Recycle Bin…", which goes through Windows' own confirmation; files dropped on it go to the bin through Windows, never deleted for good. The user can turn it on or off in Settings. |

Pinned entries can be:

- an exe file name (`"explorer.exe"`, found like the Run dialog does);
- in the user's own list only, a full path. A theme cannot know where an app is installed, so a path or any other
  address in a theme is skipped with a warning. A full path to an app
  installed by Squirrel (`...\Discord\Discord.exe`, the stub next to `Update.exe`) also matches the copy that
  runs from its versioned folder (`...\Discord\app-1.0.9269\Discord.exe`), so the pin survives updates;
- an AppUserModelID for Store and packaged apps (`"Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"`). Pin
  Store apps this way: a Store app's exe name does not match its running windows (`calc.exe` starts the
  Calculator app, which runs as `Microsoft.WindowsCalculator_8wekyb3d8bbwe!App`);
- `ms-settings:`, for Settings;
- `"---"`, a separator line.

The user can change the pinned apps from the dock (right click: Keep in Dock, Remove from Dock; drag to
reorder), or import the apps pinned to the Windows taskbar (offered on first run, and from Settings ›
Customize; the import replaces the list). The new list goes to the user's overrides as
`surfaces[id=<dock id>].defaultPinned`, so it survives theme updates, and other themes with a dock of the same `id`
use it too. A bar with an `apps` module works the same way, with its own `id`: right click Pin to Bar / Unpin from
Bar, and the taskbar import fills it too.

Running apps that are not pinned follow the pinned ones, in the order they were opened. Windows of the same
app are grouped by AppUserModelID, or by exe when the app has none.

**Desktop** (`"type": "desktop"`, `"id": "desktop"`): widget cards on the desktop of the primary screen. A theme has
at most one, and its id must be `desktop`: the user's cards are saved under it, so they follow them to any theme. A
theme without one gets an empty one. The id `desktop` is reserved: another surface using it, and a desktop surface
with another id, are skipped with a warning. A user override cannot change its `type`. `edge` is not used, and a `monitor` other than `primary` is a warning.

| Field | Type | Notes |
|-------|------|-------|
| `style` | surface style (the `style.*` fields above) | The card's look. Without it: the dock's `style`, else the first top or bottom bar's, else the built-in theme's. |
| `cornerRadius` | number 0–100 | Without it: the dock's, else that bar's, else the built-in theme's (`0` when the desktop has its own `style`). |
| `widgets` | object, as on a bar | The cards' text styles. Without it: the first top or bottom bar's `widgets`. |
| `sizes` | object | `small`, `medium`, `large`, each `{ "width", "height" }`, numbers 16–1000. Default 150×150, 316×150, 316×316. |
| `gap` | number 0–200 (`16`) | Space between cards. |
| `cards` | array | The cards. They are the user's: Veneer writes them to the overrides, so a theme normally leaves this out. |

A card is `{ "module", "size", "id", "anchor", "x", "y" }`, plus the module's options and an optional `style`, as in a bar:

- `module`: `date-time`, `weather` or `focus`.
- `size`: `small` (default), `medium` or `large`. `date-time` has no large card (medium is used).
- `id`: **required** on every card: 6–16 lowercase letters and digits. `weather` and `focus` keep their data under it.
- `anchor`: `top-left` (default), `top-right`, `bottom-left` or `bottom-right`, a corner of the work area.
- `x`, `y`: numbers 0–10000 (`0`), the distance from that corner's two edges.

A card with a problem (another module, no valid id, a value out of range) is skipped with a warning; the other
cards and the rest of the theme are kept.

### `glass`

How the lens looks: clear glass that bends what is behind it along its rim. There is one set of values for all surfaces.
**Where** the lens goes (widgets, bars, dock, Veneer's own windows) is the user's choice in Settings › Customize; a theme
cannot switch it on. It needs `style.blur`: a surface without it keeps its plain background. With the lens off, and while
effects are reduced, `glass` changes nothing. Menus and the widget catalog keep their blur.

| Field | Type | Notes |
|-------|------|-------|
| `strength` | number 0–60 (`24`) | How far the rim shifts the picture behind it. Device-independent pixels. |
| `rim` | number 4–80 (`42`) | Width of the bent rim. A surface less than two rims high bends half its height, and less strongly. |
| `blur` | number 0–20 (`3`) | Blur in the middle; it grows from none at the edge. |
| `tint` | number 0–1 (`0.3`) | Opacity of the surface's `style.background` color over the picture. It replaces that color's own alpha while the lens is on. |
| `saturation` | number 0–2 (`1.12`) | Colors of the picture: 0 grey, 1 as they are. |
| `rainbow` | number 0–1 (`0.12`) | How much more the rim bends blue than red. |
| `edgeLight` | number 0–1 (`0.35`) | The fixed light along the rim. |
| `pointerLight` | number 0–1 (`0.9`) | The light on the rim that follows the mouse pointer. |
| `elasticity` | number 0–1 (`0.6`) | How softly a widget follows the mouse, stretches and bounces. Widgets only. |
| `shadow` | number 0–1 (`0.15`) | The shadow around the glass. Widgets only. |

A theme without `glass` gets the values in parentheses. A variant or the user can change single values.

### `menu`

The look of Veneer's menus (logo menu, active app, dock). Without it, menus keep the Windows 11 look. It is a
**pop-up style**, like the dock's `label`:

| Field | Type | Notes |
|-------|------|-------|
| `background`, `foreground`, `border` | color | |
| `borderHighlight` | color | Top color of a gradient border (see `style.borderHighlight`). |
| `blur` | boolean (`false`) | Blur behind the menu. Blurred menus have no drop shadow. Turned off like the surfaces' blur (see `style.blur`). |
| `cornerRadius` | number 0–50 (`0`) | |
| `padding` | number 0–100 (`4`) | |
| `font`, `fontSize`, `fontWeight` | | As in `style`. |
| `highlight`, `highlightForeground` | color | The menu item under the mouse. |
| `separator` | color | Separator lines. |
| `shadow` | boolean (`true`) | A soft drop shadow (not with `blur`). |

### Icons

- `iconOverrides`: keys are `exe:<name.exe>` or `aumid:<AppUserModelID>`, values are image paths. The dock's own items use `dock:downloads`, `dock:trash` and `dock:trash-full` (a bin with files in it; without it, `dock:trash` is used for both states). Without them, the Windows icons are used. The weather card takes `weather:<kind>` images (`clear`, `partlycloudy`, `cloudy`, `fog`, `drizzle`, `rain`, `snow`, `showers`, `thunder`, `unknown`), used day and night; without them, Windows glyphs are drawn.
- `iconFolder`: a folder of images named after the exe, for example `discord.png` for `discord.exe`.
- Order: `iconOverrides` (`aumid:` first, then `exe:`), then `iconFolder`, then the icon Windows shows.

### `variants`

A variant is a partial theme applied on top of the base, for example `dark`. It uses the same shape as the
theme and the same merge rules as user overrides (see below). If the requested variant does not exist, the
base theme is used.

## Values

- **Colors:** `#RRGGBB` or `#AARRGGBB` (alpha first).
- **Paths:** relative to the theme folder, with `/` or `\`. Absolute paths, drive letters, `..`, links
  (symlinks, junctions) and other file types are errors. A file that does not exist is only a warning: the
  value is ignored.

## Layers and user overrides

A theme is applied in three layers: **theme → variant → user overrides**. The user's overrides file
(`%APPDATA%\Veneer\profiles\<profile>\overrides.json`, one per profile, written by Settings and by the dock) has the
same shape as `theme.json` but holds only the changed values:

```json
{ "surfaces": [ { "id": "dock", "iconSize": 56 } ] }
```

Merge rules:

- Objects merge key by key.
- `surfaces` merge by `id`. A user override for a surface the theme no longer has is kept in the file, is
  not applied, and is reported as orphaned.
- Every other array (module lists, `defaultPinned`) is replaced as a whole.
- In a module list that comes from the overrides (the widget catalog copies the theme's entries there), a `$token`
  the theme no longer has leaves out only that value, with a warning; the rest of the theme loads. Elsewhere an
  unknown token is an error, as before.
- `null` removes the value, so the default applies.

Switching or updating a theme never changes the overrides file.

## Errors

Veneer never crashes on a bad theme. Each problem is reported with its path, for example
`surfaces[id=dock].iconSize: 900 is out of range (16–256)`.

- **Errors** reject the theme, and the previous theme stays active: invalid JSON, a wrong type, a value out of
  range, an unknown token, an unsafe path, an unsupported `schemaVersion`.
- **Warnings** keep the theme: unknown surface types or modules, missing files, orphaned overrides. Unknown
  fields are ignored.
- A broken overrides file is ignored with a warning, and the theme loads without it.
- Overrides that make the theme invalid (a value out of range, a token the theme does not have) are not applied:
  the theme loads without them, and their problems are listed as warnings. The file is never changed.
- When Veneer writes the overrides file (for example after pinning an app), comments cannot be kept. A file that
  has comments is first copied to `overrides.json.bak`.

## Installing from a `.zip`

The zip holds the theme folder's contents, either at its root or inside a single folder. Limits:

- 100 MB unpacked in total, 30 MB per file, 2,000 files.
- Allowed files: `.json`, `.png`, `.ico`, `.jpg`, `.jpeg`, `.ttf`, `.otf`, `.txt`, `.md`, `LICENSE`, `CREDITS`.
- Paths outside the folder and links are rejected.
- macOS metadata (`__MACOSX/`, `.DS_Store`) is skipped.

The theme is validated before it is installed. An existing theme with the same `id` is replaced only when
the new one is valid.

# Technical decisions

Record each decision with its date, context, the options considered and the outcome.

## 2026-11-23: Stack

C# + WPF on .NET 10 (LTS), Windows 11 only. .NET 8 reached end of support on 2026-11-10.

## 2026-12-25: Two fixes from the live tests

Measured in the running app (window positions, one 1920x1080 monitor at 100%), then fixed.

- **Dock when the taskbar is restored by hand:** the shell moved the dock's glass up by the taskbar's 48 px and the icons
  stayed behind. The dock now follows its window when the shell moves it, as the bar already did: icons, lens and an open
  widget catalog. The same after an Explorer restart. Run live again: glass and icons move together.
- **Show desktop:** with an administrator's window open (Task Manager) the others were minimized and came back, as meant,
  but in another order. Traced step by step with test windows on a hidden desktop: minimizing shuffles them (each app does
  it when it gets to it), and showing them does not move them. Raising them with `HWND_TOP` does nothing: Windows reports
  success and ignores it for a program that is not in front. Each window is now put right under the one before it, off the
  UI thread, since each call waits for the window's app. Always-on-top windows and apps that hang are left where they are.
  Checked with 6 busy test windows: the same order 40 times out of 40, 0 out of 20 before. Run live again
  with Task Manager open: the same order 3 times out of 3.

## 2026-12-24: Fixes after a second review, before the stable release

A second read-only review of the whole code. All its findings are fixed but two that need a live test (below).

- **Themes:** names a theme gives for apps and fonts are checked more strictly ([theme format](theme-format.md)). Every
  face of a theme font is tried before use, not only the regular one.
- **No user data lost:** the widget catalog does not open when the customizations cannot be read (it would start from the
  theme's bar and write that over the user's). A removed note's text goes only after the bar without it is saved. A
  slider's value still waiting is saved when something else changes or the window closes, always into the profile it was
  moved in.
- **The user's own wallpaper and accent:** Veneer keeps a list of what it set. A value in Windows that is not in the list was
  picked by the user, and becomes the one to give back. In doubt (only one monitor differs, Windows' own copy of a picture,
  an accent Windows takes from the wallpaper) the saved original stays.
- **Quit waits for a restore of the Windows settings** under way, 10 s at most; a sign-out or a crash 2 s, after the taskbar.
- **Updates:** going back to the old version renames the new files first and deletes them after, so a read-only file cannot
  stop it half way. A leftover old folder that cannot go is kept under another name.
- **Profiles:** a switch always applies the new profile's Windows settings; when its theme does not load, the bars on
  screen no longer write to the old profile.
- **Full screen after a rebuild:** Windows tells only the app bars registered at that moment, and a game that changes the
  resolution makes Veneer build new ones just then. One second after a rebuild the window in front decides, both ways.
  Capture overlays and Veneer's own windows decide nothing.
- **Lens after a graphics reset:** the capture asks Direct3D to be told (`RegisterDeviceRemovedEvent`); with a still screen
  nothing else would wake it. A capture that worked for a minute may be opened again each time it is lost; one lost at once
  still gets a single try.
- **Lens at rest:** a window of Veneer's behind a maximized or full-screen app is not drawn. No timer brings it back:
  uncovering it changes the screen, and that picture draws it. Known limit: with only that window on glass the screen
  is still copied (not drawn) meanwhile.
- **`apps` and `tray` added from the catalog work at once.** The bar is updated in place; a full rebuild would close the
  catalog and resize every maximized window.
- **Settings › Customize:** the keyboard goes back to a row by surface and key, since two surfaces have rows of the same name.
- **Time zone:** .NET keeps the first one it read; the cache is cleared when Windows says the time changed.
- **Show desktop** remembers only the windows Windows agreed to minimize, so an administrator's window that stayed does not
  keep the others from coming back.
- **Release zip:** it carries the license files of the .NET packages it contains.
- Checked: 36 new tests (897); damaged fonts with the real WPF code; the lens source in a scratch program (first picture,
  covered and uncovered, lost and opened again). Not run live: everything in Veneer's own windows, a real graphics reset,
  "show desktop" with an administrator's window.
- Need a live test: whether the Windows taskbar can stay on auto-hide after a shutdown that follows an Explorer restart, and
  whether a dock's glass and icons part when the taskbar is restored by hand.

## 2026-12-24: More fixes from the audit, before the stable release

Findings 7, 8, 9, 10, 12, 13 and 17 of the audit of 2026-12-23. Left for later: 15, 16, 18, 19, 20.

- **Updating the theme in use works.** WPF keeps a font it has drawn open until Veneer ends (measured: also after dropping
  every reference), and Windows then refuses to move the theme's folder. So "switch to another theme first" would not
  have helped. Each file can still be moved by itself, so the install falls back to that, and puts everything back if one
  file refuses. The theme is applied again after the install, and every load makes its folder watcher anew, because a
  watcher stays with the folder it was made for. Known limit: a font with the same file name shows its new shapes only
  after a restart.
- **A full-screen report ignored while editing the desktop** is looked at again when editing ends.
- **Off the UI thread:** the network adapters, and what Veneer's own menu lists (it is read when the menu is asked for, then
  the menu opens). Theme images are read once per theme load; the weather read up to 11 at every redraw. The Settings pages
  still read small files when they are built.
- **Windows settings change one after another**, "Restore" included: the last profile picked is the one that stays.
- **Turning the wheel on the volume while the device goes away** is logged, not fatal. While the next device is being bound
  the turn is dropped: the UI thread does not wait for it.
- **Images Veneer draws: 2048 pixels per side at most** (16 MB of memory). A larger one is treated like a damaged one. The
  size is read from the header, before decoding. The wallpaper has no such limit: Windows loads it.
- **Exit waits for the last widget edits**, together with the notes, 2 s at most for both.
- Checked: 3 new tests (861); images, the volume call and an install over a theme whose font WPF had drawn, with the real
  code in a scratch program. Not run live: the game during editing, unplugging headphones, quick profile switches, the menu.

## 2026-12-24: The glass of Aqua and Strip (block 13c)

- Both themes write all ten `glass` values, the ones settled with the author, though they equal the defaults: a later change of
  the defaults must not change a shipped theme. The light variant's tint is 0.38, the dark one's 0.3 (from the mockups).
- Checked with the real bars and dock over each theme's own wallpaper at both tints: hard to tell apart there, since the
  wallpapers are calm. Computed contrast of a widget's text over every point of the wallpaper (blurred, tinted): lowest 12.2
  Aqua light, 10.1 Strip light, 4.8 Aqua dark, 11.1 Strip dark.

- **README pictures** are real screen copies over a window with the theme's wallpaper, so no Windows setting was changed. Under
  the dock that window must also cover the taskbar, or the lens bends the open apps' icons into its rim. Surfaces with the
  lens are in no screen copy: the self-test `lens-shoot` stops their picture and shows them for the shot. The pictures are
  1920×1032 (the work area) scaled to 1600 wide. No desktop widgets in them: their lens would show the real wallpaper.

## 2026-12-24: What the light that follows the pointer costs (block 13c)

Debug build, Aqua's bar and dock, simulated mouse moves (200-500 a second), two rounds of 4 s each, quiet screen. Processor as
the share of the whole PC (12 threads), power of the whole graphics card.

| | Lens off | Lens on |
|---|---|---|
| Pointer still | 12.4 W, 0.1-0.2% | 14.0 W, 0.1-0.3% |
| Moving near the dock (light on) | 13.2 W, 0-0.2% | 16.7 W, 1.7-3.7%, up to 199 pictures a second |
| Moving far from both | 12.6 W, 0.1% | 15.9 W, 0.3-0.4%, about 5 pictures a second |

So the light costs about 1 W more than the same moves do without it near a surface, only while the mouse moves there. Accepted.

## 2026-12-24: Code review of block 13

- **Checkboxes did not save for screen readers:** UI Automation switches a box without a `Click`. All of Settings, and the
  catalog's grid box and tabs, now listen to `Checked`/`Unchecked`. Checked through UI Automation (two boxes in Settings, both
  ways, the grid and the Desktop tab): each change is in its file.
- **Display scaling:** the lens of an open Veneer window kept the old scale after a change. It is made again now; to be tried
  with a real scaling change.
- **A leak:** each closed window with the lens stayed in memory (about 7 MB, 20 handles, 6 GDI objects): WPF keeps a child
  window's source until it is disposed. `WindowGlass.Close` does that now. Settings opened and closed 12 times: managed heap
  2-4 MB, GDI and USER flat, private memory 194-199 MB, as steady as with the lens off (137-139 MB). About 2 handles per
  opening remain; opening ends and starts the screen capture, and Windows does not give all of it back (see `LensSource.Paused`).

## 2026-12-24: The glass logo (block 13c)

- `BrandMark` is the only drawing of the logo now: version 2 of the mockups of 2026-12-23 (thick light rim, light through the
  bottom right, plain V). The self-test `logo:<folder>` saves the exe icon's sizes, `tools/app-icon/make-icon.ps1` packs them
  into `veneer.ico` and `docs/logo.png`. Before, the script drew the same mark a second time and had to be kept in step.
- The soft rim and the V's shadow are 24 thin lines on top of each other that add up to a Gaussian's profile: a WPF blur
  effect turns a vector picture into pixels. Against the approved mockup the mean difference is 1.3 of 255 per channel.
- Up to 24 px, and in the title bar, only the rim and a thicker V.
- Measured on the drawn pixels around the V, in every style and tone: contrast 3.8 (Sage) or more. The Layers style keeps its
  dark V, as before: its light second color would leave a white one under 3.

## 2026-12-24: The lens on Veneer's own windows (block 13c)

Asked by the author after seeing bars and dock; it replaces the glass design's non-goal for windows. Menus and the widget
catalog stay out: they follow the theme.

- **A fourth switch, "Veneer's windows"**, off by default like bars and dock and for the same reason: the lens reads the
  screen, and the window is then in no screenshot, recording or screen share. Off: Windows' Acrylic, as before.
- **The content lives in a transparent child window** (`WindowGlass`): the lens hides what its window draws, but not the
  window's children. The real window keeps its frame (snap, resize, shadow), and the two move as one.
- **That child is made once and stays**, also with the lens off. After a second one, UI Automation no longer found the
  content, and with `HwndHost`'s own entry it found it twice, in a loop. Checked: 179 elements in every state.
- **Text stays readable:** the tint grows from the glass's own at the edge to the identity's computed one within 16 DIP.
- A child window's content does not reach `Window` by itself: Escape on a Cancel button, the window's size following its
  content (`FitContent`) and the keyboard focus (at opening, and after WPF's own check) are passed on by hand. Checked with
  the lens on and off: Tab, Enter, Escape, and the city window growing with its results.
- **Glass on glass** (`GlassStack`, picked by the author): a surface in no capture would be missing from the lens above it. One
  that lies still under other glass therefore rests: its glass keeps its last picture and it is in captures again, so the
  upper lens shows it, text included. It wakes 0.1 s after it moves, changes or is free, and rests again 0.3 s after its last
  move. Known limits: a resting glass does not follow the pointer's light or what changes behind it, and it is in screenshots
  meanwhile. Drawing every layer ourselves would have no such limits, but needs a copy of the covered window's content at each
  change. Checked: a dialog on a dialog on Settings, Settings under and over the dock, and no difference in any pixel after
  the upper window closed.
- **The light follows the pointer from outside** on every glass surface, as in the demo: raw mouse input (`PointerWatch`),
  only while a lens shows, never under a full-screen app. Before, each surface only knew the pointer over itself.

## 2026-12-24: Glass in Settings (block 13c)

- Settings › Customize starts with **Glass**: the switches (one set for every profile), "All on" and "All off", one
  note about screenshots for bars and dock, and the ten values of the profile with their reset.
- **A slider shows at once and saves when it rests.** While it moves, the values are only a preview in the app; the save goes
  through `overrides.json` like every other setting. A load where only `glass` changed rebuilds nothing.
- One table (`GlassSettings.Values`) holds each value's range, for the theme loader and for the sliders.
- After a save the page is built again; the keyboard focus now stays on the same row, for every setting.

## 2026-12-24: The lens on bars and docks (block 13c)

- **Captures the primary monitor**, only while the user's switch is on and a bar or dock with `style.blur` exists. Both
  off: no session. Every window of the surface (glass, modules, icons) is left out of captures first; if Windows refuses,
  the surface stays frosted.
- **Echo.** A frame whose only changes near a plate are our own drawings is ignored once per drawing, with one late
  drawing 100 ms after. `DirtyRegions` is called through its interface by hand (the 22621 projection does not have it);
  where Windows has none, the first frame after a drawing counts as the echo (that path is untested here).
- **Switching never moves other windows.** Rebuilding Aqua's bar gave its strip back for 0.7 s and resized every maximized
  window twice. Now a bar whose glass is DWM's keeps its window: the lens goes over it, and the modules move to a window on
  top. Only a dock with corners up to 8 px is still rebuilt.
- **No shadow and no spring** on bars and docks: their windows end where the plate does, and they are not dragged. The
  pointer's light is there.
- **A bar on the screen edge never looks past its own end** (the author: the light line sat a few pixels below the bar's
  end). The lens drew in the first 4 px of the maximized window under it, so the bar seemed to end there. Now the picture is
  mirrored at the bar's end, as it is at the end of the screen.
- **Under the pointer** the dock draws at the display's own rate (its plate stretches with the icons), not at 60 a second;
  it stops when the pointer does.
- **Frosted while the widget catalog stands on the surface.** Hidden surfaces (full screen, auto-hide) draw nothing.
- Measured with Aqua (bar and dock, RTX 4060 Ti, one run of 10 s each): moving background 19.5 W with the lens, 16.3 W
  frosted, 55 drawings a second per surface; still screen 15.9 W and 2 drawings in 12 s.
- A test theme must have no `windows` section: a sandboxed run changes the real wallpaper too (restored with
  `--restore-windows-settings`).

## 2026-12-24: The demo's glass, ported (block 13c)

The author asked for the glass of the demo, faithfully, with its elasticity; its author agreed that Veneer reuses the code
(MIT, `THIRD-PARTY-NOTICES.md`). This replaces the lens written from optics and "a stretch without wobble".

- **Look:** the shader of the demo "curva dolce" and its values: strength 24, rim 42, rainbow 0.12, pointer light 0.9, edge
  light 0.35, blur 3, saturation 1.12, tint 0.3, shadow 0.15. New: the shadow (7 px down, 20 px soft), the darker turn of
  the rim, the pointer's veil. The tint's color stays the theme's.
- **Motion:** its spring, read from the program (natural frequency 30 - 12e, damping ratio 1 - 0.38e, stretch 0.011% per
  px/s up to 16%, half of it taken off across; e = `glass.elasticity`, 0.6). Measured on a card sent 304 px away: 5 px past
  the target, at rest after about 0.5 s, glass 8% longer on the way. Text moves with the card and never stretches,
  but the whole widget grows with the glass in the hand and under the pointer (`GlassMotion.Lift`, the same both ways); the
  edit ring has the glass's own stretch (the author, 2026-12-24).
- **Windows' "Animation effects" is not read,** as nowhere else in Veneer: it is off on the author's PC, who asked for the
  bounce. Elasticity 0 turns it off.
- **Glass window larger than the card** (38 px and 12% of the size on each side), for the shadow and the stretch.
- **Removed:** the light limit and `bulge` (both turned down by the author on 2026-12-23), `stretch` (now `elasticity`).
- **Known difference:** in the demo the pointer's light shows also from just outside the glass. Here it starts when the
  pointer enters the card: Veneer does not follow the mouse over the desktop.

## 2026-12-23: The lens on desktop widgets, measured (block 13c, first half)

Design: `docs/superpowers/specs/2026-12-23-glass-design.md`. Plan: `docs/superpowers/plans/2026-12-23-glass.md`. The
engine is `Veneer.Interop.Lens`, a project of its own because CsWin32 has one marshaling mode per project.

- **Measured** with `nvidia-smi` once a second (RTX 4060 Ti, 1920x1080, Debug build, three cards, no bars;
  12 s to settle, then about 40 s). The animated wallpaper is Wallpaper Engine at about 30 pictures a second.

  | Desktop | Glass | GPU power | CPU, share of one core | Pictures drawn |
  |---|---|---|---|---|
  | still | frosted | 11.6 W | 0.3% | none |
  | still | lens | 11.7 W | 0.1% | none in 40 s |
  | animated | frosted | 16.2 and 16.3 W | 0.1 to 0.2% | none |
  | animated | lens | 16.6 and 16.8 W | 5.1 to 6.5% | 3 cards x 30 a second |
  | covered by a maximized window | lens | 11.7 W | 0.2% | none in 40 s |

  The gate was no redraw on a still desktop and at most 5 W more on an animated one: it is about 0.5 W. CPU power was not
  measured. Wallpaper Engine stops by itself under a maximized window, so the last row shows both effects together.
- **Covered:** Veneer looks at the window in front only. A maximized window behind a small one in front does not stop the
  lens; that costs the half watt above, not more.
- **The light limit is off again.** The author, looking at the widgets: the new transparency is not evident, only the
  light on the rim; reproduce the demos faithfully. Cause: for white text the limit brought everything brighter than about
  `#343434` into the band up to `#585858`, so most wallpapers became one grey. Tried instead: the
  glass as in the demos and a shadow behind the letters (no offset, blur 8, full strength; light behind dark text). The
  author saw it on the widgets and did not like the halo, so the text has no aid.
  Measured beside the letters over a white stripe, on rendered pictures: big text 1.9 without and 2.9 with the shadow,
  small text 1.9 and 2.4. So white text over a white area is hard to read: the price of clear glass.
- **Contrast on real pixels, with the limit** (Aqua and Strip, light and dark, a card half over a sunlit wall): at least 7.5 for the text
  and 5.1 for the secondary text. Frosted glass in the same places: 6.2 and 4.3.
- **Video memory:** 9 MB before the lens is used, 47 MB with it. Windows (build 26300) loses one screen-size texture, 8 MB
  here, each time a capture is closed; the order of closing, draining the pool, shrinking it first and collecting the
  wrappers change nothing, and a test program without Veneer's windows shows the same. So a pause (full-screen app, covered
  desktop) keeps the capture open and takes no pictures, which stays flat over seven rounds. Only switching the lens off,
  reduced effects and an Explorer restart close it: seven times off and on left 59 MB behind until Veneer ends.

## 2026-12-23: Glass material, spike 13a

`spikes/Glass`, on the author's PC (build 26300, RTX 4060 Ti, 1920x1080 at 164 Hz, 100% scaling). One plate of 456x216 px
over a test picture of our own. Question: how close to the author's glass references can Veneer get, and at what cost?

**What the references show** (measured in the pictures' own pixels). `macos-menubar-extras-blue.webp`, battery widget: a
nearly clear glass (thin cables stay readable), the background folded back like a mirror along the rim, stronger colors
(sky `#1B81CA` outside, `#007DD5` inside), a bright line of about 2 px above and below (`#20B8FE`), almost none at the
sides. The docks there and in `macos27-widgets-light.webp` have the same rim with a little more blur. 

**The demos in `references/liquidglass`** were run and their windows recorded while the author used them (look only; their
code was not read). They differ from the macOS pictures in one point: the rim brings **in** what is **outside** the glass,
squeezed, instead of folding back what is inside. In two of them the rim stays sharp and the blur grows towards the
middle; in the jelly one the blur is even. The rim lights up near the pointer, a dragged glass stretches along its way,
and two close glasses join like drops. The values the author left them on:

| Demo | Lens | Rim | Rainbow | Pointer light | Fixed light | Blur | Colors | Tint | Other |
|---|---|---|---|---|---|---|---|---|---|
| Glass (`DemoVetro`) | 34 | 22 | 0.12 | 0.60 | 0.55 | 5 | | 0.22 | elasticity 0.45, joining 28 |
| Curves (`DemoCurve`), soft curve | 24 | 42 | 0.12 | 0.90 | 0.35 | 3 | | 0.30 | elasticity 0.60 |
| Jelly (`DemoGelatina`) | 24 | 25 | | | 0.30 | 7 | 1.82 | 0.16 | jelly 3, elasticity 0.59 |

The spike's own lens gives the still look of all three (`Glass lens --tune`: sliders, presets, a plate to drag). The
units of the demos are not known, so its numbers are matched by eye. Elasticity, joining and jelly are not in it.
The author closed the panel on the Curves preset with a little more blur: lens 24, rim 40, rainbow 0.12, pointer light
0.9, fixed light 0.35, blur 4, colors 1, tint 0.3, soft curve, sharp rim, dark. Bulge 0 (below). The author
keeps these for now (2026-12-23) as the starting values.

Two seams the author saw in the first version of that lens, and their fixes, for the build:
- Mixing a sharp and a blurred picture along the rim shows where one ends. The blur's width itself has to grow, without a
  step, from the outside of the plate to the end of the rim.
- With a rim wider than the corner radius (40 over 28) the bending changed direction along the corner's diagonal. Bending
  along rounder corners (1.25 times the rim) removed the step but made the whole plate look like a pillow (the author:
  "far too bulging"). Now each side bends on its own, so lines stay straight and there is no step; "bulge" (0 to 1, 0 by
  default) mixes the round version back in.

**The user can change the glass values** (author, 2026-12-23): the theme gives the starting values, the user changes them
in Settings, as every other override. White text on a light tint is hard to read over a white window, so the build needs
a readability rule for text on clear glass.


| Way | Look | Cost |
|---|---|---|
| Windows' host backdrop (today) | Heavy blur, cables and text gone | 15.1 W with a moving scene |
| Host backdrop + our effects (level 1) | Same blur, stronger colors, tint, light edge | 14.9 W, no measurable difference |
| Host backdrop + transform | Impossible: "Backdrop brushes cannot be transformed." | |
| Screen capture + lens shader (level 2) | Clear glass with the folded rim, like the references | 17.5 W with a moving scene, 12.5 W when nearly still; about 0.1 ms of GPU time per drawing |

- **The host backdrop arrives already blurred.** Effects can only add blur, so level 1 can never be the clear glass of the
  references. Composition effects work without Win2D: `IGraphicsEffectD2D1Interop` written by hand in C#.
- **The lens needs pixels** (Windows Graphics Capture). They stay on the GPU. `IsBorderRequired = false` was accepted
  without asking for access; that no yellow border shows was not checked by eye.
- **Echo:** our own drawing comes back as a new capture frame, even with the plate excluded from capture, so a still
  desktop was redrawn for ever. Ignoring one frame whose only change is exactly the plate brings that to 0 drawings.
- **55 frames/s by default** on this display; `MinUpdateInterval = 1 ms` gives 164. `DirtyRegions` (needed against
  the echo) is in the 26100 SDK but not in 22621, so the product must check for it at run time.
- **A plate that captures the monitor must be excluded from capture** (`WDA_EXCLUDEFROMCAPTURE`), or it sees itself. The
  price: the bar or dock is missing from every screenshot, recording and screen share.
- **Capturing only Explorer's desktop window works** (`GetShellWindow`: wallpaper and icons, no other app's window). That
  is all there is behind a desktop widget, and the plate then needs no exclusion.
- GPU percentages from the counters mislead (clocks from 210 to 2640 MHz); the watts were read after 10 s, once the clocks
  had settled.
- **Not tried:** an animated Wallpaper Engine wallpaper in view (it used no GPU in these runs), several plates at once,
  video memory, a laptop with two GPUs, 22H2.

## 2026-12-23: Fixes after the audit

The author picked findings 1-6, 11 and 14 of the audit (a local report on `d0059fe`). Each data loss got a failing test
first.

- **An update keeps the user's files.** Veneer can be unzipped anywhere, so its folder may hold anything. Whatever the
  new version does not have is copied from `.old` before the new Veneer starts (its theme may be one of those files),
  and `.old` is deleted only when nothing in it is missing from the new folder. Not a list of our own files: releases up
  to 0.2.1 ship none. The price: a file an older Veneer installed and a newer one dropped stays behind, unused. A
  changed copy of one of Veneer's own files is still replaced. The helper that runs is the new version's, so this
  already protects the update away from 0.2.1.
- **Everything that touches `widgets.json` runs in one queue**, the rename of its profile's folder included
  (`WidgetState.MoveAsync`): a debounced write can no longer bring the old folder back. If `settings.json` cannot be
  written, the renamed folder is put back.
- **A broken `settings.json` is kept as `settings.json.bad`** at the first write, not at the first read (the user may
  still be editing it). A key written twice counts as broken. A file that cannot be read is not written.
- **Widgets wait for their data.** While another program holds `widgets.json`, Veneer tries every 5 s for a minute, then
  every 30 s; the note does not open and says why.
- **Full-screen reports count only for a window that covers its screen.** After "show desktop" the window in front is
  still the one just minimized, or the taskbar. An ignored report is looked at again when another window comes to the
  front, or a game that was slow to come up would stay under the bars.
- **A theme's font is drawn once before it is used.** Catching every error at load was not enough: of 350 damaged copies
  of Nunito, 158 did not open (one with a `NullReferenceException`) and 11 opened but threw at the first text drawn,
  where nothing catches it. With the test drawing all 169 fall back to the normal font, the other 181 and the undamaged
  one are kept. It takes under 20 ms for Segoe UI and for the 30,209 glyphs of Microsoft YaHei.
- **No names of the user's files in the log** from the photo widget, or when a picture or a download does not open.

## 2026-12-22: Desktop widgets (12)

Design: `docs/superpowers/specs/2026-12-22-desktop-widgets-design.md`. Plan:
`docs/superpowers/plans/2026-12-22-desktop-widgets.md`. The spike's results are in the next entry.

**How it is built**

- **The desktop is not a `Surface`.** It has no edge, so `Theme` has a separate `Desktop`. A theme without one gets an
  empty one: the user's cards live in the overrides under the reserved id `desktop` and follow them to any theme.
- **A card's position** is the nearest corner of the work area plus the distance (DIP) from its two edges. A smaller
  work area only moves where the card is drawn; the saved position never changes because of it.
- **Snap guides within 8 DIP** by default, or an invisible grid with a step of half a small card plus the gap (83 DIP
  with the bundled sizes). The grid and the weather switch are settings of Veneer, not of a profile.
- **One card = two windows**: the glass, and on top of it the content, owned by the glass (the glass hides the WPF
  content of its own window, as in the dock). Correction to the spike, which had one window: the resting place has to
  be given to the pair, or the content could end up under its glass.
- **The catalog comes out of the dock** when the Desktop tab opens and the theme has a dock (author, changing the
  design, which had it always come out of the bar). The dock's own plate stretches around the panel, so there is one
  glass and no joint. The Bar tab still comes out of the bar it edits; with neither, the panel stands alone.
- **The dock window grows only after its glass is committed.** A window move shows on the next frame and the glass
  values only once committed: the other way round, a grey strip showed on top of the panel for about 80 ms.
- **DWM moves the glass** while the catalog opens and closes (a composition animation), not our own step per frame:
  steps that were on time still reached the screen unevenly (0, 27, 0, 28 px instead of 15, 14, 14, 13).
- **The dim never fades while the glass moves**: it comes in after the stretch, with the cards, and goes out once the
  glass is back. Together they lost frames on the author's PC (RTX 4060 Ti, 164 Hz, everyday windows open): 6 of 15
  openings showed only about half to three quarters of the refreshes. In the run logged with `nvidia-smi`, all four
  choppy moves had the GPU in power state P5 at least in part (up to 84% busy) and the six smooth ones never did. One
  after the other: 15 of 15 openings and 15 of 15 closings showed 92% or more, 16 of those 30 moves with P5. Any
  comparison of animations has to log the GPU's power state too: without it our first ones pointed at the wrong part.
- **A gentle start for the stretch** (author, comparing curves by eye): `EaseSoft`, 300 ms. The slides' ease-out
  covers most of the way in the first frames, which looked abrupt on a shape this large.
- **The edit mode's wash is 40% black** (`0x66`): our own choice, not a measured value, so that the scene reads as "editing". It cannot break
  the cards' contrast: a black wash only moves what is behind the glass between white and black, the two cases below.
- **Fixed layout, not theme values:** the Focus ring (180 across, 8 thick), its buttons (44 on a large card, else 32),
  dots (8) and progress bar (6), and the text sizes relative to the card's font size (caption 0.85, date 1.5). They
  keep the content inside the card. Colors, font, sizes, padding, corner radius and the large figure are the theme's.

**Text contrast on the cards**

Cards stand on any wallpaper. The blur of a plain wallpaper is that same color, so white and black are the worst cases.
With the dock's or the bar's glass as it is, text did not reach 4.5:1 on one of them. The cards keep that glass's
color, edge and corner radius (measured earlier, see 6b, 8a and 11b), with a stronger tint of their own. The caption
line takes the text color: the Windows accent can be any color, and Strip's red (`#FF453A`) does not reach 4.5:1 over
both wallpapers in either variant.

| Theme | Tint before | White / black | Card tint | White / black |
|---|---|---|---|---|
| Aqua light | `#59FFFFFF` | 13.2 / **2.3** | `#90FFFFFF` | 17.5 / 5.5 |
| Aqua dark | `#4D1E2633` | **1.8** / 17.6 | `#AA1E2633` | 4.8 / 15.9 |
| Strip light | `#8CF7F4F0` | 12.6 / **4.3** | `#96F7F4F0` | 16.5 / 5.5 |
| Strip dark | `#8C161A24` | **3.7** / 17.3 | `#A2161A24` | 4.8 / 17.1 |

The numbers are computed (WCAG formula, tint and text blended), and a unit test keeps every bundled variant at 4.5:1 or
more. Pixels read from the screen (2026-12-23, Aqua, all seven card sizes, a plain window behind the raised cards): dark
over white 4.95 to 5.05, light over black 5.40. The first light try kept the theme's text color `#E6151A22`: computed
4.8, but 3.87 on screen, because WPF draws dark translucent text lighter than its color (`#30343A`). So the light cards
have an opaque text color of their own, `#151A22`. The bars, the dock and the catalog panel on the dock
keep their lighter glass: their contrast over an extreme wallpaper is below this, as before.

**Weather**

Weather data comes from Open-Meteo. Pages read on **2026-12-22**: <https://open-meteo.com/en/terms> and
<https://open-meteo.com/en/licence>. Neither shows a "last updated" date.

**Free use (terms, "Non-Commercial Use"):** "You may only use the free API services for non-commercial purposes."
Limits: "Less than 10'000 API calls per day, 5'000 per hour and 600 per minute." "Rate limits are applied by IP
addresses and application." "We reserve the right to block applications and IP addresses that misuse our service
without prior notice." The requests we build carry no API key and were answered without one (the terms page does not
mention keys for the free API). Non-commercial includes "Private or non-profit websites or apps that do not have
subscriptions or advertising" and "Voluntary donations"; commercial includes "Websites or apps that have subscriptions
or display advertisements" and "Commercial products or promotional activities". A commercial use of Veneer with weather
on would need a paid plan.

**Data licence:** "API data are offered under Attribution 4.0 International (CC BY 4.0)"
(<https://creativecommons.org/licenses/by/4.0/>). "You must give appropriate credit, provide a link to the licence, and
indicate if changes were made. You may do so in any reasonable manner, but not in any way that suggests the licensor
endorses you or your use."

**Required credit:** "You must include a link next to any location Open-Meteo data are displayed, for example:"

```html
<a href="https://open-meteo.com/">
Weather data by Open-Meteo.com
</a>
```

So: every place that shows weather shows **"Weather data by Open-Meteo.com"**, linking to <https://open-meteo.com/>.
The licence page also lists the location database as GeoNames (CC BY 4.0), used by the city search.

**"Indicate if changes were made":** temperatures are rounded for display; the credit "Weather data by Open-Meteo.com"
(linking to <https://open-meteo.com/>) is shown on the weather card or its city panel, and the licence link goes in
About/README.

## 2026-12-22: Desktop widgets, spike 12a

Question: can a widget window live on the desktop (above the wallpaper and the icons, below every app window), stay
there through Win+D, Win+M, Veneer's own show desktop, Wallpaper Engine and an Explorer restart, without code in
other processes and without `SetParent` into Explorer's windows? Spike: `spikes/DesktopWidgets` (WinForms, one
borderless `WS_EX_TOOLWINDOW` window, logs z-order and the window under its center; run on build 26300, 1920×1080,
Wallpaper Engine running). Rejected up front: parenting into Progman/WorkerW (a parent in another process shares the
input queue, so our UI thread could wait for Explorer) and owning by the shell window (same concern).

Results:

- **Resting place:** keeping the window directly above `GetShellWindow()` (answer `WM_WINDOWPOSCHANGING` with
  `hwndInsertAfter` = the window just above it) puts it above the wallpaper and the icons and below every app.
  `HWND_BOTTOM` lands in the same place on this build. Works with Wallpaper Engine running.
- **Win+M / `MinimizeAll` and Veneer's show desktop:** the widget is not minimized and shows on the empty desktop.
  Veneer's `ShowDesktop` already skips `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` windows (`AppWindows.cs`).
- **Win+D:** the shell brings the desktop window to the top, so a resting widget is hidden. `EVENT_SYSTEM_FOREGROUND`
  with Progman as the foreground window arrives (real Win+D, pressed by the author), but raising with `HWND_TOP` is
  not enough: about 85-200 ms later the shell lifts the desktop again (hidden in 2 of 3 presses). Raising with
  **`HWND_TOPMOST` while Progman/WorkerW is the foreground window** kept the widget visible on all 3 presses (author
  confirmed by eye); when any other window comes to the front, the widget goes back to its resting place (placing it
  after a non-topmost window also drops the topmost flag). Event-driven, no polling. The real thing must not lower on
  Veneer's own windows becoming foreground (the spike lowered when its second test window took the foreground).
- **Explorer restart:** the widget stays visible; the shell window gets a new handle; `TaskbarCreated` arrives
  ~1.5 s after the new desktop window, and a re-settle then puts the widget back above it.
- **Input:** clicks reach a `WS_EX_NOACTIVATE` widget. Keyboard needs activation, so text editing (the note) opens
  in a panel that may activate, as in the bar.
- `Shell.Application.ToggleDesktop()` from a script is not a reliable stand-in for Win+D (often does nothing):
  Win+D checks need a real key press.

Outcome: desktop widgets are possible with plain top-level windows: rest above the shell window, `HWND_TOPMOST` while
the desktop is the foreground window, re-settle on `TaskbarCreated`. Untested: multi-monitor, virtual desktops, DPI
other than 100%, a full-screen game in front.

## 2026-12-16: Widget look and the catalog panel (11b)

- **Strip remade after the author's reference bar** (author's choice over a new theme or the local theme only). The
  reference is a 1560×121 screenshot of a floating dark bar with widget tiles (`references/barra-widget-2026-12-16.png`,
  local only), read at 1:1 with per-pixel samples:
  - bar 64 px tall (outer line y 26 to 89), corner radius about 18 (the curve runs from x 24 to 39 and y 26 to 43);
  - tiles 56 px tall, 4 px from the bar's edge (y 30 to 85), 4 px apart (event tile ends x 1221, battery tile starts
    1226; battery ends 1281, chevron tile starts 1286), radius about 14 (the chevron tile's corner from y 30 to 44):
    concentric with the bar (18 − 4);
  - tile edge: a 1 px light line, luminance 45 over 18 inside (white at about 11%, `#1CFFFFFF`); the tiles have no
    fill of their own;
  - smallest tiles 56 and 58 px wide (battery, chevron) → `sizes.small` 56; medium and large keep the defaults
    (the wider tiles' right edges sit on a bright background and could not be read);
  - caption line (the weekday) `#FF453A`, caps 7 px tall → about 10 px, which is 0.85 × Strip's 12 px text; the date
    and the time are bold with digits 11 px tall → `figureSize` 16;
  - app icons 29 to 33 px wide (Telegram, File Explorer) → `iconSize` 32; their centers 52 px apart → `itemPadding`
    10; running dots 4 px, `#0A84FF`.
  Not measured, so kept: the bar's tint and edge lines (the reference's glass sits on a striped wallpaper), the light
  variant's tile edge (`#1A000000`, the dark value mirrored) and its caption red (the measured dark value).
- **Theme format:** a module `style.border` (1 px tile line; a border alone makes a tile), `widgets.label` (caption color,
  default the `active` color, as before) and `widgets.figureSize` (default: the old formula). The 8 px margin that
  the code put inside every tile is gone: a tile's inner space is its style `padding` only.
- **The catalog is a panel of its bar**, no longer a Settings-like window (author). As wide as a top or bottom bar,
  next to it on the desktop side, `margin` apart from a floating bar (Strip: 8) and touching an edge bar, whose side
  then has square corners. Glass: the bar's `GlassPlate` recipe in a window of its own under the panel (a GlassPlate
  hides its window's WPF content); without blur, or if the glass fails, the panel paints the bar's tint at alpha 0xF2
  at least, for readable text. It opens and closes by moving 24 DIPs toward the bar and fading, inside the two windows
  (no window move per frame), with the same 300 ms ease as the auto-hide slide; instant with reduced effects. Esc,
  Done or a click that brings another app to the front closes it; Veneer's own windows (the bar being edited, a
  confirmation) do not. Buttons are drawn in the bar's highlight colors, not Windows' Fluent ones, so the panel reads
  like the bar in every theme. Checked on screen in a sandbox (Strip at the bottom, Aqua at the top) with the author's
  OK for the screen copies.
- **Sections** come from `WidgetModules.Groups` (time, notes and photos, system, bar), tested so every catalog module
  is in exactly one.
- **A small quick-toggles tile holds one button** (Wi-Fi, or Bluetooth without Wi-Fi): three did not fit in 56 px.
- **Known limit, not changed:** a bar edited in the catalog keeps copies of the theme's entries in the overrides, so
  Strip's new tile look reaches such a bar only after "Reset to the theme's bar". Several edits in the same instant
  (self-test steps without a wait) can still overfill a bar, because the room check reads the widths last drawn; one
  edit at a time is refused correctly when the bar is full.

## 2026-12-12: Bar widgets (11)

Design: `docs/superpowers/specs/2026-12-12-bar-widgets-design.md`. Plan: `docs/superpowers/plans/2026-12-12-bar-widgets.md`.

- **Radios work from an unpackaged Veneer.** `Windows.Devices.Radios`: `Radio.RequestAccessAsync()` answered
  `Allowed` on build 26300; Bluetooth off and on through `SetStateAsync` both `Allowed`, and the state read back
  matched. Wi-Fi was only read, not switched: the author's PC reaches the network over Wi-Fi and the author was
  connected remotely. Bluetooth was put back off, as it was before the check. A click on a toggle is the user's own
  choice: no snapshot, no restore (author, 2026-12-12).
- **Approach A: widgets are bar modules** (author). A widget is a module entry with an optional `size` and, for the
  ones that keep data, an `id`; its data lives in the profile's `widgets.json`. No second layout system.
- **Theme values reuse what each theme already has.** Strip's `widgets.style` is its clock's tile style (`padding`
  12, `background` `$tile`, `cornerRadius` 8); Aqua's is its clock's `padding` 8 and no background, like the rest of
  its menu bar. Neither sets `sizes` (the defaults 48/160/240 from the design apply) nor `active` (the Windows accent:
  readable in both variants, where Strip's `$running` would put a white glyph on white in the dark variant). No widget
  is added to their default layouts: users add them.
- **Tile or one line is computed**, not a fixed thickness: tile when two text lines plus 4 px fit in the bar's
  thickness minus `highlightInset` at the widget's font size. Strip (44 px, inset 5) and Aqua (28 px) show one line;
  a thicker bar shows tiles.
- **"Does it fit" follows the bar's layout**, not its total width: start grows from the left, end from the right,
  center stays centered, and none may reach another. A sandbox bar with five medium widgets ran over the centered
  apps under a total-width check (seen in a WPF rendering); the group-aware rule refuses that drop with a message.
  Moving across groups and resizing are checked the same way.
- **Only the module lists changed → the bar keeps its window.** The catalog writes the lists to the overrides; the
  reload sees that nothing else changed and swaps the bar's content in place: no screen strip released, no maximized
  window moved (sandbox: four edits, four in-place updates, no work-area change in between).
- **Lenient tokens only in user module lists.** The catalog copies the theme's entries (with their `$tokens`) into the
  overrides; if a theme update drops one of those tokens, only that value is left out, with a warning. Everywhere
  else an unknown token stays an error.
- **First catalog open costs about 360 ms of UI time**, measured with the stall watch; a first Settings open costs
  265 ms, and after it the catalog adds nothing above 240 ms. It is WPF loading its control styles for the first
  Veneer window, not disk or registry work. The catalog itself builds in 63 ms; a bar content swap takes 1 ms.
- **Widget data is never written over a file that could not be read.** `widgets.json` is read in the background; until
  it is, widgets show empty and keep nothing, and a locked file (antivirus or sync at login) is tried again every 5 s
  for a minute. The bars redraw their widgets once it is read. (Final review.)
- **One overrides edit at a time.** Settings and the catalog save from background tasks; a process-wide lock keeps a
  read-modify-write from losing another's key (24 parallel writes lost keys before, none after), and the catalog's
  saves run in the order the edits were made. (Final review.)
- **A bar module is found in the list by module and id**, not only by its position: the bar skips entries it cannot
  build and keeps old positions until it is rebuilt. No single match → the edit is refused with a message. (Final
  review.)
- **Photo widget**: listing (first 500 by name) and decoding (at tile width) run off the UI thread; a 0-byte file
  is skipped. Sandbox with 600 pictures and a broken file: 500 listed, slowest UI answer 72 ms.

## 2026-12-10: Fixes after 10b (10c)

Found with the author on build 26300, from the log and live checks while the problem was on screen.

- **The bar "changed colour" and stayed so.** It was a classic light-blue Windows title bar with the text "Veneer"
  painted over the bar (seen in the author's screenshots; dark boxes where the clock and app name redrew). The
  surfaces have `WS_CAPTION`, and a bar without shadow has a window region, so DWM leaves its frame to GDI: our
  `WM_NCACTIVATE` handler called `DefWindowProc`, which repainted that caption over the WPF content until the content
  redrew. An `InvalidateRect` from outside cleared it live. Fix: `DefWindowProc(WM_NCACTIVATE, TRUE, -1)` for every
  `WM_NCACTIVATE`; lParam -1 keeps the active look (blur) without repainting the frame. Checked with the author:
  hide/show and inactive/active messages from outside, "show desktop", a maximized browser losing focus. An earlier
  theory (a hidden window comes back inactive, fixed by posting the message on `WM_SHOWWINDOW`) was wrong and is gone.
- **Snipping Tool is not a full-screen app.** Windows reports its capture overlay (`SnippingTool.exe`, window class
  `XamlWindow`) as one for about 2 s. Other capture tools (ShareX and the like) are not on the list.
- **"Show desktop" hid the bars.** Windows reports the desktop (`Progman`/`WorkerW`) as a full-screen app, and a
  click on our own surfaces can come with one too. Full-screen signals are ignored while the window in front is a
  capture overlay (`SnippingTool.exe`, `ScreenClippingHost.exe`), the desktop, or Veneer's own exe
  (`FullScreen.Ignored`). The Debug self-test has a `full-screen:on|off` step to hide and show the surfaces.
- **"The panel closes by itself"** was the button: a press on a module closes its open menu (a click outside the
  menu) and the release then opened it again, about 100 ms later in the log. A release that follows a press which
  closed the module's own menu no longer opens it. Applies to every bar module with a menu. The log now has
  "background apps panel opened" next to the close line.
- **Panel width:** in tiles the name line is as wide as the tiles row, so a long name is cut instead of widening
  the panel.
- **Pixelated icons:** icons Windows shows without a program behind (volume, microphone) exist only at the tray
  size (16 px at 100%). Stretched to a 32 px tile they looked pixelated; pictures in the panel are never drawn larger
  than they are (`StretchDirection.DownOnly`), and the tray icon's pixels are read at the bar's DPI. Not checked
  above 100% scaling.

## 2026-12-09: Background apps panel (10b)

The `tray` bar module, built on spike 10a's tray host. Measured on build 26300 with the author's apps (14-21 icons).

- **The host loses first place while Veneer hides the taskbar.** The spike never saw it (taskbar visible): about
  150 ms after Explorer's taskbar is hidden, Explorer puts its `Shell_TrayWnd` back in front, and no WinEvent marks it.
  The host now looks again 0.5 s and 2 s after each Explorer event (a one-shot timer that only events start, so it
  never runs on its own). Measured: first place held for the whole run. An icon added inside that half second goes
  only to Explorer until the app's next update.
- **Asking apps again.** When first place was lost, the host asks the apps once more for their icons after things
  settle. Not with a broadcast: Explorer answers `TaskbarCreated` by showing its taskbar, Veneer hides it, Explorer
  takes first place again, and the loop ran every 3 s (measured). So the host posts it to every top-level window except
  Explorer's, and ignores losses in the 10 s after its own request (the apps' re-adds move Explorer's taskbar too).
- **Explorer's own icons** (volume, "microphone in use") come from `explorer.exe`: they show their own icon and text,
  not File Explorer's name and folder icon. App names come from the program (as in the dock), never from the
  title of the tray icon's hidden window.
- **One setting for theme and user:** the bar field `trayLayout` (`tiles`, `list`, `grid`). The theme sets the
  default, the user's override wins, and "reset to theme value" works as for every other setting. Settings shows it
  only for bars with a `tray` module.
- **The panel is a menu** (`ContextMenu` with one item that is only its content): the theme's `menu` style, blur,
  placement, auto-hide while open and the Windows 11 look without a theme style come for free.
- **Clicks:** left and right as measured in 10a; a double click is a second click within 500 ms (the Windows
  default), so after a left click the panel stays open that long. Keyboard: arrows, Enter, Shift+F10 or the menu key.
- **Taskbar safety:** every lookup of the taskbar uses Explorer's `Shell_TrayWnd` (the shell window's process), never
  the host's. A `TaskbarCreated` that leaves Explorer's window unchanged is the host's, not an Explorer restart.
  Checked on the real system with the host running: normal exit, Veneer killed (the host leaves within 0.1 s, the
  watchdog restores), host killed (restarted at once), Explorer restarted.
- **Known limit:** apps draw their tray icons for the Windows taskbar's mode. A light theme on dark Windows shows
  white icons on a light panel.
- **Explorer restart.** With the host's `Shell_TrayWnd` present, a new Explorer builds its taskbar but sends no
  `TaskbarCreated` (measured): Veneer never hid the new taskbar and apps never sent their icons again. The host now
  also waits on Explorer's process and leaves with it (exit code 2); Veneer starts no host while Explorer's taskbar is
  missing and starts a new one on `TaskbarCreated`. Measured: one "Explorer restarted", taskbar hidden again, icons
  back. Icons added in the 2 s gap go only to Explorer until the app's next update.
- **At exit the host is not stopped:** the taskbar restore and the app bar removals reach Explorer through it
  (`SHAppBarMessage` goes to the first `Shell_TrayWnd`); it leaves by itself once Veneer's process ends. Measured:
  restore, then the host gone 0.1 s later.
- **The author's hand test** (real profile, Aqua): the three layouts from Settings, left/right/double click on
  WhatsApp, Discord and Steam, an app run as administrator, an app's notification, Start, Quick Settings,
  notifications and the clock: all fine. The keyboard focus on the first cell no longer lights it when the panel is
  opened with the mouse; it shows from the first key.
- **Open: the panel sometimes closes by itself.** Not found yet. Ruled out by measurement: the panel rebuilding on an
  icon update (8 runs opening it while icons arrived, 7 stayed open, with or without moving the focus first). Each
  close now logs whether it followed a click, whether the bar module was still shown and whether a Veneer window was
  active; with the foreground changes already logged, that separates another app taking the foreground from a bar
  rebuild.
- **Seen during the test:** the Snipping Tool's capture overlay counts as a full-screen app, so the bar switches to
  its plain look while a screenshot is taken (and the screenshot shows it).

## 2026-12-09: Background apps, spike 10a (`spikes/TrayHost`)

Question: can Veneer show the notification-area icons of other apps, and pass clicks to them, while the Windows
taskbar is hidden, with no hooks and no code in other processes? Measured on build 26300, Explorer running.

- **How icons travel.** `Shell_NotifyIcon` sends `WM_COPYDATA` (`dwData` 1) to the first top-level `Shell_TrayWnd`
  in z-order (hidden windows count). A second `Shell_TrayWnd`, `WS_EX_TOPMOST`, never shown, gets them first. Payload:
  signature `0x34753423`, the `NIM_` message, then `NOTIFYICONDATAW` with 32-bit handles. It is 1484 bytes here (more
  than the documented struct), but the fields we use sit where expected: flags @12, callback @16, `hIcon` @20, tip @24,
  state/mask @280, version @800, info title @804, GUID @936 (offsets from the start of `NOTIFYICONDATAW`, which is
  8 bytes into the payload).
- **Explorer keeps working.** Every message is passed on unchanged with `SendMessageTimeout` to Explorer's own
  `Shell_TrayWnd`, and its answer goes back to the app. Author's hand test: the taskbar icons, Start, Quick Settings,
  notifications and the calendar all behave as before. If our window goes away, apps simply reach Explorer again.
- **App bar messages travel the same way** (`dwData` 0: `APPBARDATA` with a 32-bit `hWnd`, 40 bytes, then the `ABM_`
  message @40, a 64-bit value @48 and a process id @56). Called from another process, the value is a shared-memory
  handle made for the process that owns the tray window, and forwarding works (`ABM_GETTASKBARPOS` returns the right
  rect). **Called from the process that owns our tray window, the answer comes back empty.** Veneer's bars use
  `SHAppBarMessage`, so the tray window must live in a **separate process**, not in Veneer.
- **Icons that already exist.** A `TaskbarCreated` broadcast makes running apps add their icons again (about 20 here).
  Explorer refuses an add for an icon it already has, and Everything then retried every second, even after the spike
  quit. Answer "yes" to an add that Explorer refused: the icon is on the taskbar already, and the retries stop.
- **First place.** Explorer's taskbar moves above ours when the user uses it (Start, flyouts). WinEvent hooks
  (`EVENT_SYSTEM_FOREGROUND`, plus `EVENT_OBJECT_SHOW`..`EVENT_OBJECT_REORDER` for Explorer's process only) take first
  place back without polling. A 2 s diagnostic check still saw one loss before the event fixed it (gap under 0.5 s):
  icon changes sent in such a gap reach only Explorer. Accepted; while Veneer hides the taskbar this is rarer.
- **Clicks.** Measured with a test app clicked on the real taskbar: version 0 left click = `WM_LBUTTONDOWN`,
  `WM_LBUTTONUP` (`wParam` = id, `lParam` = event); version 4 = the same plus `NIN_SELECT`, with `wParam` = anchor
  x | y << 16 and `lParam` = event | id << 16; double click = `WM_LBUTTONDBLCLK`, `WM_LBUTTONUP`; right click on
  version 4 adds `WM_CONTEXTMENU`; hover on version 4 sends `NIN_POPUPOPEN`/`NIN_POPUPCLOSE`. The panel posts the same
  sequences after `AllowSetForegroundWindow(app pid)` (the panel is in front after the click). Author: left, right and
  double click work (WhatsApp, Discord, test apps).
- **Traps found.** Icons identified by GUID (WhatsApp, Discord) send `hWnd` 0 in later calls: keep the window known
  from the add. Apps send icons of 16, 32 or 51 px: copy the handle at once (`CopyIcon`, the app may destroy it) and
  draw every icon at `SM_CXSMICON`, like the taskbar. Some apps change their icon every second (Logitech G HUB).
- **Not tested yet:** Explorer restart while the tray window runs, elevated apps, balloons through the host (the
  spike's own balloon was not reported by the author).

**Outcome for 10b:** a tray host process (`Veneer.App.exe --tray-host <veneer pid>`, quits with Veneer) owns the
`Shell_TrayWnd`, forwards everything to Explorer and sends Veneer the icon list over `WM_COPYDATA` (keys, window, id,
callback message, version, tip, hidden, icon pixels). Veneer posts the clicks itself. A crash of either side loses
nothing: Explorer always has every icon. Veneer's own code that looks for `Shell_TrayWnd` (hiding the taskbar,
`TaskbarCreated`) must skip the host's window and must not treat the host's broadcast as an Explorer restart.

## 2026-12-04: Identity (Veneer's own look)

Designed with the author (spec: `docs/superpowers/specs/2026-12-04-identity-design.md`). The identity is Veneer's
own UI only (Settings and other Veneer windows, tray icon, exe icon, README); themes still decide the desktop.

- **Author's choices:** clean and calm, "liquid glass, transparency, minimal". The face is style **B, glass and one
  calm tone, in Sage**. Styles Neutral / Tone / Layers and tones Sage, Mist, Lavender, Slate, Windows accent are user
  preferences (Settings › General › Appearance, saved in `settings.json` as `identityStyle` / `identityTone`). No free
  color picker. Logo: mark 1, a white rounded V on a rounded square, no dot. Type: Nunito. Voice: calm and short, no
  slogans. Menus stay theme-styled.
- **Colors are design choices, not measurements** (there is no reference to match): Sage `#4F9A92`, Mist `#5B84A8`,
  Lavender `#8A7FC0`, Slate `#5F6B7A`; the Sage logo gradient `#55A098` to `#3F857E` (the mockup's lighter top end
  darkened until the white V reaches 3:1).
- **Contrast is computed, then tested** (`IdentityPalette`, `IdentityTests`): text 4.5:1 (secondary text at opacity
  0.7 too), accent fills 3:1, text on the accent 4.5:1, logo V 3:1. Each is measured over the tint on pure white and
  on pure black, on the bare tint and on cards, because the glass can sit over any wallpaper. The tint's alpha is the
  lowest that passes. Worst cases (minimum over both backdrops, bare tint and cards):

  | Style / tone | Mode | Tint | Text | Accent | Text on accent |
  |---|---|---|---|---|---|
  | Tone / Sage | dark | `#E0202B2E` | 7.57 | 3.07 | 6.16 |
  | Tone / Sage | light | `#D0E6EEEF` | 9.20 | 3.33 | 6.00 |
  | Tone / Mist | dark | `#DC212930` | 7.37 | 3.06 | 6.29 |
  | Tone / Mist | light | `#D4E7ECF1` | 9.46 | 3.24 | 5.69 |
  | Tone / Lavender | dark | `#E0262933` | 7.61 | 3.15 | 6.29 |
  | Tone / Lavender | light | `#D0EBECF3` | 9.23 | 3.22 | 5.79 |
  | Tone / Slate | dark | `#DC22272C` | 7.46 | 3.05 | 6.20 |
  | Tone / Slate | light | `#D4E7EAED` | 9.37 | 3.06 | 5.43 |
  | Tone / Windows (`#0067C0`) | dark | `#D8182633` | 7.31 | 3.27 | 6.79 |
  | Tone / Windows (`#0067C0`) | light | `#D4E0EAF3` | 9.28 | 3.17 | 5.67 |
  | Neutral | dark | `#D41B1F23` | 7.45 | 4.93 | 10.04 |
  | Neutral | light | `#CCF3F5F7` | 9.49 | 9.49 | 16.60 |

  Layers uses the Tone values. The alpha is conservative: Acrylic already blurs and tints what is behind, and the
  rule assumes pure white or black. Loosening it needs a measured Acrylic output, not a guess.
- **Glass on `VeneerWindow`:** `DwmExtendFrameIntoClientArea(-1)`, `DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_TRANSIENTWINDOW`
  (Acrylic), `DWMWA_CAPTION_COLOR = DWMWA_COLOR_NONE`, the HwndSource background transparent and the identity tint
  as the window background. `WindowChrome.GlassFrameThickness` goes from 0 to -1 while the glass is on. With the frame
  over the client area DWM draws its own caption buttons under Veneer's; removing `WS_SYSMENU` (with
  `SWP_FRAMECHANGED`) hides them, and Alt+Space opens the system menu from Veneer's own key handler. An inactive window
  gets Windows' solid backdrop (by design). With reduced effects (transparency off, energy saver) the tint is opaque
  and the backdrop is off.
- **Fluent brushes:** the identity colors go on the window's own resources, so theme menus keep their look. Fluent's
  control brushes (checkbox, radio, slider thumb, accent button, list pills) take the Windows accent by
  `StaticResource` when the Fluent dictionary loads, so they are overridden by name too (keys from
  `PresentationFramework.Fluent` 10.0). If a Fluent update renames them, those controls show the Windows accent.
- **Nunito:** SIL OFL 1.1, from `googlefonts/nunito` at commit `8c6a9bb9732545b9ed53f29ec5e1ab0ff53c4e6f`. Only a
  variable font is published and WPF reads only its default instance, so `tools/fonts/make-nunito.ps1` cuts static
  Regular (400) and SemiBold (600) with fontTools 4.55.3 in a throwaway venv, after checking the SHA-256 of the
  download. The license ships next to the exe (`Fonts/Nunito-OFL.txt`) and in `THIRD-PARTY-NOTICES.md`.
- **Logo:** drawn in code (`BrandMark`) in the user's tone for the title bar, the window icon and the tray icon (at
  the tray's size for the DPI, the V never thinner than 1.6 px); `tools/app-icon/make-icon.ps1` draws the same
  geometry in Sage for `veneer.ico` and `docs/logo.png`.
- **README picture:** `settings-render` draws the window off-screen, where there is nothing behind the glass, so
  `docs/screenshots/settings.png` is rendered with Windows transparency effects off (the opaque look, real output).

## 2026-12-04: Releases are drafts, not pre-releases; 0.2.1 tests the real update

- The release workflow now makes a plain **draft** (no `--prerelease`). The update check reads GitHub's
  `releases/latest`, which skips pre-releases, so a release published with the pre-release box still ticked would
  never reach installed copies. The draft step stays: nothing is public before the author signs and publishes.
- **0.2.1** carries only this change. Its purpose is the first real automatic update on the author's PC
  (0.2.0 → 0.2.1: notice, download, signature, "Restart to update", folder swap, taskbar back); until now the install
  was only checked in a sandbox with a test key.
- **Result** (same day): published, signed, then 0.2.0 in the author's `Documents\Veneer` found it ("Check now"),
  downloaded and verified it in about 4 s, and on "Restart to update" gave the taskbar back, swapped the folder and
  started 0.2.1 two seconds later; `Veneer.old` deleted, no dirty state. The staging folder stays until a Veneer runs
  for 2 minutes (by design).
- **Log lines lost between processes**: the helper's last lines ("started") were missing although its work was done.
  Two Veneer processes appending to `veneer.log` at the same moment: `File.AppendAllText` fails on the sharing
  violation and the lines were dropped. `Log.Flush` now tries up to 10 times, 50 ms apart (at most 0.45 s, only when
  the file is busy), then drops them as before. Reproduced by a test that holds the file open.

## 2026-12-04: Signed automatic install (0.2, second update block)

- **Our own key, kept on the author's PC** (author's choice, 2026-12-04, over a GitHub secret that lets CI sign):
  whoever takes over the GitHub account or the CI still cannot sign a release. ECDSA P-256 with SHA-256 (in .NET, no
  new dependency), signature in IEEE P1363 form, base64 in `<zip>.sig`. The private key is a PKCS#8 file encrypted
  with the author's password (AES-256, 600,000 PBKDF2 rounds), made by `tools/release-signing keygen`, which refuses
  to write inside a git repository or over an existing key. The public half is `UpdateSignature.PublicKey`. Losing
  the key or the password means installed copies stop installing by themselves (they still show the notice).
- **What is signed**: `veneer-update-v1`, the version, the zip's file name and its SHA-256. Veneer rebuilds that text
  from the version it expects and the bytes it downloaded, so a signature for another release (an older one passed off
  as new, or another file) never matches. Nothing is read from the `.sig` but the signature.
- **Release steps**: the workflow still makes a draft; `tools/release-signing/sign-release.ps1 vX.Y.Z` downloads its
  zip, checks it against the workflow's `.sha256`, signs it (the tool also checks the signature against the key built
  into Veneer, so a wrong key is caught before publishing) and uploads the `.sig`. Then the author publishes.
- **Download**: release builds only, after a check finds a newer release. Addresses built from the tag
  (`github.com/.../releases/download/vX.Y.Z/<file>`, which redirects to `release-assets.githubusercontent.com`, checked
  with curl), never taken from the answer. The `.sig` first (a 404 means "not signed": notice only), then the zip,
  hashed while it is written, cut off past 300 MB or 15 minutes. Signature checked before anything is unpacked; the
  unpack uses the theme zip checks (paths, links, sizes) without the file-type list: 500 MB, 100 MB a file, 3,000
  files (a release is 159 MB in 278 files, the largest 25 MB, measured). Staging in `%APPDATA%\Veneer\updates`.
  Not when Veneer's folder or its parent cannot be written to (Program Files): notice only, with the reason.
- **Install only on the user's click** ("Restart to update" in Settings, the Veneer menu and the logo notice), never
  by itself. The running Veneer starts the new version's exe from staging as the helper (`--finish-update <pid>
  <folder> [args]`), waits up to 20 s for it to answer, and quits through the normal exit path (taskbar back). The
  helper waits for it, renames the folder to `<folder>.old` (Windows refuses as a whole while a file is open, so it is
  retried for 30 s while the watchdog ends), copies the new files in, and starts the new Veneer with the same
  arguments. Once that Veneer has built its surfaces it signals `Local\Veneer.UpdateStarted`; then `.old` is deleted.
  No signal in 90 s, or the new Veneer ends: it is ended, the new files removed, `.old` put back and started again.
  A release whose exe cannot even run the helper leaves the old Veneer running.
- **Checked in a sandbox** (copy of a debug build in a scratch folder, `VENEER_HOME`, `--keep-taskbar`, a throwaway key
  through `VENEER_UPDATE_TEST_KEY`, debug builds only): 0.1.0 → a signed 9.9.9 installed and started in 5 s, `.old`
  gone; a signed release with a broken `Veneer.App.dll` left 0.1.0 running ("the update helper did not start"); a signed 9.9.7 that ends before it reports a good start (`VENEER_TEST_FAIL_START`, debug only) was removed and 0.1.0 put back and started again in 3 s, `.old` gone.
  Debug builds never download by themselves and refuse `update-local` from their build output.
- 0.1.0 has none of this: 0.2 is installed by hand once, and the first real automatic update is 0.2 → 0.3.

## 2026-12-03: Update check (0.2, first of two blocks)

- **Two blocks** (author, 2026-12-03): first a check that only tells, then automatic install with a signature check.
  A download without our own signature would let whoever takes over the repository or a release install anything.
- **The check**: off by default (Settings › General, `checkForUpdates` in `settings.json`). When on, at most once a
  day (`lastUpdateCheck`, failures included, so an offline PC retries the next day rather than in a loop); "Check
  now" works with it off, because the user asked. One `GET` to GitHub's `releases/latest` (drafts and pre-releases
  are not returned, and are ignored if they were), User-Agent `Veneer/<version>` (GitHub refuses requests without
  one), 20 s timeout, answer capped at 1 MiB. Checked against GitHub for real from the sandbox: "0.1.0 is the latest".
- **The answer is untrusted**: only a `vMAJOR.MINOR.PATCH` tag is read from it (`\z`, not `$`: .NET's `$` also
  matches before a final newline, and a test caught it). The page opened is built from that tag
  (`github.com/Mynamesdsuper/veneer/releases/tag/<tag>`), never taken from the answer's `html_url`.
- **The notice**: once per new version (`updateAnnounced`), as a notification from the notification-area icon
  (`NIF_INFO`, respecting quiet time; a click opens the release page), plus a first item in the Veneer menu and a line
  with "Open the release page" in Settings for as long as Veneer runs. A daily timer (`DispatcherTimer`, re-armed for
  the time left), not polling; the request is awaited and the settings file is read and written off the UI thread.
- `settings.json` reads and writes now share one lock: the check uses the file from a background thread; two
  read-change-writes at once could lose a key, and a read in progress makes the writer's file swap fail.
- Self-test steps `update-check` (one real request) and `update-pretend:<version>` (notice, menu item and Settings
  line without the network). The author saw the notification with the Windows taskbar hidden.
- **In the top bar too** (author's choice among a logo badge, a bar "notices" module, or waiting for the island): a
  dot on the `logo-menu` logo while there is a notice, and the notice as the logo menu's first item. It works with
  every theme without changes; a theme styles it with `badge.color` and `badge.size`. The default (Windows accent
  color, 3/8 of the 16 px logo) is Veneer's own, not measured from a reference. The notice is generic
  (`Modules.Notice`), so later notices can use the same dot. The Windows notification stays, once per version.

## 2026-12-03: Quality-of-life before 0.1.0 (Phase 9d)

- **Minimize animation toward the dock: postponed** (spike `spikes/GetMinRect`). A hidden top-level window with
  `RegisterShellHookWindow` does get `HSHELL_GETMINRECT`, also for other processes' windows, on minimize and restore,
  and only while "animate windows when minimizing" is on (`SPI_GETANIMATION`; off on the author's PC, the spike turns
  it on for the session only, no `SPIF_UPDATEINIFILE`). The `SHELLHOOKINFO` it points to is a copy in our process:
  the rect we write is not read back. Seen by the author: without an answer the window shrinks toward the taskbar;
  answering TRUE with our rect makes it vanish in place (Windows uses the uninitialized rect it sent). Docks that
  redirect the animation load a hook DLL into other processes, which our rules forbid. The other route (own animation
  with a DWM thumbnail while Windows' animation is off) is real work, so it moved after 0.1.0 (author, 2026-12-03).
- **Auto-hide for bars, and a slide for every surface.** Bars got the dock's `autoHide` (theme key and a toggle in
  Settings › Customize, saved as a user override, so it works with any theme). The slide moves the real windows
  (`SetWindowPos`, 300 ms, cubic ease-out both ways) and fades them (composition glass and WPF content; a DWM-drawn
  backdrop cannot fade, so there only the tint and content do), from where they sit to just past the outer side of
  their strip; composition
  glass moves with its window, so nothing has to be redrawn. Frames are capped at 8 ms like the dock's magnification.
  With reduced effects the surfaces appear and go at once. A surface stays out while one of its menus is open.
  Known limit: on a monitor with a neighbour on that side, the sliding surface shows on the neighbour for the 300 ms
  (single monitor for now, like the rest of the layout). An auto-hidden bar's 2 px edge strip, like the Windows
  taskbar's, takes the clicks on the outermost pixels of maximized windows under it.
- **Show desktop**, done by Veneer: the app windows (the taskbar's rule) are minimized without activation, and the
  next click brings back the same ones, back to front, if none was restored in between. `IShellDispatch4.ToggleDesktop`
  was tried first: in the author's hand test it acted once and then never again, and in a self-test (no real input)
  it never acted. Ways in: a `show-desktop` bar module (in Strip, and in Aqua after the clock: the author asked for a
  visible button) and a 4 px almost invisible square in the bottom-right
  screen corner, where the end of the Windows taskbar was. The corner is a user setting in Settings › General
  (`showDesktopCorner` in `settings.json`, on by default; author, 2026-12-01) and goes away while a full-screen app
  is in front.
- **Clock and status clicks**: checked on this PC (build 26300) by the author: `ms-actioncenter:` opens notifications
  and calendar, `ms-controlcenter:` (registered to `ShellHost.exe`) opens Quick Settings. The clock became a clickable
  module (it gets the bar's hover highlight); volume, network and battery open Quick Settings instead of muting or
  opening Settings pages (the mouse wheel still changes the volume). On a Windows build without `ms-controlcenter:`
  the click only writes "could not start" to the log.
- **Dock and `apps` clicks like the taskbar**: a click on the app whose window is in front minimizes that window
  (the last foreground window of another process: in the author's hand test the foreground window at click time was
  sometimes Veneer's own, so the first version only ever activated); a middle click starts the
  app again (pinned entry, or the running app's entry), which opens a new window in most apps. A self-test cannot
  check the minimize: a window started by Veneer does not get the foreground without real input (Windows'
  foreground lock), so it is in the author's hand tests.
- **After the author's first hand test**: "Hide the top bar automatically" is also a switch of its own in Settings ›
  General (author: a separate preference); it writes the same `autoHide` override on the theme's top bars. Every
  rebuild now re-maximizes maximized windows when the reserved strips changed (turning a bar to auto-hide left
  maximized apps below the old bar's strip). The dock magnification ramp is 160 ms with a smoothstep.
- **After the second hand test**: animations looked choppy. The author's display runs at 164 Hz (6.1 ms a frame).
  The first fix (step only when DWM's frame counter moved) was not enough; a frame log then showed why.
- **Frame log** (`--frame-log`, off by default): one CSV row in `logs\frames.csv` per frame Veneer draws (slides,
  dock magnification ramp, dock hover): time since the previous step, refreshes since it, UI thread work, DWM's
  refresh period and its missed/dropped/late counters; a summary per kind goes to the main log at exit. A background
  thread writes the file. Findings (sandbox, 6 reveal/hide cycles each):
  - Animations were driven by WPF's `CompositionTarget.Rendering`, which does not beat evenly: with only window moves
    (a slide without fade) it slowed to one step every ~31 ms; with the fade it gave 6 ms steps with 20-35 ms gaps
    (p99 29-35 ms).
  - DWM's `cFrame` and `cRefresh` advanced 2-4 times per 6 ms refresh on this PC (it also has two virtual displays),
    so they cannot count frames; refreshes are counted from the time and the refresh period.
  - Now a background thread waits for each DWM composition (`DwmFlush`) and posts one step to the UI thread, never two
    queued (`FrameTicker`); it runs only while something animates or the mouse is on the dock. Steps p50/p95/p99:
    bar 6.0/6.9/7.3 ms, dock 6.0/7.4/9.2 ms, both at once about 99% on the next refresh. The dock fade costs
    1.2 ms of UI thread work a step (p99 4.6-5.4 ms), so it stays. Dock hover layouts are drawn at most once per
    frame instead of once per mouse move.
  - The author's 15-minute run with `--frame-log` (5,805 frames, DWM missed/dropped 0): bar slide 93% on the next
    refresh, dock slide 84%, dock magnification ramp 70% with 4.5 ms of work a step (p99 17, max 40 ms). A split
    measurement put it on the plate: resizing the per-pixel transparent plate window cost 9.8 ms a frame. With
    composition glass the plate window is now made long enough for the most magnified row once
    (`iconSize × (maxScale − 1) × (radius + 1)` on each side) and only the glass is stretched inside it
    (`GlassPlate.SetBounds`: composition values, no resize, no WPF redraw); the window has no content, so its empty
    ends let clicks through, and the icons window takes the clicks on the plate. Plate step 0.01 ms; the dock sweep
    went from 61-73 fps to 161-165 fps at 164 Hz (the sweep self-test now runs on `FrameTicker` too). Minimize on
  click now trusts only the foreground events (the last app window seen there), and never "minimizes" a window that
  is already minimized: after show desktop the minimized window stayed the foreground one, so the dock kept
  minimizing it instead of bringing it back.
- Dock names: an exe with no file description (a Steam game) gave the shell's name, the file name with `.exe`, and an
  AppUserModelID missing from the Apps folder (Steam's `valve.steam.client`, on `steamwebhelper.exe`) gave the exe
  file name. The window title now comes before the file name ("Rayman Legends Retold", "Steam"); the file name is not
  cached, so a pinned app that starts later gets its title. The bar's active-app name keeps the file name first: a
  title there changes with the open document.

## 2026-12-01: Release packaging, sandboxed tests, theme format 1 (Phase 9c)

- **Release zip**: `.github/workflows/release.yml` runs on a `v*` tag: build, test, `dotnet publish` win-x64
  self-contained with `-p:Version` from the tag (`vMAJOR.MINOR.PATCH` only), then a **draft pre-release** with the zip
  and a `.sha256` file. The author presses "Publish". Not single-file and not trimmed (WPF does not support trimming,
  and a folder keeps `themes\` next to the exe where `ThemeFolders` looks). `SatelliteResourceLanguages=en;it`
  drops the framework's other language folders: 422 → 278 files, 167 → 159 MB unpacked, 67 MB zipped. No code
  signing: the README explains SmartScreen and how to check the hash.
- **Self-contained build checked locally** (unzipped into a scratch folder, sandbox `VENEER_HOME`, Windows settings
  left to Windows): bundled themes found next to the exe, taskbar hidden and restored on `--quit-after`, and
  restored by the watchdog after `Stop-Process -Force` (the watchdog is the same exe, started from
  `Environment.ProcessPath`). Work area, `StuckRects3`, `Run` and `RunOnce` identical to the record taken before.
- **Tests no longer touch `%APPDATA%\Veneer`**: a `[ModuleInitializer]` in the test assembly sets `VENEER_HOME` to a
  temp folder before `AppPaths` is first read, and deletes it at exit; a test checks `AppPaths.Root` is under temp.
  Before this, every test run added "settings.json: 'b' is an invalid start..." lines to the real log.
- **Theme format**: schema version 1 is the one 0.1 reads. Optional fields can be added without a new version; a
  breaking change bumps it. Added to theme-format.md: where themes live, a short "making a theme" workflow (live
  reload, errors in Settings › Theme), where the overrides file is, surfaces hiding for full-screen apps. A test that
  every key the binder reads is documented was not added: the binder has no single key list (a script check
  against `ThemeBinder.cs` and the App modules' option reads found no undocumented key).
- `Veneer.App` has `<Version>0.1.0</Version>`, so Settings › About shows 0.1.0 also in local builds.
- **Explorer restart while Veneer runs** (author's hand test): Explorer saves the taskbar settings it has, so
  `StuckRects3` holds auto-hide ON. Veneer's restore on exit sets the live state right (`ABM_GETSTATE` 0), but
  Explorer writes the registry lazily: it still said ON afterwards. A clean Explorer exit (`0x5B4` to
  `Shell_TrayWnd`) wrote OFF, and the new Explorer started with auto-hide off. Left as is: the only gap is an Explorer
  crash or power loss before its next clean save, and the restore path cannot force that save.
- **Dock plate growing without end**: past either end of the row, the magnifier's "keep the point under the cursor"
  shift followed the cursor; the plate stretched with the row and kept the mouse over the dock, so moving outward
  stretched it again. `Magnifier.Layout` now clamps the cursor to the row (test
  `Cursor_past_the_ends_does_not_drag_the_row_along`).

## 2026-11-26: Measured performance and the stress test (Phase 9b)

- **How it is measured**: `tools/perf` starts Veneer itself in a sandbox `VENEER_HOME` (wallpaper, accent and mode
  left to Windows), reads it from outside once a second (`Process` for CPU, memory and handles; `GetGuiResources` in
  `Veneer.Interop.ProcessCounters` for GDI and USER objects) and writes a CSV and a summary. Veneer ends itself
  with the new `--quit-after <seconds>` option (Release too), so every run goes through the normal exit path and
  logs the slowest UI answer. The verdict logic is `Core.PerfSummary` (tested): minutes 2-3 against the last
  3 minutes; handles, GDI and USER may grow by 5% or 20, private memory by 10%; the working set is not judged.
- **Stress load**: test windows, each in its own process (`perf window`, WinForms): open, minimize, restore, close,
  about 3 s each, 6 at a time, about 90 a minute. The dock shows them as a running app (checked with `dock-shot`).
- **Results** (Release, Aqua, taskbar hidden, Ryzen 5 5600X, 32 GB, build 26300, 1920×1080 at 100%), CPU as share
  of the whole machine, start-up (first 10 s) left out:
  - At rest, 10 min: CPU 0.006% average, 0.52% highest second; private memory 86–89 MB; handles ~1,040, GDI 78,
    USER ~50, flat. Watchdog: 0.00% CPU, 8.5 MB private, 29.5 MB working set.
  - Stress, 15 min, 1,350 windows: CPU 0.023% average, 1.83% highest second; handles 1,021 → 1,021, GDI 78 → 78,
    USER 49 → 49; no stall; slowest UI answer 230 ms.
  - Private memory under stress went 93 → 105 MB (the tool says "grows"). A Debug run with a forced full
    collection (new self-test step `gc`) at minutes 2, 7 and 11 gave a managed heap of 3.0 / 2.9 / 2.9 MB and private
    memory of 91.3 / 92.3 / 91.0 MB: garbage not collected yet, not a leak. From outside the two look the same,
    so a "grows" on private memory is checked with `gc` before calling it a leak (tools/perf/README.md).
  - First use costs memory once (Debug, measured one by one): the first dock magnification sweep about +50 MB, the
    first menu about +16 MB, a still hover about +1.4 MB. 90 more sweeps and menus kept it within 160–168 MB.
  - Dock magnification sweep: 77–79 fps, slowest frame 27–38 ms (Debug).
- **A first stress run was discarded**: the dock was clicked by hand at minutes 4 and 13 (the log shows the
  activations), and the first magnification's one-time cost looked like a leak. Runs need a PC nobody uses.
- **Full-screen notification**: during a 1-minute smoke run Explorer twice sent `ABN_FULLSCREENAPP` for about
  0.5–1 s (bars and dock hid and came back). It did not happen again in about 50 minutes of later runs. The log line now names
  the foreground window's class (never its title, which can hold personal text) so the next one can be traced.
- The taskbar came back identical after each run (work area and `StuckRects3` compared with a record taken
  before).

## 2026-11-26: Reduced effects and the stall watch (Phase 9a)

- **When effects are reduced**: Windows "Transparency effects" off, or energy saver on (battery saver before
  Windows 11 24H2). Rule in Core (`ReducedEffects.Active`, tested). A full-screen app needs no rule: bars and dock
  are already hidden then, and DWM does not compose hidden windows.
- **What changes**: every surface and pop-up with `blur: true` loses the blur, and its background is drawn without
  its alpha (`#66FFFFFF` → `#FFFFFFFF`), like Windows' own acrylic fallback (a solid color). Surfaces without blur
  keep their look. This reuses the `blur: false` path from Phase 8b, so there is no second drawing path. The theme
  stays unchanged on disk and in the settings window; only the surfaces are built from the reduced copy
  (`ReducedEffects.Apply`). Open: a glass surface without a background stays see-through (no theme has one); a
  theme fallback color can be added if one needs it.
- **How Windows tells us** (event-driven, nothing polls): transparency through WinRT
  `UISettings.AdvancedEffectsEnabled` and its `AdvancedEffectsEnabledChanged` event (read on the thread pool);
  energy saver through `RegisterPowerSettingNotification` on the message window, for both
  `GUID_ENERGY_SAVER_STATUS` and the older `GUID_POWER_SAVING_STATUS` (GUIDs from `winnt.h`, Windows SDK
  10.0.26100). Windows sends the current value right after registering.
- **Measured**: with the transparency setting turned off and on (registry value plus the `ImmersiveColorSet`
  broadcast, as Settings does), the bar went to a solid color and back within about 0.5 s each time; the change
  event fired before the broadcast. Energy saver: registration works; switching it on is still to be tried by hand
  (no command switches it on a desktop PC).
- **Stall watch** (`StallWatch`, App): a background thread asks the UI thread for a no-op at `Send` priority once
  a second. No answer within 1 s → the log gets "not answered … (doing: X)" and then the full pause length. .NET
  cannot read another thread's stack, so `X` is the last mark set with `StallWatch.Doing(...)` (surface rebuild,
  theme load, settings window, dock icon load). The exit line gives the slowest sampled answer. Cost: one wake-up
  per second on two threads. Tested with the new `stall:<ms>` self-test step (2.5 s block → logged as 2324 ms from
  the first ping).
- **Log writes no longer touch the disk on the caller's thread**: `Log.Write` queues the line and a background
  thread appends it; `Log.Flush` runs at exit, on crash (in `Cleanup`) and on `ProcessExit`.
- **Measured on the test PC** (Aqua, Debug build): building the bar and the dock takes 650–680 ms at start (icons
  not cached yet) and about 500 ms on a later rebuild. The time goes to WPF window creation (about 50 ms per
  window), app-bar registration and removal with Explorer (about 60 ms each) and the dock's first refresh (about
  190 ms). It only happens at start (nothing is on screen yet), on a theme or profile switch, a display change or a
  reduced-effects change. Accepted for now; app-bar calls must stay on the window's own thread.
- **Still on the UI thread, accepted**: small reads done when the user acts (the Veneer menu reads the profile and
  theme folders and the autostart value; the settings window reads its files; the light/dark check reads
  `windows.json` and one registry value). Each is a few hundred bytes on a local disk. The stress test (9b) runs
  with the stall watch on to catch any that matter.

## 2026-11-26: Dock items: window dots, window list, Downloads, Recycle Bin (Phase 8c)

- **One mark per window**: theme `runningIndicator.mode` = `app` (default, one mark, like macOS) or `window` (one
  per open window, up to three, a mark's size apart; lines share the old length). The dock redraws when an app's
  window count changes (the count, capped at 3, is part of the item signature). Values are Veneer's own, not
  measured from a reference: no reference theme uses window dots yet.
- **Window list**: the dock menu of a running app lists its windows, most recently used first, by title
  (`GetWindowText`: for another process's window Windows answers from its own copy, so a hung app cannot block the
  dock). A click brings that window to the front. Titles longer than 60 characters are cut; `_` is shown as is.
- **Downloads and Recycle Bin are theme booleans** (`downloads`, `trash`), not entries in the pinned list and not
  an `extras` list as first planned: two booleans reuse the settings window's toggles, origins and "reset" as they
  are. They sit at the very end of the dock after their own separator, Downloads first. Bundled Aqua and the local
  Golden Gate theme turn both on; Strip has no dock.
- **Downloads**: the folder comes from `SHGetKnownFolderPath(FOLDERID_Downloads)` (it can be moved). A click (left
  or right) reads the 10 newest entries on a worker thread (`DownloadsStack.Latest`, in Core with a test): newest
  by the later of creation and write time, because browsers keep the server's date as the write time. Hidden,
  system, links and unfinished downloads (`.crdownload`, `.part`, `.partial`, `.download`, `.tmp`) are skipped. A
  menu entry opens the file through the shell, the same as a double click in Explorer (SmartScreen and the
  downloaded-file mark still apply). Fan and grid views stay in "After the first release".
- **Recycle Bin state**: `SHChangeNotifyRegister` on the bin (recursive, all events) plus the global
  `SHCNE_UPDATEIMAGE`, posting a message to the dock window; after a 300 ms quiet time `SHQueryRecycleBin` runs on a
  worker thread (it asks every drive). Measured: a file sent to the bin by another process turned the icon full
  0.1 s later. Icons: theme `iconOverrides` `dock:trash` / `dock:trash-full` (full falls back to `dock:trash`, so a
  theme keeps one look), else the Windows stock icons `SIID_RECYCLER` / `SIID_RECYCLERFULL`.
- **Emptying and dropping** run on their own STA thread (shell operations show their own windows and may take
  long). Empty = `SHEmptyRecycleBin` without `SHERB_NOCONFIRMATION`, so Windows asks first (Microsoft's docs; the
  self-tests never empty the bin, so this is still to be tried by hand). The menu item is disabled while the bin is
  empty. Dropped files go through `SHFileOperation(FO_DELETE, FOF_ALLOWUNDO)`: to the bin, with Windows' progress
  and its question for files too big for the bin. Tested with the `trash-drop` self-test step (the file landed in
  the bin); a real drag from Explorer is still to be tried by hand.
- New self-test steps: `dock-shot` and `menu-shot` (drawn by WPF, no screen copy, so no other window can be in the
  picture), `menu-count`, `trash-drop:<path>`; `app` can run twice for an app with two windows.
## 2026-11-26: Lessons from WacOS (look only)

- WacOS (source-available, reuse forbidden) was read again to see how it gets so close to macOS. The findings, the
  picked ideas and what Veneer will not do are in [roadmap.md](roadmap.md#ideas-from-wacos). Only product ideas and
  public Windows API names are taken; no code, shaders, algorithms or constants.
- **New rules in `CLAUDE.md`:** the UI thread never waits for the disk, the registry or another process; costly
  effects have a cheap fallback (transparency off, battery saver, full-screen app); no code loaded into other
  processes, no reading other apps' pixels unless the user turns it on; theme look values are measured in a
  reference, with the source noted here; README claims about safety, network and performance must be checked.
- **Its glass, in short:** the base is the same as Veneer's dock glass (the compositor's host backdrop clipped to a
  rounded shape), plus GPU effects for blur and color boost and a drawn edge highlight. Its refracting glass needs a
  capture of the windows behind it, which is costly and has privacy questions: for Veneer it is a later, opt-in
  spike (level 2), after the frosted level 1.
- **README** reorganized: badges, contents line, screenshots in a grid with captions, new "Is it safe?" (checked:
  no network code, no elevation in the manifest, registry writes only under `HKCU`) and "Testing and stability"
  sections.

## 2026-11-26: SVG icon tool and the fidelity pass (Phase 8b)

- **`tools/svg-icons`** is a small console app with Svg.Skia 5.2.4, the only place that dependency lives (the app never
  references it). It is in `Veneer.slnx` so CI builds it. Input: a JSON map `{ "exe name": "path/to/icon.svg" }`,
  the SVG folder and the output folder; output: `<exe name>.png`, 256×256, centered and scaled to fit, which is the
  name the dock already looks up in `iconFolder`. Store apps have no exe when pinned, so a theme maps their PNG with
  `iconOverrides` `aumid:` keys.
- **The map logic is in Core** (`Themes/IconMap`, tested): names must be valid file names, paths go through
  `AssetPaths.TryResolve` (no `..`, absolute paths or links, `.svg` only), nothing under a `links` folder (icon sets
  keep symlinks to other icons there), missing files are reported. The good entries are still converted.
- **It never writes into a repository.** The output folder is refused when it, or any folder above it, holds a
  `.git` entry: converted icons can be non-redistributable (GPL-3.0 icon sets), and this covers every repository,
  not only Veneer's. An output file that is a link is not overwritten.
- **Fidelity pass** with a local theme built from private references (not in the repository). Found and fixed: a
  bar with `blur: false` kept DWM's extended frame, so a see-through background showed DWM's dark frame color
  instead of the desktop. A bar without blur now uses the per-pixel transparent window (as rounded bars do), and a
  fully transparent background is drawn at alpha 1 so the bar keeps taking clicks. Side effects: such a bar's
  corners are rounded by WPF, and a floating one has no DWM shadow. The built-in fallback bar takes this path too
  (checked).
- **Known limit:** the repository check walks the folder names as written; it does not follow a junction that
  points into a repository.
- **Remaining differences** against the references: no system font like the reference's (Inter instead); the
  placeholder logo; no Downloads stack, Recycle Bin or separator before them (8c); no search or control-center
  icons in the bar; no text shadow on a transparent bar; a pinned app whose window reports another
  AppUserModelID (Steam) shows twice in the dock (carried over).

## 2026-11-25: The Strip theme, the apps module and floating bars (Phase 8a)

- **Strip = one floating bar, no dock.** Menu on a tile at the start, pinned and running apps in the center, status
  and clock (on a tile) at the end. Original art from the same generator as Aqua, now `tools/theme-art`
  (`-Theme aqua|strip`): dusk and dawn hills. From the author's taskbar inspiration only the cheap, data-only parts
  were taken (a floating pill and per-module tiles); widgets, folder tiles and the glass material stay for later.
- **The `apps` module shares the dock's logic.** Pinned + running apps, activation, pin/unpin/close and the overrides
  write moved from `DockWindow` to `AppList`, used by the dock and the module. The module's pinned list is the bar's
  `defaultPinned` (a surface key, not a module option): module lists are arrays and an override would replace the
  whole `start`/`center`/`end` list, freezing the theme's modules. `ThemeChanges.OnlyPinnedChanged` covers bars, so
  pinning in a bar updates it in place. The taskbar import fills docks and apps bars; its texts no longer say "dock".
- **Floating bars.** `margin` > 0: the shell reserves `thickness + margin` and the window sits `margin` away from the
  edge and both ends (`SurfaceLayout.Float`), through `AppBar.Place`'s fit callback. `cornerRadius` ≤ 8 uses DWM
  rounding and keeps the DWM shadow; above 8 the bar is drawn like the dock: per-pixel transparent window plus a
  `GlassPlate`. A `GlassPlate` hides its own window's WPF content, so then the modules live in a second transparent
  window owned by the bar and laid over it (the dock does the same with its icons); it follows the bar on shell moves
  (`AppBar.Moved`) and hides with it for full-screen apps.
- **Tiles.** A module `style.background` (+ `style.cornerRadius`) wraps it in a tile that spans the bar minus
  `highlightInset`; a clickable module's hover fills the tile.
- **Not done here:** drag to reorder in the `apps` module, a distinct indicator for the app in front.
- Self-test steps: `bar-shot` (screen copy of the bars only, plus 4 px), `bar-unpin:<text>`.

## 2026-11-25: Settings polish and Veneer's own window frame (Phase 7d)

- **One fixed Veneer frame, not a themed one** (the author's choice). Veneer's windows (settings, the taskbar import
  offer, the profile name dialog) share `VeneerWindow`: a 40 px title bar with the app icon, the title and Windows
  11-style caption buttons (Segoe Fluent Icons; Close turns red). A frame styled by the theme would need a theme
  format section; it can come later.
- **WindowChrome, glass frame 0.** WPF's `WindowChrome` keeps the native frame's behavior (move, resize edges, Aero
  snap, Win+arrows, Alt+Space system menu, double-click to maximize). With the DWM glass extended into the window
  (`GlassFrameThickness -1`), DWM paints its own caption under Veneer's: the accent-colored strip and the old
  caption buttons show through, and the window background turns black. With glass 0 the window is opaque and draws
  the Fluent `ApplicationBackgroundBrush` itself; no Mica.
- **Rounded corners must be asked for.** With the client area covering the whole frame, Windows 11 drew square
  corners and no border; `DWMWA_WINDOW_CORNER_PREFERENCE = ROUND` brings the rounded corners and the 1 px border
  back. The DWM shadow stays (pixels just outside the edge are darker than with the window closed).
- **Snap layouts.** Windows 11 shows the snap layouts flyout only where `WM_NCHITTEST` answers `HTMAXBUTTON`. The
  window answers it over its Maximize button; the clicks then arrive as non-client messages WPF never routes, so
  hover, press, click and double click of that one button are handled in the window procedure. Checked by the
  self-test step `frame-hittest` (sends `WM_NCHITTEST`: 9 on Maximize, 2 on the title bar, normal and maximized); the
  flyout itself needs a real mouse.
- **Maximized**: a maximized window is larger than the screen by its invisible resize edges, so the content gets
  that margin (`SystemParameters.WindowResizeBorderThickness`).
- **Settings layout.** Windows 11 navigation (icons, a subtle fill and a small accent bar instead of a solid accent
  block); every page on cards; pages fill up to 820 px and stay on the left. Where a value comes from is a small line
  under its name, and "Reset" shows only on the values you changed (a column of disabled buttons said nothing).
- **Screenshots without the screen.** `settings-render` draws the window with WPF instead of copying the screen, so no
  other window (the author's chats, games) can end up in a picture; `settings-mode:light|dark` switches that window
  only, so the README picture of both modes no longer changes the Windows mode. Renders have no shadow or rounded
  corners.

## 2026-11-25: Importing the taskbar's pinned apps (Phase 7c)

- **Source: the taskbar's own record.** Store apps pinned to the taskbar have no shortcut file; only
  `HKCU\...\Explorer\Taskband\FavoritesResolve` lists every pin, in taskbar order. It is a run of serialized shell
  links, each after its 4-byte size; Windows' own `ShellLink` object reads each one (`IPersistStream.Load`), so no
  undocumented format is decoded by hand. Desktop pins point at the shortcut files of `User Pinned\TaskBar` (or
  `ImplicitAppShortcuts`), which are read in turn. If the record cannot be read, the shortcut files are the fallback
  (desktop apps only, logged). Nothing on the system is written.
- **Which entry each pin becomes.** Running windows of desktop apps often do not carry the id their shortcut sets
  (Discord, Spotify, Explorer windows have none; Zen and Steam carry ids without `!`, which the pinned-list format
  reads as exe names). So: Store apps by AppUserModelID; desktop apps by the full path of their exe; Explorer (whose
  pin is a shell folder) as `explorer.exe`; other id-only desktop pins are skipped and logged.
- **Squirrel apps (Discord).** Their shortcut starts `Update.exe --processStart Discord.exe`, and the app runs from
  `app-<version>\`, a folder that changes on every update. The pin is the stub `...\Discord\Discord.exe`, which
  starts the newest version, and a full-path pin also matches the same exe one `app-*` folder below it. The name
  from the arguments may not leave the updater's folder. "Keep in Dock" on a running Squirrel app pins the stub too.
- **Replace, not merge** (the author's choice): the import replaces the dock's pinned list in the user's overrides
  (every dock of the theme), without duplicates; the theme's own list stays in the theme.
- **Offered once.** A small Fluent window (icons and names, Import / Not now) after the first theme load, when the
  profile's theme has a dock and the taskbar has something to import. The answer is stored as `pinImportOffered` in
  `settings.json`, next to the active profile; quitting Veneer with the window open is no answer. Not shown with
  `--theme` or during self-tests. Settings › Customize can run the import again.

## 2026-11-24: Settings window and translations (Phase 7b)

- **Built in code, in the Fluent style.** Like the bars and the dock, the window is built in C# (no XAML), and the
  app's `ThemeMode = System` gives it the Windows 11 look (Mica, Fluent controls) with no new dependency. Six pages:
  General, Profiles, Theme, Customize, Windows, Diagnostics. Opened from "Veneer Settings…" in the Veneer menu; the
  logo menu's own "Settings…" (Windows Settings) became "System Settings…" so the two are not confused.
- **One path for every change.** The window writes the same files as the menus (the profile's `overrides.json`
  and `windows.json`, the profile store); hot reload applies the change and `App.Changed` rebuilds the page. A
  slider saves when the drag ends (or 0.6 s after a key press), because every save rebuilds the bars. A value set
  back to what the theme says is not written, so it never turns into "yours" by accident.
- **Customize shows the main values only** (position, thickness, reserved space, icon size, magnification,
  auto-hide). An editor for every key belongs to the live theme editor, after the first release. Their ranges come
  from the theme loader's own checks.
- **Nested overrides.** `OverridesFile` now takes dotted keys (`magnification.maxScale`), so changing one value of an
  object keeps the theme's other values in it; a reset removes the objects it leaves empty, and the surface entry
  when only its id is left. Orphaned surfaces can be removed from the Customize page.
- **Translations.** Every UI text is in `Strings.resx` (English) and `Strings.it.resx` (Italian), in `Veneer.App`
  and, for the profile messages, in `Veneer.Core`. The language follows Windows. The MSBuild strongly-typed resource
  generation (`StronglyTypedLanguage`) did not run in the SDK build, so a small hand-written `Strings` class reads each
  key by its property name; a test checks that both languages have the same keys and placeholders and that every key
  has a property. **Theme diagnostics stay in English**: they are for theme authors and match `theme-format.md`.
- **Diagnostics report** in English (anyone can read the issue), with the user folder replaced by `%USERPROFILE%` and
  the user and PC names by placeholders (whole words only, at least 3 letters, the PC name first because it often
  contains the user name). It includes the last 40 log lines, which can name running apps; the user sees the whole
  text before copying it.
- **Tested in a sandbox** (`VENEER_HOME`, a copy of Aqua without its `windows` section, `--keep-taskbar`): every page,
  a value set and reset, installing a `.zip` over the active theme while it is watched (works: the watcher does not
  lock the folder), installing a new theme, and renaming the active profile (its folder moves; the session reloads
  from the new place). New self-test steps drive the window without simulated input.

## 2026-11-24: Profiles, Veneer menu, autostart (Phase 7a)

- **Profile layout.** One folder per profile under `profiles\`: `profile.json` (the theme, by folder name),
  `overrides.json`, and `windows.json` (the Phase 5 file, which already held the light/dark choice, so a profile's
  "variant" lives there). The active profile is in `settings.json` at the root. `default` always exists; an existing
  install needs no migration (no `profile.json` means the default theme).
- **Names are folder names**, checked before any path is built (no separators, `..`, reserved device names, trailing
  dots or spaces): profile names come from the UI and theme names from an editable file.
- **Themes by name**: the user's `themes\` first, then the ones bundled next to the executable, so an installed copy
  wins. A missing theme falls back to `aqua`, then to the built-in theme.
- **`--theme` on the command line turns profiles off** for that run (tests and theme development).
- **A switch gives back what the new profile leaves to Windows.** When a setting is left to Windows (its choice is
  "system", or the theme does not set it) and the snapshot holds its original, that setting alone is restored and
  dropped from the snapshot. Before, the previous theme's wallpaper stayed until "Restore original Windows
  settings". Tested for real: the wallpaper came back and the snapshot was deleted.
- **Veneer menu.** The author chose (option 1): the same menu in the bar (logo menu → "Veneer ›") and on a
  notification-area icon. Veneer hides the taskbar, so the icon alone would rarely be visible. Themed menus have no
  submenus (their item template is only the text), so "Veneer ›" opens a second, flat menu in the same place, with
  profiles and themes listed under section titles and a check mark in the text.
- **Notification-area icon** through `Shell_NotifyIcon` (no WinForms: in a WPF project its types clash with WPF's).
  It has a fixed GUID, so Windows remembers the user's show/hide choice. Windows binds that GUID to the
  executable's path, so when another copy owns it (a Debug build), the icon falls back to the window + number
  identity.
- **App icon**: the Aqua logo's "V" on a slate rounded square, drawn by `tools/app-icon/make-icon.ps1` (original, MIT).
- **Start with Windows**: a `Veneer` value in `HKCU\...\Run` with the quoted executable path. Before the first
  change the previous value (or its absence) goes to `state\autostart.json`; turning it off puts that back.
  Tested for real: on, then off, with the Run key unchanged afterwards.
- **The quit hang** (found in the Phase 6 fixes): a blurred (acrylic) menu still open while WPF shuts down its
  dispatcher keeps `Application.Run` from returning. Closing the menu during `Exit` is too late. Every way out now
  goes through `App.Quit`, which closes the open menu and queues the shutdown after WPF has finished closing it.
  An unblurred menu never hung.
- **UI strings** of the new menu are still English literals; they move to resource files with the settings window
  (7b), together with the existing menus. (Done in 7b.)

## 2026-11-24: Bar shadow and rounded dock glass (Phase 6 fixes)

Two defects the author saw in the Aqua screenshots, measured with pixel samples over a plain white (and a striped)
window with Veneer off and on.

- **The dark band under the top bar was DWM's window shadow**: about 60 px deep (`#6F6F6F` fading to white), as
  large as an active window's, because the bar is kept "active" for its blur. Fix: give the bar a window region.
  DWM draws no shadow around a window with a region. The region is larger than any window, so it clips nothing and
  never needs updating.
- **The bar was 34 px tall, not 28**: Windows' minimum height for a captioned window (`SM_CYMINTRACK`) is 34 px.
  The app-bar position pin now marks `WM_WINDOWPOSCHANGING` handled, so no later handler enlarges the window. WPF
  also lays the content out at the minimum it saw at creation, so the bar's content is pinned to the bar's
  thickness. Before, 6 px of bare backdrop sat under the bar's edge line, and the modules sat 3 px low.
- **The dock's square corners: no DWM backdrop can be rounded above 8 px.** Measured: the system backdrop, the
  composition-attribute blur (also with a `DwmEnableBlurBehindWindow` blur region) and even the bare extended frame
  without blur all fill the whole window rectangle, whatever the window region or the per-pixel alpha.
  - Options: native rounding (certain, but only ~8 px), no blur on the dock, or drawing the glass ourselves. The
    author chose the last.
  - Outcome: above 8 px the dock window is per-pixel transparent, and its plate is drawn by the composition engine
    (`GlassPlate`, through `ICompositorDesktopInterop.CreateDesktopWindowTarget`). It has a host-backdrop blur
    clipped to a rounded rectangle, with the theme's tint and gradient edge as composition shapes on top. The
    blur needs the window's undocumented accent state 5 (`ACCENT_ENABLE_HOSTBACKDROP`); without it the brush is
    black. The composition tree hides the window's WPF content, so the plate is drawn entirely in composition; an
    almost invisible WPF shape keeps the plate clickable.
  - If composition fails, the dock falls back to the old plain blur, with square blurred corners and a log line.
  - Without blur, a dock above 8 px is a per-pixel transparent WPF plate: the bare DWM frame used to show a
    dark square there too.
- **Found, not fixed here:** quitting while a bar menu is open hung the process after its cleanup (the taskbar was
  already back). It also happened on the previous commit. Fixed in Phase 7a.

## 2026-11-25: The default theme, Aqua (Phase 6b)

- **Style A** (author's choice): macOS-like, a glass menu bar on top and a magnifying dock at the bottom, but every
  piece of art is original. Wallpapers and logo are drawn by a script (`tools/aqua-art/make-art.ps1`) from
  gradients and shapes, so they are reproducible and MIT like the code. Status icons stay Windows' Segoe Fluent
  glyphs, drawn at run time.
- **Follows Windows' light/dark** (`appearance: system`) with a `dark` variant; the logo is a token, so the variant
  swaps it. The theme sets no accent color: a default theme should not repaint the user's Windows accent.
- **Shipped next to the executable** (`themes\aqua`, copied by the App project) and used when no `--theme` is given.
  `BuiltInTheme` stays as the fallback when the files are missing or broken.
- **A test loads every bundled theme**, base and variants, and requires zero diagnostics.
- **Packaged apps show Windows' name** in the bar: their exe description is often a host ("Windows Terminal Host").
- **Restyled after a reference image** the author provided (aesthetic only, widgets later): smoked slate glass,
  monochrome text and highlights (no blue), radii 12–22, and **gradient borders** (`borderHighlight`, a new theme
  field for surfaces and pop-ups) that imitate light on a glass edge. New wallpapers in the same spirit: silky
  slate folds (dark) and ice (light), still generated by the script. Soft drop shadows under the bar and dock
  were left out: a shadow outside a DWM window needs an extra window under it, for a small gain.
- **Large radii use a plain blur.** The DWM system backdrop ignores a window region, so a dock rounder than 8 px
  showed solid square corners (visible on a light wallpaper). Above that radius the surface now uses the
  composition-attribute blur without tint: outside the region it shows only the blurred wallpaper. (Replaced on
  2026-11-24: see "Bar shadow and rounded dock glass".)
- **Repository screenshots** are taken with `--demo` (Debug and release): the bar shows "Desktop" and the dock
  only the theme's pinned apps, so no personal app appears in a public image.

## 2026-11-25: Look and feel, engine part (Phase 6a)

- **New phase.** The author found the look too bare and asked for a polished default theme before profiles. Phase 6
  is "look and feel"; the former Phases 6–8 became 7–9.
- **Module highlight** is the module's own rounded background: padding moved inside it, the bar's `highlightInset`
  keeps it off the bar edges. "Pressed" lasts while the module's menu is open.
- **Themed menus** are built from XAML text with the theme's values (the shortest way to express WPF control
  templates). Item styles are set per item: `ItemContainerStyle` would also hit the separators, which WPF refuses
  (it crashed the shell in the first test). Any style error falls back to the Windows look.
- **Blur on menus** uses the `SetWindowCompositionAttribute` acrylic from Phase 0: WPF menus are per-pixel
  transparent windows, where the DWM backdrop does not work. Windows 11 rounding is requested on the pop-up.
- **The dock plate stretches** with the magnified icons by moving the plate window inside its reserved strip every
  frame (`AppBar.MoveWindow`, no new shell request). Scripted sweep: 72 fps, slowest frame 37 ms.
- **Dock label and bounce** live in the icons window, which gets extra room toward the screen for them.

## 2026-11-25: Windows settings from themes (Phase 5)

- **User choices** (author, 2026-11-24): every setting starts "from the theme". Wallpaper and accent: theme or
  system; light/dark: theme, light, dark or system. "System" means Veneer leaves that setting alone. Switching a
  setting to "system" does not undo what the theme already changed; "Restore original Windows settings" does.
  Stored in `profiles\default\windows.json`, read leniently (each bad value falls back alone, with a warning).
- **Snapshot per setting**, taken right before that setting is first changed and never overwritten while the file
  exists (`state\windows-settings.json`), so it always holds the user's own values. A damaged snapshot blocks
  further changes instead of being overwritten.
- **Wallpaper:** `IDesktopWallpaper`, declared by hand (CsWin32 only exposes it with raw pointers). Set for all
  monitors with position Fill; restored per monitor, or for all monitors at once when they shared one picture
  (that also updates the registry value). Explorer writes `Control Panel\Desktop\WallPaper` a few seconds after
  the change, so a check right after a restore still sees the old value. Slideshows and Spotlight are saved as
  their current picture (noted in the code).
- **Accent:** `SetUserColorPreference` (ordinal 122) only while `GetUserColorPreference` is still ordinal 120,
  otherwise "not supported". `ColorizationColor` and `ColorizationAfterglow` are written too, since the API
  leaves them alone. The restore calls the API with the saved preference, then writes the saved registry values
  back, which also puts the palette back byte for byte.
- **Off the UI thread.** `WM_SETTINGCHANGE "ImmersiveColorSet"` is broadcast with `SMTO_ABORTIFHUNG`, but slow
  apps still make it take seconds; on the UI thread the bars froze for 4–5 s at startup. Applying runs on the
  thread pool, one change at a time (lock), and never fatal.
- **Variant choice:** dark mode loads the `dark` variant, light mode `light` (or the base). The app reloads the theme
  with the right variant before building the surfaces, and listens for `ImmersiveColorSet` to switch when Windows
  changes mode. `--variant` on the command line wins.
- **Maximized windows follow the restored work area.** After a crash the author's maximized browser (Zen) kept
  the size it had under Veneer's bars (top at y=20, bottom past the returning taskbar): Windows does not always
  resize maximized windows when app bars disappear. Every taskbar restore now moves maximized windows whose
  bounds do not match their monitor's work area back onto it (keeping the frame overhang and the maximized state,
  `SetWindowPos` async). Restore-then-maximize was tried first; Zen ignored it.
- **Emergency exit in the watchdog:** Ctrl+Alt+Shift+F12, registered on the watchdog's thread. The watchdog sleeps
  in `MsgWaitForMultipleObjects` on the main process handle and its message queue (no polling), ends the main
  process on the hotkey, then restores the taskbar as after any crash.

## 2026-11-24: Code review of Phases 2–4

Three read-only reviewers (one per phase); every finding was checked against the code before fixing. The real
system tests were repeated afterwards (quit, second instance, crash, `taskkill /T /F`, Explorer restart, auto-hide).

**Taskbar safety**
- **The state file is written atomically** (temporary file, flush, swap) and read leniently: a damaged or empty
  snapshot no longer blocks the restore forever; auto-hide is then turned off (the Windows default).
  The logic is in `Veneer.Core.TaskbarState`, with tests.
- **Restore keeps the state file unless it worked.** Without Explorer's taskbar (logoff, Explorer restarting) the
  request would go nowhere, so the file stays for the next attempt. After the change, the shell is asked again
  and the file is deleted only if auto-hide really is what we asked for.
- **Restore always shows the taskbar windows**, even with no state file: an earlier run or a manual restore may
  have reset the settings while our show hook kept hiding the windows.
- **The watchdog is not a child of Veneer.** It is started by a short-lived launcher (`--launch-watchdog`), so
  "End process tree" and `taskkill /T` leave it alive. It waits up to 30 s for Explorer, and does nothing if a
  newer Veneer owns the state (single-instance mutex).
- **RunOnce safety net:** `HKCU\...\RunOnce\VeneerRestoreTaskbar` runs `Veneer.App --restore-taskbar-at-signin`
  at the next sign-in. It is set before the first change and removed after every successful restore.
  **Explorer also runs RunOnce entries when it restarts.** The first version restored the taskbar under a running
  Veneer, whose show hook then hid it again, and the exit left it hidden. Found by the restart test, fixed: the
  sign-in argument does nothing while a Veneer runs except put the consumed entry back. `--restore-taskbar`
  (manual) stays unconditional, as an emergency command.
- **One Veneer at a time** (`Local\Veneer.App` mutex). Two instances fought over the state file and reserved the
  bars twice.
- **Logoff:** after cleaning up on `SessionEnding`, Veneer exits. If another app cancels the logoff, a half-cleaned
  Veneer would have been worse than none.
- **Cleanup** runs every step on its own, with the taskbar restore in `finally`.

**Theme input**
- **Duplicate JSON keys are parse errors** (`AllowDuplicateProperties = false`, .NET 10). Before, they slipped
  through parsing and threw later, which rejected the whole theme because of a broken overrides file.
- **Overrides that break a theme are skipped:** the theme loads without them and their errors become warnings.
  The overrides file is shared by every theme, so a value valid for one can be invalid for another.
- **Merging is linear.** Origin cleanup scanned every recorded path for every scalar key (minutes for a crafted
  1 MB theme); now it scans only when an object or array is replaced, with ordinal comparisons, and surfaces are
  indexed by id.
- **Zip extraction never throws** (corrupt data, CRC errors, unsupported methods such as LZMA), and a zip larger
  than the total limit is rejected before its directory is read.
- **Numbers outside the double range** (`1e400`) are errors at their own path.
- **Overrides writes** go through a flushed temporary file and `File.Replace`, retry on a sharing violation, and
  copy a commented file to `.bak` first.

**Dock and bars**
- **The window tracker reacts only to app windows:** shown or uncloaked windows that pass the taskbar filter, and
  hide, destroy or cloak events for windows of the last listing. Before, every tooltip and menu of every app
  re-listed all windows, and windows closed in the background were missed. The most recently used window is
  looked up at click time.
- **Visibility is one rule** (`ShowsSurfaces`): the plate and the owned icons window hide together for full-screen
  apps and auto-hide (an owned window does not hide with its owner); the auto-hide edge strip exists only while
  the dock is tucked away; the dock tucks itself away again if the mouse leaves without reaching it.
- **Pin, unpin and reorder no longer rebuild every surface.** `ThemeChanges.OnlyDockPinnedChanged` recognizes a
  reload where only a dock's pinned list changed, and the dock updates in place (no strip released and reserved,
  no resize of maximized windows).
- **Closed docks stay closed:** timers stop, and a menu or drag that outlives a rebuild cannot write a stale list.
- **Magnifier:** the cursor maps through each cell plus its gap, so the row no longer jumps when crossing a gap.
- **Calls to other apps** use `ShowWindowAsync` and `PostMessage`; exe descriptions are cached; theme images
  load through one guarded loader (`ThemeVisuals.LoadImage`), so a damaged image falls back instead of crashing.
- **Moved to Core with tests:** taskbar snapshot rules, clock tick math, battery level, virtual adapter
  detection, drag drop index and order.

**Deferred:** loading dock icons in the background (Phase 8), checking files inside `iconFolder` for links at
every read, and a log shared safely between Veneer and its watchdog.

## 2026-11-24: Dock magnification and editing (Phase 4b)

- **Two windows.** The plate is the blurred DWM window (it reserves the strip). The icons live in a per-pixel
  transparent window (`AllowsTransparency`) that is larger than the plate, so magnified icons can grow out of
  it. Fully transparent pixels let clicks through to the windows behind. Over the plate the icons window has an
  alpha-1 fill, so the gaps between icons still count as "inside the dock".
- **The icons window is owned by the plate** (`Owner`). Windows keeps an owned window above its owner, even when
  the shell moves the plate to the top of the topmost band. Without it the icons ended up behind the plate.
- **Frame cap.** A per-pixel transparent WPF window gets `CompositionTarget.Rendering` callbacks far above the
  display rate (over 1000 per second measured). The hover animation caps its work at about 120 updates per
  second, and unsubscribes when it ends, so an idle dock costs nothing. Scripted sweep: 63 fps, slowest frame
  33 ms.
- **Pinned apps are user overrides** (`surfaces[id=<dock>].defaultPinned`), written with `OverridesFile`: it keeps
  the rest of the file, writes a temporary file and swaps it in, and never overwrites a file it cannot parse.
  The theme then hot-reloads.
- **A pinned running app is stored by AppUserModelID when it has one**, otherwise by full exe path.
- **Full screen:** bars and dock hide on `ABN_FULLSCREENAPP`. The shell only sends it to registered app bars, so
  at least one surface must reserve space.

## 2026-11-24: Dock (Phase 4a)

- **Grouping key:** AppUserModelID (window property first, then the packaged process), else the exe path. This
  matches how the taskbar groups Store apps, Terminal, Chromium apps and Steam.
- **Updates** come from WinEvent hooks (object create, destroy, show, hide, cloak, uncloak; foreground) and are
  debounced by 150 ms, then the windows are listed again. A burst of events costs one listing; idle costs nothing.
  The icons are rebuilt only when the set of apps or their running state changes.
- **The dock reserves a full-width strip** on its edge (`AppBar`), but its window is only as long as its icons,
  centered in the strip the shell grants.
- **The running indicator lives inside each icon cell**, in the padding strip on the screen-edge side. Drawing it
  outside the icon box with negative margins or a Canvas got it clipped by WPF layout.
- **Icon quality.** `IShellItemImageFactory` returns some icons premultiplied and some with straight alpha.
  Each icon is checked (a color channel above its alpha means straight alpha). Guessing wrong gave light
  fringes. Icons are requested at 256 px, cached per theme and app, and scaled down with
  `BitmapScalingMode.HighQuality`; the default bilinear filter gave jagged edges.
- **Store apps use their unplated icon**, like the taskbar: the manifest's `Square44x44Logo` in its largest
  `altform-unplated` target size (package found through `PackageManager`). The shell icon of some Store apps
  sits on a gray plate.
- **Activation** uses `SetForegroundWindow` right after the user's click on the dock, which Windows allows to
  the process that received the last input.

## 2026-11-24: Bar modules (Phase 3b)

- **Menus use the WPF Fluent theme** (`Application.ThemeMode = System`, still marked experimental, `WPF0001`
  suppressed). It gives the Windows 11 look and follows light/dark for free. Theme-styled menus come later
  (roadmap, Phase 7).
- **Confirmation** for Sleep, Restart and Shut Down is a plain Windows message box with "No" as the default.
  Restart and shut down run `shutdown.exe`, which enables the shutdown privilege by itself.
- **"Quit" never kills.** It posts `WM_CLOSE` to the app's visible top-level windows, like closing them by
  hand, so the app can ask to save.
- **Volume** uses Core Audio through CsWin32 COM interfaces with change callbacks, and re-binds when the default
  device changes. No audio library was needed.
- **Network state** comes from `NetworkChange` events. Virtual adapters (Hyper-V, VPN, VM software) are
  excluded by name, a heuristic noted in the code.
- **Status icons** are glyphs from Segoe Fluent Icons in the text color by default. A theme can give one image
  per state (`icons`), so a theme can match any look without code changes.
- **Debug self-test** (`--self-test "wait:2,menu,..."`): Claude Code's auto mode refuses commands that simulate
  keyboard and mouse input on the user's session, so the app drives itself instead. It also makes the checks
  repeatable.

## 2026-11-24: Bars in the app (Phase 3a)

- **Target framework `net10.0-windows10.0.22621.0`** for `Veneer.Interop` and `Veneer.App` (Windows 11 22H2), and
  `PlatformTarget` x64 for CsWin32.
- **Default font: "Segoe UI Variable Text, Segoe UI", 12 px.** `SystemFonts.MessageFontFamily` returned Tahoma on
  the test PC, an old non-client metrics value, so it is not used. Themes set their own font anyway.
- **A hidden top-level window** receives `TaskbarCreated` and the hotkeys. Message-only windows do not receive
  broadcasts.
- **Bars are rebuilt from scratch** on every theme load and display change. This is simple and fast enough
  (two bars in well under a second). Incremental updates only if this ever shows up as a problem.
- **Without blur**, a translucent bar background shows the desktop unblurred: DWM draws no backdrop
  (`DWMSBT_NONE`) and the extended frame stays transparent.
- **The clock wakes once per minute** (once per second only when the format shows seconds), aligned to the
  boundary. Idle CPU with two bars: 0.04%.

## 2026-11-23: Theme engine (Phase 2)

- **Layers merge on raw JSON, before binding.** Theme → variant → user overrides are merged as `JsonNode`
  trees, and only then turned into typed records. This way overrides have exactly the theme's shape,
  fields unknown to this version are not lost, and each value records the layer it came from (needed for
  "reset to theme value").
- **Orphans are tracked per surface.** A user override for a surface `id` the theme no longer has is kept and
  reported. Field-level overrides always apply: any field in the schema is valid for the user to set, even
  when the theme leaves it out.
- **`height` became `thickness`.** In the draft, `height` was wrong for left/right bars.
- **No exceptions for bad input.** Loading returns a result with diagnostics, and a catch-all turns any
  unexpected failure into an error diagnostic.
- **Fallback theme.** `BuiltInTheme` is plain JSON loaded through the same loader. It is used until a theme
  loads.
- **Hot reload.** A `FileSystemWatcher` with a 300 ms debounce raises `ThemeManager.Loaded` on a thread-pool
  thread; the WPF layer marshals it to the UI thread.

## 2026-11-23: Phase 0 spikes

The spikes live in `spikes/` (throwaway code, not in `Veneer.slnx`, not built by CI). Test machine: Windows 11
26H2 build 26300, one 1920×1080 monitor at 100% scaling, dark mode, transparency effects on, x64.

### Blurred overlay windows (`spikes/OverlayBlur`)

Goal: a borderless, topmost WPF window, hidden from Alt+Tab (`WS_EX_TOOLWINDOW`), that never takes focus
(`WS_EX_NOACTIVATE`), with real blur behind it and rounded corners.

Options tried:

| Option | Blur | Notes |
|--------|------|-------|
| DWM system backdrop (`DWMWA_SYSTEMBACKDROP_TYPE` = `DWMSBT_TRANSIENTWINDOW`), `WindowStyle=None` | No | DWM draws the solid "inactive" fallback. A `WS_EX_NOACTIVATE` window is never active. |
| Same, plus forcing `WM_NCACTIVATE(TRUE)` | No | Still solid while the window has no `WS_CAPTION`. |
| Same, `WindowStyle=SingleBorderWindow` (keeps `WS_CAPTION`) + forced `WM_NCACTIVATE(TRUE)` | **Yes** | Stays blurred when other windows take focus. |
| `SetWindowCompositionAttribute` (`ACCENT_ENABLE_ACRYLICBLURBEHIND` / `BLURBEHIND`), `AllowsTransparency=True` | Yes | Undocumented API; needs layered (`AllowsTransparency`) rendering; square blur unless clipped. |

**Decision:** use the documented DWM system backdrop. The recipe:

1. `AllowsTransparency=False`, `Background=Transparent`, `WindowStyle=SingleBorderWindow`, and a
   `WindowChrome` with `GlassFrameThickness=-1`, `CaptionHeight=0`, `ResizeBorderThickness=0`.
2. `HwndSource.CompositionTarget.BackgroundColor = Transparent` and
   `DwmExtendFrameIntoClientArea(-1)`.
3. `DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_TRANSIENTWINDOW` (acrylic).
4. Remove `WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX`. Otherwise DWM draws a close button.
5. Set `DWMWA_CAPTION_COLOR` and `DWMWA_BORDER_COLOR` to `DWMWA_COLOR_NONE`. Otherwise DWM draws an
   accent-colored caption strip and a border.
6. Handle `WM_NCACTIVATE`: answer `wParam=0` with `DefWindowProc(..., TRUE)`, and send `WM_NCACTIVATE(TRUE)`
   once at start. This keeps the backdrop in its active (blurred) state.
7. Add `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, `Topmost`, `ShowActivated=False`.

The theme tint (e.g. `#99F5F5F5`) is a WPF brush painted over the backdrop. The backdrop's own tint
follows the system light/dark mode and cannot be changed, so themes control color through that brush.

**Corners:** `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND` gives about 8 px, antialiased, with the DWM
shadow. `DWMWCP_DONOTROUND` gives square corners (bars). A larger radius (the dock draft uses 18) needs
`SetWindowRgn` with a rounded rectangle. That works with the backdrop, but the edge is aliased (1-bit) and
it clips the DWM shadow. Theme value `cornerRadius` ≤ 8 → DWM rounding; > 8 → window region, with a WPF
1 px border drawn on top to soften the edge.

**Cost:** idle CPU 0.00–0.21 % with both surfaces up; about 110 MB working set for the spike process.

**Kept as fallback:** `SetWindowCompositionAttribute` works too, if a future Windows build breaks the
`WM_NCACTIVATE` trick.

**Risk:** the `WM_NCACTIVATE` behavior is not a documented contract. Smooth movement (the dock animation)
was not measured in this spike; Phase 4 checks it.

### Several app bars at once (`spikes/AppBars`)

Two app bars registered with `SHAppBarMessage` (`ABM_NEW`, `ABM_QUERYPOS`, `ABM_SETPOS`, `ABM_REMOVE`),
top (28 px) and bottom (64 px), work together. With the taskbar visible, the bottom bar sits above
it and the work area becomes `0,28,1920,968`. With the taskbar hidden, the bottom bar sits on the
screen edge (`0,28,1920,1016`). After `ABM_REMOVE` the work area is back to the original.

Findings:

- **The system moves an app bar into the work area it just reserved.** The top bar was moved
  to `y=28` (its own height) right after `ABM_SETPOS`. Fix: keep the shell-approved rectangle and enforce it
  in `WM_WINDOWPOSCHANGING`.
- `ABN_POSCHANGED` arrives in short bursts after each registration. Re-running `QUERYPOS`/`SETPOS` is
  cheap and converges.
- Also forward `WM_ACTIVATE` → `ABM_ACTIVATE` and `WM_WINDOWPOSCHANGED` → `ABM_WINDOWPOSCHANGED`, as the docs
  ask.
- After a forced kill, Explorer drops the dead app bars by itself and the work area recovers.

### Hiding the taskbar safely (`spikes/AppBars --hide-taskbar`)

How it hides:

1. Write the original taskbar state (`ABM_GETSTATE`) to a state file *before* touching anything. The
   file's existence means "dirty".
2. Turn on auto-hide (`ABM_SETSTATE` with `ABS_AUTOHIDE`). This frees the work area.
3. `ShowWindow(SW_HIDE)` on `Shell_TrayWnd` and every `Shell_SecondaryTrayWnd`. This stops the
   auto-hidden taskbar from popping up.
4. Explorer shows the taskbar again on its own (7 times in the first second in the spike). A WinEvent
   hook (`EVENT_OBJECT_SHOW`, filtered to Explorer's process, out of context) hides it again. It is
   event-driven, with no polling.

How it comes back:

| Exit path | Who restores | Result |
|-----------|--------------|--------|
| Normal exit | `Application.Exit` | ✓ |
| Unhandled exception (dispatcher) | `DispatcherUnhandledException` / `AppDomain.UnhandledException` | ✓ |
| `Environment.FailFast` (no handler runs) | Watchdog process | ✓ |
| `taskkill /f` | Watchdog process | ✓ |
| `taskkill /f` with no watchdog | Explorer shows the taskbar again (still auto-hide); next start restores the rest from the dirty state file | ✓ (degraded until next start) |
| Explorer restart | `TaskbarCreated` → hide again + re-register app bars | ✓ |
| Logoff / shutdown | `Application.SessionEnding` | Wired, not tested |

**Watchdog:** the app starts a second copy of itself with `--watchdog <pid>`, before any WPF window
exists. It waits for that process to exit and restores the taskbar only if the state file is still
there. Cost: about 31 MB, no CPU. A smaller dedicated executable can replace it later if memory matters.

**Explorer restart:** a force-killed Explorer does not save the auto-hide bit we set, so the new
Explorer reserves its 48 px again. On `TaskbarCreated`, run the full hide again (auto-hide + `SW_HIDE` +
a new WinEvent hook on the new Explorer process), not only `SW_HIDE`.

**Cost:** idle CPU 0.00 % with both bars, the hidden taskbar and the hook.

**Not tested (single monitor):** `Shell_SecondaryTrayWnd`, and the multi-monitor work area.

### Accent color on Windows 11 (`spikes/Accent`)

There is no documented API to set the accent color. Two paths tried on build 26300:

| Path | Registry | Palette regenerated | Apps see it (`UISettings.Accent`) | Live on screen |
|------|----------|---------------------|------------------------------------|----------------|
| Write `DWM\AccentColor`, `ColorizationColor`, `Explorer\Accent\AccentColorMenu` + broadcast `WM_SETTINGCHANGE "ImmersiveColorSet"` | Changed | **No** | **No** | No |
| `uxtheme.dll` `SetUserColorPreference` (export **ordinal 122**, no name), `IMMERSIVE_COLOR_PREFERENCE { COLORREF start, accent }`, `forceCommit=TRUE` | Changed | **Yes** (`AccentPalette`, `StartColorMenu`) | **Yes** | Yes (taskbar badges and indicators) |

**Decision:** set the accent with `SetUserColorPreference`. First read the current value with the named
export `GetUserColorPreference` (ordinal 120), change only the accent field and keep the alpha byte
`0xFF`. Windows derives its own palette from the color, so `UISettings.Accent` is a Windows-adjusted shade
(`#0A84FF` in → `#0075EE` out).

**Snapshot and restore:** before the first change, save `DWM\{AccentColor, ColorizationColor,
ColorizationAfterglow, ColorPrevalence}`, `Explorer\Accent\{AccentPalette, AccentColorMenu, StartColorMenu}`,
`Control Panel\Desktop\AutoColorization` and the `GetUserColorPreference` result. To restore, write the
values back, call `SetUserColorPreference` with the saved preference, and broadcast `ImmersiveColorSet`.
In the spike the values came back byte for byte.

**Risks:** the export is ordinal-only. Check that `GetUserColorPreference` is still at ordinal 120 before
calling ordinal 122, and fall back to "accent not supported on this build" otherwise. `SetUserColorPreference`
does not update `ColorizationColor` (title bars with "show accent color" on); Phase 5 decides whether to
write it as well.

### CsWin32

CsWin32 works for this layer, with two notes:

- `APPBARDATA` has an architecture-specific layout, so `Veneer.Interop` needs `PlatformTarget` set (x64, and
  arm64 as a separate build) instead of AnyCPU.
- `SetWinEventHook` returns `UnhookWinEventSafeHandle`.

Undocumented APIs (`SetUserColorPreference` by ordinal, `SetWindowCompositionAttribute`) need a manual
`DllImport` inside `Veneer.Interop`.

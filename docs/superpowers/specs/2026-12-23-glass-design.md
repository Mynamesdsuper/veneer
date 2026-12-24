# Glass: design

Date: 2026-12-23. Block 13 "graphic polish" (roadmap "Glass material", levels 1 and 2, plus the open Identity points).
Spike 13a proved the technique ([decision](../../decisions.md#2026-12-23-glass-material-spike-13a)). Designed with the
author over mockups (local, `.superpowers/brainstorm/179-1798053184` and `artifacts/screenshots/glass-13b-*`, not
committed).

## Intent

The next stable release must have a complete visual identity (author, 2026-12-22). The author wants the clear, bending
glass of their references on Veneer's surfaces, wants to choose where it goes, and wants to tune it.

## Goals

- A **lens**: clear glass that bends what is behind it along the rim, on desktop widgets, bars and docks.
- A user switch for each: **desktop widgets, bars, dock**, plus **all on** and **all off**.
- Text on the lens stays readable over anything.
- A dragged widget **stretches** a little along its way.
- The theme gives the glass values; the user can change them in Settings and go back to the theme's.
- Veneer's **logo** becomes glass, slightly 3D.
- The README's Settings picture shows the real window glass.

## Non-goals

- The lens on menus, labels and the widget catalog. They keep today's glass. (Veneer's own windows were here too; the author
  asked for them on 2026-12-24, see `docs/decisions.md`.)
- Glasses that join like drops, and jelly wobble (seen in the clip, not picked).
- Guided first start, theme editor, a Frutiger Aero theme, continuous corners.
- More than the primary monitor (as the surfaces today).

## Anti-goals (a failure even if it works)

- Reading other apps' pixels without the user turning it on. **A theme can never turn the lens on for a bar or dock.**
- Captured pixels leaving the graphics card, or being saved, logged or sent.
- Redrawing while nothing moves. Idle CPU and GPU stay at about 0%.
- A pillow look ("veramente troppo bombato") or a visible seam between blur and rim ("il taglio netto tra sfocatura e
  bordo").
- A black, empty or missing surface when the capture fails: it must fall back to frosted glass.

## Approaches

1. **Live capture** (picked by the author). Windows Graphics Capture feeds one shader. Widgets get Explorer's desktop
   window only (wallpaper and icons, never another app); bars and docks get the monitor, only when switched on. The only
   way that makes all three switches real, with true contents behind the glass. In the spike: 17.5 W against 15.1 W with
   a moving scene, and no drawing at all on a still screen.
2. **The wallpaper file.** Bend a picture of the wallpaper. Lightest, and captures nothing, but icons behind widgets
   vanish, animated wallpapers do not show, and a bar or dock would show wallpaper where a window is. Rejected.
3. **Composition effects only.** Windows' backdrop arrives already blurred and cannot be bent (spike). Rejected.

## How it behaves (decided with the author)

### Where the lens goes

- Settings › Customize gets a **Glass** section with the switches "Desktop widgets", "Bars", "Dock", and the buttons
  "All on" and "All off".
- **Off means frosted glass**, not no glass. Start: widgets on, bars and dock off. *(Claude's call, told to
  the author.)*
- Under the Bars and Dock switches, a line says that a surface with the lens on **does not appear in screenshots,
  recordings and screen sharing**, and that Veneer then reads the screen behind it, on this PC only.
- The switches are the user's preferences, one set for all profiles, saved in `settings.json` like the identity style,
  not in the theme's overrides. The theme loader ignores any attempt to set them, with a warning.
- The lens applies only to surfaces whose `style.blur` is `true`. A theme with flat surfaces stays flat.

### The look

The values the author settled on in the spike, now the bundled themes' values (dark):

| Value | Theme field (`glass.`) | Aqua, Strip | Range |
|---|---|---|---|
| Lens strength (DIP) | `strength` | 24 | 0–60 |
| Rim width (DIP) | `rim` | 40 | 4–80 |
| Rainbow | `rainbow` | 0.12 | 0–1 |
| Pointer light | `pointerLight` | 0.9 | 0–1 |
| Fixed edge light | `edgeLight` | 0.35 | 0–1 |
| Blur (DIP) | `blur` | 4 | 0–20 |
| Colors | `saturation` | 1 | 0–2 |
| Tint | `tint` | 0.3 (light variant 0.38) | 0–1 |
| Bulge | `bulge` | 0 | 0–1 |
| Stretch while dragging | `stretch` | 0.09 | 0–0.3 |

- `glass` is a new top-level object of `theme.json`, one set for all surfaces. Variants and user overrides change it like
  any other value. Missing fields take the values above, so older themes get the lens too.
- The tint's color is the surface's `style.background`; `glass.tint` replaces its opacity while the lens is on. The light
  0.38 is the mockup's value. The rim, blur, colors and motion above were settled again on real widgets: `themes/` and
  `docs/theme-format.md` have the final values (rim 42, blur 3, colors 1.12, `elasticity` and `shadow` for bulge and stretch).
- The lens behaves as in the last version of the spike: each side bends on its own, the outside is drawn in along the
  rim, the blur grows without a step from the edge inwards.
- On a surface less than two rims high, the rim is half the short side and the strength shrinks with it (a 28 DIP bar:
  rim 14, strength 8.4). A bar resting on the screen edge bends only on the side facing the desktop. *(Claude's calls.)*
- With the lens on, its own edge light replaces the style's `border` and `borderHighlight`.
- **Frosted glass stays exactly as today.** Aqua and Strip already give it a light edge (`borderHighlight`), so the
  roadmap's "level 1" extras are not built. *(Claude's call.)*

### Readable text: the light limit

**Replaced on trial, 2026-12-23.** On real widgets the limit made the glass look flat ("the new transparency is not
evident"; the author wants the look of the demos). A soft shadow behind the letters was tried next and rejected too. Now:
plain clear glass, as in the demos. What follows is the first version.

- Picked by the author over a text shadow and a stronger tint. Behind light text, points that are too bright are dimmed;
  behind dark text, points that are too dark are lifted; the rest is untouched. The limit is soft, so no contour shows.
- The limit is computed in `Veneer.Core` from the surface's text color, secondary text included, for **4.5:1**. In the
  mockup the worst case went from 2.7 to 4.8 (dark) and from 4.1 to 5.3 (light).
- It is always on and is not one of the user's values.

### Motion

**Replaced on 2026-12-24** by the demo's own shader and spring, bounce included, also with Windows' animations off: see
`docs/decisions.md`. The values are now those of `GlassStyle`.

- While a widget is dragged, its glass stretches along the way it moves, up to `glass.stretch`, and settles back without
  wobbling when it stops. Text and controls never stretch. Widgets can be dragged only while editing them, so that is
  where it shows. It works with the lens on or off.
- The rim lights up near the pointer, on the lens only.
- No stretch when Windows' animations are off (Veneer does not read that setting yet: new) or effects are reduced.

### When the lens steps back

| Situation | What shows |
|---|---|
| Transparency effects off, energy saver on | Solid tint, as today; capture stopped |
| Full-screen app or game in front | Capture stopped (bars and docks are hidden, as today) |
| Capture not available, refused, or the graphics device is lost | Frosted glass at once, one log line, a retry when the display or the device changes |
| The widget catalog is open out of a bar or dock | That bar or dock is frosted until it closes, so the two stay one piece of glass *(Claude's call)* |
| Explorer restarts | Widgets are frosted until the new desktop window is captured |

### Logo

- Version 2 of the three shown: a thick light rim, light passing through the bottom, a plain white V. In every tone.
- At 24 px and below: only the light rim and the V.
- The white V keeps at least 3:1 in every tone (3.68 in the Sage mockup).
- Used in the title bar, the window icon, the notification area, `veneer.ico` and `docs/logo.png`.

### The other Identity points

- "Appearance" stays after the first three General rows. The window glass keeps its computed transparency: it is
  already the most that keeps text readable, and Windows draws that glass, so the light limit cannot help there.
- `docs/screenshots/settings.png` is taken again with the real glass over Aqua's own wallpaper.

## How it is built

- **`Veneer.Core`** (tested): binding and ranges of `glass`, the switches' rule (user switch, `style.blur`, reduced
  effects, availability → lens, frosted or solid), rim and strength on small surfaces, the light limit, the stretch.
- **`Veneer.Interop`**: capture, device and shader, from the spike, behind an interface. **One capture per source**, shared
  by every plate that uses it: at most the desktop window and the primary monitor.
- **`GlassPlate`** stays the one glass class for the app. It gains the lens as another way to fill the same rounded
  shape, so bars, docks and cards keep their code for moving, sliding and fading.
- With the lens on, **every window of that bar or dock** (glass, modules, icons) is excluded from capture. Otherwise its
  own icons would show up bent in the glass under them.
- The app targets the 22621 SDK. What only newer Windows has is checked at run time.
- No new dependency. The shader is our own, compiled when building or on first use (builder's choice).
- **Logo:** `BrandMark` becomes the only drawing. The icon script packs pictures that Veneer renders, instead of drawing
  the mark a second time.

### Order, with a stop after step 1

1. Theme values and the lens on **widgets**. Then measure: several widgets, a still screen, an animated wallpaper, a
   maximized window over the widgets, video memory. The author sees the numbers before step 2.
2. **Bars and dock**, with the exclusion from capture.
3. **Settings**, stretch, logo, Aqua and Strip, README and `docs/theme-format.md`.

Step 1 passes when a still screen causes **no** redraws, and an animated wallpaper adds **no more than 5 W** with three
widgets *(Claude's proposal)*. While a maximized window covers the widgets, their lens must not draw. Redraws are capped at
60 per second.

## Checks

- Unit tests for everything in `Veneer.Core`, with the logo's contrast in every tone.
- By self-test in the sandbox: each switch, all on and all off, fallbacks, light and dark, both bundled themes.
- By hand, with the author: a bright wallpaper, 125% scaling, the yellow capture border (must not show), a screen share.
- Not possible here, to be said in the release notes if still untested: two graphics cards, HDR screens, Windows 11 22H2.
- README "Is it safe?" says what the lens reads, that it stays on the PC, and that it is off for bars and dock at first.

## Left to the builder

- Capture details (buffers, frame interval, how our own drawing is ignored) and how the shader is compiled.
- The stretch's spring, starting from the clip: 0.2 s response, no visible bounce.
- How the logo's soft rim is drawn without blur effects (layered strokes or gradients).
- Slider steps and the wording in Settings, in Veneer's calm, short voice.
- How the Debug screenshot hotkey shows a bar or dock that is excluded from capture.

# Veneer identity: design

Date: 2026-12-04. Decided with the author over mockups (brainstorming session, choices quoted below).
Roadmap item: "After the first release" › **Identity**.

## Intent

Veneer looks anonymous today: its Settings window is stock WPF Fluent in Segoe UI, its accent is whatever Windows
uses, and its app icon is borrowed from the bundled Aqua theme's logo. The author wants a defined look of its own,
**very clean, never cluttered**, in line with the relaxing desktop Veneer is for: **glass, transparency, minimal**.

The identity belongs to Veneer's own UI. Themes still decide how the desktop looks (bars, dock, their menus).

## Goals

- One official face: the **B style ("glass and one calm tone") in the Sage tone, with logo mark 1 (a plain V)**.
  Used by the exe icon, the README and GitHub, and what a new user sees first.
- Veneer's own windows (Settings, the first-start pin import window) drawn in glass, with Nunito and a calm, short voice.
- User preferences for the look of those windows: **style** A/B/C and **tone** (palette).
- Texts readable on glass at all times (measured contrast).

## Non-goals

- No free color picker (author did not ask for it; may come later).
- No change to bars, dock or menus: they stay theme-styled, also when the Veneer menu is opened from the tray icon,
  so one menu never has two looks.
- No new onboarding window; the existing pin import window just takes the identity.
- No themed window frame (still a later item), no replacement of the native `MessageBox` in `Modules.Confirm` (later).

## Anti-goals (a failure even if it works)

- Clutter: extra decoration, gradients everywhere, busy layers. When in doubt, remove.
- Unreadable text on glass (the author flagged a grey label in a mockup as hard to read).
- Slogans or AI-sounding copy ("reimagined", "seamless", "elevate", exclamation marks, emoji). Author: "evita slogan
  e AI slop".
- Settings window losing anything it does today: snap layouts, drag, edge resize, maximize, DPI, light/dark.
- Glass that costs CPU/GPU when Windows says effects should be cheap.

## Decisions taken with the author

| Topic | Choice | Notes |
|-------|--------|-------|
| Direction | **B, glass + one calm tone** as the face; A and C as user styles | Author first asked for all three as preferences, then picked B as the face. |
| Styles | **A** neutral glass (no color), **B** glass + tone (default), **C** layered glass (two-tone, from the tone) | A stays colorless by design. C derives a lighter second color from the tone (builder's call on how). |
| Tones | **Sage** (default), **Mist**, **Lavender**, **Slate**, **Windows accent** | Sand and Blush were shown and dropped. Starting values from the mockups: Sage `#4F9A92`, Mist `#5B84A8`, Lavender `#8A7FC0`, Slate `#5F6B7A`; "Windows accent" follows the live accent. |
| Logo | **Mark 1: a plain rounded V on a rounded square** in the tone | Chosen over V-with-dot (today's Aqua logo, fades at 16 px and ties Veneer to a theme), two plates, V under a glass band. |
| Type | **Nunito** (SIL OFL 1.1), Regular + SemiBold, shipped inside Veneer | Chosen over Segoe UI Variable (the anonymous look), Inter, Quicksand. |
| Voice | **Calm and short**, no slogans | Plain sentences, second person, no exclamation marks, no jargon; technical detail stays in Diagnostics. |
| Glass | **Approach 1** (below) | |

The colour values are design choices made with the author on mockups, not measurements of a reference; they are
recorded as such in `docs/decisions.md`. The contrast numbers are measured.

## Approaches considered (how the window glass is built)

1. **Windows' own backdrop behind the window (Acrylic), our tint and type on top.** *Picked by the author.* DWM blurs
   what is behind the window; a WPF tint layer gives the style and tone. A/B/C are only different brushes over the same
   backdrop. Windows falls back to a solid backdrop when transparency effects are off. Little code; the window keeps
   its behavior. Limit: Windows decides the blur amount; corners stay the Windows 8 px.
2. **Reuse the dock's GlassPlate.** Full control (blur, large radius, light edge), same material as the dock. But
   GlassPlate hides its own window's WPF content, so the window would need a second owned window moving and resizing
   in step: fragile with snap and resize. Rejected.
3. **"Painted" glass**: a blurred copy of the wallpaper behind the window. Static, wrong as soon as the window moves,
   and blind to Wallpaper Engine (which the author uses). Rejected.

## Design

### 1. Core: the palette (`Veneer.Core/Identity/`)

- `IdentityStyle { Neutral, Tone, Layers }` and `IdentityTone { Sage, Mist, Lavender, Slate, Windows }`.
- A pure resolver: (style, tone, light/dark, Windows accent color) → the colors Veneer's windows need: glass tint
  (ARGB), card fill, card border, selected-item fill and marker, toggle/accent fill, text primary/secondary, logo fill
  and logo stroke, and for Layers the second color.
- Contrast is a tested rule, not a hope: text colors must reach **4.5:1** against the tint composited over both a white
  and a black backdrop (worst cases of what Acrylic can show); non-text marks (toggle, V on the logo, selection marker)
  **3:1**. Where a tone fails, the resolver darkens or lightens that tone's shade for that use. Tests cover every
  style × tone × mode.
- Accent from Windows: if it gives poor contrast, the same adjustment applies.

### 2. Preferences

- Global (not per profile), in `settings.json` through `ProfileStore`, like `showDesktopCorner`: `identityStyle`
  (`neutral` | `tone` | `layers`, default `tone`) and `identityTone` (`sage` | `mist` | `lavender` | `slate` |
  `windows`, default `sage`). Unknown or missing values fall back to the defaults, never an error.
- Settings › General gets an **Appearance** section: style (three choices) and tone (a row of round swatches with
  names for screen readers). Tone is disabled while the style is Neutral. Changes apply at once, no restart.

### 3. Veneer's windows (`VeneerWindow`, used by `SettingsWindow` and `PinImportWindow`)

- Acrylic system backdrop (`DWMWA_SYSTEMBACKDROP_TYPE`, transient-window/Acrylic type) with the client area see-through
  and the tint from the resolver painted as the window background.
- **Risk, handle first (spike):** `VeneerWindow` sets `GlassFrameThickness = 0` because DWM glass in the client area
  made DWM paint its own caption under Veneer's. A see-through client area needs the frame extended again. The Phase 0
  blur recipe (caption and border color `DWMWA_COLOR_NONE`, see `docs/decisions.md`) is the expected fix. The spike
  must show: no DWM caption, snap flyout over Maximize still works, drag/resize/maximize unchanged, light/dark.
- Identity brushes live in the window's own resources, **never** in `Application.Resources`: the app-wide Fluent
  dictionary also feeds the theme-styled menus and must stay untouched.
- Light or dark follows Windows, as today (`ThemeMode.System`); the resolver gives both.
- Cheap fallback: when `reducedEffects` is on (transparency effects off or energy saver, already tracked in `App`), the
  window uses an opaque version of the tint. Windows' own fallback covers the backdrop; ours covers the tint alpha.
- Cards, nav selection, toggles, sliders and combo boxes take the resolver's colors; corner radii and spacing stay as
  today unless the builder finds a clear clutter win.

### 4. Type

- Nunito Regular and SemiBold, static TTF from the official upstream release, embedded as WPF resources in
  `Veneer.App`. `OFL.txt` shipped next to them and an entry in `THIRD-PARTY-NOTICES.md`.
- Used by Veneer's windows only. Bars, dock and menus keep the theme's font. The diagnostics text box keeps its
  monospace font; icon glyphs keep Segoe Fluent Icons.

### 5. Icons

- `tools/app-icon/make-icon.ps1` redraws the mark (rounded square in Sage, white rounded V, no dot) into
  `src/Veneer.App/veneer.ico`. The exe icon is always Sage: it is compiled in and is the official face.
- At run time the window icon and the tray icon are drawn from the same geometry in the user's tone (Neutral: a neutral
  slate/white variant; Layers: the same V mark with the tone and its second color as a soft gradient, not the stacked
  plates of the mockup, which blur at 16 px; Windows accent: redrawn when the accent changes). `TrayIcon` needs a way
  to replace its icon. *(Builder's call, made while writing this design.)*
- Legibility at 16, 20 and 24 px (100/125/150% DPI) is checked on real screenshots; stroke width may grow at small
  sizes.

### 6. Voice

- Rewrite the user-facing strings (English and Italian resx, App and Core) to the voice: say what happens, short, plain,
  second person, no exclamation marks, no slogans, no filler words. Theme diagnostics and the diagnostics report stay
  technical (they are for bug reports).
- Example of the target: "Saved in the profile "default" and applied at once. The theme itself never changes." becomes
  "Your changes stay even when you switch themes."

### 7. README and GitHub

- README opens with the logo (a PNG made by the icon tool, in `docs/`) and a one-line description in the voice.
- New `docs/screenshots/settings.png` (light and dark, real output via the self-test).
- GitHub social preview image: optional; the author uploads it by hand if wanted.

## Testing

- Core: resolver colors and contrast for every style × tone × mode; preference parsing and fallbacks.
- Self-test: a step to set style/tone, then `settings-shot` in light, dark and reduced effects, English and Italian.
- By hand (author): Settings snap flyout, drag, resize, maximize; DPI 125%; tray icon at 16 px; a busy/bright wallpaper
  behind the window for readability.

## Left to the builder

Exact tint alphas, per-mode shades of each tone (bounded by the contrast tests), how Layers derives its second color,
logo stroke widths per size, the self-test step name, file names, and how the Appearance section is laid out within
the existing card style.

# Background apps panel Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A bar module `tray` whose panel shows other apps' notification-area icons (tiles, list or grid) and passes
clicks to them, while the Windows taskbar stays hidden and always comes back.

**Architecture:** A host process (`Veneer.App.exe --tray-host`) owns a hidden topmost `Shell_TrayWnd`, forwards every
message to Explorer's, keeps the icon list (pure rules in `Veneer.Core/Tray`) and sends it to Veneer over
`WM_COPYDATA`. Veneer shows it in a theme-styled `ContextMenu` opened by the module and posts clicks to the apps
itself. Taskbar code finds Explorer's `Shell_TrayWnd` through one helper that never returns the host's.

**Tech Stack:** C# / WPF on .NET 10, CsWin32, xUnit. No new package.

**Spec:** `docs/superpowers/specs/2026-12-09-background-apps-design.md` (spike facts: `docs/decisions.md`,
"2026-12-09: Background apps, spike 10a"; reference code: `spikes/TrayHost/Program.cs`).

## Global Constraints

- `CLAUDE.md` rules: P/Invoke only in `Veneer.Interop` (CsWin32 via `NativeMethods.txt`, raw `DllImport` only where
  CsWin32 lacks it); testable logic in `Veneer.Core` + xUnit; the UI thread never waits on the host, disk or another
  process; no polling; reduced effects → no animation.
- **The Windows taskbar must always come back.** Task 1 lands first and is verified on the real system before
  anything else.
- Spike facts to keep: payload signature `0x34753423`; `NOTIFYICONDATAW` starts at payload offset 8 with 32-bit handles;
  offsets inside it: flags 12, callback 16, `hIcon` 20, tip 24 (128 chars), state 280, state mask 284, version 800,
  GUID 936 (needs 952 bytes); forward with `SendMessageTimeout` 4000 ms `SMTO_ABORTIFHUNG`; answer 1 when Explorer
  refuses a `NIM_ADD`; keep the known window when a later call sends `hWnd` 0; retake first place on
  `EVENT_SYSTEM_FOREGROUND` (any process) and `EVENT_OBJECT_SHOW`..`EVENT_OBJECT_REORDER` (Explorer's process only).
- Click sequences (measured): v0 left `0x201, 0x202` with `wParam = id`, `lParam = msg`; v4 left `0x201, 0x202, 0x400`
  with `wParam = x | y << 16`, `lParam = msg | id << 16`; double `0x203, 0x202` (+ `0x400` on v4); right `0x204, 0x205`
  (+ `0x7B` on v4). `AllowSetForegroundWindow(app pid)` before posting.
- Limits on everything that crosses a process boundary: at most 256 icons, tip 128 chars, paths 1024 chars, icon pixels
  at most 64×64. Bad input is dropped, never thrown into native code.
- Plan decisions (not in the spec): the user's layout and the theme's default are the **same bar field**
  `trayLayout` (one key: the origin/reset machinery works unchanged; the module has no `layout` option); the host
  sends the **whole list with pixels** on each coalesced update (about 20 KB, simpler than deltas); the panel is a
  `ContextMenu` (theme `menu` style, blur, placement, `Modules.MenuOpen` for auto-hide and the Windows 11 fallback come
  for free).
- **One commit for the whole block, at the end (Task 8). No push without the author's yes.**
- Real runs: sandbox `VENEER_HOME` in the scratchpad, theme copies without `windows` sections, `--keep-taskbar`
  unless the test is about the taskbar; ask the author before runs that change the screen.

## Review Focus

1. **Veneer killed (or crashing) while the host runs** → the host quits within a second; the watchdog restores the
   taskbar against Explorer's window, not the host's (Task 1 real-system check, Task 5 check).
2. **Explorer restarted while the host runs** → apps' icons come back in Explorer and in the panel; Veneer re-hides
   the taskbar once; the host's own `TaskbarCreated` does not trigger that (Task 1 + Task 5 checks).
3. **A malicious or broken app sends a short or oversized `WM_COPYDATA`** → ignored, forwarded unchanged, no crash
   (Task 2 tests `Short_payloads_are_rejected`, `Wrong_signature_is_rejected`).
4. **An app that dies without deleting its icon** → its entry goes when its window is gone (Task 3 rule
   `RemoveDead`, test `Entries_of_dead_windows_are_removed`).
5. **Theme without a `menu` style, and reduced effects on** → panel in Windows 11 menu colors, no animation (Task 6
   self-test run with the built-in theme and with transparency off).

---

### Task 1: Find Explorer's taskbar, never the host's

**Files:**
- Create: `src/Veneer.Interop/ExplorerTray.cs`
- Modify: `src/Veneer.Interop/Taskbar.cs` (lines 94, 192, 204, 220: every `FindWindow("Shell_TrayWnd", null)`)
- Modify: `src/Veneer.App/App.cs:582-591` (`TaskbarCreated` handling)
- Modify: `src/Veneer.Interop/NativeMethods.txt` (`GetShellWindow`)

**Interfaces:**
- Produces: `public static class ExplorerTray { public static nint Find(); }` — the `Shell_TrayWnd` whose process is
  `GetShellWindow()`'s process; when there is no shell window, the first `Shell_TrayWnd` whose process is not one
  running `Environment.ProcessPath` (the host is Veneer.App.exe); 0 when none.

- [ ] **Step 1:** Implement `ExplorerTray.Find()` by walking `FindWindowEx(default, prev, "Shell_TrayWnd", null)`.
- [ ] **Step 2:** Replace the four lookups in `Taskbar.cs` with `(HWND)ExplorerTray.Find()`. `Windows()` keeps
  `Shell_SecondaryTrayWnd` as it is.
- [ ] **Step 3:** In `App`, keep `nint explorerTray` (set in `OnStartup` from `ExplorerTray.Find()`). On
  `TaskbarCreated`, read `ExplorerTray.Find()`; if it equals the stored handle, log `TaskbarCreated without an Explorer
  restart (tray host)` and return; otherwise store it and run the existing restart code.
- [ ] **Step 4: Real-system check with the spike as a stand-in host.** `dotnet build`, then: start
  `spikes/TrayHost` (`--seconds 120`, no broadcast), run Veneer in a sandbox home without `--keep-taskbar`, quit with
  Ctrl+Alt+Shift+Q → `spikes/check-taskbar.ps1` prints `trayVisible=True autoHide=False stateDirty=False`. Repeat
  killing Veneer (`Stop-Process`) → the watchdog restores, same output. Then `--broadcast` once while Veneer runs →
  log shows `TaskbarCreated without an Explorer restart`, no `Explorer restarted`.
- [ ] **Step 5:** `dotnet test` green (no new tests: native lookup).

### Task 2: Parse what `Shell_NotifyIcon` sends

**Files:**
- Create: `src/Veneer.Core/Tray/TrayPayload.cs`
- Test: `tests/Veneer.Core.Tests/Tray/TrayPayloadTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public enum TrayCommand : uint { Add = 0, Modify = 1, Delete = 2, SetFocus = 3, SetVersion = 4 }
  public sealed record TrayRequest(TrayCommand Command, uint Window, uint Id, uint Flags, uint CallbackMessage,
      uint Icon, string? Tip, bool? Hidden, uint Version, Guid? Guid)
  { public string Key => Guid is { } g ? g.ToString("D") : $"{Window:X}/{Id}"; }
  public static class TrayPayload { public const uint Signature = 0x34753423; public static TrayRequest? Parse(ReadOnlySpan<byte> data); }
  ```
  `Tip` only with `NIF_TIP` (0x4), `CallbackMessage` only with `NIF_MESSAGE` (0x1), `Hidden` only when state mask bit 1
  is set, `Guid` only with `NIF_GUID` (0x20), `Version` only for `SetVersion`.

- [ ] **Step 1: Write the failing tests** (build payloads with a helper `Payload(uint nim, uint flags, ...)` writing the
  offsets from Global Constraints into a 1484-byte array):
  - `Add_with_tip_icon_and_message_is_read` → `Command == Add`, `Window == 0x60462`, `Id == 7`,
    `CallbackMessage == 0x8001`, `Tip == "TrayHost own icon"`, `Key == "60462/7"`.
  - `Guid_icon_key_is_the_guid` (flags `0x27`) → `Key == "699e423d-73da-42ba-b94e-881ff8672467"`.
  - `Set_version_reads_version_4`.
  - `Hidden_state_needs_the_mask` → mask 1 state 1 → `Hidden == true`; mask 0 → `null`.
  - `Short_payloads_are_rejected` (sizes 0, 7, 100, 951 with `NIF_GUID`) → `null`.
  - `Wrong_signature_is_rejected` → `null`.
  - `Tip_without_terminator_stops_at_128_chars`.
- [ ] **Step 2:** Run `dotnet test --filter TrayPayloadTests` → FAIL (type missing).
- [ ] **Step 3:** Implement `Parse` with `BinaryPrimitives` reads; minimum length 8 + 284 (through the state mask);
  GUID read needs 8 + 952.
- [ ] **Step 4:** Run the filter → PASS.

### Task 3: The icon list, clicks and the wire format

**Files:**
- Create: `src/Veneer.Core/Tray/TrayIcons.cs`, `src/Veneer.Core/Tray/TrayClicks.cs`, `src/Veneer.Core/Tray/TrayWire.cs`
- Test: `tests/Veneer.Core.Tests/Tray/TrayIconsTests.cs`, `TrayClicksTests.cs`, `TrayWireTests.cs`

**Interfaces:**
- Consumes: `TrayRequest`, `TrayCommand` (Task 2).
- Produces:
  ```csharp
  public sealed record TrayEntry(string Key, nint Window, uint Id, uint CallbackMessage, uint Version, string Tip,
      bool Hidden, int ProcessId, string? ExePath, string? Aumid, int IconSize, byte[]? IconPixels, bool IconChanged);
  public sealed class TrayIcons
  {
      // Pixels/size/pid/exe/aumid are read by the host before calling; null pixels = no new icon in this request.
      public bool Apply(TrayRequest r, int processId, string? exePath, string? aumid, byte[]? pixels, int size);
      public bool RemoveDead(Func<nint, bool> windowExists);
      public IReadOnlyList<TrayEntry> Entries { get; }   // in the order icons were added
  }
  public enum TrayClick { Left, Right, Double }
  public static class TrayClicks
  { public static IReadOnlyList<(uint Message, nint WParam, nint LParam)> Messages(uint version, uint id, TrayClick click, int x, int y); }
  public static class TrayWire
  {
      public const nint Kind = 0x56545259; // WM_COPYDATA dwData, "VTRY"
      public const int MaxIcons = 256, MaxTip = 128, MaxPath = 1024, MaxIconSize = 64;
      public static byte[] Encode(IReadOnlyList<TrayEntry> entries);
      public static IReadOnlyList<TrayEntry>? Decode(ReadOnlySpan<byte> data);
  }
  ```

- [ ] **Step 1: Write the failing tests.**
  - `TrayIconsTests`: `Add_then_modify_updates_tip`; `Delete_removes`; `Later_call_with_window_0_keeps_the_window`
    (GUID entry, modify with `Window 0` → entry `Window` unchanged); `Set_version_is_kept`;
    `Same_pixels_again_is_not_a_change` (`IconChanged == false`, `Apply` returns false when nothing else changed);
    `Different_pixels_mark_the_icon_changed` (`IconChanged == true`); `Entries_of_dead_windows_are_removed`;
    `Modify_for_an_unknown_key_adds_it` (apps that missed our broadcast).
  - `TrayClicksTests`: one test per measured sequence in Global Constraints, e.g.
    `Messages(4, 1, TrayClick.Left, 0x64E, 0x390)` → `[(0x201, 0x0390064E, 0x10201), (0x202, 0x0390064E, 0x10202), (0x400, 0x0390064E, 0x10400)]`;
    `Messages(0, 1, TrayClick.Right, 9, 9)` → `[(0x204, 1, 0x204), (0x205, 1, 0x205)]`.
  - `TrayWireTests`: `Round_trip_keeps_every_field`; `More_than_256_icons_are_cut`; `Truncated_data_is_rejected`;
    `Oversized_icon_is_rejected` (size 65); `Unknown_format_version_is_rejected`.
- [ ] **Step 2:** Run `dotnet test --filter Tray` → FAIL.
- [ ] **Step 3:** Implement. `IconChanged`: compare with the first pixels stored for that key
  (`SequenceEqual`, keep the first array). Wire: byte 0 = format version 1, then count, then per entry
  length-prefixed UTF-16 strings and the fields in record order; `Decode` returns null on any bound violation.
- [ ] **Step 4:** Run the filter → PASS.

### Task 4: The host window in Interop

**Files:**
- Create: `src/Veneer.Interop/TrayHost.cs`
- Modify: `src/Veneer.Interop/NativeMethods.txt` (`RegisterClassEx`, `CreateWindowEx`, `SendMessageTimeout`,
  `CopyIcon`, `DestroyIcon`, `DrawIconEx`, `CreateDIBSection`, `SendNotifyMessage`, `AllowSetForegroundWindow`,
  `PostMessage`, `IsWindow`, others as the compiler asks)

**Interfaces:**
- Consumes: `ExplorerTray.Find` (Task 1), `TrayPayload`, `TrayIcons`, `TrayClicks`, `TrayClick` (Tasks 2-3),
  `WindowTools.ExePath(uint pid)`, `AppWindowTracker.AumidOf(nint hwnd)`.
- Produces:
  ```csharp
  public sealed class TrayHostWindow : IDisposable
  {
      public TrayHostWindow(int iconSize);                       // physical px of the small icon
      public event Action<IReadOnlyList<TrayEntry>>? Changed;   // raised on the host thread
      public void Start();                                      // own STA thread + message loop; broadcasts TaskbarCreated once
      public void Dispose();                                    // WM_CLOSE to the window, joins the thread (3 s)
  }
  public static class TrayActions
  {
      public static void Click(TrayEntry entry, TrayClick click, int x, int y); // AllowSetForegroundWindow + PostMessage per TrayClicks.Messages
      public static bool SendList(nint to, byte[] data);                       // WM_COPYDATA, dwData = TrayWire.Kind, SendMessageTimeout 2000 ms
  }
  ```
- Behaviour copied from the spike (`spikes/TrayHost/Program.cs`, class `Host`), with: `TrayIcons` as the store; icon
  pixels = `CopyIcon`, then `DrawIconEx` into a 32-bit top-down DIB of `iconSize`, read as BGRA, `DestroyIcon`;
  `RemoveDead(IsWindow)` on each change; every exception in the window procedure caught and logged.

- [ ] **Step 1:** Implement `TrayHostWindow` and `TrayActions`.
- [ ] **Step 2:** `dotnet build` with 0 warnings in Interop.

### Task 5: The host process and Veneer's side

**Files:**
- Create: `src/Veneer.App/TrayHostProcess.cs`, `src/Veneer.App/TrayService.cs`
- Modify: `src/Veneer.App/Program.cs` (argument before WPF starts, like the watchdog), `src/Veneer.App/App.cs`
  (`MessageHook`, `Rebuild`, `Cleanup`)

**Interfaces:**
- Consumes: `TrayHostWindow`, `TrayActions`, `TrayWire`.
- Produces:
  ```csharp
  static class TrayHostProcess { public const string Argument = "--tray-host"; public static int Run(int veneerPid, nint veneerWindow); }
  sealed class TrayService : IDisposable          // owned by App, UI thread
  {
      public IReadOnlyList<TrayEntry> Entries { get; }
      public bool Available { get; }               // false after 3 unexpected exits in 10 minutes
      public event Action? Changed;
      public void SetWanted(bool wanted);          // starts or stops the host
      public bool WndProc(int msg, nint wParam, nint lParam); // WM_COPYDATA from the host only
  }
  // App: internal TrayService Tray { get; }  (created in OnStartup after the message window)
  ```
- Host: `TrayHostWindow` with the small-icon size for the primary monitor's DPI; coalesce `Changed` for 100 ms, then
  `TrayActions.SendList(veneerWindow, TrayWire.Encode(...))`; exit when the Veneer process handle is signaled (the
  thread blocks on it; no polling) or on `WM_CLOSE`.
- Veneer: `Process.Start(Environment.ProcessPath, "--tray-host <pid> <hwnd>")` with `CreateNoWindow`; `Exited` event →
  restart unless stopping (at most 3 in 10 minutes, then `Available = false` and log). `WndProc` accepts
  `WM_COPYDATA` only when `dwData == TrayWire.Kind` and the sender window's process id is the host's; decodes and
  raises `Changed` via `Dispatcher.BeginInvoke`. `App.Rebuild` calls `SetWanted(theme has any bar module "tray")`;
  `Cleanup` disposes it.

- [ ] **Step 1:** Implement both classes and the wiring.
- [ ] **Step 2: Real-system checks** (sandbox home with a copy of Aqua plus a `tray` module, no `windows` section;
  ask the author first): (a) Veneer up → log has the host's pid and an icon count; (b) kill the host → restarted, log;
  (c) kill Veneer → host gone within 1 s (`Get-Process Veneer.App` shows none), taskbar restored by the watchdog,
  `check-taskbar.ps1` clean; (d) Explorer restart with the author's OK → icons back in Explorer and in the list, one
  `Explorer restarted` line. Everything spike 10a left untested (elevated app, balloon) goes to the author's hand list.

### Task 6: Theme format, settings and the panel

**Files:**
- Modify: `src/Veneer.Core/Themes/ThemeBinder.cs` (`KnownModules`, `ModuleOptions` case `"tray"`, bar field
  `trayLayout`), `src/Veneer.Core/Themes/ThemeModel.cs` (`BarSurface.TrayLayout`, `enum TrayLayout { Tiles, List, Grid }`),
  `src/Veneer.Core/Settings/SurfaceSettings.cs`, `src/Veneer.App/SettingsWindow.cs` (`Label`, choice labels),
  `src/Veneer.App/Strings.resx` + `Strings.it.resx` + `Strings.cs`, `src/Veneer.App/Modules.cs` (factory),
  `src/Veneer.App/SelfTest.cs`
- Create: `src/Veneer.App/TrayModule.cs`
- Test: `tests/Veneer.Core.Tests/Themes/ThemeLoaderTests.cs`, `tests/Veneer.Core.Tests/SettingsWindowLogicTests.cs`

**Interfaces:**
- Consumes: `TrayService` (reached as `App.Tray`), `TrayActions.Click`, `DockIcons.For` / `DockIcons.Name` with
  `new DockItem(entry.Key, null, new RunningApp(entry.Key, entry.Aumid, entry.ExePath, [entry.Window]))`,
  `Modules.Open`, `SlideAnimation.Instant`.
- Theme values: `"trayLayout": "tiles" | "list" | "grid"` on a bar (default `tiles`); module `tray` options `columns`
  int 1–12 (default tiles 4, grid 6; ignored by list), `iconSize` int 12–64 (default tiles 32, list 20, grid 16),
  `icon` (chevron image; otherwise a Segoe Fluent Icons chevron in the text color pointing away from the bar's edge:
  U+E70D down on a top bar, U+E70E up on a bottom bar, U+E76C / U+E76B on left / right bars).
- Panel: a `ContextMenu` with one item whose style is a bare `ContentPresenter` (no highlight), content = the layout
  view. Tiles: `UniformGrid` of 58×58 rounded tiles (radius = menu radius − padding, min 6), large icon, the small live
  icon 16 px in the bottom-right corner when `IconChanged`; a caption under the grid with name + tip of the hovered or
  focused tile. List: rows with small icon, name (bold) and tip when it differs from the name. Grid: small icons, name
  as `ToolTip`. Hover/focus background = the theme menu's `highlight` (fallback `#1F808080`). Empty: one line,
  `Strings.TrayEmpty`; not `Available`: `Strings.TrayUnavailable`. Opening: opacity 0→1 and 6 px slide over 150 ms,
  none when `SlideAnimation.Instant`. Left/double click → `TrayActions.Click` then close; right click → click without
  closing (the app's menu deactivates and closes it). Keys: arrows move focus, Enter = Left, Shift+F10/Apps = Right.
- Strings (en / it): `SettingTrayLayout` "Background apps panel" / "Pannello app in background"; `TrayLayoutTiles`
  "Tiles" / "Tessere"; `TrayLayoutList` "List" / "Lista"; `TrayLayoutGrid` "Grid" / "Griglia"; `TrayEmpty`
  "No apps in the background" / "Nessuna app in background"; `TrayUnavailable` "Background apps are not available right
  now" / "Le app in background non sono disponibili ora"; `TrayButton` (tooltip) "Background apps" / "App in background".

- [ ] **Step 1: Write the failing tests.** `ThemeLoaderTests`: `Tray_module_and_layout_load` (bar with
  `"trayLayout": "list"` and `{ "module": "tray", "columns": 5 }` → no diagnostics, `TrayLayout.List`);
  `Bad_tray_layout_is_an_error_and_falls_back_to_tiles`; `Tray_columns_out_of_range_is_an_error` (13).
  `SettingsWindowLogicTests`: `Tray_layout_setting_only_for_bars_with_a_tray_module` and
  `Tray_layout_setting_writes_a_choice` (`ToJson("grid")` → `"grid"`).
- [ ] **Step 2:** `dotnet test --filter "Tray|SettingsWindowLogic"` → FAIL.
- [ ] **Step 3:** Core changes (binder, model, `SurfaceSettings` adds `Choice("trayLayout", ..., ["tiles","list","grid"])`
  when the bar has a `tray` module) → filter PASS.
- [ ] **Step 4:** App: `TrayModule` (a `ClickableModule`), factory entry `["tray"]`, settings labels, strings.
  Self-test steps: `tray-open`, `tray-close`, `tray-layout:<tiles|list|grid>` (writes the override like Settings),
  `tray-count` (logs the entry count), `tray-shot` (`SaveRendering` of the open panel).
- [ ] **Step 5: Look check in the sandbox** (Aqua copy dark and light, Strip copy, built-in theme, transparency off):
  `tray-open,wait:1,tray-shot` per layout; read every image; fix what looks wrong; show the images to the author
  before Task 8.

### Task 7: Themes and docs

**Files:**
- Modify: `themes/aqua/theme.json` (end zone, before `network`), `themes/strip/theme.json` (end zone, before the
  status modules), `src/Veneer.Core/Themes/BuiltInTheme.cs` (before `volume`), `docs/theme-format.md` (modules table,
  bar fields table, module list), `README.md` (status table row), `docs/roadmap.md` (tick "Background apps"),
  `docs/decisions.md` (10b entry: the plan decisions above, the real-system results)
- Local only, never committed: `%APPDATA%\Veneer\themes\golden-gate\theme.json` (back it up to `theme.json.bak-10b`
  first).

- [ ] **Step 1:** Add `{ "module": "tray" }` to each theme; Aqua and Golden Gate `"trayLayout": "tiles"`, Strip
  `"grid"`.
- [ ] **Step 2:** Docs as listed; `dotnet test` (the bundled-theme load tests) green.

### Task 8: Finish the block

- [ ] **Step 1:** `dotnet build` and `dotnet test` green.
- [ ] **Step 2:** Code review of the block's diff (`/code-review` at the author's chosen level, or the
  `superpowers:requesting-code-review` skill); fix the real problems.
- [ ] **Step 3:** The author's hand test, with the real profile: open the panel in each layout from Settings ›
  Customize; left, right, double click on WhatsApp, Discord, Steam; an app started as administrator; a notification
  balloon; Explorer still fine (Start, Win+A, Win+N, clock).
- [ ] **Step 4:** Update memory; one commit (`git add` the files of Tasks 1-7; never `wallpaper/`, `.superpowers/`,
  the local theme). Ask the author before pushing.

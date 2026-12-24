#if DEBUG
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Diagnostics;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Desktop;
using Veneer.Core.Layout;
using Veneer.Interop;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>
/// Debug builds only: drives the running app from the command line, without simulated input. Steps run in order:
/// <c>wait:&lt;seconds&gt;</c>, <c>menu</c> (open the logo menu), <c>close-menu</c>, <c>screenshot</c>,
/// <c>dock-click</c>, <c>dock-close</c>, <c>dock-pin</c>, <c>dock-unpin</c>, <c>dock-menu</c> with <c>:&lt;text&gt;</c>
/// (the first dock icon whose key contains the text), <c>demo</c> (dock shows pinned apps only), <c>dock-hover:&lt;0..1|off&gt;</c>, <c>dock-reveal:on|off</c>, <c>dock-sweep</c> (magnification frame rate), <c>app</c> (start winver.exe so the foreground app changes; it holds no user data; again for a second window), <c>close-app</c> (closes them all), <c>dock-shot</c> (the dock icons drawn by WPF: no other window), <c>bar-render</c> (the first bar's modules drawn by WPF on grey), <c>widget-catalog:&lt;bar id&gt;</c>, <c>widget-add:&lt;start|center|end&gt;:&lt;index&gt;:&lt;module&gt;[:&lt;size&gt;]</c>, <c>widget-move:&lt;group&gt;:&lt;index&gt;:&lt;group&gt;:&lt;index&gt;</c>, <c>widget-remove:&lt;group&gt;:&lt;index&gt;</c>, <c>widget-size:&lt;group&gt;:&lt;index&gt;:&lt;size&gt;</c>, <c>widget-reset</c>, <c>widget-catalog-shot</c>, <c>widget-catalog-close</c> (the widget catalog, Debug), <c>catalog:desktop</c> (the catalog's Desktop tab, as "Edit desktop widgets…"), <c>catalog-add-desktop:&lt;module&gt;:&lt;size&gt;</c> (as Enter on its card), <c>catalog-frames</c> (opens and closes it once; with <c>--frame-log</c> logs the step times), <c>close-catalog</c> (as Done), <c>catalog-cancel</c> (opens the Desktop tab and closes it at once), <c>catalog-tab:bar|desktop</c> (as its tabs), <c>widget-note:&lt;text, | for a new line&gt;</c> (types into the first note widget), <c>menu-shot</c> (the open menu, drawn by WPF), <c>menu-count</c> (its item count to the log), <c>tray-open</c> (the first background apps panel; <c>menu-shot</c> draws it), <c>trash-drop:&lt;path, with | for the drive colon&gt;</c> (as if dropped on the Recycle Bin item), <c>crash</c> (unhandled exception), <c>stall:&lt;ms&gt;</c> (blocks the UI thread, for the stall watch), <c>gc</c> (full collection, then memory to the log), <c>menu-item:&lt;text&gt;</c> (clicks the open menu's first item containing the text), <c>veneer-menu</c> (Veneer's own menu at the mouse, as from the notification-area icon),
/// <c>profile:&lt;name&gt;</c>, <c>theme:&lt;folder name&gt;</c>, <c>autostart:on|off</c> (writes HKCU Run),
/// <c>settings[:&lt;page id&gt;]</c>, <c>settings-shot</c> (the settings window only), <c>settings-render</c> (the same, drawn by WPF
/// instead of copied from the screen: no other window can show in it; no frame shadow or rounded corners),
/// <c>logo:&lt;folder, with | for the drive colon&gt;</c> (the logo as pictures: the exe icon's sizes, and every tone),
/// <c>settings-mode:light|dark</c> (that window only, the Windows mode stays), <c>identity:&lt;style&gt;:&lt;tone&gt;</c> (Appearance preferences, e.g. <c>identity:layers:mist</c>), <c>settings-set:&lt;surface&gt;:&lt;key&gt;:&lt;value&gt;</c>,
/// <c>settings-reset:&lt;surface&gt;:&lt;key&gt;</c>, <c>settings-install:&lt;zip, with | for the drive colon&gt;</c>,
/// <c>settings-report</c> (first report lines to the log), <c>settings-rename:&lt;old&gt;:&lt;new&gt;</c>, <c>settings-close</c>,
/// <c>settings-maximize</c> (maximize or restore), <c>frame-hittest</c> (the title bar's hit-test answers to the log),
/// <c>pin-offer[:first]</c> (the taskbar import offer; <c>first</c> saves the first-run flag on close), <c>pin-offer-shot</c>,
/// <c>pin-offer-import</c>, <c>pin-offer-close</c>, <c>update-check</c> (one real request to GitHub),
/// <c>radio:wifi|bluetooth[:on|off]</c> (log or set a radio; never turn off the network a remote session uses), <c>update-pretend:&lt;version&gt;</c> (as if that release were out: notice, menu item, Settings line; no network),
/// <c>update-local:&lt;version&gt;:&lt;folder&gt;</c> (downloads that release from a folder holding its zip and a .sig made with
/// <c>VENEER_UPDATE_TEST_KEY</c>; write a drive colon as <c>|</c>), <c>update-apply</c> (restarts into it; run from a copy, not the build output), <c>culture:&lt;name&gt;</c> (e.g. <c>en-US</c>: UI texts and clock), <c>quit</c>,
/// <c>weather-canned:&lt;path, with | for the drive colon&gt;</c> (every weather card shows that forecast answer; no network),
/// <c>focus-both</c> (a bar and a card Focus with one id, off screen; logs both times after 2 s),
/// <c>desktop-add:&lt;module&gt;:&lt;size&gt;:&lt;anchor&gt;:&lt;x&gt;:&lt;y&gt;</c> (saves a desktop card, DIP from that corner of the work area),
/// <c>desktop-shot</c> (each card drawn by WPF on grey), <c>desktop-workarea:&lt;w&gt;x&lt;h&gt;</c> (places the cards in that work area and logs their bounds),
/// <c>desktop-resize:&lt;n&gt;:&lt;size&gt;</c> (card n from 0, in the order added),
/// <c>desktop-edit:on|off</c>, <c>desktop-grid:on|off</c> (saved in settings.json),
/// <c>desktop-drag:&lt;id or n&gt;:&lt;dx&gt;:&lt;dy&gt;[:alt|:hold]</c> (editing only: moves the card by that many DIP as a mouse drag would
/// and saves; the log has the stored anchor, x, y and guides; hold: selects it and keeps it in the hand until <c>desktop-edit:off</c>), <c>desktop-remove:&lt;id or n&gt;</c>,
/// <c>desktop-screen</c> (a screen copy of each card's area, with whatever covers it: run <c>show-desktop</c> first),
/// <c>lens:widgets|bars|dock|windows:on|off</c> (the lens switches, saved in settings.json), <c>lens-stats</c> (glass of each surface and pictures drawn), <c>lens-lose</c> (as if the capture broke),
/// <c>lens-shoot:on|off</c> (the lenses stand still and are in screen copies, for a screenshot), <c>lens-pointer:&lt;x&gt;:&lt;y&gt;</c> (as if the mouse were there, physical pixels),
/// <c>window:ask|confirm|city</c> (opens that window of Veneer's; the first two over Settings), <c>window:close</c> (the newest),
/// <c>desktop-probe:&lt;seconds&gt;</c> (one glass window pair kept at the desktop's z-order; logs on every foreground change).
/// Example: <c>--self-test "wait:2,menu,wait:1,screenshot,close-menu,wait:1,quit"</c>.
/// </summary>
static class SelfTest
{
    public static void Run(string script, App app)
    {
        var steps = new Queue<string>(script.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        var started = new List<Process>();
        var timer = new DispatcherTimer { Interval = TimeSpan.Zero };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!steps.TryDequeue(out string? step))
                return;
            Log.Write($"self-test: {step}");
            var next = TimeSpan.FromMilliseconds(50);
            switch (step.Split(':'))
            {
                case ["wait", var seconds]:
                    next = TimeSpan.FromSeconds(double.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case ["menu"]:
                    app.OpenLogoMenu();
                    break;
                case ["close-menu"]:
                    if (Modules.LastMenu is { } menu)
                        menu.IsOpen = false;
                    break;
                case ["screenshot"]:
                    app.SaveScreenshot();
                    break;
                case ["bar-unpin", var key]:
                    app.Bars.Select(b => b.FindModule<AppsModule>()).FirstOrDefault(m => m is not null)?.UnpinItem(key);
                    break;
                case ["bar-shot"]:
                    // Only the bars and a few pixels around them: the real glass and corners, no other window.
                    foreach (var bar in app.Bars)
                    {
                        var b = bar.Bounds;
                        var screen = Veneer.Interop.Monitors.Primary().Bounds;
                        app.SaveScreenshot(new Veneer.Core.Layout.PixelRect(Math.Max(screen.Left, b.Left - 4), Math.Max(screen.Top, b.Top - 4),
                            Math.Min(screen.Right, b.Right + 4), Math.Min(screen.Bottom, b.Bottom + 4)));
                    }

                    break;
                case ["bar-render"]:
                    // The first bar's modules drawn by WPF over a plain grey (screen copies come out black while the
                    // screen is off). A hidden bar (full-screen app, locked screen) does not redraw: show it first.
                    if (app.Bars.FirstOrDefault()?.ModulesView is { } view)
                        app.SaveRendering(view, new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x50, 0x56, 0x5E)));
                    break;
                case ["widget-catalog", var id]:
                    app.OpenWidgetCatalog(id, CatalogTab.Bar);
                    break;
                case ["catalog", "desktop"]:
                    app.EditDesktopWidgets();
                    next = TimeSpan.FromSeconds(1);
                    break;
                case ["catalog-add-desktop", var module, var size]:
                    WidgetCatalog.Current?.AddDesktop(module, Enum.Parse<WidgetSize>(size, ignoreCase: true));
                    next = TimeSpan.FromSeconds(1.5); // the save and the overrides reload
                    break;
                case ["catalog-frames"]:
                    CatalogFrames(app);
                    next = TimeSpan.FromSeconds(3); // so a following step does not cut it short
                    break;
                case ["catalog-cancel"]:
                    app.OpenWidgetCatalog(null, CatalogTab.Desktop);
                    WidgetCatalog.Current?.Dismiss(); // before the dock window has grown
                    next = TimeSpan.FromSeconds(1);
                    break;
                case ["close-catalog"]:
                    WidgetCatalog.Current?.Dismiss();
                    next = TimeSpan.FromSeconds(1); // the glass goes back into the bar
                    break;
                case ["catalog-tab", var name]:
                    WidgetCatalog.Current?.ShowTab(Enum.Parse<CatalogTab>(name, ignoreCase: true));
                    next = TimeSpan.FromSeconds(1.5); // it may close and open again elsewhere
                    break;
                case ["widget-add", var group, var index, var module]:
                    WidgetCatalog.Current?.AddWidget(GroupOf(group), int.Parse(index, CultureInfo.InvariantCulture), module, null);
                    break;
                case ["widget-add", var group, var index, var module, var size]:
                    WidgetCatalog.Current?.AddWidget(GroupOf(group), int.Parse(index, CultureInfo.InvariantCulture), module, Enum.Parse<WidgetSize>(size, ignoreCase: true));
                    break;
                case ["widget-move", var from, var fromIndex, var to, var toIndex]:
                    WidgetCatalog.Current?.MoveWidget(GroupOf(from), int.Parse(fromIndex, CultureInfo.InvariantCulture), GroupOf(to), int.Parse(toIndex, CultureInfo.InvariantCulture));
                    break;
                case ["widget-remove", var group, var index]:
                    WidgetCatalog.Current?.RemoveWidget(GroupOf(group), int.Parse(index, CultureInfo.InvariantCulture));
                    break;
                case ["widget-size", var group, var index, var size]:
                    WidgetCatalog.Current?.ResizeWidget(GroupOf(group), int.Parse(index, CultureInfo.InvariantCulture), Enum.Parse<WidgetSize>(size, ignoreCase: true));
                    break;
                case ["widget-reset"]:
                    WidgetCatalog.Current?.ResetBar();
                    break;
                case ["widget-catalog-shot"]:
                    // The window is glass: drawn alone its background is transparent, so a plain grey goes under it.
                    if (WidgetCatalog.Current?.Content is FrameworkElement catalog)
                        app.SaveRendering(catalog, new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x50, 0x56, 0x5E)));
                    break;
                case ["widget-catalog-close"]:
                    WidgetCatalog.Current?.Close();
                    break;
                case ["widget-note", var text]:
                    app.Bars.Select(b => b.FindModule<NoteWidget>()).FirstOrDefault(m => m is not null)?.Write(text.Replace('|', '\n'));
                    break;
                case ["weather-canned", var path]:
                    app.Weather.Canned(System.IO.File.ReadAllText(path.Replace('|', ':')));
                    break;
                case ["focus-both"]:
                    FocusBoth(app);
                    next = TimeSpan.FromSeconds(2.5); // so a following "quit" does not cut it short
                    break;
                case ["desktop-add", var module, var size, var anchor, var x, var y]:
                    app.Cards.Add(module, Enum.Parse<WidgetSize>(size, ignoreCase: true), Enum.Parse<CardAnchor>(anchor.Replace("-", ""), ignoreCase: true),
                        double.Parse(x, CultureInfo.InvariantCulture), double.Parse(y, CultureInfo.InvariantCulture));
                    next = TimeSpan.FromSeconds(1.5); // the overrides reload builds the card
                    break;
                case ["desktop-shot"]:
                    foreach (var card in app.Cards.Windows)
                        app.SaveRendering(card.Drawing, new SolidColorBrush(Color.FromRgb(0x50, 0x56, 0x5E)), $"-{card.Card.Spec.Module}-{card.Card.Spec.Size}-{card.Id}");
                    break;
                case ["desktop-resize", var index, var size]:
                    app.Cards.Resize(app.Cards.Windows[int.Parse(index, CultureInfo.InvariantCulture)].Id, Enum.Parse<WidgetSize>(size, ignoreCase: true));
                    next = TimeSpan.FromSeconds(1.5); // the overrides reload resizes the card
                    break;
                case ["desktop-edit", var on]:
                    if (on == "on")
                        app.Cards.BeginEdit();
                    else
                        app.Cards.EndEdit();
                    break;
                case ["desktop-grid", var on]:
                    app.Cards.Grid = on == "on";
                    break;
                case ["desktop-drag", var card, var dx, var dy, .. var rest] when rest is [] or ["alt"] or ["hold"]:
                    if (app.Cards.Editing)
                    {
                        app.Cards.DragStart(CardId(app, card));
                        app.Cards.DragTo(new Vector(double.Parse(dx, CultureInfo.InvariantCulture), double.Parse(dy, CultureInfo.InvariantCulture)), rest is ["alt"]);
                        if (rest is ["hold"])
                        {
                            app.Cards.Windows.First(w => w.Id == CardId(app, card)).Selected = true;
                            break;
                        }

                        app.Cards.DragEnd();
                        next = TimeSpan.FromSeconds(1.5); // the save and the overrides reload
                    }
                    else
                    {
                        Log.Write("self-test: desktop-drag needs desktop-edit:on");
                    }

                    break;
                case ["desktop-remove", var card]:
                    app.Cards.Remove(CardId(app, card));
                    next = TimeSpan.FromSeconds(1.5);
                    break;
                case ["desktop-screen"]:
                    // What is really on screen: a drawing of the visual would not show a layered window left blank.
                    double dip = Monitors.Primary().Dpi / 96.0;
                    foreach (var card in app.Cards.Windows)
                    {
                        var r = card.Bounds;
                        app.SaveScreenshot(new PixelRect((int)(r.Left * dip), (int)(r.Top * dip), (int)(r.Right * dip), (int)(r.Bottom * dip)),
                            $"-screen-{card.Card.Spec.Module}-{card.Card.Spec.Size}-{card.Id}");
                        Log.Write($"self-test: card {card.Id}: {card.Diagnose()}");
                    }

                    break;
                case ["desktop-workarea", var area] when area.Split('x') is [var w, var h]:
                    app.Cards.OnWorkAreaChanged(new DipRect(0, 0, double.Parse(w, CultureInfo.InvariantCulture), double.Parse(h, CultureInfo.InvariantCulture)));
                    foreach (var card in app.Cards.Windows)
                        Log.Write($"self-test: card {card.Card.Spec.Module} {card.Card.Spec.Size} {card.Id}: {card.Bounds} (DIP)");
                    break;
                case ["lens", var where, var on]:
                    app.GlassSwitches = where switch
                    {
                        "widgets" => app.GlassSwitches with { Widgets = on == "on" },
                        "windows" => app.GlassSwitches with { Windows = on == "on" },
                        "bars" => app.GlassSwitches with { Bars = on == "on" },
                        _ => app.GlassSwitches with { Dock = on == "on" },
                    };
                    break;
                case ["window", "close"]:
                    app.Windows.OfType<VeneerWindow>().LastOrDefault()?.Close();
                    break;
                case ["window", var kind]:
                    // Later: a dialog would hold up the next steps.
                    _ = app.Dispatcher.BeginInvoke(() =>
                    {
                        if (kind == "city")
                            CityPanel.Open("self-test");
                        else if (kind == "ask")
                            Log.Write($"self-test: name = {app.Settings?.Ask("Name", "default") ?? "none"}");
                        else
                            Log.Write($"self-test: confirmed = {VeneerDialog.Confirm(app.Settings, "Remove this note?", "Remove", "Keep")}");
                    });
                    break;
                case ["logo", var folder]:
                    // Sage in the exe icon's sizes, for tools/app-icon/make-icon.ps1, and every tone to look at. A drive colon: C|/...
                    folder = folder.Replace('|', ':');
                    Directory.CreateDirectory(folder);
                    void Save(string file, Veneer.Core.Identity.IdentityColors colors, int px) => File.WriteAllBytes(Path.Combine(folder, file), BrandMark.Png(colors, px));
                    foreach (var look in Enum.GetValues<Veneer.Core.Identity.IdentityStyle>())
                    {
                        foreach (var tone in Enum.GetValues<Veneer.Core.Identity.IdentityTone>())
                        {
                            var colors = Veneer.Core.Identity.IdentityPalette.Resolve(look, tone, dark: true, app.WindowsAccent);
                            foreach (int px in new[] { 16, 32, 256 })
                                Save($"tone-{look}-{tone}-{px}.png", colors, px);
                        }
                    }

                    foreach (int px in new[] { 16, 20, 24, 32, 40, 48, 64, 256 })
                        Save($"logo-{px}.png", Veneer.Core.Identity.IdentityPalette.Resolve(Veneer.Core.Identity.IdentityStyle.Tone, Veneer.Core.Identity.IdentityTone.Sage, dark: true, default), px);
                    Log.Write($"self-test: logo pictures in {folder}");
                    break;
                case ["lens-pointer", var x, var y]:
                    PointerWatch.Tell(int.Parse(x, CultureInfo.InvariantCulture), int.Parse(y, CultureInfo.InvariantCulture));
                    break;
                case ["lens-stats"]:
                    Log.Write($"lens: {app.Lens.Desktop.Source?.Drawn.ToString() ?? "no"} desktop and {app.Lens.Screen.Source?.Drawn.ToString() ?? "no"} screen pictures drawn; covered {WindowTools.CoversPrimaryWorkArea(ForegroundWatcher.Current)}; cards: {string.Join(", ", app.Cards.Windows.Select(w => $"{w.Id} {w.GlassNow}"))}; bars: {string.Join(", ", app.Bars.Select(b => $"{b.Bar.Id} {b.Lens?.GlassNow ?? "no lens window"}"))}; docks: {string.Join(", ", app.Docks.Select(d => $"{d.Dock.Id} {d.Lens?.GlassNow ?? "no lens window"}"))}; settings: {app.Settings?.Lens?.GlassNow ?? "Windows' glass"}");
                    break;
                case ["lens-shoot", var on]:
                    // A surface with the lens is in no capture. For a screenshot: its last picture stands still, and the surface shows.
                    if (on == "on")
                        app.Lens.Screen.Paused = true;
                    foreach (var lens in app.Bars.Select(b => b.Lens).Concat(app.Docks.Select(d => d.Lens)).Concat(app.Windows.OfType<VeneerWindow>().Select(w => w.Lens)))
                        lens?.ShowInCaptures(on == "on");
                    if (on != "on")
                        app.Lens.Screen.Paused = false;
                    break;
                case ["lens-lose"]:
                    app.Lens.Screen.Source?.Fail();
                    app.Lens.Desktop.Source?.Fail();
                    break;
                case ["desktop-probe", var seconds]:
                    var probeTime = TimeSpan.FromSeconds(double.Parse(seconds, CultureInfo.InvariantCulture));
                    DesktopProbe(app, probeTime);
                    next = probeTime + TimeSpan.FromSeconds(0.5); // so a following "quit" does not cut it short
                    break;
                case ["app"]:
                    started.Add(Process.Start("winver.exe"));
                    break;
                case ["close-app"]:
                    foreach (var p in started)
                        Veneer.Interop.WindowTools.Quit(p.Id);
                    break;
                case ["dock-shot"]:
                    if (app.FirstDock?.IconsView is { } icons)
                        app.SaveRendering(icons);
                    break;
                case ["tray-open"]:
                    app.Bars.Select(b => b.FindModule<TrayModule>()).FirstOrDefault(m => m is not null)?.OpenPanel();
                    break;
                case ["menu-shot"]:
                    if (Modules.LastMenu is { IsOpen: true } openMenu)
                        app.SaveRendering(openMenu);
                    break;
                case ["trash-drop", var path]:
                    // What a file dropped on the Recycle Bin item does (| stands for the drive colon).
                    DockWindow.MoveToTrash([path.Replace('|', ':')]);
                    break;
                case ["menu-count"]:
                    Log.Write($"self-test: open menu has {(Modules.LastMenu is { IsOpen: true } m ? m.Items.Count : -1)} items");
                    break;
                case ["dock-click", var key]:
                    app.FirstDock?.ClickItem(key);
                    break;
                case ["dock-close", var key]:
                    app.FirstDock?.CloseItem(key);
                    break;
                case ["dock-pin", var key]:
                    app.FirstDock?.PinItem(key);
                    break;
                case ["dock-unpin", var key]:
                    app.FirstDock?.UnpinItem(key);
                    break;
                case ["dock-menu", var key]:
                    app.FirstDock?.OpenMenu(key);
                    break;
                case ["dock-hover", var fraction]:
                    app.FirstDock?.Hover(fraction == "off" ? null : double.Parse(fraction, System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case ["dock-reveal", var on]:
                    app.FirstDock?.SetRevealed(on == "on");
                    Log.Write($"self-test: dock revealed = {app.FirstDock?.Revealed}, visible = {app.FirstDock?.IsVisible}");
                    break;
                case ["bar-reveal", var on]:
                    foreach (var bar in app.Bars)
                        bar.SetRevealed(on == "on");
                    break;
                case ["full-screen", var on]:
                    // as Windows' signal does: bars and dock hide, then show again
                    foreach (var bar in app.Bars)
                        bar.SetFullScreen(on == "on");
                    break;
                case ["surfaces"]:
                    // Where every surface is right now: auto-hide slides show up as bounds between shown and tucked away.
                    foreach (var bar in app.Bars)
                        Log.Write($"self-test: bar {bar.Bar.Id} revealed = {bar.Revealed}, visible = {bar.IsVisible}, bounds = {bar.Bounds}");
                    if (app.FirstDock is { } d)
                        Log.Write($"self-test: dock revealed = {d.Revealed}, visible = {d.IsVisible}, bounds = {d.Bounds}, window = {Veneer.Interop.SurfaceWindow.BoundsOf(new System.Windows.Interop.WindowInteropHelper(d).Handle)}");
                    Log.Write($"self-test: work area = {System.Windows.SystemParameters.WorkArea}, desktop corner = {app.Corner?.Bounds}");
                    break;
                case ["show-desktop"]:
                    Veneer.Interop.ShowDesktop.Toggle();
                    break;
                case ["corner"]:
                    // Which window gets a click at the very corner, and which one is in front (classes only).
                    var hit = Veneer.Interop.WindowTools.AtPoint(Veneer.Interop.Monitors.Primary().Bounds.Right - 1, Veneer.Interop.Monitors.Primary().Bounds.Bottom - 1);
                    Log.Write($"self-test: corner hit {Veneer.Interop.WindowTools.ClassOf(hit)} (ours: {Veneer.Interop.WindowTools.IsOwn(hit)}), in front {Veneer.Interop.WindowTools.ClassOf(Veneer.Interop.ForegroundWatcher.Current)}");
                    break;
                case ["dock-state"]:
                    Log.Write($"self-test: dock revealed = {app.FirstDock?.Revealed}, visible = {app.FirstDock?.IsVisible}");
                    break;
                case ["demo"]:
                    DockWindow.Demo = true; // screenshots for the public repository: no personal running apps
                    app.FirstDock?.Refresh(force: true);
                    break;
                case ["dock-sweep"]:
                    app.FirstDock?.Sweep();
                    break;
                case ["stall", var ms]:
                    using (StallWatch.Doing("self-test stall"))
                        Thread.Sleep(int.Parse(ms, System.Globalization.CultureInfo.InvariantCulture)); // blocks the UI thread on purpose
                    break;
                case ["update-check"]:
                    _ = app.Updates.Check(); // one real request to GitHub
                    break;
                case ["update-local", var version, var folder]:
                    _ = app.Updates.PrepareLocal(Version.Parse(version), folder.Replace('|', ':')); // release files signed with VENEER_UPDATE_TEST_KEY
                    break;
                case ["update-apply"]:
                    app.ApplyUpdate(); // installs what update-local prepared: Veneer quits, the helper swaps the folders
                    break;
                case ["update-pretend", var version]:
                    app.Updates.Pretend(Version.Parse(version)); // the notice, menu item and Settings line, no network
                    break;
                case ["radio", var kind]:
                    _ = Task.Run(async () => Log.Write($"self-test: radio {kind} = {await app.Radios.GetAsync(RadioKindOf(kind))}"));
                    break;
                case ["radio", var kind, var on]:
                    _ = Task.Run(() => app.Radios.SetAsync(RadioKindOf(kind), on == "on"));
                    break;
                case ["gc"]:
                    // Full blocking collection, then the managed heap and the private memory: tells a managed leak from lazy GC or native growth.
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
                    using (var me = Process.GetCurrentProcess())
                        Log.Write($"gc: managed heap {GC.GetTotalMemory(false) / 1048576.0:F1} MB, private {me.PrivateMemorySize64 / 1048576.0:F1} MB, handles {me.HandleCount}");
                    break;
                case ["crash"]:
                    throw new InvalidOperationException("simulated crash (self-test)");
                case ["menu-item", var text]:
                    if (Modules.LastMenu is { } open && open.Items.OfType<System.Windows.Controls.MenuItem>().FirstOrDefault(i => (i.Header as string)?.Contains(text) == true) is { } item)
                    {
                        open.IsOpen = false; // a real click closes the menu first
                        item.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                    }

                    break;
                case ["veneer-menu"]:
                    app.OpenVeneerMenu();
                    break;
                case ["profile", var name]:
                    app.SwitchProfile(name);
                    break;
                case ["theme", var name]:
                    app.SetTheme(name);
                    break;
                case ["autostart", var on]:
                    Veneer.Interop.Autostart.Set(on == "on");
                    Log.Write($"self-test: autostart = {Veneer.Interop.Autostart.IsEnabled}");
                    break;
                case ["settings"]:
                    app.OpenSettings();
                    app.Settings!.Topmost = true; // a self-test cannot take the foreground: never shoot the windows behind
                    break;
                case ["settings", var page]:
                    app.OpenSettings(page);
                    app.Settings!.Topmost = true;
                    break;
                case ["settings-shot"]:
                    if (app.Settings is { } shown)
                    {
                        // A screen copy shows another window wherever Windows kept this one from being topmost or active.
                        Log.Write($"self-test: settings window at {shown.ScreenBounds()}, visible {shown.IsVisible}, active {shown.IsActive}, {shown.WindowState}");
                        app.SaveScreenshot(shown.ScreenBounds());
                    }
                    break;
                case ["settings-mode", var mode]:
                    // Light or dark for this window only, to picture both without changing the Windows mode.
#pragma warning disable WPF0001 // Fluent ThemeMode is marked experimental
                    app.Settings?.ThemeMode = mode == "light" ? System.Windows.ThemeMode.Light : System.Windows.ThemeMode.Dark;
#pragma warning restore WPF0001
                    app.RefreshIdentity(); // the identity colors follow the window's mode
                    break;
                case ["identity", var style, var tone]
                    when Enum.TryParse<Veneer.Core.Identity.IdentityStyle>(style, ignoreCase: true, out var s)
                        && Enum.TryParse<Veneer.Core.Identity.IdentityTone>(tone, ignoreCase: true, out var t):
                    app.IdentityStyle = s;
                    app.IdentityTone = t;
                    break;
                case ["settings-render"]:
                    if (app.Settings is { } drawn)
                        app.SaveRendering(drawn);
                    break;
                case ["settings-set", var surface, var key, var value]:
                    SetSetting(app, surface, key, value);
                    break;
                case ["settings-reset", var surface, var key]:
                    SetSetting(app, surface, key, null);
                    break;
                case ["settings-install", var zip]:
                    app.Settings?.InstallFrom(zip.Replace('|', ':')); // a drive colon would split the step: write C|\...
                    break;
                case ["settings-report"]:
                    foreach (string line in app.Settings?.DiagnosticsText().Split('\n').Take(8) ?? [])
                        Log.Write($"self-test: report: {line.TrimEnd()}");
                    break;
                case ["settings-rename", var old, var name]:
                    app.Settings?.RenameProfile(old, name);
                    break;
                case ["settings-close"]:
                    app.Settings?.Close();
                    break;
                case ["settings-maximize"]:
                    if (app.Settings is { } toMaximize)
                        toMaximize.WindowState = toMaximize.WindowState == System.Windows.WindowState.Maximized ? System.Windows.WindowState.Normal : System.Windows.WindowState.Maximized;
                    break;
                case ["frame-hittest"]:
                    if (app.Settings is { } framed)
                    {
                        // The answers Windows gets from Veneer's title bar: 9 = maximize button (snap layouts), 2 = caption (drag).
                        nint hwnd = new System.Windows.Interop.WindowInteropHelper(framed).Handle;
                        var max = framed.MaximizeCenterOnScreen();
                        var bar = framed.TitleBarPointOnScreen();
                        Log.Write($"self-test: hit test maximize = {Veneer.Interop.WindowTools.HitTest(hwnd, (int)max.X, (int)max.Y)}, title bar = {Veneer.Interop.WindowTools.HitTest(hwnd, (int)bar.X, (int)bar.Y)}, state = {framed.WindowState}");
                    }

                    break;
                case ["culture", var name]:
                    // Screenshots for the public (English) README on a PC in another language: texts and clock.
                    var culture = System.Globalization.CultureInfo.GetCultureInfo(name);
                    System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = culture;
                    System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
                    break;
                case ["pin-offer"]:
                case ["pin-offer", "first"]:
                    Log.Write($"self-test: pin offer shown = {app.OfferPinImport(firstRun: step.EndsWith(":first"))}");
                    if (app.PinImportOffer is { } offer)
                        offer.Topmost = true;
                    break;
                case ["pin-offer-shot"]:
                    if (app.PinImportOffer is { } window)
                    {
                        var scale = System.Windows.PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice ?? System.Windows.Media.Matrix.Identity;
                        app.SaveScreenshot(new((int)(window.Left * scale.M11), (int)(window.Top * scale.M22),
                            (int)((window.Left + window.ActualWidth) * scale.M11), (int)((window.Top + window.ActualHeight) * scale.M22)));
                    }

                    break;
                case ["pin-offer-import"]:
                    app.PinImportOffer?.Import();
                    break;
                case ["pin-offer-close"]:
                    app.PinImportOffer?.Close();
                    Log.Write($"self-test: pin import offered = {app.Profiles.PinImportOffered}");
                    break;
                case ["quit"]:
                    app.Quit();
                    return;
                default:
                    Log.Write($"self-test: unknown step \"{step}\"");
                    break;
            }

            timer.Interval = next;
            timer.Start();
        };
        timer.Start();
    }

    // One card as desktop widgets will have it: glass backing owning a WPF content window, z-order set on the owner.
    static void DesktopProbe(App app, TimeSpan duration)
    {
        var monitor = Monitors.Primary();
        double scale = monitor.Dpi / 96.0;
        int width = (int)(316 * scale), height = (int)(150 * scale);
        int left = monitor.Bounds.Right - width - (int)(40 * scale), top = monitor.Bounds.Top + (int)(120 * scale);
        var bounds = new PixelRect(left, top, left + width, top + height);

        var plate = CatalogPlate.Create(app.Bars[0].Bar.Style, (float)(22 * scale), (int)Math.Round(scale), topmost: false);
        if (!plate.HasGlass)
        {
            Log.Write("desktop-probe: no glass, nothing to probe");
            plate.Close();
            return;
        }

        plate.Place(bounds, monitor.Dpi);
        plate.Glass((0, 0, width, height), 1);
        var content = new Window
        {
            Owner = plate,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), // alpha 0 would let clicks through
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            Left = left / scale,
            Top = top / scale,
            Width = width / scale,
            Height = height / scale,
            Content = new TextBlock
            {
                Text = "probe",
                Foreground = Brushes.White,
                FontSize = 24,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        nint owner = new WindowInteropHelper(plate).Handle;
        nint card = new WindowInteropHelper(content).EnsureHandle();
        SurfaceWindow.MakeOverlay(card);
        content.Show();
        SurfaceWindow.Move(card, bounds);

        var level = DesktopLevelRule.Decide(WindowTools.ClassOf(ForegroundWatcher.Current), false, DesktopLevel.Rest) ?? DesktopLevel.Rest;
        HwndSourceHook hook = (nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
        {
            DesktopOrder.WndProc(hwnd, msg, lParam, owner, card, level);
            return 0;
        };
        HwndSource.FromHwnd(owner).AddHook(hook);
        HwndSource.FromHwnd(card).AddHook(hook);

        void Report(string when)
        {
            nint hit = WindowTools.AtPoint(left + width / 2, top + height / 2);
            Log.Write($"desktop-probe: {when}: level {level}, card directly above its owner {DesktopOrder.IsDirectlyAbove(card, owner)}, " +
                      $"owner topmost {DesktopOrder.IsTopmost(owner)}, owner directly above the shell window {DesktopOrder.IsDirectlyAbove(owner, DesktopOrder.ShellWindow)}, " +
                      $"at center {(hit == card ? "card" : hit == owner ? "owner" : $"{WindowTools.ClassOf(hit)} (ours: {WindowTools.IsOwn(hit)})")}");
        }

        // The shell may still be reordering when the event arrives: report again a little later.
        var again = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        again.Tick += (_, _) =>
        {
            again.Stop();
            Report("500 ms later");
        };

        void Foreground(nint hwnd)
        {
            string cls = WindowTools.ClassOf(hwnd);
            // Settle even without a level change: the last anchor may be stale.
            if (DesktopLevelRule.Decide(cls, WindowTools.IsOwn(hwnd), level) is { } next)
            {
                level = next;
                DesktopOrder.Settle(owner, card, level);
            }

            Report($"foreground {cls}");
            again.Stop();
            again.Start();
        }

        Modules.Foreground.Changed += Foreground;
        DesktopOrder.Settle(owner, card, level);
        Report("opened");

        var end = new DispatcherTimer { Interval = duration };
        end.Tick += (_, _) =>
        {
            end.Stop();
            again.Stop();
            Modules.Foreground.Changed -= Foreground;
            HwndSource.FromHwnd(owner)?.RemoveHook(hook); // also keeps it alive: WPF holds hooks weakly
            HwndSource.FromHwnd(card)?.RemoveHook(hook);
            content.Close();
            plate.Close();
            Log.Write("desktop-probe: closed");
        };
        end.Start();
    }

    // Opens and closes the desktop catalog once, then logs its slowest animation frame.
    static async void CatalogFrames(App app)
    {
        if (!FrameLog.Enabled)
            Log.Write("catalog-frames: no frames are recorded without --frame-log");
        WidgetCatalog.Current?.Close();
        app.EditDesktopWidgets();
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        WidgetCatalog.Current?.Dismiss();
        await Task.Delay(TimeSpan.FromSeconds(1));
        Log.Write($"catalog-frames: {FrameLog.Slowest("catalog")}");
    }

    // A bar Focus and a desktop card Focus with one id, off screen: one plays, both must show the same time.
    static void FocusBoth(App app)
    {
        if (app.Bars.FirstOrDefault() is not { } bar || app.CurrentTheme.Desktop is not { } desktop || app.Widgets is not { } state)
        {
            Log.Write("focus-both: needs a bar, a desktop surface and widget data");
            return;
        }

        ModuleSpec Spec(WidgetSize? size) => new("focus", "self-test", null, new Dictionary<string, string>(),
            new ModuleStyle(null, new TextStyle(null, null, null), null), [], size, "selftest0focus");
        var ctx = new ModuleContext(app.CurrentTheme, bar.Bar.Edge, bar.Bar, State: state);
        var inBar = new FocusWidget(Spec(null), ctx);
        var card = new FocusWidget(Spec(WidgetSize.Medium), ctx with { Bar = null, Desktop = desktop, Card = WidgetSize.Medium });
        var window = new Window
        {
            Left = -10000, Top = -10000, Width = 400, Height = 300, ShowInTaskbar = false, ShowActivated = false,
            WindowStyle = WindowStyle.None, Content = new StackPanel { Children = { inBar, card } },
        };
        window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            inBar.Toggle();
            var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                Log.Write($"focus-both: bar {inBar.TimeText}, card {card.TimeText}");
                inBar.Toggle(); // pause again: no notification later
                window.Close();
            };
            later.Start();
        });
        window.Show();
    }

    // A card's id, or its number from 0 (ids are random, so scripts use the number).
    static string CardId(App app, string card) =>
        card.Length < 6 && int.TryParse(card, out int n) && n < app.Cards.Windows.Count ? app.Cards.Windows[n].Id : card;

    static BarGroup GroupOf(string name) => Enum.Parse<BarGroup>(name, ignoreCase: true);

    static Veneer.Interop.RadioKind RadioKindOf(string name) => name == "wifi" ? Veneer.Interop.RadioKind.WiFi : Veneer.Interop.RadioKind.Bluetooth;

    // The same path as the Customize page: the value goes through SurfaceSetting into the profile's overrides.
    static void SetSetting(App app, string surfaceId, string key, string? text)
    {
        var theme = app.CurrentTheme;
        var setting = theme.Surfaces.Where(s => s.Id == surfaceId).SelectMany(s => Veneer.Core.Settings.SurfaceSettings.For(theme, s))
            .Concat(surfaceId == "glass" ? Veneer.Core.Settings.GlassSettings.For(theme) : []).FirstOrDefault(s => s.Key == key || s.Key == $"glass.{key}");
        if (setting is null || app.Settings is not { } window)
        {
            Log.Write($"self-test: no setting {surfaceId}.{key}, or the settings window is closed");
            return;
        }

        object? value = text is null ? null : setting.Kind switch
        {
            Veneer.Core.Settings.SettingKind.Toggle => bool.Parse(text),
            Veneer.Core.Settings.SettingKind.Number => double.Parse(text, System.Globalization.CultureInfo.InvariantCulture),
            _ => text,
        };
        window.Set(setting, value);
    }
}
#endif

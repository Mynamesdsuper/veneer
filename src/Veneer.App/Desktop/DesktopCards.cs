using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Desktop;
using Veneer.Core.Glass;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// The widget cards on the desktop: one window per card of the theme's desktop surface, and the edits of the user's
/// cards. Edits are written to the overrides; the theme reload that follows calls <see cref="Apply"/>.
/// </summary>
sealed class DesktopCards(App app)
{
    // What a card's view is built from: a different value means a new view. The position is not part of it.
    sealed record ViewKey(WidgetState? State, bool Loaded, string Entry);

    readonly Dictionary<string, (DesktopCardWindow Window, ViewKey Key)> cards = [];
    readonly List<DesktopCardWindow> retired = []; // replaced windows, closed once the new ones are drawn
    Theme? theme;
    DesktopLevel level = DesktopLevelRule.Decide(WindowTools.ClassOf(ForegroundWatcher.Current), false, DesktopLevel.Rest) ?? DesktopLevel.Rest;
    Task saves = Task.CompletedTask;

    /// <summary>Ends when the edits made so far are saved.</summary>
    internal Task Saves => saves;
    // Cards asked for and not built yet (the save and the reload take a moment): their places are taken.
    readonly List<(string Module, DipRect Rect)> pending = [];

    public IReadOnlyList<DesktopCardWindow> Windows => [.. cards.Values.Select(c => c.Window)];

    public event Action? Changed;

    const double SnapDistance = 8, ArrowStep = 8; // DIP

    DesktopEditLayer? layer;
    DimWindow? dim; // outlives the layer while it fades out
    bool grid;
    bool beforeFade; // edit mode is on, the dim has not started: the cards rise with it, in the same frame
    string? selected, nudged;
    (string Id, DipRect Start, Point Cursor, bool Moved, SnapResult? Snap)? drag;

    public bool Editing => layer is not null;

    public event Action<bool>? EditingChanged;

    /// <summary>The cards were put back above the edit layer: what must stay above it too follows.</summary>
    public event Action? Raised;

    /// <summary>F6 in edit mode: the keyboard goes to the catalog, and <see cref="FocusLayer"/> brings it back.</summary>
    public event Action? KeyboardLeft;

    public void FocusLayer() => layer?.Activate();

    /// <summary>Cards move on an invisible grid instead of snapping to guides. Loaded at start, saved when set.</summary>
    public bool Grid
    {
        get => grid;
        set
        {
            grid = value;
            PlaceLayer();
            // Off the UI thread, one write after another: the last value wins.
            saves = saves.ContinueWith(_ =>
            {
                try
                {
                    app.Profiles.DesktopGrid = value;
                }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
                {
                    Log.Write($"could not save the grid setting: {e.Message}");
                }
            }, TaskScheduler.Default);
        }
    }

    public void LoadGrid() => grid = app.Profiles.DesktopGrid; // once, at start: like the other settings

    /// <summary>
    /// Edit mode: a dim layer over the apps, the cards above it, draggable, removable, moved by keyboard. With
    /// <paramref name="dimLater"/> the caller starts the dim's fade (<see cref="FadeDimIn"/>) after its own animation.
    /// </summary>
    public void BeginEdit(bool dimLater = false)
    {
        if (Editing)
            return;
        if (!app.CanEditWidgets || theme?.Desktop is not { } surface)
        {
            Log.Write("desktop: widgets cannot be edited now");
            return;
        }

        if (dim is null)
        {
            var wash = dim = new DimWindow();
            wash.Closed += (_, _) =>
            {
                if (dim == wash)
                    dim = null;
                if (!Editing)
                    LowerCards(); // only now: lowered under a still dimmed wash, they darkened in one frame
            };
            wash.Cover();
            wash.Show();
        }

        dim.Keep();
        beforeFade = true;

        var opened = layer = new DesktopEditLayer(surface); // topmost: always above the wash
        if (!dimLater)
            opened.ContentRendered += (_, _) => FadeDimIn(); // not before there is something on screen
        opened.PreviewKeyDown += OnKey;
        opened.PreviewKeyUp += OnKeyUp;
        opened.Clicked += EndEdit;
        opened.Dropping += OnDropping;
        opened.DragLeft += () => opened.Guides(null, null);
        opened.Closed += (_, _) => EndEdit(); // Alt+F4
        // Activation lifts the layer over the cards: put them back above it.
        opened.Activated += (_, _) => app.Dispatcher.BeginInvoke(RaiseCards);
        PlaceLayer();
        opened.Show();
        opened.Activate(); // for the keyboard; the cards rise with the fade (FadeDimIn)
        Log.Write("desktop: editing");
        EditingChanged?.Invoke(true);
    }

    public void EndEdit() => EndEdit(now: false);

    // The cards go back to their level once the dim has faded out; <paramref name="now"/> when another app came to the
    // front, which must be above them at once.
    void EndEdit(bool now)
    {
        if (layer is not { } closing)
            return;
        DragEnd();
        CommitNudge();
        layer = null;
        selected = null;
        foreach (var (window, _) in cards.Values)
        {
            window.DragSurface.ReleaseMouseCapture();
            window.SetEditing(false, settle: now || dim is null);
        }

        closing.Close(); // does nothing when this comes from its own Closed event
        Log.Write("desktop: editing ended");
        EditingChanged?.Invoke(false);
        // A catalog on its way back fades the dim once its glass has arrived, as when it opened.
        if (now || WidgetCatalog.Current is not { Leaving: true })
            FadeDimOut();
        app.Dispatcher.BeginInvoke(app.RecheckFullScreen); // a game that came up meanwhile was not taken for one
    }

    public void FadeDimOut()
    {
        if (!Editing)
            dim?.FadeOut();
    }

    public void FadeDimIn()
    {
        if (!Editing)
            return;
        beforeFade = false;
        RaiseCards();
        dim?.FadeIn();
    }

    void LowerCards()
    {
        foreach (var (window, _) in cards.Values)
            window.SetEditing(false);
    }

    void RaiseCards()
    {
        if (!Editing || beforeFade)
            return;
        foreach (var (id, (window, _)) in cards)
        {
            window.SetEditing(true);
            window.Selected = id == selected;
        }

        RaiseAbove();
    }

    // What belongs above the cards while editing: the catalog (with its bar), then an open city panel.
    void RaiseAbove()
    {
        Raised?.Invoke();
        CityPanel.Raise();
    }

    void PlaceLayer()
    {
        if (theme?.Desktop is not { } surface)
            return;
        dim?.Cover();
        layer?.Place(WorkArea(), grid ? CardGeometry.GridStep(surface.Sizes, surface.Gap) : null);
    }

    void Watch(DesktopCardWindow window)
    {
        string id = window.Id;
        window.Redrawn = RaiseAbove;
        var area = window.DragSurface;
        // Preview events: while editing, the widget's own buttons and clicks do not act.
        area.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!Editing)
                return;
            e.Handled = true;
            CommitNudge();
            Select(id);
            DragStart(id);
            area.CaptureMouse();
        };
        area.PreviewMouseMove += (_, _) =>
        {
            if (drag is not { } d || d.Id != id || !area.IsMouseCaptured)
                return;
            var cursor = Monitors.CursorPosition();
            double scale = window.Dpi / 96.0;
            var delta = new Vector((cursor.X - d.Cursor.X) / scale, (cursor.Y - d.Cursor.Y) / scale);
            if (d.Moved || Math.Abs(delta.X) >= SystemParameters.MinimumHorizontalDragDistance
                || Math.Abs(delta.Y) >= SystemParameters.MinimumVerticalDragDistance)
                DragTo(delta, Keyboard.Modifiers.HasFlag(ModifierKeys.Alt));
        };
        area.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!Editing)
                return;
            e.Handled = true;
            area.ReleaseMouseCapture();
        };
        area.LostMouseCapture += (_, _) =>
        {
            if (drag?.Id == id)
                DragEnd();
        };
        window.CloseButton.Click += (_, _) => Remove(id);
    }

    public void DragStart(string id)
    {
        if (!Editing || !cards.TryGetValue(id, out var c))
            return;
        var cursor = Monitors.CursorPosition();
        drag = (id, Dip(c.Window.Bounds), new Point(cursor.X, cursor.Y), false, null);
        c.Window.Held = true;
    }

    /// <summary>Moves the dragged card <paramref name="delta"/> DIP from where the drag began; nothing is saved yet.</summary>
    public void DragTo(Vector delta, bool alt)
    {
        if (drag is not { } d || !cards.TryGetValue(d.Id, out var c))
            return;
        var moved = d.Start with { X = d.Start.X + delta.X, Y = d.Start.Y + delta.Y };
        var snap = Move(d.Id, c.Window, moved, alt);
        layer?.Guides(snap.GuideX, snap.GuideY);
        drag = d with { Moved = true, Snap = snap };
    }

    /// <summary>Saves where the dragged card was left (only if it moved).</summary>
    public void DragEnd()
    {
        if (drag is not { } d)
            return;
        drag = null;
        if (cards.TryGetValue(d.Id, out var c))
            c.Window.Held = false;
        layer?.Guides(null, null);
        if (d.Moved)
            Commit(d.Id, $", guide x {d.Snap?.GuideX.ToString() ?? "none"}, y {d.Snap?.GuideY.ToString() ?? "none"}");
    }

    SnapResult Move(string id, DesktopCardWindow window, DipRect moved, bool free)
    {
        var surface = theme!.Desktop!;
        var snap = CardGeometry.Drag(moved, Others(id), WorkArea(), grid ? CardGeometry.GridStep(surface.Sizes, surface.Gap) : null,
            SnapDistance, free);
        window.Place(new Rect(snap.Rect.X, snap.Rect.Y, snap.Rect.Width, snap.Rect.Height), dragging: true);
        return snap;
    }

    List<DipRect> Others(string? id) => [.. cards.Where(c => c.Key != id).Select(c => Dip(c.Value.Window.Bounds))];

    static DipRect Dip(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    void Commit(string id, string note = "")
    {
        // Not from a window never placed, or placed for another DPI than the work area's: the saved position stays.
        if (!cards.TryGetValue(id, out var c) || c.Window.Bounds.Width <= 0 || c.Window.Dpi != Monitors.Primary().Dpi)
            return;
        var (anchor, x, y) = CardGeometry.Store(Dip(c.Window.Bounds), WorkArea());
        (x, y) = (Math.Round(x, 2), Math.Round(y, 2));
        c.Window.Card = c.Window.Card with { Anchor = anchor, X = x, Y = y };
        Edit($"moved {id} to {anchor} {x},{y}{note}", (list, _) => DesktopLayout.Move(list, id, anchor, x, y));
    }

    void CommitNudge()
    {
        if (nudged is not { } id)
            return;
        nudged = null;
        Commit(id);
    }

    void Select(string? id)
    {
        selected = id;
        foreach (var (key, (window, _)) in cards)
            window.Selected = key == id;
        if (id is not null && cards.TryGetValue(id, out var c))
        {
            var spec = c.Window.Card.Spec;
            layer?.Announce($"{Strings.WidgetName(spec.Module)}, {Strings.SizeName(spec.Size ?? WidgetSize.Small)}");
        }
    }

    List<string> InReadingOrder() => [.. cards.OrderBy(c => c.Value.Window.Bounds.Top).ThenBy(c => c.Value.Window.Bounds.Left).Select(c => c.Key)];

    void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true; // Alt alone must not start a menu loop
        var (dx, dy) = key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
        if (key == Key.Escape || key == Key.F4 && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            EndEdit();
        }
        else if (key == Key.F6)
        {
            CommitNudge();
            KeyboardLeft?.Invoke();
        }
        else if (key == Key.Tab)
        {
            CommitNudge();
            var order = InReadingOrder();
            if (order.Count == 0)
                return;
            int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
            int at = selected is null ? -1 : order.IndexOf(selected);
            Select(order[at < 0 ? (step > 0 ? 0 : order.Count - 1) : (at + step + order.Count) % order.Count]);
        }
        else if (key == Key.Delete && !e.IsRepeat && selected is { } gone) // a held key must not remove card after card
        {
            var order = InReadingOrder();
            nudged = null;
            Select(order.Count > 1 ? order[(order.IndexOf(gone) + 1) % order.Count] : null);
            Remove(gone);
        }
        else if ((dx, dy) != (0, 0) && selected is { } id && cards.TryGetValue(id, out var c))
        {
            var surface = theme!.Desktop!;
            double step = grid ? CardGeometry.GridStep(surface.Sizes, surface.Gap) : ArrowStep;
            var before = c.Window.Bounds;
            var r = Dip(before);
            // No guides here: they would pull a card back that is one small step away from them.
            Move(id, c.Window, r with { X = r.X + dx * step, Y = r.Y + dy * step }, free: !grid);
            if (c.Window.Bounds != before)
                nudged = id; // against an edge nothing moved: do not write a clamp back
        }
    }

    void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            CommitNudge(); // one save per press, not one per key repeat
    }

    // A widget dragged over the layer (from the catalog): show the guides, and on release add it there.
    void OnDropping(DesktopDrop widget, Point at, bool alt, bool release)
    {
        if (theme?.Desktop is not { } surface)
            return;
        var size = surface.Sizes.Of(widget.Size);
        var area = WorkArea();
        var snap = CardGeometry.Drag(new DipRect(at.X - size.Width / 2, at.Y - size.Height / 2, size.Width, size.Height), Others(null), area,
            grid ? CardGeometry.GridStep(surface.Sizes, surface.Gap) : null, SnapDistance, alt);
        layer?.Guides(release ? null : snap.GuideX, release ? null : snap.GuideY);
        if (!release)
            return;
        var (anchor, x, y) = CardGeometry.Store(snap.Rect, area);
        Add(widget.Module, widget.Size, anchor, x, y);
    }

    /// <summary>
    /// Builds the new cards, swaps the widget of the changed ones, closes the gone ones and places what moved. A card
    /// whose entry did not change is left alone.
    /// </summary>
    public void Apply(Theme next, WidgetState? state)
    {
        // Save a move in progress first: this reload may replace the windows it is read from.
        DragEnd();
        CommitNudge();
        if (theme is not null && !ThemeChanges.SameDesktopLook(theme, next))
        {
            retired.AddRange(Windows);
            cards.Clear();
        }

        theme = next;
        pending.Clear();
        uint dpi = Monitors.Primary().Dpi;
        var wanted = new Dictionary<string, (DesktopCard Card, ViewKey Key)>();
        foreach (var card in next.Desktop?.Cards ?? [])
        {
            var entry = (JsonObject)card.Spec.Options.DeepClone();
            entry.Remove("anchor");
            entry.Remove("x");
            entry.Remove("y");
            if (card.Spec.WidgetId is { } id && !wanted.TryAdd(id, (card, new ViewKey(state, state?.IsLoaded == true, entry.ToJsonString()))))
                Log.Write($"desktop: two cards with the id \"{id}\"; the second is not shown");
        }

        foreach (var (id, (window, key)) in cards.ToList())
        {
            if (!wanted.ContainsKey(id))
                window.Close();
            else if (window.Dpi != dpi)
                retired.Add(window);
            else
                continue;
            cards.Remove(id);
        }

        foreach (var (id, (card, key)) in wanted)
        {
            bool exists = cards.TryGetValue(id, out var existing);
            if (exists)
            {
                existing.Window.Card = card;
                if (existing.Key == key)
                    continue;
            }

            var ctx = new ModuleContext(next, Edge.Top, Dpi: dpi, State: state, Desktop: next.Desktop, Card: card.Spec.Size,
                CardMenu: menu => FillMenu(menu, id));
            if (Modules.Create(card.Spec, ctx) is not { } view)
                continue;
            if (exists)
                existing.Window.SetView(view);
            var window = exists ? existing.Window : new DesktopCardWindow(id, card, next.Desktop!, dpi, view, level);
            if (!exists)
                Watch(window);
            cards[id] = (window, key);
        }

        WantLens();
        if (next.Desktop is { } style)
            layer?.Restyle(style);
        OnWorkAreaChanged();
        if (Editing)
        {
            if (!app.CanEditWidgets || next.Desktop is null)
                EndEdit();
            else
                RaiseCards(); // new windows join the edit
        }
        if (retired.Count > 0)
            app.Dispatcher.BeginInvoke(CloseRetired, DispatcherPriority.Background); // after the new ones have rendered
        Changed?.Invoke();
    }

    /// <summary>
    /// Places every card inside the primary work area (or <paramref name="fake"/>, for self-tests). The saved
    /// position is never changed by this.
    /// </summary>
    public void OnWorkAreaChanged(DipRect? fake = null)
    {
        PlaceLayer();
        if (theme?.Desktop is not { } surface || cards.Count == 0)
            return;
        var area = fake ?? WorkArea();
        foreach (var (window, _) in cards.Values)
        {
            if (drag?.Id == window.Id)
                continue; // the mouse has it
            var card = window.Card;
            var r = CardGeometry.Place(card.Anchor, card.X, card.Y, surface.Sizes.Of(card.Spec.Size ?? WidgetSize.Small), area);
            if (window.Place(new Rect(r.X, r.Y, r.Width, r.Height)))
                Paint(window); // the glass follows the window's new size
        }
    }

    public void RefreshEffects()
    {
        WantLens();
        app.Lens.Paused = app.FullScreenOn;
        foreach (var (window, _) in cards.Values)
            Paint(window);
    }

    bool Reduced => app.ReducedEffectsOn || app.FullScreenOn;

    void Paint(DesktopCardWindow window)
    {
        if (theme?.Desktop is not { } surface)
            return;
        var kind = GlassRule.Decide(surface.Style.Blur, app.Lens.Switches.Widgets, app.Lens.Desktop.Source is not null, Reduced);
        window.Paint(kind, app.Lens.Desktop.Source, app.GlassValues);
    }

    // The desktop is captured only while some card can show it. A full-screen app only pauses it: it will be back.
    void WantLens() =>
        app.Lens.Desktop.Want(cards.Count > 0 && theme?.Desktop is { Style.Blur: true } && app.Lens.Switches.Widgets && !app.ReducedEffectsOn);

    public void OnForeground(nint hwnd)
    {
        // Another app, the desktop (Win+D), Settings or a dialog came to the front: editing ends, or the dim layer
        // would cover it. A late event about a window no longer in front is not one.
        bool ends = Editing && hwnd != 0 && hwnd == ForegroundWatcher.Current && !IsOwnSurface(hwnd);
        if (DesktopLevelRule.Decide(WindowTools.ClassOf(hwnd), IsOwnSurface(hwnd), level) is not { } next)
        {
            if (ends)
                EndEdit(now: true);
            return;
        }

        level = next;
        // Settle even without a change: the last anchor may be stale.
        foreach (var (window, _) in cards.Values)
            window.SetLevel(level);
        if (Editing && !ends)
            RaiseAbove(); // the cards just went back to the top
        if (ends)
            EndEdit(now: true);
    }

    // Bars, docks, menus, popups, cards and the city panel keep the cards raised. Settings, dialogs and the pin
    // offer count like another app's window, or the raised cards would cover them; so does a native dialog (no HwndSource).
    static bool IsOwnSurface(nint hwnd) =>
        WindowTools.IsOwn(hwnd) && HwndSource.FromHwnd(hwnd) is { RootVisual: not VeneerWindow or CityPanel };

    /// <summary>Explorer restarted: the desktop window the cards rest on is a new one.</summary>
    public void Resettle()
    {
        foreach (var (window, _) in cards.Values)
            window.SetLevel(level);
    }

    /// <summary>The first weather card with weather off also asks for the city; only that panel turns weather on.</summary>
    public void Add(string module, WidgetSize size, CardAnchor anchor, double x, double y)
    {
        bool ask = module == "weather" && Modules.Weather is { Enabled: false }
            && !cards.Values.Any(c => c.Window.Card.Spec.Module == module) && !pending.Any(p => p.Module == module);
        if (theme?.Desktop is { } surface)
            pending.Add((module, CardGeometry.Place(anchor, x, y, surface.Sizes.Of(size), WorkArea())));
        Edit($"added {module}", (list, focusId) => DesktopLayout.Add(list, module, size, anchor, x, y, focusId),
            added: ask ? CityPanel.Open : null);
    }

    /// <summary>
    /// Adds a card in the first free place from the top right of the work area, not under <paramref name="covered"/>
    /// (the open catalog).
    /// </summary>
    public void AddFirstFree(string module, WidgetSize size, DipRect covered)
    {
        if (theme?.Desktop is not { } surface)
            return;
        var area = WorkArea();
        List<DipRect> taken = [.. Others(null), .. pending.Select(p => p.Rect), covered];
        var (anchor, x, y) = CardGeometry.Store(CardGeometry.FirstFree(surface.Sizes.Of(size), taken, area, surface.Gap), area);
        Add(module, size, anchor, x, y);
    }

    public void Resize(string id, WidgetSize size) => Edit($"resized {id} to {size}", (list, _) => DesktopLayout.Resize(list, id, size));

    public void Remove(string id)
    {
        bool stateful = cards.TryGetValue(id, out var c) && WidgetModules.Stateful.Contains(c.Window.Card.Spec.Module);
        Edit($"removed {id}", (list, _) => DesktopLayout.Remove(list, id), stateful ? id : null);
    }

    void CloseRetired()
    {
        foreach (var window in retired)
            window.Close();
        retired.Clear();
    }

    void FillMenu(ContextMenu menu, string id)
    {
        if (!app.CanEditWidgets || !cards.TryGetValue(id, out var c))
            return;
        var spec = c.Window.Card.Spec;
        foreach (var size in WidgetModules.DesktopSizes(spec.Module))
        {
            string name = size switch { WidgetSize.Small => Strings.SizeSmall, WidgetSize.Medium => Strings.SizeMedium, _ => Strings.SizeLarge };
            menu.Items.Add(Modules.Item(Modules.Checked(name, size == spec.Size), () => Resize(id, size)));
        }

        menu.Items.Add(Modules.Item(Strings.Remove, () => Remove(id)));
    }

    // Reads, changes and saves the user's cards off the UI thread, one edit after another. Widget data goes only when
    // no bar entry or card uses its id any more.
    void Edit(string what, Func<JsonArray, string?, JsonArray> change, string? dataId = null, Action<string>? added = null)
    {
        if (!app.CanEditWidgets)
        {
            Log.Write($"desktop: not {what}: widgets cannot be edited now");
            return;
        }

        string path = app.OverridesPath;
        var state = app.Widgets;
        var effective = app.WidgetEntries().Bars;
        // Cards a theme ships are the list to start from until the user changes it.
        var themeSurface = WidgetCatalog.Surface(app.LastLoad?.Unresolved, "desktop")?.DeepClone().AsObject();
        saves = saves.ContinueWith(_ =>
        {
            string? error = "the customizations file cannot be read";
            if (OverridesFile.ReadSurfaces(path) is { } surfaces)
            {
                var list = DesktopLayout.Current(themeSurface, surfaces.FirstOrDefault(s => s["id"]?.ToString() == "desktop"));
                var lists = effective.Concat(surfaces.SelectMany(s => new[] { s["start"], s["center"], s["end"] }.OfType<JsonArray>())).ToList();
                var next = change(list, WidgetModules.SharedFocusId(lists, list));
                if (JsonNode.DeepEquals(next, list))
                {
                    Log.Write($"desktop: not {what}: nothing to change");
                    return;
                }

                if (DesktopLayout.Save(path, next, out error))
                {
                    if (dataId is not null && !WidgetModules.InUse(dataId, lists, next))
                        state?.Remove(dataId);
                    Log.Write($"desktop: {what}");
                    if (added is not null && next[^1]?["id"]?.ToString() is { } id)
                        app.Dispatcher.BeginInvoke(() => added(id));
                    return;
                }
            }

            Log.Write($"desktop: not {what}: {error}");
            app.Dispatcher.BeginInvoke(() => Modules.Notify?.Invoke("Veneer", Strings.CatalogSaveFailed(error ?? "")));
        }, TaskScheduler.Default);
    }

    static DipRect WorkArea()
    {
        double scale = Monitors.Primary().Dpi / 96.0;
        var r = Monitors.PrimaryWorkArea();
        return new DipRect(r.Left / scale, r.Top / scale, r.Width / scale, r.Height / scale);
    }
}

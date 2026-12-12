using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Veneer.Core;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// The widget catalog: a Veneer window next to one bar. Widgets are dragged from it into the bar; while it is open,
/// the bar's modules can be dragged to a new place or out of the bar (removed), and their right-click menu has the
/// sizes and Remove. A row of chips does the same with the keyboard. Every change writes the bar's lists to the
/// profile's overrides (off the UI thread); the theme reload then updates the bar in place.
/// </summary>
sealed class WidgetCatalog : VeneerWindow
{
    static WidgetCatalog? current;

    readonly App app;
    readonly BarWindow bar;
    readonly JsonObject? themeSurface;
    readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly WrapPanel chips = new();
    readonly WrapPanel cards = new();
    readonly Dictionary<string, WidgetSize> sizes = [];
    readonly string barId;
    BarLists lists;
    InsertionMark? mark;
    Point? pressAt;
    (FrameworkElement Element, BarEntry Entry)? pressed;
    bool dragCancelled;
    Task saves = Task.CompletedTask;

    WidgetCatalog(App app, BarWindow bar, JsonObject? themeSurface, JsonObject? userSurface)
    {
        this.app = app;
        this.bar = bar;
        this.themeSurface = themeSurface;
        barId = bar.Bar.Id;
        lists = BarLayout.Current(themeSurface, userSurface);
        Title = Strings.CatalogTitle;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        Topmost = true;
        AllowDrop = true; // a bar module dropped here is removed
        Width = Math.Min(860, Math.Max(480, bar.ActualWidth - 32));

        var done = new Button { Content = Strings.CatalogDone, MinWidth = 100, IsDefault = true };
        done.SetResourceReference(StyleProperty, "AccentButtonStyle");
        done.Click += (_, _) => Close();
        var reset = new Button { Content = Strings.CatalogReset };
        reset.Click += (_, _) => ResetBar();
        var buttons = new DockPanel { Margin = new Thickness(0, 16, 0, 0), LastChildFill = false };
        DockPanel.SetDock(done, Dock.Right);
        buttons.Children.Add(done);
        buttons.Children.Add(reset);

        var panel = new StackPanel { Margin = new Thickness(20, 4, 20, 20) };
        panel.Children.Add(new TextBlock { Text = Strings.CatalogNote, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 12) });
        panel.Children.Add(new ScrollViewer { Content = cards, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(new TextBlock { Text = Strings.CatalogInBar, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) });
        panel.Children.Add(chips);
        panel.Children.Add(message);
        panel.Children.Add(buttons);
        Body = panel;

        BuildCards();
        BuildChips();
        Hook(true);
        bar.ModulesChanged += OnBarChanged;
        bar.Closed += OnBarClosed;
        Loaded += (_, _) => Place();
        SizeChanged += (_, _) => Place();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(BarDrop.Format) is DragPayload { From: { } from })
            {
                e.Effects = DragDropEffects.Move; // removed below, after the confirmation for a note
                e.Handled = true;
                Dispatcher.BeginInvoke(() => RemoveFromBar(from));
            }
        };
        Closed += (_, _) =>
        {
            Hook(false);
            bar.ModulesChanged -= OnBarChanged;
            bar.Closed -= OnBarClosed;
            if (current == this)
                current = null;
        };
    }

    /// <summary>The catalog is open: auto-hidden surfaces stay shown.</summary>
    public static bool IsOpen => current is { IsVisible: true };

    public static WidgetCatalog? Current => current;

    public static void Open(App app, BarWindow bar)
    {
        if (current is { } open)
        {
            if (open.bar == bar)
            {
                open.Activate();
                return;
            }

            open.Close();
        }

        string overrides = app.OverridesPath;
        var themeSurface = Surface(app.LastLoad?.Unresolved, bar.Bar.Id);
        _ = Task.Run(() => OverridesFile.ReadSurface(overrides, bar.Bar.Id)).ContinueWith(t =>
            app.Dispatcher.BeginInvoke(() =>
            {
                if (!bar.IsLoaded || current is not null)
                    return;
                // A read that failed in a way ReadSurface does not expect: open as if the user had no changes yet.
                current = new WidgetCatalog(app, bar, themeSurface, t.IsCompletedSuccessfully ? t.Result : null);
                current.Opacity = app.ReducedEffectsOn ? 1 : 0;
                if (bar.Bar.AutoHide)
                    bar.SetRevealed(true); // stays shown until the catalog closes
                current.Show();
                current.Activate();
                if (!app.ReducedEffectsOn)
                    current.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
                Log.Write($"widget catalog: opened for \"{bar.Bar.Id}\"");
            }), TaskScheduler.Default);
    }

    static JsonObject? Surface(JsonObject? root, string id) =>
        root?["surfaces"] is JsonArray surfaces
            ? surfaces.OfType<JsonObject>().FirstOrDefault(s => s["id"] is JsonValue v && v.TryGetValue(out string? text) && text == id)
            : null;

    // ---- edits (mouse, keyboard and the Debug self-test all come here) ----

    public void AddWidget(BarGroup group, int index, string module, WidgetSize? size)
    {
        if (WidgetModules.OnePerBar.Contains(module) && BarLayout.Has(lists, module))
        {
            Say(Strings.CatalogAlreadyThere(Strings.WidgetName(module)));
            return;
        }

        if (!Room(group, WidthOf(module, WidgetModules.Sizable.Contains(module) ? size : null) + bar.Bar.Style.Spacing))
        {
            NoRoom(module);
            return;
        }

        Apply(BarLayout.Insert(lists, group, index, module, WidgetModules.Sizable.Contains(module) ? size : null), $"added {module}");
    }

    public void MoveWidget(BarGroup from, int fromIndex, BarGroup to, int toIndex)
    {
        if (from != to && PlacedWidth(from, fromIndex) is { } width && !Room(to, width + bar.Bar.Style.Spacing, from))
        {
            NoRoom(ModuleAt(from, fromIndex));
            return;
        }

        Apply(BarLayout.Move(lists, from, fromIndex, to, toIndex), $"moved {from}[{fromIndex}] to {to}[{toIndex}]");
    }

    public void ResizeWidget(BarGroup group, int index, WidgetSize size)
    {
        string module = ModuleAt(group, index);
        if (WidgetModules.Sizable.Contains(module) && PlacedWidth(group, index) is { } now && !Room(group, WidthOf(module, size) - now))
        {
            NoRoom(module);
            return;
        }

        Apply(BarLayout.Resize(lists, group, index, size), $"resized {group}[{index}] to {size}");
    }

    public void RemoveWidget(BarGroup group, int index)
    {
        if (index < 0 || index >= lists[group].Count)
            return;
        var entry = lists[group][index] as JsonObject;
        if (NoteText(entry) is { } text && !VeneerDialog.Confirm(this, Strings.ConfirmRemoveNote(FirstLine(text)), Strings.RemoveYes, Strings.RemoveNo))
            return;
        var next = BarLayout.Remove(lists, group, index, out string? removedId);
        if (removedId is not null)
            app.Widgets?.Remove(removedId);
        Apply(next, $"removed {group}[{index}]");
    }

    public void ResetBar()
    {
        var theme = BarLayout.Current(themeSurface, null);
        var kept = Ids(theme);
        var lost = Entries(lists).Where(e => Id(e) is { } id && !kept.Contains(id)).ToList();
        var notes = lost.Select(NoteText).OfType<string>().Select(FirstLine).ToList();
        if (notes.Count > 0 && !VeneerDialog.Confirm(this, Strings.ConfirmResetNotes(string.Join(", ", notes)), Strings.ResetYes, Strings.RemoveNo))
            return;
        foreach (var e in lost)
            app.Widgets?.Remove(Id(e)!);
        lists = theme;
        BuildChips();
        BuildCards();
        string path = app.OverridesPath;
        Save(() => (BarLayout.Reset(path, barId, out string? error), error));
        Log.Write($"widget catalog: \"{barId}\" reset to the theme's bar");
    }

    void Apply(BarLists next, string what)
    {
        lists = next;
        message.Visibility = Visibility.Collapsed;
        BuildChips();
        BuildCards();
        string path = app.OverridesPath;
        var snapshot = next.Copy();
        Save(() => (BarLayout.Save(path, barId, snapshot, out string? error), error));
        Log.Write($"widget catalog: \"{barId}\" {what}");
    }

    // The saves run one after another off the UI thread, in the order the edits were made: a quick run of edits (a
    // held arrow key) always leaves the last layout in the file.
    void Save(Func<(bool Ok, string? Error)> write) =>
        saves = saves.ContinueWith(_ =>
        {
            var (ok, error) = write();
            if (!ok)
                Dispatcher.BeginInvoke(() => Say(Strings.CatalogSaveFailed(error ?? "")));
        }, TaskScheduler.Default);

    // Whether `added` more width in `group` (taken from `from` when moving; spacing included by the caller) keeps the
    // bar's groups apart.
    bool Room(BarGroup group, double added, BarGroup? from = null)
    {
        if (added <= 0 || bar.ModulesView.Child is not Grid zones || zones.ActualWidth <= 0)
            return true;
        var panels = zones.Children.OfType<StackPanel>().ToArray();
        double Width(BarGroup g) => panels[(int)g].ActualWidth - (g == from ? added : 0);
        return WidgetForm.Fits(zones.ActualWidth, Width(BarGroup.Start), Width(BarGroup.Center), Width(BarGroup.End), group, added, bar.Bar.Style.Spacing);
    }

    // The width a module would take: its tile width, or what it measures as built.
    double WidthOf(string module, WidgetSize? size)
    {
        var spec = PreviewSpec(module, size);
        if (WidgetLook.TileWidth(spec, bar.Context) is { } tile)
            return tile;
        var probe = Modules.Create(spec, bar.Context);
        probe?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe?.DesiredSize.Width ?? 0;
    }

    // The width a placed module takes in the bar now (null when it is not drawn, e.g. no battery).
    double? PlacedWidth(BarGroup group, int index) =>
        bar.ModulesView.Child is Grid zones && zones.Children.OfType<StackPanel>().ElementAtOrDefault((int)group) is { } panel
            ? panel.Children.OfType<FrameworkElement>().FirstOrDefault(c => BarDrop.GetEntry(c)?.Index == index)?.ActualWidth
            : null;

    string ModuleAt(BarGroup group, int index) => (lists[group].ElementAtOrDefault(index) as JsonObject)?["module"]?.ToString() ?? "?";

    void NoRoom(string module)
    {
        Say(Strings.CatalogFull);
        Log.Write($"widget catalog: no room for {module} in \"{barId}\"");
    }

    // ---- the catalog's cards and chips ----

    void BuildCards()
    {
        cards.Children.Clear();
        bool compact = bar.Bar.Thickness - 2 * bar.Bar.Style.HighlightInset < 40;
        var modules = WidgetModules.Catalog
            .Where(m => m != "battery" || Power.Battery().Present)
            .Where(m => m != "photo" || !compact);
        foreach (string module in modules)
            cards.Children.Add(Card(module));
    }

    FrameworkElement Card(string module)
    {
        var size = sizes.TryGetValue(module, out var s) ? s : WidgetSize.Medium;
        bool sizable = WidgetModules.Sizable.Contains(module);
        bool placed = WidgetModules.OnePerBar.Contains(module) && BarLayout.Has(lists, module);
        var spec = PreviewSpec(module, sizable ? size : null);

        var preview = new Border { Height = 48, Margin = new Thickness(0, 0, 0, 6), IsHitTestVisible = false, ClipToBounds = true };
        if (Modules.Create(spec, bar.Context) is { } element)
        {
            ThemeVisuals.ApplyText(element, bar.Context.Theme, bar.Bar.Style.Text, bar.Bar.Style.Foreground);
            if (WidgetLook.TileWidth(spec, bar.Context) is { } width)
                element.Width = width;
            var sample = new Border
            {
                Child = element,
                Background = ThemeVisuals.Brush(spec.Style.Background ?? bar.Bar.Style.Background),
                CornerRadius = new CornerRadius(spec.Style.CornerRadius),
                Height = bar.Bar.Thickness - 2 * bar.Bar.Style.HighlightInset,
            };
            preview.Child = new Viewbox { Child = sample, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left };
        }

        var name = new TextBlock { Text = Strings.WidgetName(module), FontWeight = FontWeights.SemiBold };
        var stack = new StackPanel { Children = { preview, name } };
        if (placed)
            stack.Children.Add(new TextBlock { Text = Strings.CatalogPlaced, Opacity = 0.7 });
        if (sizable && !placed)
            stack.Children.Add(SizePicker(module, size));

        var card = new Border
        {
            Child = stack,
            Padding = new Thickness(10),
            Margin = new Thickness(0, 0, 8, 8),
            Width = 188, // four to a row in the widest catalog
            CornerRadius = new CornerRadius(8),
            Focusable = !placed,
            Opacity = placed ? 0.55 : 1,
            ToolTip = placed ? null : Strings.CatalogDragHint,
            Cursor = placed ? null : Cursors.SizeAll,
        };
        card.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        AutomationName(card, Strings.WidgetName(module));
        if (placed)
            return card;

        card.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && FindParent<ComboBox>(o) is not null)
                return; // the size list
            pressAt = e.GetPosition(card);
        };
        card.PreviewMouseMove += (_, e) =>
        {
            if (pressAt is not { } start || e.LeftButton != MouseButtonState.Pressed)
                return;
            var p = e.GetPosition(card);
            if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            pressAt = null;
            DragDrop.DoDragDrop(card, new DataObject(BarDrop.Format, new DragPayload(barId, module, sizable ? size : null, null)), DragDropEffects.Copy);
            mark?.Hide();
        };
        card.PreviewMouseLeftButtonUp += (_, _) => pressAt = null;
        card.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                AddWidget(BarGroup.End, lists.End.Count, module, sizable ? size : null);
            }
        };
        return card;
    }

    UIElement SizePicker(string module, WidgetSize current)
    {
        var sizes = Enum.GetValues<WidgetSize>();
        var box = new ComboBox { Margin = new Thickness(0, 6, 0, 0), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var size in sizes)
            box.Items.Add(Strings.SizeName(size));
        box.SelectedIndex = Array.IndexOf(sizes, current);
        AutomationName(box, Strings.WidgetName(module));
        box.SelectionChanged += (_, _) =>
        {
            this.sizes[module] = sizes[box.SelectedIndex];
            Dispatcher.BeginInvoke(BuildCards); // the preview follows the size
        };
        return box;
    }

    void BuildChips()
    {
        chips.Children.Clear();
        foreach (var group in Enum.GetValues<BarGroup>())
        {
            chips.Children.Add(new TextBlock { Text = Strings.GroupName(group), Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) });
            var list = lists[group];
            for (int i = 0; i < list.Count; i++)
            {
                string module = (list[i] as JsonObject)?["module"]?.ToString() ?? "?";
                var chip = new Button { Content = Strings.WidgetName(module), Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
                var (g, index) = (group, i);
                chip.ToolTip = Strings.CatalogChipHint;
                chip.PreviewKeyDown += (_, e) => ChipKey(e, g, index);
                chip.ContextMenu = EntryMenu(g, index, module);
                chips.Children.Add(chip);
            }

            if (group != BarGroup.End)
                chips.Children.Add(new Border { Width = 12 });
        }
    }

    void ChipKey(KeyEventArgs e, BarGroup group, int index)
    {
        var groups = Enum.GetValues<BarGroup>();
        switch (e.Key)
        {
            case Key.Left when index > 0:
                MoveWidget(group, index, group, index - 1);
                break;
            case Key.Left when group != BarGroup.Start:
                MoveWidget(group, index, groups[(int)group - 1], lists[groups[(int)group - 1]].Count);
                break;
            case Key.Right when index < lists[group].Count - 1:
                MoveWidget(group, index, group, index + 1);
                break;
            case Key.Right when group != BarGroup.End:
                MoveWidget(group, index, groups[(int)group + 1], 0);
                break;
            case Key.Delete or Key.Back:
                RemoveWidget(group, index);
                break;
            default:
                return;
        }

        e.Handled = true;
        FocusChip(e.Key == Key.Delete || e.Key == Key.Back ? null : (group, index, e.Key == Key.Left ? -1 : 1));
    }

    // Keeps the keyboard on the chip that moved (it is rebuilt).
    void FocusChip((BarGroup Group, int Index, int Step)? moved) => Dispatcher.BeginInvoke(() =>
    {
        var buttons = chips.Children.OfType<Button>().ToList();
        if (buttons.Count == 0)
            return;
        int flat = 0;
        if (moved is { } m)
        {
            foreach (var g in Enum.GetValues<BarGroup>().TakeWhile(g => g < m.Group))
                flat += lists[g].Count;
            flat = Math.Clamp(flat + m.Index + m.Step, 0, buttons.Count - 1);
        }

        buttons[flat].Focus();
    });

    ContextMenu EntryMenu(BarGroup group, int index, string module)
    {
        var menu = new ContextMenu();
        if (WidgetModules.Sizable.Contains(module))
        {
            foreach (var size in Enum.GetValues<WidgetSize>())
                menu.Items.Add(Modules.Item(Strings.SizeName(size), () => ResizeWidget(group, index, size)));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(Modules.Item(Strings.Remove, () => RemoveWidget(group, index)));
        return menu;
    }

    // ---- the bar while the catalog is open ----

    void Hook(bool on)
    {
        var root = bar.ModulesView;
        if (on)
        {
            root.AllowDrop = true;
            root.DragOver += OnDragOver;
            root.DragLeave += OnDragLeave;
            root.Drop += OnDrop;
            root.PreviewMouseLeftButtonDown += OnBarPress;
            root.PreviewMouseMove += OnBarMove;
            root.PreviewMouseLeftButtonUp += OnBarRelease;
            root.PreviewMouseRightButtonUp += OnBarRightClick;
            if (AdornerLayer.GetAdornerLayer(root) is { } layer)
            {
                var brush = new SolidColorBrush(Colors.White);
                if (TryFindResource("AccentFillColorDefaultBrush") is SolidColorBrush accent)
                    brush = accent;
                mark = new InsertionMark(root, brush);
                layer.Add(mark);
            }
        }
        else
        {
            root.AllowDrop = false;
            root.DragOver -= OnDragOver;
            root.DragLeave -= OnDragLeave;
            root.Drop -= OnDrop;
            root.PreviewMouseLeftButtonDown -= OnBarPress;
            root.PreviewMouseMove -= OnBarMove;
            root.PreviewMouseLeftButtonUp -= OnBarRelease;
            root.PreviewMouseRightButtonUp -= OnBarRightClick;
            if (mark is not null)
                AdornerLayer.GetAdornerLayer(root)?.Remove(mark);
            mark = null;
        }
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(BarDrop.Format) is not DragPayload payload || payload.BarId != barId || bar.ModulesView.Child is not Grid zones)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var target = BarDrop.Target(zones, e.GetPosition(zones).X);
        mark?.Show(zones.TranslatePoint(new Point(target.MarkX, 0), bar.ModulesView).X);
        e.Effects = payload.From is null ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    void OnDragLeave(object sender, DragEventArgs e) => mark?.Hide();

    void OnDrop(object sender, DragEventArgs e)
    {
        mark?.Hide();
        if (e.Data.GetData(BarDrop.Format) is not DragPayload payload || payload.BarId != barId || bar.ModulesView.Child is not Grid zones)
            return;
        var (group, anchor, after, _) = BarDrop.Target(zones, e.GetPosition(zones).X);
        e.Effects = payload.From is null ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
        int index;
        if (anchor is null)
            index = 0;
        else if (Resolve(anchor) is { } at)
            index = after ? at + 1 : at;
        else
            return;
        if (payload.From is { } entry)
        {
            if (Resolve(entry) is not { } from)
                return;
            if (entry.Group == group && from < index)
                index--; // the list closes up when the module leaves its place
            if (entry.Group != group || from != index)
                MoveWidget(entry.Group, from, group, index);
        }
        else
        {
            AddWidget(group, index, payload.Module, payload.Size);
        }
    }

    void OnBarPress(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // while editing, a click on a module does not run it
        pressed = BarDrop.EntryAt(e.OriginalSource as DependencyObject);
        pressAt = pressed is null ? null : e.GetPosition(bar.ModulesView);
    }

    void OnBarMove(object sender, MouseEventArgs e)
    {
        if (pressed is not { } item || pressAt is not { } start || e.LeftButton != MouseButtonState.Pressed)
            return;
        var p = e.GetPosition(bar.ModulesView);
        if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        pressed = null;
        pressAt = null;
        dragCancelled = false;
        QueryContinueDragEventHandler escape = (_, q) =>
        {
            if (q.EscapePressed)
                dragCancelled = true;
        };
        item.Element.QueryContinueDrag += escape;
        var result = DragDrop.DoDragDrop(item.Element, new DataObject(BarDrop.Format, new DragPayload(barId, item.Entry.Module, null, item.Entry)), DragDropEffects.Move);
        item.Element.QueryContinueDrag -= escape;
        mark?.Hide();
        if (result == DragDropEffects.None && !dragCancelled)
            Dispatcher.BeginInvoke(() => RemoveFromBar(item.Entry)); // dropped outside every bar
    }

    void OnBarRelease(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        pressed = null;
        pressAt = null;
    }

    void OnBarRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (BarDrop.EntryAt(e.OriginalSource as DependencyObject) is { } item && Resolve(item.Entry) is { } index)
            Modules.Open(EntryMenu(item.Entry.Group, index, item.Entry.Module), item.Element, bar.Bar.Edge);
    }

    void OnBarChanged() => mark?.Hide();

    // A module of the bar → its index in the list being edited (see BarLayout.Locate); null, with a message, when the
    // list no longer has exactly one such entry.
    int? Resolve(BarEntry entry)
    {
        if (BarLayout.Locate(lists, entry.Group, entry.Index, entry.Module, entry.WidgetId) is { } index)
            return index;
        Say(Strings.CatalogStale);
        Log.Write($"widget catalog: {entry.Module} at {entry.Group}[{entry.Index}] not found in the list");
        return null;
    }

    void RemoveFromBar(BarEntry entry)
    {
        if (Resolve(entry) is { } index)
            RemoveWidget(entry.Group, index);
    }

    void OnBarClosed(object? sender, EventArgs e) => Close(); // theme or profile switch: this bar is gone

    // ---- helpers ----

    void Place()
    {
        var b = bar.Bounds;
        if (b.Width <= 0)
            return;
        double scale = bar.Dpi / 96.0;
        Left = b.Left / scale + (b.Width / scale - ActualWidth) / 2;
        Top = bar.Bar.Edge == Edge.Top ? b.Bottom / scale + 8 : b.Top / scale - ActualHeight - 8;
    }

    void Say(string text)
    {
        message.Text = text;
        message.Visibility = Visibility.Visible;
    }

    ModuleSpec PreviewSpec(string module, WidgetSize? size) =>
        WidgetLook.Styled(new ModuleSpec(module, "catalog", null, new Dictionary<string, string>(), new ModuleStyle(null, new TextStyle(null, null, null), null), [], size), bar.Bar);

    string? NoteText(JsonObject? entry) =>
        entry?["module"]?.ToString() == "note" && Id(entry) is { } id && WidgetValues.Text(app.Widgets?.Get(id)?["text"]) is { Length: > 0 } text ? text : null;

    static string? Id(JsonObject? entry) => entry?["id"] is JsonValue v && v.TryGetValue(out string? id) ? id : null;

    static IEnumerable<JsonObject> Entries(BarLists l) => l.Start.Concat(l.Center).Concat(l.End).OfType<JsonObject>();

    static HashSet<string> Ids(BarLists l) => Entries(l).Select(Id).OfType<string>().ToHashSet();

    static string FirstLine(string text) => text.Split('\n')[0].Trim() is { Length: > 0 } line ? (line.Length > 40 ? line[..40] + "…" : line) : Strings.NoteEmpty;

    static void AutomationName(DependencyObject element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    static T? FindParent<T>(DependencyObject? node) where T : DependencyObject
    {
        for (; node is not null; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is T found)
                return found;
        }

        return null;
    }
}

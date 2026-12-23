using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>
/// A Veneer note: the first line bold, the next ones below (tile), or the first line only (compact). A click opens a
/// small editor; text is saved as it is typed (the store debounces and writes atomically). Plain text, at most
/// <see cref="WidgetState.MaxNoteChars"/> characters.
/// </summary>
sealed class NoteWidget : WidgetHost
{
    readonly TextBlock title = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock body = new() { TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.75 };
    string text;
    Window? editor;

    public NoteWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        text = WidgetValues.Text(LoadState()?["text"]) ?? "";
        Build();
        Show();
        Unloaded += (_, _) => editor?.Close();
    }

    /// <summary>The note's text, for the catalog's "remove a note with text" confirmation.</summary>
    public string Text => text;

    protected override FrameworkElement BuildTile()
    {
        body.FontSize = FontSize * 0.9;
        body.MaxHeight = Math.Max(FontSize * 1.4, TileHeight - FontSize * 1.6);
        body.TextWrapping = TextWrapping.Wrap;
        return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, body } };
    }

    protected override FrameworkElement BuildCompact()
    {
        title.MaxWidth = 220;
        return title;
    }

    protected override void OnClick()
    {
        if (editor is not null)
        {
            editor.Close();
            return;
        }

        if (!CheckStateReady())
            return;
        editor = Editor();
        editor.Closed += (_, _) => editor = null;
        editor.Show();
        editor.Activate();
    }

    /// <summary>Saves the note as typed (also the Debug self-test step <c>widget-note</c>).</summary>
    internal void Write(string value)
    {
        string capped = WidgetState.CapNote(value);
        if (!SaveState(new JsonObject { ["text"] = capped }))
            return; // never show text that is not kept
        text = capped;
        Show();
    }

    void Show()
    {
        if (!StateReady)
        {
            title.Text = "…"; // not "empty": the note is still in the file
            ToolTip = Strings.WidgetDataBusy;
            return;
        }

        string[] lines = text.Split('\n', 2);
        title.Text = lines[0].TrimEnd('\r') is { Length: > 0 } first ? first : Strings.NoteEmpty;
        body.Text = lines.Length > 1 ? lines[1].Trim() : "";
        ToolTip = text.Length > 0 ? WidgetState.CapNote(text) : Strings.NoteEmpty;
    }

    Window Editor()
    {
        var style = Ctx.Theme.Menu;
        var box = new TextBox
        {
            Text = text,
            AcceptsReturn = true,
            AcceptsTab = false,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxLength = WidgetState.MaxNoteChars,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            FontSize = style?.Text.FontSize ?? 13,
        };
        if (style?.Foreground is { } fg)
            box.Foreground = ThemeVisuals.Brush(fg);
        box.TextChanged += (_, _) => Write(box.Text);
        var frame = new Border
        {
            Child = box,
            Padding = new Thickness(Math.Max(8, style?.Padding ?? 8)),
            CornerRadius = new CornerRadius(style?.CornerRadius ?? 8),
            Background = ThemeVisuals.Brush(Opaque(style?.Background)) ?? SystemColors.WindowBrush,
            BorderBrush = ThemeVisuals.Brush(style?.Border),
            BorderThickness = new Thickness(style?.Border is null ? 0 : 1),
        };
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            Topmost = true,
            ResizeMode = ResizeMode.NoResize,
            Width = 300,
            Height = 220,
            Content = frame,
            Title = Strings.NoteEditorTitle,
        };
        window.Deactivated += (_, _) => window.Close();
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                window.Close();
        };
        window.Loaded += (_, _) =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        };
        Place(window);
        return window;
    }

    // The editor sits next to the widget, on the side away from the bar's edge.
    void Place(Window window)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
            return;
        var toDip = source.CompositionTarget.TransformFromDevice;
        var topLeft = toDip.Transform(PointToScreen(new Point(0, 0)));
        var bottomRight = toDip.Transform(PointToScreen(new Point(ActualWidth, ActualHeight)));
        window.Left = topLeft.X;
        window.Top = Ctx.Edge == Edge.Top ? bottomRight.Y + 6 : topLeft.Y - window.Height - 6;
    }

    // An editor over a busy desktop needs a solid background to stay readable.
    static ThemeColor? Opaque(ThemeColor? color) => color is { } c ? c with { A = Math.Max(c.A, (byte)0xF2) } : null;
}

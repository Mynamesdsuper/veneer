using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>How a bar entry with a <c>size</c> looks: the tile or the one-line form, its width, its style.</summary>
static class WidgetLook
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Unsized entries keep today's look: always the compact (one-line) form.</summary>
    public static WidgetLayout LayoutOf(ModuleSpec spec, ModuleContext ctx) =>
        spec.Size is null || ctx.Bar is not { } bar || !ctx.Horizontal
            ? WidgetLayout.Compact
            : WidgetForm.Choose(bar.Thickness, bar.Style.HighlightInset, LineHeight(FontSize(spec, ctx)));

    /// <summary>The tile's width, or null when the entry keeps its natural width.</summary>
    public static double? TileWidth(ModuleSpec spec, ModuleContext ctx) =>
        spec.Size is { } size && ctx.Bar is { } bar && LayoutOf(spec, ctx) == WidgetLayout.Tile ? bar.Widgets.Sizes.Of(size) : null;

    /// <summary>A sized entry without a style of its own takes the bar's <c>widgets.style</c>.</summary>
    public static ModuleSpec Styled(ModuleSpec spec, BarSurface bar) =>
        spec.Size is not null && spec.Options["style"] is null && bar.Widgets.Style is { } style ? spec with { Style = style } : spec;

    public static double FontSize(ModuleSpec spec, ModuleContext ctx) =>
        spec.Style.Text.FontSize ?? ctx.Bar?.Style.Text.FontSize ?? 12;

    /// <summary>
    /// A tile's large figure (time, percent): the bar's <c>widgets.figureSize</c>, else bigger than the text and never
    /// taller than half the tile.
    /// </summary>
    public static double Figure(ModuleSpec spec, ModuleContext ctx)
    {
        double size = FontSize(spec, ctx);
        return ctx.Bar is not { } bar
            ? size
            : bar.Widgets.FigureSize ?? Math.Max(size, Math.Min(size * 1.8, (bar.Thickness - 2 * bar.Style.HighlightInset) * 0.5));
    }

    // Segoe UI's line spacing is about 1.33 em.
    static double LineHeight(double fontSize) => fontSize * 1.33;

    public static TextBlock Glyph(string glyph, double size) => new()
    {
        Text = glyph,
        FontFamily = IconFont,
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
    };
}

/// <summary>
/// A widget in a bar: builds its tile or compact form once. Not tied to <c>BarWindow</c>, so desktop widgets can host
/// the same views later. Derived classes call <see cref="Build"/> at the end of their constructor.
/// </summary>
abstract class WidgetHost : ClickableModule
{
    protected WidgetHost(ModuleSpec spec, ModuleContext ctx)
    {
        Spec = spec;
        Ctx = ctx;
        Layout = WidgetLook.LayoutOf(spec, ctx);
        MouseRightButtonUp += (_, e) =>
        {
            var menu = new ContextMenu();
            FillMenu(menu);
            Modules.AddEditWidgets(menu, ctx);
            if (menu.Items.Count == 0)
                return;
            e.Handled = true;
            Modules.Open(menu, this, ctx.Edge);
        };
    }

    protected ModuleSpec Spec { get; }

    protected ModuleContext Ctx { get; }

    protected WidgetLayout Layout { get; }

    protected bool IsTile => Layout == WidgetLayout.Tile;

    protected double FontSize => WidgetLook.FontSize(Spec, Ctx);

    /// <summary>The tile's inner height.</summary>
    protected double TileHeight => Ctx.Bar is { } bar ? bar.Thickness - 2 * bar.Style.HighlightInset : 0;

    /// <summary>The large figure (time, percent), see <see cref="WidgetLook.Figure"/>.</summary>
    protected double Big => WidgetLook.Figure(Spec, Ctx);

    // The space around a tile's content is the entry's style padding (inside the highlight), set by the bar.
    protected void Build()
    {
        Child = IsTile ? BuildTile() : BuildCompact();
        if (Child is FrameworkElement content)
            content.VerticalAlignment = VerticalAlignment.Center;
    }

    protected abstract FrameworkElement BuildTile();

    protected abstract FrameworkElement BuildCompact();

    /// <summary>Items of the widget's right-click menu.</summary>
    protected virtual void FillMenu(ContextMenu menu)
    {
    }

    /// <summary>The bar's "on" color (<c>widgets.active</c>), else the Windows accent.</summary>
    protected void UseActive(FrameworkElement element, DependencyProperty property)
    {
        if (Ctx.Bar?.Widgets.Active is { } active)
            element.SetValue(property, ThemeVisuals.Brush(active));
        else
            element.SetResourceReference(property, "AccentFillColorDefaultBrush");
    }

    /// <summary>A tile's small caption line (weekday, "Focus 1/4"): bold, in <c>widgets.label</c>, else the "on" color.</summary>
    protected void UseLabel(TextBlock text)
    {
        text.FontSize = FontSize * 0.85;
        text.FontWeight = FontWeights.Bold;
        if (Ctx.Bar?.Widgets.Label is { } label)
            text.Foreground = ThemeVisuals.Brush(label);
        else
            UseActive(text, TextBlock.ForegroundProperty);
    }

    protected JsonObject? LoadState() => Spec.WidgetId is { } id ? Ctx.State?.Get(id) : null;

    protected void SaveState(JsonObject value)
    {
        if (Spec.WidgetId is { } id)
            Ctx.State?.Set(id, value);
    }
}

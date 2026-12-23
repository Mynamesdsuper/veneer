using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Veneer.Core;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>How a bar entry with a <c>size</c> looks: the tile or the one-line form, its width, its style.</summary>
static class WidgetLook
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>Unsized entries keep today's look: always the compact (one-line) form.</summary>
    public static WidgetLayout LayoutOf(ModuleSpec spec, ModuleContext ctx) =>
        ctx.Card is not null
            ? WidgetLayout.Card
            : spec.Size is null || ctx.Bar is not { } bar || !ctx.Horizontal
            ? WidgetLayout.Compact
            : WidgetForm.Choose(bar.Thickness, bar.Style.HighlightInset, LineHeight(FontSize(spec, ctx)));

    /// <summary>The tile's width, or null when the entry keeps its natural width.</summary>
    public static double? TileWidth(ModuleSpec spec, ModuleContext ctx) =>
        spec.Size is { } size && ctx.Bar is { } bar && LayoutOf(spec, ctx) == WidgetLayout.Tile ? bar.Widgets.Sizes.Of(size) : null;

    /// <summary>A sized entry without a style of its own takes the bar's <c>widgets.style</c>.</summary>
    public static ModuleSpec Styled(ModuleSpec spec, BarSurface bar) =>
        spec.Size is not null && spec.Options["style"] is null && bar.Widgets.Style is { } style ? spec with { Style = style } : spec;

    public static double FontSize(ModuleSpec spec, ModuleContext ctx) =>
        spec.Style.Text.FontSize ?? ctx.Bar?.Style.Text.FontSize
            ?? ctx.Desktop?.Widgets.Style?.Text.FontSize ?? ctx.Desktop?.Style.Text.FontSize ?? (ctx.Card is null ? 12 : 13);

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
            ctx.CardMenu?.Invoke(menu); // a desktop card's sizes and Remove come first
            int first = menu.Items.Count;
            FillMenu(menu);
            if (first > 0 && menu.Items.Count > first)
                menu.Items.Insert(first, new Separator());
            Modules.AddEditWidgets(menu, ctx);
            if (ctx.Card is not null)
                Log.Write($"desktop: {spec.Module} card menu, {menu.Items.Count} item(s)");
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
    protected double Big => Ctx.Card is null ? WidgetLook.Figure(Spec, Ctx) : Widgets?.FigureSize ?? FontSize * 3;

    /// <summary>The <c>widgets</c> styles of where this view is: its bar's or the desktop's.</summary>
    BarWidgets? Widgets => Ctx.Card is null ? Ctx.Bar?.Widgets : Ctx.Desktop?.Widgets;

    // The space around a tile's content is the entry's style padding (inside the highlight), set by the bar.
    protected void Build()
    {
        if (Ctx is { Card: { } size, Desktop: { } desktop })
        {
            // The card's window draws the glass; the content brings its own text style and inner space.
            Padding = new Thickness(desktop.Style.Padding > 0 ? desktop.Style.Padding : 14);
            ThemeVisuals.ApplyText(this, Ctx.Theme, desktop.Style.Text,
                desktop.Style.Foreground ?? Ctx.Theme.Surfaces.OfType<BarSurface>().FirstOrDefault()?.Style.Foreground);
            var own = Spec.Options["style"] is null ? desktop.Widgets.Style : Spec.Style;
            if (own is not null)
                ThemeVisuals.ApplyText(this, Ctx.Theme, own.Text, own.Foreground);
            TextElement.SetFontSize(this, FontSize);
            Child = BuildCard(size);
            return;
        }

        Child = IsTile ? BuildTile() : BuildCompact();
        if (Child is FrameworkElement content)
            content.VerticalAlignment = VerticalAlignment.Center;
    }

    protected abstract FrameworkElement BuildTile();

    protected abstract FrameworkElement BuildCompact();

    /// <summary>The desktop card's content for a size.</summary>
    protected virtual FrameworkElement BuildCard(WidgetSize size) => BuildCompact();

    /// <summary>A round (or pill) button of a card, in the card's text color, with a name for screen readers.</summary>
    protected Button CardButton(FrameworkElement content, Action action, string name, double height)
    {
        var button = new Button
        {
            Template = CardButtonTemplate,
            Content = content,
            Height = height,
            Tag = new CornerRadius(height / 2),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
        };
        UseForeground(button, Control.ForegroundProperty);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => action();
        return button;
    }

    static readonly ControlTemplate CardButtonTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <Border x:Name="Back" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                  BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="{TemplateBinding Tag}" Padding="{TemplateBinding Padding}">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Back" Property="Opacity" Value="0.8"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Back" Property="Opacity" Value="0.6"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    /// <summary>The widget's text color, followed if it changes.</summary>
    protected void UseForeground(FrameworkElement element, DependencyProperty property) =>
        element.SetBinding(property, new Binding { Source = this, Path = new PropertyPath(TextElement.ForegroundProperty) });

    /// <summary>Items of the widget's right-click menu.</summary>
    protected virtual void FillMenu(ContextMenu menu)
    {
    }

    /// <summary>The bar's "on" color (<c>widgets.active</c>), else the Windows accent.</summary>
    protected void UseActive(FrameworkElement element, DependencyProperty property)
    {
        if (Widgets?.Active is { } active)
            element.SetValue(property, ThemeVisuals.Brush(active));
        else
            element.SetResourceReference(property, "AccentFillColorDefaultBrush");
    }

    /// <summary>A glyph on the "on" color: white on the theme's, on the Windows accent the color Windows pairs with it (a light accent needs a dark one).</summary>
    protected void UseOnActive(TextBlock glyph)
    {
        if (Widgets?.Active is not null)
            glyph.Foreground = Brushes.White;
        else
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentFillColorPrimaryBrush");
    }

    /// <summary>A tile's small caption line (weekday, "Focus 1/4"): bold, in <c>widgets.label</c>, else the "on" color.</summary>
    protected void UseLabel(TextBlock text)
    {
        text.FontSize = FontSize * 0.85;
        text.FontWeight = FontWeights.Bold;
        if (Widgets?.Label is { } label)
            text.Foreground = ThemeVisuals.Brush(label);
        else
            UseActive(text, TextBlock.ForegroundProperty);
    }

    protected JsonObject? LoadState() => Spec.WidgetId is { } id ? Ctx.State?.Get(id) : null;

    /// <summary>False when nothing was kept: ask <see cref="StateReady"/> before letting the user enter anything.</summary>
    protected bool SaveState(JsonObject value) => Spec.WidgetId is { } id && Ctx.State?.Set(id, value) == true;

    /// <summary><c>widgets.json</c> has been read: before that nothing can be saved (another program may hold the file).</summary>
    protected bool StateReady => Ctx.State is not { IsLoaded: false };

    /// <summary>Whether the widget's data can be changed now; if not, tells the user why.</summary>
    protected bool CheckStateReady()
    {
        if (!StateReady)
            Modules.Notify?.Invoke("Veneer", Strings.WidgetDataBusy);
        return StateReady;
    }
}

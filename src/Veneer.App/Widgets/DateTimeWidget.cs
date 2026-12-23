using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using Veneer.Core.Modules;
using Veneer.Core.Themes;
using Veneer.Interop;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>
/// Weekday, date and time. Tile: the weekday (caption line) over the date, a thin divider, the time on the right, both
/// as large figures. A small tile shows the short weekday over the day number.
/// </summary>
sealed class DateTimeWidget : WidgetHost
{
    readonly string dateFormat;
    readonly string timeFormat;
    readonly DispatcherTimer timer = new();
    readonly TextBlock weekday = new();
    readonly TextBlock date = new() { FontWeight = FontWeights.Bold };
    readonly TextBlock time = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold };
    readonly TextBlock line = new() { VerticalAlignment = VerticalAlignment.Center };

    public DateTimeWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        dateFormat = WidgetValues.Text(spec.Options["dateFormat"]) ?? (ctx.Card == WidgetSize.Medium ? "d MMMM" : "d MMM");
        timeFormat = WidgetValues.Text(spec.Options["timeFormat"]) ?? "HH:mm";
        timer.Tick += (_, _) => Update();
        Loaded += (_, _) =>
        {
            SystemEvents.TimeChanged += OnSystemChange;
            SystemEvents.UserPreferenceChanged += OnSystemChange;
            Update();
        };
        Unloaded += (_, _) =>
        {
            SystemEvents.TimeChanged -= OnSystemChange;
            SystemEvents.UserPreferenceChanged -= OnSystemChange;
            timer.Stop();
        };
        Build();
    }

    bool Small => IsTile && Spec.Size == WidgetSize.Small;

    protected override FrameworkElement BuildTile()
    {
        UseLabel(weekday);
        date.FontSize = time.FontSize = Big;
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { weekday, date } };
        if (Small)
        {
            left.HorizontalAlignment = weekday.HorizontalAlignment = date.HorizontalAlignment = HorizontalAlignment.Center;
            return left;
        }

        // The divider: the tile's border color, else the text color faded.
        var divider = new Border { Width = 1, Margin = new Thickness(10, 0, 10, 0), Height = FontSize * 2.2, VerticalAlignment = VerticalAlignment.Center };
        if ((Spec.Style.Border ?? Ctx.Bar?.Style.Foreground) is { } line)
            divider.Background = ThemeVisuals.Brush(Spec.Style.Border is null ? line with { A = (byte)(line.A / 4) } : line);
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } } };
        grid.Children.Add(left);
        Grid.SetColumn(divider, 1);
        grid.Children.Add(divider);
        Grid.SetColumn(time, 2);
        grid.Children.Add(time);
        return grid;
    }

    protected override FrameworkElement BuildCard(WidgetSize size)
    {
        UseLabel(weekday);
        time.FontSize = Big;
        date.FontSize = FontSize * 1.5;
        var figure = new Viewbox { Child = time, StretchDirection = StretchDirection.DownOnly };
        if (size == WidgetSize.Small)
        {
            weekday.HorizontalAlignment = date.HorizontalAlignment = HorizontalAlignment.Center;
            return new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { weekday, date, figure } };
        }

        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Children = { weekday, date } };
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(side, Dock.Right);
        row.Children.Add(side);
        row.Children.Add(figure);
        return row;
    }

    protected override FrameworkElement BuildCompact() => line;

    protected override void OnClick() => SystemActions.Open("ms-actioncenter:");

    void OnSystemChange(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Update);

    void Update()
    {
        if (!IsLoaded)
            return;
        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        weekday.Text = now.ToString(Small ? "ddd" : "dddd", culture).TrimEnd('.').ToUpper(culture);
        date.Text = Small ? now.Day.ToString(culture) : now.ToString(dateFormat, culture);
        time.Text = now.ToString(timeFormat, culture);
        line.Text = $"{now.ToString("ddd", culture)} {now.ToString(dateFormat, culture)} {time.Text}";
        timer.Interval = ModuleStates.UntilNextTick(now, ModuleStates.ShowsSeconds(timeFormat));
        timer.Start();
    }
}

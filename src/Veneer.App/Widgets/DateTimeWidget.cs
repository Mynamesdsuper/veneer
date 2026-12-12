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

/// <summary>Weekday, date and time. Tile: weekday in the "on" color over the date, the time large on the right.</summary>
sealed class DateTimeWidget : WidgetHost
{
    readonly string dateFormat;
    readonly string timeFormat;
    readonly DispatcherTimer timer = new();
    readonly TextBlock weekday = new() { FontWeight = FontWeights.SemiBold };
    readonly TextBlock date = new() { FontWeight = FontWeights.SemiBold };
    readonly TextBlock time = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };
    readonly TextBlock line = new() { VerticalAlignment = VerticalAlignment.Center };

    public DateTimeWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        dateFormat = WidgetValues.Text(spec.Options["dateFormat"]) ?? "d MMM";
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

    protected override FrameworkElement BuildTile()
    {
        weekday.FontSize = FontSize * 0.85;
        UseActive(weekday, TextBlock.ForegroundProperty);
        time.FontSize = Big;
        time.Margin = new Thickness(12, 0, 0, 0);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { weekday, date } };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } } };
        grid.Children.Add(left);
        Grid.SetColumn(time, 1);
        grid.Children.Add(time);
        return grid;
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
        weekday.Text = now.ToString("dddd", culture).ToUpper(culture);
        date.Text = now.ToString(dateFormat, culture);
        time.Text = now.ToString(timeFormat, culture);
        line.Text = $"{now.ToString("ddd", culture)} {date.Text} {time.Text}";
        timer.Interval = ModuleStates.UntilNextTick(now, ModuleStates.ShowsSeconds(timeFormat));
        timer.Start();
    }
}

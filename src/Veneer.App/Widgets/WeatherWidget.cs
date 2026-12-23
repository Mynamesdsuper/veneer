using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Veneer.Core.Themes;
using Veneer.Core.Weather;

namespace Veneer.App;

/// <summary>Sky icons from the Windows icon font. It has few weather glyphs, so some kinds share one (the card names the condition).</summary>
static class WeatherGlyphs
{
    public static string Of(WeatherKind kind, bool isDay) => kind switch
    {
        WeatherKind.Clear => isDay ? "\uE706" : "\uE708", // Brightness, QuietHours
        WeatherKind.PartlyCloudy or WeatherKind.Cloudy or WeatherKind.Fog => "\uE753", // Cloud
        WeatherKind.Drizzle or WeatherKind.Rain or WeatherKind.Showers => "\uEB42", // Drop
        WeatherKind.Snow => "\uEDAD", // AsteriskBadge12
        WeatherKind.Thunder => "\uE945", // LightningBolt
        _ => "\uE9CE", // Unknown
    };
}

/// <summary>
/// The weather card (desktop only). Small: city, temperature, sky, condition and today's max/min; medium adds six hours;
/// large adds four days and when it was updated. An old forecast says when it is from, and what is over is not shown.
/// </summary>
sealed class WeatherWidget : WidgetHost
{
    readonly ContentControl body = new() { Focusable = false };
    readonly DispatcherTimer hour = new(); // past hours drop on the hour, not only when a forecast arrives
    bool watching; // Loaded may come twice: one Watch per Unwatch

    public WeatherWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        hour.Tick += (_, _) => Render();
        Loaded += (_, _) =>
        {
            if (Modules.Weather is not { } weather || Spec.WidgetId is not { } id)
                return;
            if (!watching)
            {
                watching = true;
                weather.Updated += OnUpdated;
                weather.Watch(id);
            }

            Render();
        };
        Unloaded += (_, _) =>
        {
            hour.Stop();
            if (!watching || Modules.Weather is not { } weather || Spec.WidgetId is not { } id)
                return;
            watching = false;
            weather.Updated -= OnUpdated;
            weather.Unwatch(id);
        };
        Build();
        Render(); // not only on Loaded: a view swapped into a card must not be blank until then
    }

    // Weather is not offered in bars.
    protected override FrameworkElement BuildTile() => body;

    protected override FrameworkElement BuildCompact() => body;

    protected override FrameworkElement BuildCard(WidgetSize size) => body;

    protected override void OnClick()
    {
    }

    protected override void FillMenu(ContextMenu menu)
    {
        if (Spec.WidgetId is { } id)
            menu.Items.Add(Modules.Item(Strings.WeatherChangeCity, () => CityPanel.Open(id)));
    }

    void OnUpdated(string id)
    {
        if (id == Spec.WidgetId)
            Render();
    }

    void Render()
    {
        hour.Stop();
        if (Modules.Weather is not { } weather || Spec.WidgetId is not { } id || Ctx.Card is not { } size)
            return;
        var data = weather.Data(id);
        if (!weather.Enabled)
        {
            body.Content = Message(Strings.WeatherOff, Strings.WeatherTurnOn, () =>
            {
                if (data is null)
                    CityPanel.Open(id); // nothing is sent until the user searches there
                else
                    _ = weather.SetEnabled(true);
            });
        }
        else if (data is null)
        {
            body.Content = Message(Strings.WeatherNoCity, Strings.WeatherChooseCity, () => CityPanel.Open(id));
        }
        else if (data.Last is not { } forecast)
        {
            body.Content = Message($"{data.Place.Name}\n{(weather.Failed(id) ? Strings.WeatherNoAnswer : Strings.WeatherWaiting)}", null, null);
        }
        else
        {
            var now = weather.Now;
            body.Content = Card(size, data, forecast, now);
            var into = TimeSpan.FromTicks(now.ToOffset(forecast.Hours.Count > 0 ? forecast.Hours[0].Time.Offset : now.Offset).Ticks % TimeSpan.TicksPerHour);
            hour.Interval = TimeSpan.FromHours(1) - into + TimeSpan.FromSeconds(1);
            if (watching)
                hour.Start(); // only for a view on screen: Unloaded stops it
        }
    }

    FrameworkElement Message(string text, string? button, Action? action)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        if (button is not null)
        {
            var b = CardButton(new TextBlock { Text = button, FontWeight = FontWeights.SemiBold }, action!, button, 28);
            b.Padding = new Thickness(12, 0, 12, 0);
            b.HorizontalAlignment = HorizontalAlignment.Center;
            b.Margin = new Thickness(0, 10, 0, 0);
            b.BorderThickness = new Thickness(1.5);
            UseActive(b, Control.BorderBrushProperty);
            panel.Children.Add(b);
        }

        return panel;
    }

    FrameworkElement Card(WidgetSize size, WeatherData data, Forecast forecast, DateTimeOffset now)
    {
        var (hours, days, todayCurrent) = forecast.At(now);
        bool stale = data.IsStale(now);
        var current = Current(data.Place.Name, forecast, todayCurrent);
        string? updated = data.FetchedAt is { } at && (stale || size == WidgetSize.Large)
            ? Strings.WeatherUpdated(WeatherSchedule.Stamp(at.ToLocalTime().DateTime, now.ToLocalTime().DateTime, CultureInfo.CurrentCulture))
            : null;

        var page = new DockPanel();
        if (updated is not null)
        {
            var line = new TextBlock { Text = updated, FontSize = FontSize * 0.8, TextTrimming = TextTrimming.CharacterEllipsis };
            DockPanel.SetDock(line, Dock.Bottom);
            page.Children.Add(line);
        }

        if (size == WidgetSize.Small)
        {
            page.Children.Add(current);
        }
        else if (size == WidgetSize.Medium)
        {
            current.Width = FontSize * 8;
            var row = new DockPanel();
            DockPanel.SetDock(current, Dock.Left);
            row.Children.Add(current);
            var next = Hours(hours);
            next.Margin = new Thickness(8, 0, 0, 0);
            next.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(next);
            page.Children.Add(row);
        }
        else
        {
            var stack = new StackPanel();
            stack.Children.Add(current);
            var next = Hours(hours);
            next.Margin = new Thickness(0, 10, 0, 8);
            stack.Children.Add(next);
            foreach (var day in days)
                stack.Children.Add(Day(day));
            page.Children.Add(stack);
        }

        return page;
    }

    FrameworkElement Current(string city, Forecast forecast, bool todayCurrent)
    {
        var kind = WeatherCodes.Kind(forecast.Code);
        var name = new TextBlock { Text = city, TextTrimming = TextTrimming.CharacterEllipsis };
        UseLabel(name);
        var figure = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = Degrees(forecast.Temperature), FontSize = Big, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0) },
                Sky(kind, forecast.IsDay, Big * 0.7),
            },
        };
        var panel = new StackPanel { Children = { name, new Viewbox { Child = figure, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left } } };
        panel.Children.Add(new TextBlock { Text = Strings.WeatherName(kind), TextTrimming = TextTrimming.CharacterEllipsis });
        if (todayCurrent)
            panel.Children.Add(new TextBlock { Text = $"{Degrees(forecast.TodayMax)} / {Degrees(forecast.TodayMin)}" });
        return panel;
    }

    FrameworkElement Hours(IReadOnlyList<HourForecast> hours)
    {
        string format = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? "HH" : "h tt";
        var row = new UniformGrid { Rows = 1, Columns = Math.Max(1, hours.Count) };
        foreach (var h in hours)
        {
            var sky = Sky(WeatherCodes.Kind(h.Code), true, FontSize * 1.2); // hours carry no day/night flag
            sky.HorizontalAlignment = HorizontalAlignment.Center;
            sky.Margin = new Thickness(0, 4, 0, 4);
            row.Children.Add(new StackPanel
            {
                Children = { Centered(h.Time.ToString(format, CultureInfo.CurrentCulture)), sky, Centered(Degrees(h.Temperature)) },
            });
        }

        return row;

        TextBlock Centered(string text) => new() { Text = text, FontSize = FontSize * 0.85, HorizontalAlignment = HorizontalAlignment.Center };
    }

    FrameworkElement Day(DayForecast day)
    {
        var grid = new Grid
        {
            Margin = new Thickness(0, 1, 0, 1),
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
        };
        grid.Children.Add(new TextBlock { Text = day.Day.ToString("ddd", CultureInfo.CurrentCulture) });
        var sky = Sky(WeatherCodes.Kind(day.Code), true, FontSize * 1.1);
        Grid.SetColumn(sky, 1);
        grid.Children.Add(sky);
        var range = new TextBlock { Text = $"{Degrees(day.Max)} / {Degrees(day.Min)}" };
        Grid.SetColumn(range, 2);
        grid.Children.Add(range);
        return grid;
    }

    // The theme's image for the kind (iconOverrides "weather:<kind>"), else the Windows glyph.
    FrameworkElement Sky(WeatherKind kind, bool isDay, double size) =>
        Ctx.Theme.IconOverrides.TryGetValue("weather:" + kind.ToString().ToLowerInvariant(), out string? path) && ThemeVisuals.LoadImage(path) is { } image
            ? new Image { Source = image, Height = size, Width = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center }
            : WidgetLook.Glyph(WeatherGlyphs.Of(kind, isDay), size);

    static string Degrees(double value) => ((int)Math.Round(value)).ToString(CultureInfo.CurrentCulture) + "°";
}

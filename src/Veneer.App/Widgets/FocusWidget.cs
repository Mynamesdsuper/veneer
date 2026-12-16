using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>
/// Focus (Pomodoro): round counter, time left, skip and play/pause. Ticks once a second only while running; a phase
/// that ends shows a Veneer notification. The durations are the widget's options, or a preset picked in its menu.
/// </summary>
sealed class FocusWidget : WidgetHost
{
    const string Play = "";
    const string PauseGlyph = "";
    const string Next = "";

    readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly TextBlock label = new();
    readonly TextBlock left = new() { FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock playGlyph;
    readonly Border playButton = new() { VerticalAlignment = VerticalAlignment.Center };
    FocusSettings settings;
    FocusTimer timer;

    public FocusWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        var saved = LoadState();
        settings = SettingsFrom(spec.Options, saved);
        timer = FocusTimer.Load(saved?["timer"] as JsonObject, settings, () => DateTimeOffset.UtcNow);
        playGlyph = WidgetLook.Glyph(Play, FontSize);
        ticker.Tick += (_, _) => OnTick();
        Loaded += (_, _) => OnTick();
        Unloaded += (_, _) => ticker.Stop();
        Build();
    }

    protected override FrameworkElement BuildTile()
    {
        UseLabel(label);
        left.FontSize = Big;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, left } };

        var skip = Button(WidgetLook.Glyph(Next, FontSize * 0.9), () => Change(t => t.Skip()));
        skip.Margin = new Thickness(8, 0, 6, 0);
        playButton.Child = playGlyph;
        playButton.Width = playButton.Height = Math.Min(TileHeight * 0.6, FontSize * 2.4);
        playButton.CornerRadius = new CornerRadius(playButton.Width / 2);
        UseActive(playButton, Border.BackgroundProperty);
        playGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        playGlyph.Foreground = Brushes.White;
        playButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Toggle();
        };

        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto } } };
        grid.Children.Add(text);
        Grid.SetColumn(skip, 1);
        grid.Children.Add(skip);
        Grid.SetColumn(playButton, 2);
        grid.Children.Add(playButton);
        return grid;
    }

    protected override FrameworkElement BuildCompact()
    {
        playGlyph.Margin = new Thickness(0, 0, 4, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { playGlyph, left } };
    }

    protected override void OnClick() => Toggle();

    protected override void FillMenu(ContextMenu menu)
    {
        menu.Items.Add(Modules.Item(Strings.FocusPreset(25, 5), () => Preset(25, 5)));
        menu.Items.Add(Modules.Item(Strings.FocusPreset(50, 10), () => Preset(50, 10)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Modules.Item(Strings.FocusReset, () => Change(_ => timer = new FocusTimer(settings, () => DateTimeOffset.UtcNow))));
    }

    static FocusSettings SettingsFrom(JsonObject options, JsonObject? saved) => new(
        WidgetValues.Int(saved?["focusMinutes"]) ?? WidgetValues.Int(options["focusMinutes"]) ?? 25,
        WidgetValues.Int(saved?["breakMinutes"]) ?? WidgetValues.Int(options["breakMinutes"]) ?? 5,
        WidgetValues.Int(options["rounds"]) ?? 4);

    void Preset(int focus, int pause)
    {
        settings = settings with { FocusMinutes = focus, BreakMinutes = pause };
        Change(_ => timer = new FocusTimer(settings, () => DateTimeOffset.UtcNow));
    }

    void Toggle() => Change(t =>
    {
        if (t.Running)
            t.Pause();
        else
            t.Play();
    });

    void Change(Action<FocusTimer> action)
    {
        action(timer);
        Save();
        OnTick();
    }

    void Save() => SaveState(new JsonObject
    {
        ["focusMinutes"] = settings.FocusMinutes,
        ["breakMinutes"] = settings.BreakMinutes,
        ["timer"] = timer.Save(),
    });

    void OnTick()
    {
        var phase = timer.Phase;
        int round = timer.Round;
        if (timer.Tick())
        {
            Save();
            Notify(phase, round);
        }

        Show();
        if (timer.Running && IsLoaded)
            ticker.Start();
        else
            ticker.Stop();
    }

    void Notify(FocusPhase ended, int round)
    {
        if (ended == FocusPhase.Focus && timer.Phase == FocusPhase.Done)
            Modules.Notify?.Invoke(Strings.FocusAllDoneTitle, Strings.FocusAllDoneText(settings.Rounds));
        else if (ended == FocusPhase.Focus)
            Modules.Notify?.Invoke(Strings.FocusBreakTitle, Strings.FocusBreakText(round, settings.Rounds));
        else
            Modules.Notify?.Invoke(Strings.FocusBreakOverTitle, Strings.FocusBreakOverText);
    }

    void Show()
    {
        var span = timer.Left;
        left.Text = span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : span.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
        label.Text = timer.Phase == FocusPhase.Break || timer is { Phase: FocusPhase.Paused, PausedFrom: FocusPhase.Break }
            ? Strings.FocusBreakLabel
            : Strings.FocusLabel(timer.Round, settings.Rounds);
        playGlyph.Text = timer.Running ? PauseGlyph : Play;
        if (IsTile)
        {
            if (timer.Running)
            {
                UseActive(this, BorderBrushProperty);
                BorderThickness = new Thickness(1.5);
                // Inside the tile's own 1 px border, when it has one.
                CornerRadius = new CornerRadius(Math.Max(0, Spec.Style.CornerRadius - (Spec.Style.Border is null ? 0 : 1)));
            }
            else
            {
                ClearValue(BorderBrushProperty);
                BorderThickness = new Thickness(0);
            }
        }
        else if (timer.Running)
        {
            UseActive(playGlyph, TextBlock.ForegroundProperty);
        }
        else
        {
            playGlyph.ClearValue(TextBlock.ForegroundProperty);
        }

        ToolTip = Strings.FocusLabel(timer.Round, settings.Rounds);
    }

    static Border Button(FrameworkElement content, Action action)
    {
        var button = new Border { Child = content, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        return button;
    }
}

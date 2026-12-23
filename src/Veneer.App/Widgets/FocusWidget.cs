using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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

    readonly FocusSession session;
    readonly TextBlock label = new();
    readonly TextBlock left = new() { FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock playGlyph;
    readonly Border playButton = new() { VerticalAlignment = VerticalAlignment.Center };
    Button? cardPlay;
    Action? showCard; // the card's progress, dots and ring

    public FocusWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        var options = new FocusSettings(
            WidgetValues.Int(spec.Options["focusMinutes"]) ?? 25,
            WidgetValues.Int(spec.Options["breakMinutes"]) ?? 5,
            WidgetValues.Int(spec.Options["rounds"]) ?? 4);
        session = ctx.State is { } state && spec.WidgetId is { } id
            ? FocusSessions.Get(state, id, options)
            : new FocusSession(null, null, options);
        playGlyph = WidgetLook.Glyph(Play, FontSize);
        Loaded += (_, _) =>
        {
            session.Changed -= Show; // Loaded may come twice
            session.Changed += Show;
        };
        Unloaded += (_, _) => session.Changed -= Show;
        Build();
    }

    /// <summary>The time shown (self-test).</summary>
    public string TimeText => left.Text;

    protected override FrameworkElement BuildTile()
    {
        UseLabel(label);
        left.FontSize = Big;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { label, left } };

        var skip = Button(WidgetLook.Glyph(Next, FontSize * 0.9), () => session.Change(t => t.Skip()));
        skip.Margin = new Thickness(8, 0, 6, 0);
        playButton.Child = playGlyph;
        playButton.Width = playButton.Height = Math.Min(TileHeight * 0.6, FontSize * 2.4);
        playButton.CornerRadius = new CornerRadius(playButton.Width / 2);
        UseActive(playButton, Border.BackgroundProperty);
        playGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        UseOnActive(playGlyph);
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

    protected override FrameworkElement BuildCard(WidgetSize size)
    {
        bool large = size == WidgetSize.Large;
        UseLabel(label);
        label.HorizontalAlignment = large ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        left.FontSize = Big;
        var time = new Viewbox { Child = left, StretchDirection = StretchDirection.DownOnly };

        double height = large ? 44 : 32;
        cardPlay = CardButton(playGlyph, Toggle, Strings.FocusPlay, height);
        cardPlay.Width = height;
        UseActive(cardPlay, Control.BackgroundProperty);
        playGlyph.HorizontalAlignment = HorizontalAlignment.Center;
        UseOnActive(playGlyph);
        var skip = CardButton(WidgetLook.Glyph(Next, FontSize), () => session.Change(t => t.Skip()), Strings.FocusSkip, height);
        skip.Width = height;
        skip.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { cardPlay, skip } };

        var page = new DockPanel();
        DockPanel.SetDock(label, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        page.Children.Add(label);
        page.Children.Add(buttons);
        if (size == WidgetSize.Small)
        {
            time.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(time);
        }
        else if (size == WidgetSize.Medium)
        {
            time.HorizontalAlignment = HorizontalAlignment.Left;
            var bar = ProgressBar(out var fill);
            var dots = Dots(out var paint);
            page.Children.Remove(buttons); // beside the time here, not under it
            DockPanel.SetDock(buttons, Dock.Right);
            var top = new DockPanel();
            top.Children.Add(buttons);
            top.Children.Add(time);
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Children = { top, bar, dots } };
            dots.Margin = new Thickness(0, 8, 0, 0);
            dots.HorizontalAlignment = HorizontalAlignment.Left;
            bar.Margin = new Thickness(0, 6, 0, 0);
            page.Children.Add(stack);
            showCard = () =>
            {
                fill(session.Timer.Progress);
                paint();
            };
        }
        else
        {
            var ring = Ring(time, out var draw);
            var dots = Dots(out var paint);
            dots.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(dots, Dock.Bottom);
            page.Children.Add(dots);
            page.Children.Add(ring);
            showCard = () =>
            {
                draw();
                paint();
            };
        }

        return page;
    }

    FrameworkElement ProgressBar(out Action<double> fill)
    {
        var done = new ColumnDefinition { Width = new GridLength(0, GridUnitType.Star) };
        var rest = new ColumnDefinition();
        var track = new Border { CornerRadius = new CornerRadius(3), Opacity = 0.2 };
        UseForeground(track, Border.BackgroundProperty);
        Grid.SetColumnSpan(track, 2);
        var value = new Border { CornerRadius = new CornerRadius(3) };
        UseActive(value, Border.BackgroundProperty);
        var grid = new Grid { Height = 6, ColumnDefinitions = { done, rest }, Children = { track, value } };
        fill = progress =>
        {
            done.Width = new GridLength(progress, GridUnitType.Star);
            rest.Width = new GridLength(1 - progress, GridUnitType.Star);
        };
        return grid;
    }

    // One dot per round: filled when done, outlined in the "on" color for the current one.
    StackPanel Dots(out Action paint)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var dots = new List<System.Windows.Shapes.Ellipse>();
        for (int i = 0; i < Math.Min(session.Settings.Rounds, 12); i++)
        {
            var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new Thickness(2, 0, 2, 0), StrokeThickness = 1.5 };
            dots.Add(dot);
            row.Children.Add(dot);
        }

        paint = () =>
        {
            var timer = session.Timer;
            bool pause = InBreak;
            int done = timer.Phase == FocusPhase.Done ? session.Settings.Rounds : pause ? timer.Round : timer.Round - 1;
            for (int i = 0; i < dots.Count; i++)
            {
                bool filled = i < done, now = !filled && i == timer.Round - 1;
                if (filled)
                    UseActive(dots[i], System.Windows.Shapes.Shape.FillProperty);
                else
                    dots[i].Fill = Brushes.Transparent;
                if (filled || now)
                    UseActive(dots[i], System.Windows.Shapes.Shape.StrokeProperty);
                else
                    UseForeground(dots[i], System.Windows.Shapes.Shape.StrokeProperty);
                dots[i].Opacity = filled || now ? 1 : 0.4;
            }
        };
        return row;
    }

    FrameworkElement Ring(Viewbox time, out Action draw)
    {
        const double diameter = 180, thickness = 8;
        var track = new System.Windows.Shapes.Ellipse { StrokeThickness = thickness, Opacity = 0.2 };
        UseForeground(track, System.Windows.Shapes.Shape.StrokeProperty);
        var arc = new System.Windows.Shapes.Ellipse { StrokeThickness = thickness, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-90) };
        UseActive(arc, System.Windows.Shapes.Shape.StrokeProperty);
        var next = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var inside = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = diameter - 4 * thickness };
        inside.Children.Add(time);
        inside.Children.Add(next);
        var ring = new Grid { Width = diameter, Height = diameter, Children = { track, arc, inside } };
        draw = () =>
        {
            // Dash lengths are in stroke widths.
            double length = Math.PI * (diameter - thickness) / thickness, progress = session.Timer.Progress;
            arc.StrokeDashArray = [progress * length, length];
            arc.Visibility = progress > 0 ? Visibility.Visible : Visibility.Hidden;
            int minutes = (int)Math.Ceiling(session.Timer.Left.TotalMinutes);
            next.Text = session.Timer.Phase == FocusPhase.Done ? Strings.FocusAllDoneLabel
                : InBreak ? Strings.FocusBreakEndsIn(minutes)
                : session.Timer.Round >= session.Settings.Rounds ? Strings.FocusEndsIn(minutes)
                : Strings.FocusBreakIn(minutes);
        };
        return new Viewbox { Child = ring, StretchDirection = StretchDirection.DownOnly };
    }

    protected override void OnClick() => Toggle();

    protected override void FillMenu(ContextMenu menu)
    {
        menu.Items.Add(Modules.Item(Strings.FocusPreset(25, 5), () => session.Preset(25, 5)));
        menu.Items.Add(Modules.Item(Strings.FocusPreset(50, 10), () => session.Preset(50, 10)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Modules.Item(Strings.FocusReset, session.Reset));
    }

    public void Toggle() => session.Change(t =>
    {
        if (t.Running)
            t.Pause();
        else
            t.Play();
    });

    bool InBreak => session.Timer.Phase == FocusPhase.Break || session.Timer is { Phase: FocusPhase.Paused, PausedFrom: FocusPhase.Break };

    void Show()
    {
        var timer = session.Timer;
        var span = timer.Left;
        left.Text = span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : span.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
        label.Text = InBreak ? Strings.FocusBreakLabel : Strings.FocusLabel(timer.Round, session.Settings.Rounds);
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
        else if (cardPlay is not null)
        {
            System.Windows.Automation.AutomationProperties.SetName(cardPlay, timer.Running ? Strings.FocusPause : Strings.FocusPlay);
            showCard?.Invoke();
        }
        else if (timer.Running)
        {
            UseActive(playGlyph, TextBlock.ForegroundProperty);
        }
        else
        {
            playGlyph.ClearValue(TextBlock.ForegroundProperty);
        }

        ToolTip = Strings.FocusLabel(timer.Round, session.Settings.Rounds);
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

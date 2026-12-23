using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Veneer.Core.Widgets;

namespace Veneer.App;

/// <summary>One Focus timer per widget id, shared by every view of it (a bar widget and a desktop card).</summary>
static class FocusSessions
{
    // Keyed by the profile's state: another profile has its own timers, and the old ones go with it.
    static readonly ConditionalWeakTable<WidgetState, Dictionary<string, FocusSession>> Sessions = [];

    public static FocusSession Get(WidgetState state, string id, FocusSettings settings)
    {
        var byId = Sessions.GetOrCreateValue(state);
        if (byId.TryGetValue(id, out var session))
            session.Restore(settings); // the newest view's options apply
        else
            byId[id] = session = new FocusSession(state, id, settings);
        return session;
    }
}

/// <summary>A Focus timer with its ticker: it ticks once a second only while it runs and a view listens.</summary>
sealed class FocusSession
{
    readonly WidgetState? state;
    readonly string? id;
    readonly DispatcherTimer ticker = new() { Interval = TimeSpan.FromSeconds(1) };
    Action? changed;
    bool restored; // the saved timer was read

    public FocusSession(WidgetState? state, string? id, FocusSettings options)
    {
        this.state = state;
        this.id = id;
        Settings = options;
        Timer = New();
        ticker.Tick += (_, _) => Update();
        Restore(options);
    }

    public FocusSettings Settings { get; private set; }

    public FocusTimer Timer { get; private set; }

    /// <summary>The time or the phase changed. Subscribing brings the timer up to date and tells the new view.</summary>
    public event Action Changed
    {
        add
        {
            changed += value;
            Update();
        }
        remove
        {
            changed -= value;
            if (changed is null)
                ticker.Stop();
        }
    }

    public void Change(Action<FocusTimer> edit)
    {
        edit(Timer);
        Save();
        Update();
    }

    public void Reset() => Change(_ => Timer = New());

    public void Preset(int focus, int pause)
    {
        Settings = Settings with { FocusMinutes = focus, BreakMinutes = pause };
        Reset();
    }

    /// <summary>For a view built later: the file may be read by now, or the theme's durations changed.</summary>
    public void Restore(FocusSettings options)
    {
        var saved = id is null ? null : state?.Get(id);
        var merged = options with
        {
            FocusMinutes = WidgetValues.Int(saved?["focusMinutes"]) ?? options.FocusMinutes,
            BreakMinutes = WidgetValues.Int(saved?["breakMinutes"]) ?? options.BreakMinutes,
        };
        if (restored && merged == Settings)
            return;
        Settings = merged;
        Timer = FocusTimer.Load(saved?["timer"] as JsonObject ?? Timer.Save(), merged, Now);
        restored = state?.IsLoaded == true;
    }

    static DateTimeOffset Now() => DateTimeOffset.UtcNow;

    FocusTimer New() => new(Settings, Now);

    void Save()
    {
        if (id is not null)
        {
            state?.Set(id, new JsonObject
            {
                ["focusMinutes"] = Settings.FocusMinutes,
                ["breakMinutes"] = Settings.BreakMinutes,
                ["timer"] = Timer.Save(),
            });
        }
    }

    void Update()
    {
        var phase = Timer.Phase;
        int round = Timer.Round;
        if (Timer.Tick())
        {
            Save();
            Notify(phase, round);
        }

        if (Timer.Running && changed is not null)
            ticker.Start();
        else
            ticker.Stop();
        changed?.Invoke();
    }

    void Notify(FocusPhase ended, int round)
    {
        if (ended == FocusPhase.Focus && Timer.Phase == FocusPhase.Done)
            Modules.Notify?.Invoke(Strings.FocusAllDoneTitle, Strings.FocusAllDoneText(Settings.Rounds));
        else if (ended == FocusPhase.Focus)
            Modules.Notify?.Invoke(Strings.FocusBreakTitle, Strings.FocusBreakText(round, Settings.Rounds));
        else
            Modules.Notify?.Invoke(Strings.FocusBreakOverTitle, Strings.FocusBreakOverText);
    }
}

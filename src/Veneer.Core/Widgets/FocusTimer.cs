using System.Globalization;
using System.Text.Json.Nodes;

namespace Veneer.Core.Widgets;

public sealed record FocusSettings(int FocusMinutes = 25, int BreakMinutes = 5, int Rounds = 4);

public enum FocusPhase
{
    Idle,
    Focus,
    Break,
    Paused,
    Done,
}

/// <summary>
/// The Focus (Pomodoro) widget's timer. A running phase is kept as its end time, so a restart, sleep or clock change
/// resolves against the clock. A focus round ends in a break that starts by itself; a break ends in the next round,
/// which waits for Play; the last focus round ends in Done. A phase that ended while Veneer was closed ends once.
/// </summary>
public sealed class FocusTimer(FocusSettings settings, Func<DateTimeOffset> now)
{
    FocusPhase pausedPhase;
    DateTimeOffset end;
    TimeSpan pausedLeft;

    public FocusPhase Phase { get; private set; }

    public int Round { get; private set; } = 1;

    public TimeSpan Left => Phase switch
    {
        FocusPhase.Focus or FocusPhase.Break => end - now() is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero,
        FocusPhase.Paused => pausedLeft,
        FocusPhase.Done => TimeSpan.Zero,
        _ => FocusLength,
    };

    /// <summary>While <see cref="FocusPhase.Paused"/>: the phase that was paused.</summary>
    public FocusPhase PausedFrom => pausedPhase;

    /// <summary>The part of the current phase (or the paused one) already gone, 0 to 1.</summary>
    public double Progress => Phase switch
    {
        FocusPhase.Idle => 0,
        FocusPhase.Done => 1,
        _ => Math.Clamp(1 - Left / ((Phase == FocusPhase.Paused ? pausedPhase : Phase) == FocusPhase.Break ? BreakLength : FocusLength), 0, 1),
    };

    public bool Running => Phase is FocusPhase.Focus or FocusPhase.Break;

    TimeSpan FocusLength => TimeSpan.FromMinutes(settings.FocusMinutes);

    TimeSpan BreakLength => TimeSpan.FromMinutes(settings.BreakMinutes);

    public void Play()
    {
        switch (Phase)
        {
            case FocusPhase.Idle:
                Start(FocusPhase.Focus, FocusLength);
                break;
            case FocusPhase.Done:
                Round = 1;
                Start(FocusPhase.Focus, FocusLength);
                break;
            case FocusPhase.Paused:
                Start(pausedPhase, pausedLeft);
                break;
        }
    }

    public void Pause()
    {
        if (!Running)
            return;
        pausedLeft = Left;
        pausedPhase = Phase;
        Phase = FocusPhase.Paused;
    }

    /// <summary>Ends the current phase now (no notification).</summary>
    public void Skip()
    {
        var phase = Phase == FocusPhase.Paused ? pausedPhase : Phase;
        if (phase is FocusPhase.Focus or FocusPhase.Break)
            Advance(phase);
    }

    /// <summary>True once when a running phase has just ended: the caller tells the user.</summary>
    public bool Tick()
    {
        if (!Running || now() < end)
            return false;
        Advance(Phase);
        return true;
    }

    public JsonObject Save()
    {
        var o = new JsonObject { ["phase"] = Phase.ToString().ToLowerInvariant(), ["round"] = Round };
        if (Running)
            o["end"] = end.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        if (Phase == FocusPhase.Paused)
        {
            o["pausedPhase"] = pausedPhase.ToString().ToLowerInvariant();
            o["leftSeconds"] = pausedLeft.TotalSeconds;
        }

        return o;
    }

    /// <summary>A missing or broken saved state starts idle at round 1.</summary>
    public static FocusTimer Load(JsonObject? saved, FocusSettings settings, Func<DateTimeOffset> now)
    {
        var timer = new FocusTimer(settings, now);
        if (saved is null)
            return timer;
        try
        {
            if (!Enum.TryParse((string?)saved["phase"], ignoreCase: true, out FocusPhase phase) || !Enum.IsDefined(phase))
                return timer;
            int round = (int?)saved["round"] ?? 1;
            if (round < 1 || round > settings.Rounds)
                return timer;
            timer.Round = round;
            switch (phase)
            {
                case FocusPhase.Focus or FocusPhase.Break:
                    timer.end = DateTimeOffset.Parse((string)saved["end"]!, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
                    break;
                case FocusPhase.Paused:
                    if (!Enum.TryParse((string?)saved["pausedPhase"], ignoreCase: true, out timer.pausedPhase) || timer.pausedPhase is not (FocusPhase.Focus or FocusPhase.Break))
                        return new FocusTimer(settings, now);
                    timer.pausedLeft = TimeSpan.FromSeconds(Math.Clamp((double?)saved["leftSeconds"] ?? 0, 0, 24 * 3600));
                    break;
            }

            timer.Phase = phase;
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException or NullReferenceException)
        {
            return new FocusTimer(settings, now);
        }

        return timer;
    }

    void Start(FocusPhase phase, TimeSpan length)
    {
        Phase = phase;
        end = now() + length;
    }

    void Advance(FocusPhase from)
    {
        if (from == FocusPhase.Focus)
        {
            if (Round >= settings.Rounds)
                Phase = FocusPhase.Done;
            else
                Start(FocusPhase.Break, BreakLength);
        }
        else
        {
            Round++;
            Phase = FocusPhase.Idle;
        }
    }
}

using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

public class FocusTimerTests
{
    [Fact]
    public void Progress_follows_the_running_or_paused_phase()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        var timer = new FocusTimer(new FocusSettings(20, 10, 1), () => now);
        Assert.Equal(0, timer.Progress);
        timer.Play();
        now = now.AddMinutes(5);
        Assert.Equal(0.25, timer.Progress, 6);
        timer.Pause();
        now = now.AddMinutes(5);
        Assert.Equal(0.25, timer.Progress, 6);
        timer.Skip();
        Assert.Equal(1, timer.Progress);
    }

    DateTimeOffset now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    FocusTimer New(FocusSettings? settings = null) => new(settings ?? new FocusSettings(), () => now);

    [Fact]
    public void Starts_idle_with_a_full_focus_round()
    {
        var t = New();
        Assert.Equal(FocusPhase.Idle, t.Phase);
        Assert.Equal(1, t.Round);
        Assert.Equal(TimeSpan.FromMinutes(25), t.Left);
        Assert.False(t.Tick());
    }

    [Fact]
    public void Play_counts_down_focus_then_break()
    {
        var t = New();
        t.Play();
        Assert.Equal(FocusPhase.Focus, t.Phase);
        now += TimeSpan.FromMinutes(10);
        Assert.Equal(TimeSpan.FromMinutes(15), t.Left);
        Assert.False(t.Tick());

        now += TimeSpan.FromMinutes(15);
        Assert.True(t.Tick());
        Assert.Equal(FocusPhase.Break, t.Phase);
        Assert.Equal(TimeSpan.FromMinutes(5), t.Left);

        now += TimeSpan.FromMinutes(5);
        Assert.True(t.Tick());
        Assert.Equal(FocusPhase.Idle, t.Phase);
        Assert.Equal(2, t.Round);
        Assert.Equal(TimeSpan.FromMinutes(25), t.Left);
    }

    [Fact]
    public void Skip_moves_to_next_phase()
    {
        var t = New();
        t.Play();
        t.Skip();
        Assert.Equal(FocusPhase.Break, t.Phase);
        Assert.Equal(TimeSpan.FromMinutes(5), t.Left);
        t.Skip();
        Assert.Equal(FocusPhase.Idle, t.Phase);
        Assert.Equal(2, t.Round);
    }

    [Fact]
    public void Rounds_end_in_done()
    {
        var t = New(new FocusSettings(Rounds: 2));
        t.Play();
        t.Skip(); // break
        t.Skip(); // idle, round 2
        t.Play();
        t.Skip(); // last focus over: no break
        Assert.Equal(FocusPhase.Done, t.Phase);
        Assert.Equal(2, t.Round);

        t.Play();
        Assert.Equal(FocusPhase.Focus, t.Phase);
        Assert.Equal(1, t.Round);
    }

    [Fact]
    public void Pause_keeps_left()
    {
        var t = New();
        t.Play();
        now += TimeSpan.FromMinutes(10);
        t.Pause();
        now += TimeSpan.FromHours(1);
        Assert.Equal(FocusPhase.Paused, t.Phase);
        Assert.Equal(TimeSpan.FromMinutes(15), t.Left);
        Assert.False(t.Tick());

        t.Play();
        Assert.Equal(FocusPhase.Focus, t.Phase);
        Assert.Equal(TimeSpan.FromMinutes(15), t.Left);
    }

    [Fact]
    public void Running_round_resumes_from_end_time()
    {
        var t = New();
        t.Play();
        now += TimeSpan.FromMinutes(10);
        var saved = t.Save();

        var back = FocusTimer.Load(saved, new FocusSettings(), () => now);
        Assert.Equal(FocusPhase.Focus, back.Phase);
        Assert.Equal(TimeSpan.FromMinutes(15), back.Left);
    }

    [Fact]
    public void Paused_round_survives_save_and_load()
    {
        var t = New();
        t.Play();
        t.Skip();
        now += TimeSpan.FromMinutes(2);
        t.Pause();
        var back = FocusTimer.Load(t.Save(), new FocusSettings(), () => now + TimeSpan.FromDays(1));
        Assert.Equal(FocusPhase.Paused, back.Phase);
        Assert.Equal(TimeSpan.FromMinutes(3), back.Left);
        back.Play();
        Assert.Equal(FocusPhase.Break, back.Phase);
    }

    [Fact]
    public void Round_finished_while_closed_notifies_once()
    {
        var t = New();
        t.Play();
        var saved = t.Save();
        now += TimeSpan.FromHours(3);

        var back = FocusTimer.Load(saved, new FocusSettings(), () => now);
        Assert.True(back.Tick());
        Assert.False(back.Tick());
        Assert.Equal(FocusPhase.Break, back.Phase);
        Assert.Equal(TimeSpan.FromMinutes(5), back.Left);
    }

    [Fact]
    public void Broken_saved_state_starts_idle()
    {
        var back = FocusTimer.Load(System.Text.Json.Nodes.JsonNode.Parse("""{ "phase": "warp", "round": -3 }""")!.AsObject(), new FocusSettings(), () => now);
        Assert.Equal(FocusPhase.Idle, back.Phase);
        Assert.Equal(1, back.Round);
        Assert.Equal(FocusPhase.Idle, FocusTimer.Load(null, new FocusSettings(), () => now).Phase);
    }
}

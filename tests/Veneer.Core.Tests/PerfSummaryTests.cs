namespace Veneer.Core.Tests;

public class PerfSummaryTests
{
    // One sample a second for `seconds`; the counters come from the given functions of the time.
    static List<PerfSample> Run(int seconds, Func<int, long> memory, Func<int, int> handles, Func<int, int>? gdi = null) =>
        Enumerable.Range(0, seconds + 1)
            .Select(t => new PerfSample(t, t % 10 == 0 ? 1.0 : 0.0, memory(t) * 2, memory(t), handles(t), gdi?.Invoke(t) ?? 500, 300))
            .ToList();

    [Fact]
    public void Flat_run_does_not_grow()
    {
        var trends = PerfSummary.Trends(Run(900, _ => 100_000_000, t => 1000 + t % 7));

        Assert.Equal(5, trends.Count);
        Assert.DoesNotContain(trends, t => t.Grows);
    }

    [Fact]
    public void Start_up_growth_in_the_first_minute_is_ignored()
    {
        var trends = PerfSummary.Trends(Run(900, t => t < 60 ? 50_000_000 : 100_000_000, t => t < 60 ? 400 : 1000));

        Assert.DoesNotContain(trends, t => t.Grows);
        Assert.Equal(400, trends.Single(t => t.Name == "handles").Start);
    }

    [Fact]
    public void Steady_handle_leak_grows()
    {
        // one handle every 10 s: about +72 between the two windows, more than max(5% of ~1010, 20)
        var trends = PerfSummary.Trends(Run(900, _ => 100_000_000, t => 1000 + t / 10));

        Assert.True(trends.Single(t => t.Name == "handles").Grows);
        Assert.False(trends.Single(t => t.Name == "private memory").Grows);
    }

    [Fact]
    public void Small_absolute_change_on_a_low_count_is_allowed()
    {
        // GDI 40 → 55: +37% but under the 20-object floor
        var trends = PerfSummary.Trends(Run(900, _ => 100_000_000, _ => 1000, t => t < 600 ? 40 : 55));

        Assert.False(trends.Single(t => t.Name == "GDI objects").Grows);
    }

    [Fact]
    public void Memory_over_ten_percent_grows_but_working_set_is_never_judged()
    {
        var trends = PerfSummary.Trends(Run(900, t => 100_000_000 + t * 20_000L, _ => 1000));

        Assert.True(trends.Single(t => t.Name == "private memory").Grows);
        var ws = trends.Single(t => t.Name == "working set");
        Assert.False(ws.Judged);
        Assert.False(ws.Grows);
    }

    [Fact]
    public void Short_run_gives_no_verdict()
    {
        Assert.Empty(PerfSummary.Trends(Run(300, _ => 1, _ => 1)));
        Assert.Empty(PerfSummary.Trends([]));
    }

    [Fact]
    public void Cpu_average_and_max()
    {
        var run = Run(99, _ => 1, _ => 1);

        Assert.Equal(0.1, PerfSummary.AverageCpu(run), 3);
        Assert.Equal(1.0, PerfSummary.MaxCpu(run));
        Assert.Equal(0, PerfSummary.AverageCpu([]));
    }
}

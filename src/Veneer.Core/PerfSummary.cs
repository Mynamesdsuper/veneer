namespace Veneer.Core;

/// <summary>One reading of a process, taken by tools/perf. CPU is the share of the whole machine (all cores) since the last reading.</summary>
public sealed record PerfSample(double Seconds, double CpuPercent, long WorkingSet, long PrivateBytes, int Handles, int Gdi, int User);

/// <summary>
/// How a counter moved over a run. <c>Baseline</c> is its average in minutes 2-3 (after start-up), <c>End</c> its
/// average in the last 3 minutes. <c>Grows</c> is the verdict: true means "not flat", a probable leak.
/// </summary>
public sealed record CounterTrend(string Name, double Start, double Baseline, double End, double Max, bool Judged, bool Grows);

public static class PerfSummary
{
    /// <summary>A run needs at least this many seconds: one minute of start-up, then the two windows must not overlap.</summary>
    public const double MinimumSeconds = 360;

    public static double AverageCpu(IReadOnlyList<PerfSample> samples) => samples.Count == 0 ? 0 : samples.Average(s => s.CpuPercent);

    public static double MaxCpu(IReadOnlyList<PerfSample> samples) => samples.Count == 0 ? 0 : samples.Max(s => s.CpuPercent);

    /// <summary>
    /// The trend of every counter, or an empty list when the run is shorter than <see cref="MinimumSeconds"/>.
    /// Limits: handles, GDI and USER objects may grow by 5% or 20, whichever is more; private memory by 10%.
    /// The working set is shown but not judged: Windows trims it on its own.
    /// </summary>
    public static IReadOnlyList<CounterTrend> Trends(IReadOnlyList<PerfSample> samples)
    {
        if (samples.Count == 0 || samples[^1].Seconds < MinimumSeconds)
            return [];
        double last = samples[^1].Seconds;
        var baseline = samples.Where(s => s.Seconds >= 60 && s.Seconds < 180).ToList();
        var end = samples.Where(s => s.Seconds > last - 180).ToList();
        if (baseline.Count == 0 || end.Count == 0)
            return [];

        CounterTrend Trend(string name, Func<PerfSample, double> value, Func<double, double>? allowed)
        {
            double b = baseline.Average(value), e = end.Average(value);
            return new CounterTrend(name, value(samples[0]), b, e, samples.Max(value), allowed is not null, allowed is not null && e - b > allowed(b));
        }

        static double Count(double b) => Math.Max(b * 0.05, 20);
        return
        [
            Trend("private memory", s => s.PrivateBytes, b => b * 0.10),
            Trend("working set", s => s.WorkingSet, null),
            Trend("handles", s => s.Handles, Count),
            Trend("GDI objects", s => s.Gdi, Count),
            Trend("USER objects", s => s.User, Count),
        ];
    }
}

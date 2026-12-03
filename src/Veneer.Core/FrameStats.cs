namespace Veneer.Core;

/// <summary>
/// One frame Veneer drew (<c>--frame-log</c>). <see cref="Frames"/> is how many DWM frames passed since the previous
/// step of the same kind (1 = none skipped; 0 = a second step in the same frame), <see cref="StepMs"/> the time since
/// that step and <see cref="WorkMs"/> the UI thread time the step took.
/// </summary>
public readonly record struct FrameStep(string Kind, long Frames, double StepMs, double WorkMs);

/// <summary>Summary of one kind of step: how often frames were skipped or doubled, and step and work time percentiles.</summary>
public sealed record FrameSummary(string Kind, int Steps, int Skipped, int SameFrame, double StepP50, double StepP95, double StepP99, double WorkP50, double WorkP99, double WorkMax)
{
    public override string ToString() =>
        $"{Kind}: {Steps} steps, {Skipped} skipped a frame, {SameFrame} in an already drawn frame, " +
        $"step p50/p95/p99 {StepP50:0.0}/{StepP95:0.0}/{StepP99:0.0} ms, work p50/p99/max {WorkP50:0.00}/{WorkP99:0.00}/{WorkMax:0.00} ms";
}

public static class FrameStats
{
    /// <summary>
    /// One summary per kind. The first step of each run of steps has no previous one (<see cref="FrameStep.Frames"/> &lt; 0)
    /// and only counts for work time.
    /// </summary>
    public static IReadOnlyList<FrameSummary> Summarize(IEnumerable<FrameStep> steps) =>
        steps.GroupBy(s => s.Kind).OrderBy(g => g.Key).Select(g =>
        {
            var all = g.ToList();
            var paced = all.Where(s => s.Frames >= 0).ToList();
            var step = paced.Select(s => s.StepMs).Order().ToList();
            var work = all.Select(s => s.WorkMs).Order().ToList();
            return new FrameSummary(g.Key, all.Count, paced.Count(s => s.Frames > 1), paced.Count(s => s.Frames == 0),
                Percentile(step, 50), Percentile(step, 95), Percentile(step, 99),
                Percentile(work, 50), Percentile(work, 99), work.Count == 0 ? 0 : work[^1]);
        }).ToList();

    /// <summary>Nearest-rank percentile of an ascending list; 0 for an empty list.</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0)
            return 0;
        int rank = (int)Math.Ceiling(p / 100 * sorted.Count);
        return sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];
    }
}

namespace Veneer.Core.Tests;

public class FrameStatsTests
{
    [Fact]
    public void Counts_skipped_and_doubled_frames_per_kind()
    {
        var steps = new FrameStep[]
        {
            new("slide", -1, 0, 0.5), // first step of a run: no previous one
            new("slide", 1, 6.1, 0.4),
            new("slide", 2, 12.2, 3.0), // skipped one frame
            new("slide", 1, 6.1, 0.4),
            new("hover", 0, 0.9, 0.2), // second step in the same frame
            new("hover", 1, 6.0, 0.2),
        };

        var summary = FrameStats.Summarize(steps).ToDictionary(s => s.Kind);

        Assert.Equal((4, 1, 0), (summary["slide"].Steps, summary["slide"].Skipped, summary["slide"].SameFrame));
        Assert.Equal(6.1, summary["slide"].StepP50);
        Assert.Equal(3.0, summary["slide"].WorkMax);
        Assert.Equal((2, 0, 1), (summary["hover"].Steps, summary["hover"].Skipped, summary["hover"].SameFrame));
    }

    [Fact]
    public void Percentile_is_nearest_rank()
    {
        double[] sorted = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        Assert.Equal(5, FrameStats.Percentile(sorted, 50));
        Assert.Equal(10, FrameStats.Percentile(sorted, 99));
        Assert.Equal(0, FrameStats.Percentile([], 50));
    }
}

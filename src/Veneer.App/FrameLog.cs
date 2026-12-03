using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using Veneer.Core;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// <c>--frame-log</c>: one CSV row in <c>logs\frames.csv</c> for every frame Veneer draws (auto-hide slides, dock
/// magnification ramps, dock hover), with DWM's frame number and its missed/dropped/late counters, so choppy
/// animations can be measured instead of guessed. A background thread writes the file: the UI thread never waits for
/// the disk. Off by default; a summary goes to the main log at exit.
/// </summary>
static class FrameLog
{
    static BlockingCollection<string>? rows;
    static Thread? writer;
    static readonly List<FrameStep> steps = [];
    static readonly Dictionary<string, (ulong Frame, long Qpc)> last = [];
    static (ulong Missed, ulong Dropped, ulong Late) dwm;
    static long started;

    public static bool Enabled => rows is not null;

    public static void Start()
    {
        Directory.CreateDirectory(AppPaths.Logs);
        string path = Path.Combine(AppPaths.Logs, "frames.csv");
        rows = new BlockingCollection<string>(new ConcurrentQueue<string>());
        started = Stopwatch.GetTimestamp();
        writer = new Thread(() =>
        {
            using var file = new StreamWriter(path, append: false);
            file.WriteLine("ms,kind,dwm_refresh,refreshes_since_last,step_ms,work_ms,refresh_ms,dwm_missed,dwm_dropped,dwm_late");
            foreach (string row in rows.GetConsumingEnumerable())
                file.WriteLine(row);
        }) { IsBackground = true, Name = "Veneer frame log" };
        writer.Start();
        Log.Write($"frame log: writing {path}");
    }

    /// <summary>
    /// A run of steps starts (a slide or a ramp): the next step of this kind has no previous one to be timed against.
    /// </summary>
    public static void Begin(string kind)
    {
        if (Enabled)
            last.Remove(kind);
    }

    /// <summary>Records a step that started at <paramref name="workStart"/> (a Stopwatch timestamp) and just ended.</summary>
    public static void Step(string kind, long workStart)
    {
        if (rows is null)
            return;
        long now = Stopwatch.GetTimestamp();
        double workMs = Stopwatch.GetElapsedTime(workStart, now).TotalMilliseconds;
        if (FrameClock.Counters() is not { } c)
            return;
        long frames = -1;
        double stepMs = 0;
        double refreshMs = c.RefreshPeriod * 1000.0 / Stopwatch.Frequency;
        if (last.TryGetValue(kind, out var previous))
        {
            // Display refreshes since the last step, from the time and DWM's refresh period: DWM's own counters advanced
            // several times per refresh on a PC with virtual displays, so they cannot be used.
            stepMs = Stopwatch.GetElapsedTime(previous.Qpc, now).TotalMilliseconds;
            frames = refreshMs > 0 ? (long)Math.Round(stepMs / refreshMs) : 1;
        }

        last[kind] = (c.Frame, now);
        var delta = (c.Missed - dwm.Missed, c.Dropped - dwm.Dropped, c.Late - dwm.Late);
        bool first = dwm == default;
        dwm = (c.Missed, c.Dropped, c.Late);
        steps.Add(new FrameStep(kind, frames, stepMs, workMs));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        rows.Add(string.Create(inv, $"{Stopwatch.GetElapsedTime(started, now).TotalMilliseconds:0.0},{kind},{c.Frame},{frames},{stepMs:0.00},{workMs:0.000},{refreshMs:0.00},{(first ? 0 : delta.Item1)},{(first ? 0 : delta.Item2)},{(first ? 0 : delta.Item3)}"));
    }

    /// <summary>At exit: the summary goes to the main log, and the file is finished.</summary>
    public static void Finish()
    {
        if (rows is null)
            return;
        foreach (var s in FrameStats.Summarize(steps))
            Log.Write($"frame log: {s}");
        rows.CompleteAdding();
        writer?.Join(TimeSpan.FromSeconds(2));
        rows = null;
    }
}

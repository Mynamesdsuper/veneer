using System.Windows.Threading;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// One call per DWM composition, on the UI thread, while anything is subscribed: the beat of Veneer's animations.
/// WPF's <c>CompositionTarget.Rendering</c> was tried first and does not beat evenly: when nothing in the window changes
/// (a slide only moves windows) it slowed to about 30 ms a step, and it left 20-35 ms gaps otherwise (frame log,
/// 2026-12-03). A background thread waits for each composition (<c>DwmFlush</c>) and posts one step; a step still
/// queued is never doubled. The thread runs only while something animates: an idle Veneer costs nothing.
/// </summary>
static class FrameTicker
{
    static readonly List<Action> subscribers = [];
    static Dispatcher? dispatcher;
    static int generation;
    static int pending;

    /// <summary>Call on the UI thread.</summary>
    public static void Add(Action tick)
    {
        subscribers.Add(tick);
        if (subscribers.Count > 1)
            return;
        dispatcher = Dispatcher.CurrentDispatcher;
        int mine = ++generation;
        new Thread(() => Run(mine)) { IsBackground = true, Name = "Veneer frame ticker" }.Start();
    }

    /// <summary>Call on the UI thread.</summary>
    public static void Remove(Action tick)
    {
        subscribers.Remove(tick);
        if (subscribers.Count == 0)
            generation++; // the running thread sees it and ends
    }

    static void Run(int mine)
    {
        while (Volatile.Read(ref generation) == mine)
        {
            if (!FrameClock.WaitForFrame())
                Thread.Sleep(6); // no DWM clock: about one 165 Hz frame
            if (Interlocked.Exchange(ref pending, 1) == 0)
                dispatcher!.BeginInvoke(Tick, DispatcherPriority.Render);
        }
    }

    static void Tick()
    {
        pending = 0;
        foreach (var tick in subscribers.ToArray())
            tick();
    }
}

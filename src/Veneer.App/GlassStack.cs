using System.Windows.Threading;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Glass on glass. A surface with the lens is left out of captures, or it would see itself, so the glass above it would
/// look straight through it. One that lies still under another therefore rests: its glass keeps its last picture, and it is
/// in captures again. All lenses of bars, docks and windows are here; on the UI thread.
/// </summary>
static class GlassStack
{
    static readonly List<ScreenLens> lenses = [];
    static bool pending;

    public static void Add(ScreenLens lens) => lenses.Add(lens);

    public static void Remove(ScreenLens lens)
    {
        if (lenses.Remove(lens))
            Check();
    }

    /// <summary>Something moved, came or went: look soon who is under whom.</summary>
    public static void Check()
    {
        if (pending)
            return;
        pending = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            pending = false;
            foreach (var lens in lenses.ToArray())
                lens.Rest(lens.Still && lenses.Exists(other => other != lens && other.Shown && Overlap(lens, other)
                    && DesktopOrder.IsAbove(other.Handle, lens.Handle)));
        }, DispatcherPriority.Input);
    }

    static bool Overlap(ScreenLens a, ScreenLens b) =>
        a.Area.Left < b.Area.Right && b.Area.Left < a.Area.Right && a.Area.Top < b.Area.Bottom && b.Area.Top < a.Area.Bottom;
}

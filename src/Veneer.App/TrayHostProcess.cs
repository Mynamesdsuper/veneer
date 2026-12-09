using System.Diagnostics;
using Veneer.Core;
using Veneer.Core.Tray;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// <c>Veneer.App.exe --tray-host &lt;veneer pid&gt; &lt;veneer message window&gt;</c>: a separate process (app bar
/// messages only work across processes) that owns the hidden <c>Shell_TrayWnd</c> and sends Veneer the icon list.
/// It ends with Veneer: it waits on Veneer's process handle, so a crash or a kill takes it down too. It also ends with
/// Explorer: a new Explorer that finds another <c>Shell_TrayWnd</c> does not announce <c>TaskbarCreated</c> (measured),
/// so Veneer would never hide the new taskbar and apps would never send their icons again.
/// </summary>
static class TrayHostProcess
{
    public const string Argument = "--tray-host";

    /// <summary>Exit code when Explorer ended: Veneer starts a new host once Explorer is back, and counts no crash.</summary>
    public const int ExplorerEnded = 2;
    const int CoalesceMs = 100; // apps change tooltips and icons in bursts: one update per burst

    public static int Run(int veneerPid, nint veneerWindow)
    {
        Process veneer;
        try
        {
            veneer = Process.GetProcessById(veneerPid);
        }
        catch (ArgumentException)
        {
            return 0; // Veneer is gone already
        }

        using (veneer)
        {
            object gate = new();
            IReadOnlyList<TrayEntry>? pending = null;
            TrayHostWindow? host = null;
            using var timer = new Timer(_ =>
            {
                IReadOnlyList<TrayEntry>? list;
                lock (gate)
                    (list, pending) = (pending, null);
                if (list is not null && !TrayActions.SendList(host!.Handle, veneerWindow, TrayWire.Encode(list)))
                    Log.Write("tray host: Veneer did not take the icon list");
            });
            // The small-icon size of the primary monitor, like the taskbar's notification area.
            int size = (int)Math.Round(16 * Monitors.Primary().Dpi / 96.0);
            using var window = host = new TrayHostWindow(size);
            window.Changed += list =>
            {
                lock (gate)
                {
                    if (pending is null)
                        timer.Change(CoalesceMs, Timeout.Infinite);
                    pending = list;
                }
            };
            try
            {
                window.Start();
            }
            catch (InvalidOperationException e)
            {
                Log.Write($"tray host: {e.Message}");
                Log.Flush();
                return 1;
            }

            Log.Write($"tray host started for Veneer {veneerPid}, small icons {size} px");
            bool explorerEnded = WaitForVeneerOrExplorer(veneer);
            Log.Write(explorerEnded ? "tray host: Explorer ended, leaving" : "tray host: Veneer ended, leaving");
            Log.Flush();
            return explorerEnded ? ExplorerEnded : 0;
        }
    }

    // Blocks on the two process handles (no polling). True when Explorer ended first.
    static bool WaitForVeneerOrExplorer(Process veneer)
    {
        using var ended = new ManualResetEventSlim();
        bool explorerEnded = false;
        veneer.EnableRaisingEvents = true;
        veneer.Exited += (_, _) => ended.Set();
        Process? explorer = null;
        try
        {
            explorer = Process.GetProcessById(TrayActions.ProcessOf(ExplorerTray.Find()));
            explorer.EnableRaisingEvents = true;
            explorer.Exited += (_, _) =>
            {
                explorerEnded = true;
                ended.Set();
            };
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Write($"tray host: Explorer not watched ({e.Message})");
        }

        using (explorer)
        {
            if (veneer.HasExited)
                return false;
            if (explorer?.HasExited == true)
                return true;
            ended.Wait();
            return explorerEnded && !veneer.HasExited;
        }
    }
}

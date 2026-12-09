using Veneer.Core;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Command line:
/// <code>
///   Veneer.App [--theme &lt;folder&gt;] [--variant &lt;name&gt;] [--overrides &lt;file&gt;] [--keep-taskbar] [--quit-after &lt;seconds&gt;] [--frame-log]
///   Veneer.App --restore-taskbar     give the taskbar back by hand and exit
///   Veneer.App --restore-windows-settings   put back the wallpaper, accent and light/dark Veneer changed
///   Veneer.App --watchdog &lt;pid&gt;     internal: started by Veneer itself
///   Veneer.App --finish-update &lt;pid&gt; &lt;folder&gt; [args]   internal: installs a downloaded update, see UpdateHelper
///   --self-test "&lt;steps&gt;"          debug builds only, see SelfTest
/// </code>
/// Without <c>--theme</c> the active profile decides the theme (the bundled <c>aqua</c> by default, or the built-in
/// fallback if it is missing). <c>--theme</c> is for development and tests: it turns profile switching off.
/// </summary>
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // The watchdog, its launcher and the update helper must not create any window: handle them before WPF starts.
        if (args.Length >= 3 && args[0] == UpdateHelper.Argument && int.TryParse(args[1], out int oldPid))
            return UpdateHelper.Run(oldPid, args[2], args[3..]);
        if (args.Length == 3 && args[0] == TrayHostProcess.Argument && int.TryParse(args[1], out int veneerPid) && long.TryParse(args[2], out long veneerWindow))
            return TrayHostProcess.Run(veneerPid, (nint)veneerWindow);
        if (args.Length == 2 && int.TryParse(args[1], out int pid))
        {
            if (args[0] == Watchdog.LaunchArgument)
                return Watchdog.Launch(pid);
            if (args[0] == Watchdog.Argument)
                return Watchdog.Run(pid, new Taskbar(), NoOtherInstance);
        }

        var taskbar = new Taskbar();
        if (args.Contains(Taskbar.SignInRestoreArgument))
        {
            // Started by the RunOnce safety net, at sign-in or when Explorer restarts. Windows consumed the entry:
            // with a Veneer still running, only put the entry back; otherwise restore.
            if (!NoOtherInstance())
                Taskbar.SetRunOnce(true);
            else
                taskbar.RestoreWhenShellReady("sign-in safety net", TimeSpan.FromSeconds(30));
            return 0;
        }

        if (args.Contains("--restore-windows-settings"))
            return new WindowsSettingsService().Restore() ? 0 : 1; // also in the Veneer menu

        if (args.Contains("--restore-taskbar"))
        {
            // Manual emergency command: restores even if a (hung) Veneer is still running.
            taskbar.RestoreWhenShellReady("command line", TimeSpan.FromSeconds(30));
            return 0;
        }

        // One Veneer at a time: two would fight over the taskbar state and reserve the bars twice.
        using var instance = new Mutex(initiallyOwned: true, InstanceMutex, out bool first);
        if (!first)
        {
            Log.Write("another Veneer is already running; exiting");
            return 0;
        }

        // A previous run died without giving the taskbar back (for example, both processes were killed).
        if (taskbar.IsHidden)
            taskbar.Restore("next start (dirty state)");

        var options = new Options(
            Value(args, "--theme"),
            Value(args, "--variant"),
            Value(args, "--overrides"),
            KeepTaskbar: args.Contains("--keep-taskbar"),
        FrameLog: args.Contains("--frame-log"),
            SelfTest: Value(args, "--self-test"),
            QuitAfter: double.TryParse(Value(args, "--quit-after"), System.Globalization.CultureInfo.InvariantCulture, out double s) && s is > 0 and <= 2_000_000 ? s : null); // DispatcherTimer caps at ~24 days
        DockWindow.Demo = args.Contains("--demo"); // screenshots for the public repository: no personal apps shown
        Log.Write($"start: {string.Join(' ', args)}");
        int code = new App(options, taskbar).Run();
        Log.Write("main returned");
        return code;
    }

    const string InstanceMutex = @"Local\Veneer.App";

    // For the watchdog: restore only if no other Veneer took over in the meantime (a new instance owns the state).
    static bool NoOtherInstance()
    {
        using var mutex = new Mutex(false, InstanceMutex);
        try
        {
            if (!mutex.WaitOne(0))
                return false;
        }
        catch (AbandonedMutexException)
        {
            // the dead main process still owned it: now we do, and nobody else is running
        }

        mutex.ReleaseMutex();
        return true;
    }

    static string? Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

sealed record Options(string? Theme, string? Variant, string? Overrides, bool KeepTaskbar, string? SelfTest, double? QuitAfter = null, bool FrameLog = false);

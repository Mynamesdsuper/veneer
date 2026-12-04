using System.Diagnostics;
using System.IO;
using Veneer.Core;
using Veneer.Core.Updates;

namespace Veneer.App;

/// <summary>
/// Installs a downloaded, signature-checked release. The running Veneer starts the NEW version's exe from its staging
/// folder with <see cref="Argument"/>, waits for <see cref="HelperReadyEvent"/>, and quits (the taskbar comes back
/// through the normal exit path). The helper then waits for that Veneer to end, swaps the install folder, starts the
/// new Veneer and waits for <see cref="StartedEvent"/>, which a Veneer sets once its surfaces are built. If that
/// never comes, the new files are removed and the old version is put back and started again. Creates no window.
/// </summary>
static class UpdateHelper
{
    public const string Argument = "--finish-update";
    public const string HelperReadyEvent = @"Local\Veneer.UpdateHelperReady";
    const string StartedEvent = @"Local\Veneer.UpdateStarted";

    static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(60), StartTimeout = TimeSpan.FromSeconds(90), BusyTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Body of the helper: <c>--finish-update &lt;pid&gt; &lt;install folder&gt; [arguments for the new Veneer]</c>.
    /// </summary>
    public static int Run(int pid, string installDir, string[] forward)
    {
        string exe = Path.Combine(installDir, UpdateInstall.ExeName);
        Log.Write($"update helper: installing {UpdateChecker.Current} into {installDir}");
        // Created before the new Veneer starts, so its signal cannot come too early to be seen.
        using var started = new EventWaitHandle(false, EventResetMode.ManualReset, StartedEvent);
        if (EventWaitHandle.TryOpenExisting(HelperReadyEvent, out var ready))
            using (ready)
                ready.Set();

        if (!WaitForExit(pid))
        {
            Log.Write("update helper: Veneer did not quit, the update is cancelled");
            return 1;
        }

        started.Reset(); // the old Veneer may have rebuilt its surfaces (and signalled) while it was quitting

        // The watchdog, an antivirus scan or an Explorer preview may hold a file for a moment: retry, then give up.
        if (Retry("move the old version aside", () => UpdateInstall.MoveAside(installDir)) is { } busy)
        {
            Log.Write($"update helper: could not install, the old version stays: {busy}");
            Start(exe, forward);
            return 1;
        }

        Process? process = null;
        try
        {
            UpdateInstall.CopyIn(AppContext.BaseDirectory, installDir);
            process = Start(exe, forward);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"update helper: could not copy the new version: {e.Message}");
        }

        return process is null ? PutBack(installDir, exe, forward, null) : AwaitStart(process, started, installDir, exe, forward);
    }

    static int AwaitStart(Process process, EventWaitHandle started, string installDir, string exe, string[] forward)
    {
        // Whichever comes first: the started signal, the new Veneer ending, or the time limit.
        var signalled = Task.Run(() => started.WaitOne(StartTimeout));
        Task.WaitAny(signalled, process.WaitForExitAsync());
        if (started.WaitOne(0))
        {
            Log.Write($"update helper: Veneer {UpdateChecker.Current} started");
            if (Retry("delete the old version", () => UpdateInstall.Commit(installDir)) is { } commitError)
                Log.Write($"update helper: the old version stays in {UpdateInstall.OldFolder(installDir)}: {commitError}");
            return 0;
        }

        Log.Write($"update helper: Veneer {UpdateChecker.Current} did not report a good start (it ended, or {StartTimeout.TotalSeconds:0} s passed)");
        return PutBack(installDir, exe, forward, process);
    }

    // The new version failed: end it if it still runs, put the old folder back and start the old Veneer.
    static int PutBack(string installDir, string exe, string[] forward, Process? process)
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill(); // its watchdog gives the taskbar back
                process.WaitForExit(10_000);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Write($"update helper: could not end the new Veneer: {e.Message}");
        }

        Log.Write("update helper: putting the old version back");
        if (Retry("put the old version back", () => UpdateInstall.Rollback(installDir)) is { } rollbackError)
        {
            Log.Write($"update helper: could not put the old version back; it is in {UpdateInstall.OldFolder(installDir)}: {rollbackError}");
            return 1;
        }

        Start(exe, forward);
        return 1;
    }

    /// <summary>Called by every Veneer once its surfaces are built: tells a waiting helper the update worked.</summary>
    public static void SignalStarted()
    {
#if DEBUG
        // Sandbox test of the way back: this version "crashes" before it reports a good start.
        if (Environment.GetEnvironmentVariable("VENEER_TEST_FAIL_START") == UpdateChecker.Current.ToString())
        {
            Log.Write("VENEER_TEST_FAIL_START: ending before the update is reported as started");
            Environment.Exit(3);
        }
#endif

        if (EventWaitHandle.TryOpenExisting(StartedEvent, out var started))
            using (started)
                started.Set();
    }

    static bool WaitForExit(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.WaitForExit(QuitTimeout);
        }
        catch (ArgumentException)
        {
            return true; // already gone
        }
    }

    static string? Retry(string what, Action action)
    {
        var until = DateTime.UtcNow + BusyTimeout;
        while (true)
        {
            try
            {
                action();
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (DateTime.UtcNow >= until)
                    return e.Message;
                Log.Write($"update helper: could not {what} yet ({e.Message}), retrying");
                Thread.Sleep(1000);
            }
        }
    }

    static Process? Start(string exe, string[] forward)
    {
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            foreach (string arg in forward)
                info.ArgumentList.Add(arg);
            return Process.Start(info);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            Log.Write($"update helper: could not start {exe}: {e.Message}");
            return null;
        }
    }
}

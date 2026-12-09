using Windows.Win32;
using Windows.Win32.Foundation;

namespace Veneer.Interop;

/// <summary>
/// Explorer's taskbar window. Veneer's tray host also owns a <c>Shell_TrayWnd</c> (first in z-order, so apps send it
/// their icons); everything that hides, restores or watches the real taskbar must find Explorer's, never the host's.
/// </summary>
public static class ExplorerTray
{
    /// <summary>
    /// The <c>Shell_TrayWnd</c> of the shell's process; without a shell window (Explorer restarting), the first one
    /// not owned by a Veneer.App.exe process. 0 when there is none.
    /// </summary>
    public static unsafe nint Find()
    {
        uint shellPid = 0;
        var shell = PInvoke.GetShellWindow();
        if (!shell.IsNull)
            PInvoke.GetWindowThreadProcessId(shell, &shellPid);

        HWND prev = default, fallback = default;
        while (!(prev = PInvoke.FindWindowEx(default, prev, "Shell_TrayWnd", null)).IsNull)
        {
            uint pid;
            PInvoke.GetWindowThreadProcessId(prev, &pid);
            if (shellPid != 0)
            {
                if (pid == shellPid)
                    return prev;
            }
            else if (fallback.IsNull && !IsVeneer(pid))
            {
                fallback = prev;
            }
        }

        return fallback;
    }

    static bool IsVeneer(uint pid) =>
        pid == Environment.ProcessId
        || string.Equals(WindowTools.ExePath(pid), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
}

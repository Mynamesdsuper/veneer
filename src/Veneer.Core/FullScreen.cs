namespace Veneer.Core;

/// <summary>Which "a full-screen app is in front" signals from Windows Veneer should act on.</summary>
public static class FullScreen
{
    // Screen capture overlays cover the whole screen for a moment, and Windows reports them as full-screen apps.
    static readonly HashSet<string> Overlays = new(StringComparer.OrdinalIgnoreCase)
    {
        "SnippingTool.exe",       // Snipping Tool (Win+Shift+S), window class XamlWindow
        "ScreenClippingHost.exe", // older Snip & Sketch overlay
    };

    // The desktop's windows and the taskbar: after "show desktop" Windows reports the desktop as a full-screen app.
    static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal) { "Progman", "WorkerW", "Shell_TrayWnd" };

    /// <summary>
    /// True when the window in front is not a game or video: it does not cover its screen (just after "show desktop"
    /// that is still the window just minimized), a capture overlay, the desktop, the taskbar, or one of Veneer's own
    /// windows (a click on the dock makes it the foreground one just before the desktop shows).
    /// </summary>
    public static bool Ignored(string? exePath, string className, string? ownExePath, bool coversScreen) =>
        !coversScreen
        || ShellClasses.Contains(className)
        || (exePath is not null && (Overlays.Contains(Path.GetFileName(exePath))
            || string.Equals(exePath, ownExePath, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Rebuilt bars and docks were not told what Windows reported meanwhile: what the window in front says instead. True:
    /// a full-screen app came. False: it is gone (<paramref name="hidden"/> surfaces come back). Null: leave them as they are.
    /// </summary>
    public static bool? AfterRebuild(bool hidden, string? exePath, string className, string? ownExePath, bool coversScreen, bool maximized)
    {
        if (!hidden)
            return !maximized && !Ignored(exePath, className, ownExePath, coversScreen) ? true : null;
        // A capture overlay or one of our own windows may stand over a game that is still there.
        if (className != "Progman" && className != "WorkerW" && Ignored(exePath, className, ownExePath, coversScreen: true))
            return null;
        return !coversScreen || className is "Progman" or "WorkerW" ? false : null;
    }
}

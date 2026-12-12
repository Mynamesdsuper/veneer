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

    // The desktop's windows: after "show desktop" Windows reports the desktop as a full-screen app.
    static readonly HashSet<string> DesktopClasses = new(StringComparer.Ordinal) { "Progman", "WorkerW" };

    /// <summary>
    /// True when the window in front is not a game or video: a capture overlay, the desktop, or one of Veneer's own
    /// windows (a click on the dock makes it the foreground one just before the desktop shows).
    /// </summary>
    public static bool Ignored(string? exePath, string className, string? ownExePath) =>
        DesktopClasses.Contains(className)
        || (exePath is not null && (Overlays.Contains(Path.GetFileName(exePath))
            || string.Equals(exePath, ownExePath, StringComparison.OrdinalIgnoreCase)));
}

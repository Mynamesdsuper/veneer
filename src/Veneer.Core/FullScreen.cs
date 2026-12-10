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

    /// <summary>True when the foreground exe is a capture overlay, not a game or video.</summary>
    public static bool IsOverlay(string? exePath) =>
        exePath is not null && Overlays.Contains(Path.GetFileName(exePath));
}

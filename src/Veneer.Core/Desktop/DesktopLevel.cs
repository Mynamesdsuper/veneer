namespace Veneer.Core.Desktop;

/// <summary>Where the desktop widgets sit: under every app window, or on top while the desktop is in front.</summary>
public enum DesktopLevel
{
    Rest,
    Raised,
}

public static class DesktopLevelRule
{
    /// <summary>The level for a new foreground window; null = no change.</summary>
    public static DesktopLevel? Decide(string foregroundClass, bool foregroundIsOwn, DesktopLevel current) =>
        foregroundClass is "Progman" or "WorkerW" ? DesktopLevel.Raised
        // Veneer's own bar, dock or menu must not lower the cards the user just uncovered.
        : foregroundIsOwn || foregroundClass.Length == 0 ? null
        : DesktopLevel.Rest;
}

namespace Veneer.Core.Tray;

public enum TrayClick
{
    Left,
    Right,
    Double,
}

/// <summary>
/// The messages a click on a notification-area icon sends to its app, as Explorer sends them (measured in spike 10a).
/// Version 4 apps get the position in wParam and the event plus the icon id in lParam, and a closing
/// NIN_SELECT (left) or WM_CONTEXTMENU (right); older apps get the id in wParam and the event in lParam.
/// </summary>
public static class TrayClicks
{
    const uint ButtonDown = 0x201, ButtonUp = 0x202, DoubleClick = 0x203, RightDown = 0x204, RightUp = 0x205;
    const uint Select = 0x400, ContextMenu = 0x7B;

    public static IReadOnlyList<(uint Message, nint WParam, nint LParam)> Messages(uint version, uint id, TrayClick click, int x, int y)
    {
        uint[] events = click switch
        {
            TrayClick.Left => [ButtonDown, ButtonUp],
            TrayClick.Double => [DoubleClick, ButtonUp],
            _ => [RightDown, RightUp],
        };
        if (version < 4)
            return [.. events.Select(m => (m, (nint)id, (nint)m))];
        events = [.. events, click == TrayClick.Right ? ContextMenu : Select];
        nint position = (nint)(uint)((x & 0xFFFF) | ((y & 0xFFFF) << 16));
        return [.. events.Select(m => (m, position, (nint)(m | (id << 16))))];
    }
}

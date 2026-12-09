namespace Veneer.Core.Tray;

/// <summary>
/// One app's notification-area icon. <see cref="IconPixels"/> is the small icon as BGRA rows, <see cref="IconSize"/>
/// pixels square; <see cref="IconChanged"/> is true while it differs from the first icon the app gave (an unread
/// count, a sync state): the panel then shows it next to the program's own icon.
/// </summary>
public sealed record TrayEntry(string Key, nint Window, uint Id, uint CallbackMessage, uint Version, string Tip,
    bool Hidden, int ProcessId, string? ExePath, string? Aumid, int IconSize, byte[]? IconPixels, bool IconChanged);

/// <summary>The icons apps have put in the notification area, kept the way the taskbar keeps them.</summary>
public sealed class TrayIcons
{
    readonly List<TrayEntry> entries = [];
    readonly Dictionary<string, byte[]> firstPixels = [];

    /// <summary>In the order the icons were added.</summary>
    public IReadOnlyList<TrayEntry> Entries => entries;

    /// <summary>
    /// Applies one call. The caller reads what needs the system first: the window's process, its exe and
    /// AppUserModelID, and the icon's pixels (null when this call brings no icon). True when the list changed.
    /// </summary>
    public bool Apply(TrayRequest r, int processId, string? exePath, string? aumid, byte[]? pixels, int size)
    {
        int at = entries.FindIndex(e => e.Key == r.Key);
        switch (r.Command)
        {
            case TrayCommand.Delete:
                firstPixels.Remove(r.Key);
                if (at < 0)
                    return false;
                entries.RemoveAt(at);
                return true;
            case TrayCommand.SetVersion:
                if (at < 0 || entries[at].Version == r.Version)
                    return false;
                entries[at] = entries[at] with { Version = r.Version };
                return true;
            case TrayCommand.Add or TrayCommand.Modify:
                break;
            default:
                return false;
        }

        // An app that missed our TaskbarCreated only sends modifies: those add the icon too.
        if (at < 0 && entries.Count >= TrayWire.MaxIcons)
            return false;
        var old = at >= 0 ? entries[at] : new TrayEntry(r.Key, 0, 0, 0, 0, "", false, 0, null, null, 0, null, false);
        var e = old;
        // GUID icons may send window 0 in later calls: keep the one we know.
        if (r.Window != 0)
            e = e with { Window = (nint)r.Window, Id = r.Id, ProcessId = processId, ExePath = exePath, Aumid = aumid };
        if ((r.Flags & 0x1) != 0)
            e = e with { CallbackMessage = r.CallbackMessage };
        if (r.Tip is not null)
            e = e with { Tip = r.Tip };
        if (r.Hidden is { } hidden)
            e = e with { Hidden = hidden };
        if (pixels is not null && !(old.IconPixels is { } current && current.AsSpan().SequenceEqual(pixels)))
        {
            if (!firstPixels.TryGetValue(r.Key, out var first))
                firstPixels[r.Key] = first = pixels;
            e = e with { IconPixels = pixels, IconSize = size, IconChanged = !first.AsSpan().SequenceEqual(pixels) };
        }

        if (at < 0)
        {
            entries.Add(e);
            return true;
        }

        entries[at] = e;
        return e != old;
    }

    /// <summary>Drops icons whose window is gone (the app died without deleting them). True when any went.</summary>
    public bool RemoveDead(Func<nint, bool> windowExists)
    {
        var dead = entries.Where(e => !windowExists(e.Window)).ToList();
        foreach (var e in dead)
        {
            entries.Remove(e);
            firstPixels.Remove(e.Key);
        }

        return dead.Count > 0;
    }
}

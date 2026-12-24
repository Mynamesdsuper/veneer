using System.Text.Json;

namespace Veneer.Core.Settings;

/// <summary>A registry value as it was: kind (<c>DWord</c>, <c>QWord</c>, <c>Binary</c>, <c>String</c>) and data, or missing.</summary>
public sealed record SavedValue(string Key, string Name, string? Kind, long? Number, string? Base64, string? Text)
{
    public bool Existed => Kind is not null;
}

public sealed record MonitorWallpaper(string MonitorId, string Path);

public sealed record WallpaperSnapshot(List<MonitorWallpaper> Monitors, int Position);

/// <summary><see cref="PreferenceStart"/>/<see cref="PreferenceAccent"/>: the uxtheme user color preference (COLORREF).</summary>
public sealed record AccentSnapshot(uint PreferenceStart, uint PreferenceAccent, List<SavedValue> Values);

public sealed record AppearanceSnapshot(List<SavedValue> Values);

/// <summary>
/// The Windows settings as they were before Veneer first changed them. Each part is captured right before its
/// setting is first changed, and again only when the user picked another value in Windows since, so it always holds the
/// user's own values. <see cref="WallpapersSet"/> and <see cref="AccentsSet"/> (what Veneer set) tell the two apart.
/// "Restore original Windows settings" writes them back and deletes the file.
/// </summary>
public sealed record WindowsSnapshot(WallpaperSnapshot? Wallpaper, AccentSnapshot? Accent, AppearanceSnapshot? Appearance)
{
    public const string FileName = "windows-settings.json";

    public static WindowsSnapshot Empty { get; } = new(null, null, null);

    public bool IsEmpty => Wallpaper is null && Accent is null && Appearance is null;

    /// <summary>Every wallpaper Veneer has set since the snapshot; null in a file from a version that did not keep them.</summary>
    public List<string>? WallpapersSet { get; init; }

    /// <summary>Every accent color (COLORREF) Veneer has set since the snapshot; null as above.</summary>
    public List<uint>? AccentsSet { get; init; }

    /// <summary>The snapshot to save before setting <paramref name="file"/> while Windows shows <paramref name="now"/>.</summary>
    public WindowsSnapshot BeforeWallpaper(WallpaperSnapshot now, string file) =>
        Wallpaper is null || IsUsersWallpaper(now)
            ? this with { Wallpaper = now, WallpapersSet = [file] }
            : this with { WallpapersSet = [.. (WallpapersSet ?? [.. now.Monitors.Select(m => m.Path)]).Append(file).Distinct(StringComparer.OrdinalIgnoreCase)] };

    /// <summary>
    /// True when the user picked what is on screen after Veneer's last change. In doubt false, so that the saved
    /// original is kept: only one monitor differs, no picture, or Windows' own copy of a picture.
    /// </summary>
    public bool IsUsersWallpaper(WallpaperSnapshot now)
    {
        string copies = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\");
        return Wallpaper is not null && WallpapersSet is { } set && now.Monitors.Count > 0 && now.Monitors.All(m =>
            m.Path.Length > 0 && !set.Contains(m.Path, StringComparer.OrdinalIgnoreCase) && !m.Path.StartsWith(copies, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The snapshot to save before setting <paramref name="color"/> while Windows uses <paramref name="now"/>.</summary>
    public WindowsSnapshot BeforeAccent(AccentSnapshot now, uint color) =>
        Accent is null || IsUsersAccent(now)
            ? this with { Accent = now, AccentsSet = [color] }
            : this with { AccentsSet = [.. (AccentsSet ?? [now.PreferenceAccent]).Append(color).Distinct()] };

    /// <summary>As <see cref="IsUsersWallpaper"/>. A color Windows takes from the wallpaper by itself is not the user's.</summary>
    public bool IsUsersAccent(AccentSnapshot now) =>
        Accent is not null && AccentsSet is { } set && !set.Contains(now.PreferenceAccent)
        && !now.Values.Any(v => v.Name == "AutoColorization" && v.Number is not (null or 0));

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public string Serialize() => JsonSerializer.Serialize(this, Options);

    /// <summary>The snapshot, or null when the text is missing or damaged (the caller must then not overwrite the file).</summary>
    public static WindowsSnapshot? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            return JsonSerializer.Deserialize<WindowsSnapshot>(text, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Veneer.Core.Tray;

/// <summary>The <c>NIM_</c> messages an app sends with <c>Shell_NotifyIcon</c>.</summary>
public enum TrayCommand : uint
{
    Add = 0,
    Modify = 1,
    Delete = 2,
    SetFocus = 3,
    SetVersion = 4,
}

/// <summary>
/// One <c>Shell_NotifyIcon</c> call as the taskbar receives it. Handles are 32-bit on the wire. Fields the call's
/// flags do not cover are null (or 0): the icon keeps what it had.
/// </summary>
public sealed record TrayRequest(TrayCommand Command, uint Window, uint Id, uint Flags, uint CallbackMessage,
    uint Icon, string? Tip, bool? Hidden, uint Version, Guid? Guid)
{
    /// <summary>The icon's identity: its GUID when it has one, otherwise window and id.</summary>
    public string Key => Guid is { } g ? g.ToString("D") : $"{Window:X}/{Id}";
}

/// <summary>
/// Reads the WM_COPYDATA payload (dwData 1) that <c>Shell_NotifyIcon</c> sends to <c>Shell_TrayWnd</c>. Layout measured
/// on build 26300 (spike 10a, docs/decisions.md). The data comes from any app: anything malformed gives null.
/// </summary>
public static class TrayPayload
{
    public const uint Signature = 0x34753423;

    const int Header = 8; // signature + NIM_ message
    const uint NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifState = 0x8, NifGuid = 0x20;
    const int TipChars = 128;

    public static TrayRequest? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < Header + 288 || U32(data, 0) != Signature)
            return null;
        uint nim = U32(data, 4);
        if (nim > (uint)TrayCommand.SetVersion)
            return null;
        var n = data[Header..];
        uint flags = U32(n, 12);
        if ((flags & NifGuid) != 0 && n.Length < 952)
            return null;
        var command = (TrayCommand)nim;
        if (command == TrayCommand.SetVersion && n.Length < 804)
            return null;

        bool? hidden = null;
        if ((flags & NifState) != 0 && (U32(n, 284) & 1) != 0)
            hidden = (U32(n, 280) & 1) != 0;
        return new TrayRequest(
            command,
            U32(n, 4),
            U32(n, 8),
            flags,
            (flags & NifMessage) != 0 ? U32(n, 16) : 0,
            (flags & NifIcon) != 0 ? U32(n, 20) : 0,
            (flags & NifTip) != 0 ? Text(n.Slice(24, TipChars * 2)) : null,
            hidden,
            command == TrayCommand.SetVersion ? U32(n, 800) : 0,
            (flags & NifGuid) != 0 ? new Guid(n.Slice(936, 16)) : null);
    }

    static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    static string Text(ReadOnlySpan<byte> bytes)
    {
        var chars = MemoryMarshal.Cast<byte, char>(bytes);
        int end = chars.IndexOf('\0');
        return new string(end < 0 ? chars : chars[..end]);
    }
}

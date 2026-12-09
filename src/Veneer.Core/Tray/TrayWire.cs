using System.Text;

namespace Veneer.Core.Tray;

/// <summary>
/// The icon list the tray host sends Veneer in a WM_COPYDATA (dwData <see cref="Kind"/>). Veneer reads it only from its
/// own host, but still checks every bound: anything out of range gives null.
/// </summary>
public static class TrayWire
{
    public const nint Kind = 0x56545259; // "VTRY"
    public const int MaxIcons = 256, MaxTip = 128, MaxPath = 1024, MaxIconSize = 64;
    const byte Format = 1;

    public static byte[] Encode(IReadOnlyList<TrayEntry> entries)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Format);
            var list = entries.Take(MaxIcons).ToList();
            w.Write(list.Count);
            foreach (var e in list)
            {
                Text(w, e.Key);
                w.Write((long)e.Window);
                w.Write(e.Id);
                w.Write(e.CallbackMessage);
                w.Write(e.Version);
                Text(w, e.Tip.Length > MaxTip ? e.Tip[..MaxTip] : e.Tip); // one long text must not lose the whole list
                w.Write(e.Hidden);
                w.Write(e.ProcessId);
                Text(w, e.ExePath?.Length > MaxPath ? null : e.ExePath);
                Text(w, e.Aumid?.Length > MaxPath ? null : e.Aumid);
                w.Write(e.IconSize);
                w.Write(e.IconPixels?.Length ?? -1);
                if (e.IconPixels is { } pixels)
                    w.Write(pixels);
                w.Write(e.IconChanged);
            }
        }

        return stream.ToArray();
    }

    public static IReadOnlyList<TrayEntry>? Decode(ReadOnlySpan<byte> data)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(data.ToArray()), Encoding.UTF8);
            if (r.ReadByte() != Format)
                return null;
            int count = r.ReadInt32();
            if (count is < 0 or > MaxIcons)
                return null;
            var list = new List<TrayEntry>(count);
            for (int i = 0; i < count; i++)
            {
                string? key = Text(r, MaxPath);
                nint window = (nint)r.ReadInt64();
                uint id = r.ReadUInt32(), callback = r.ReadUInt32(), version = r.ReadUInt32();
                string? tip = Text(r, MaxTip);
                bool hidden = r.ReadBoolean();
                int pid = r.ReadInt32();
                string? exe = Text(r, MaxPath), aumid = Text(r, MaxPath);
                int size = r.ReadInt32(), length = r.ReadInt32();
                if (key is null || tip is null || size is < 0 or > MaxIconSize || (length != -1 && length != size * size * 4))
                    return null;
                byte[]? pixels = length < 0 ? null : r.ReadBytes(length);
                if (pixels is not null && pixels.Length != length)
                    return null;
                list.Add(new TrayEntry(key, window, id, callback, version, tip, hidden, pid, exe, aumid, size, pixels, r.ReadBoolean()));
            }

            return r.BaseStream.Position == r.BaseStream.Length ? list : null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    static void Text(BinaryWriter w, string? s)
    {
        w.Write(s?.Length ?? -1);
        if (s is not null)
            w.Write(Encoding.Unicode.GetBytes(s));
    }

    // Null stands for both "no value" and "bad data": callers that need a value treat null as bad.
    static string? Text(BinaryReader r, int max)
    {
        int length = r.ReadInt32();
        if (length < 0 || length > max)
            return length == -1 ? null : throw new EndOfStreamException();
        var bytes = r.ReadBytes(length * 2);
        return bytes.Length == length * 2 ? Encoding.Unicode.GetString(bytes) : throw new EndOfStreamException();
    }
}

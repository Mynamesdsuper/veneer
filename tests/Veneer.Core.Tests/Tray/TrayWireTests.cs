using Veneer.Core.Tray;

namespace Veneer.Core.Tests.Tray;

public class TrayWireTests
{
    static TrayEntry Entry(int i = 1, int size = 2) => new($"key{i}", 0x60462 + i, 7, 0x8001, 4, "tip ü", false, 42, @"C:\a.exe", "App.Id",
        size, size == 0 ? null : Enumerable.Range(0, size * size * 4).Select(b => (byte)b).ToArray(), true);

    [Fact]
    public void Round_trip_keeps_every_field()
    {
        var e = Entry();
        var back = Assert.Single(TrayWire.Decode(TrayWire.Encode([e, Entry(2, 0) with { ExePath = null, Aumid = null }]))!.Take(1));
        Assert.Equal(e with { IconPixels = null }, back with { IconPixels = null });
        Assert.Equal(e.IconPixels, back.IconPixels);
        var second = TrayWire.Decode(TrayWire.Encode([Entry(2, 0) with { ExePath = null, Aumid = null }]))![0];
        Assert.Null(second.ExePath);
        Assert.Null(second.IconPixels);
    }

    [Fact]
    public void More_than_256_icons_are_cut() =>
        Assert.Equal(256, TrayWire.Decode(TrayWire.Encode(Enumerable.Range(0, 300).Select(i => Entry(i)).ToList()))!.Count);

    [Fact]
    public void Truncated_data_is_rejected()
    {
        var data = TrayWire.Encode([Entry()]);
        Assert.Null(TrayWire.Decode(data.AsSpan(0, data.Length - 3)));
        Assert.Null(TrayWire.Decode([]));
    }

    [Fact]
    public void Oversized_icon_is_rejected() =>
        Assert.Null(TrayWire.Decode(TrayWire.Encode([Entry(1, 65)])));

    [Fact]
    public void Pixel_count_must_match_the_size() =>
        Assert.Null(TrayWire.Decode(TrayWire.Encode([Entry() with { IconPixels = [1, 2, 3] }])));

    [Fact]
    public void Unknown_format_version_is_rejected()
    {
        var data = TrayWire.Encode([Entry()]);
        data[0] = 99;
        Assert.Null(TrayWire.Decode(data));
    }

    [Fact]
    public void Trailing_bytes_are_rejected()
    {
        var data = TrayWire.Encode([Entry()]);
        Assert.Null(TrayWire.Decode([.. data, 0]));
    }

    [Fact]
    public void Long_tip_is_cut_not_the_whole_list() =>
        Assert.Equal(TrayWire.MaxTip, TrayWire.Decode(TrayWire.Encode([Entry() with { Tip = new string('x', 300) }]))![0].Tip.Length);
}

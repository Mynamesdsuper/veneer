using Veneer.Core.Tray;
using static Veneer.Core.Tests.Tray.TrayPayloadTests;

namespace Veneer.Core.Tests.Tray;

public class TrayIconsTests
{
    static readonly Guid AppGuid = new("699e423d-73da-42ba-b94e-881ff8672467");

    static TrayRequest Req(uint nim, uint flags, uint window = 0x60462, string? tip = null, uint version = 0, Guid? guid = null, uint state = 0, uint mask = 0) =>
        TrayPayload.Parse(Payload(nim, flags, window: window, tip: tip, version: version, guid: guid, state: state, mask: mask))!;

    static bool Apply(TrayIcons icons, TrayRequest r, byte[]? pixels = null) => icons.Apply(r, 42, @"C:\app.exe", null, pixels, pixels is null ? 0 : 1);

    [Fact]
    public void Add_then_modify_updates_tip()
    {
        var icons = new TrayIcons();
        Assert.True(Apply(icons, Req(0, 0x5, tip: "one")));
        Assert.True(Apply(icons, Req(1, 0x4, tip: "two")));
        var e = Assert.Single(icons.Entries);
        Assert.Equal("two", e.Tip);
        Assert.Equal(0x8001u, e.CallbackMessage);
        Assert.Equal(42, e.ProcessId);
        Assert.Equal(@"C:\app.exe", e.ExePath);
    }

    [Fact]
    public void Delete_removes()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0x5, tip: "one"));
        Assert.True(Apply(icons, Req(2, 0)));
        Assert.Empty(icons.Entries);
    }

    [Fact]
    public void Later_call_with_window_0_keeps_the_window()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0x25, guid: AppGuid));
        Apply(icons, Req(1, 0x24, window: 0, tip: "new", guid: AppGuid));
        var e = Assert.Single(icons.Entries);
        Assert.Equal((nint)0x60462, e.Window);
        Assert.Equal("new", e.Tip);
    }

    [Fact]
    public void Set_version_is_kept()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0x5));
        Apply(icons, Req(4, 0, version: 4));
        Assert.Equal(4u, icons.Entries[0].Version);
    }

    [Fact]
    public void Hidden_state_is_kept()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0xD, state: 1, mask: 1));
        Assert.True(icons.Entries[0].Hidden);
    }

    [Fact]
    public void Same_pixels_again_is_not_a_change()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0x7), [1, 2, 3, 4]);
        Assert.False(Apply(icons, Req(1, 0x2), [1, 2, 3, 4]));
        Assert.False(icons.Entries[0].IconChanged);
    }

    [Fact]
    public void Different_pixels_mark_the_icon_changed()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0x7), [1, 2, 3, 4]);
        Assert.True(Apply(icons, Req(1, 0x2), [9, 9, 9, 9]));
        Assert.True(icons.Entries[0].IconChanged);
        Assert.Equal(new byte[] { 9, 9, 9, 9 }, icons.Entries[0].IconPixels);
        Apply(icons, Req(1, 0x2), [1, 2, 3, 4]); // back to the first icon
        Assert.False(icons.Entries[0].IconChanged);
    }

    [Fact]
    public void Entries_of_dead_windows_are_removed()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0x5, window: 0x111));
        Apply(icons, Req(0, 0x5, window: 0x222));
        Assert.True(icons.RemoveDead(w => w == 0x222));
        Assert.Equal((nint)0x222, Assert.Single(icons.Entries).Window);
        Assert.False(icons.RemoveDead(w => w == 0x222));
    }

    [Fact]
    public void Modify_for_an_unknown_key_adds_it()
    {
        var icons = new TrayIcons();
        Assert.True(Apply(icons, Req(1, 0x5, tip: "late")));
        Assert.Equal("late", Assert.Single(icons.Entries).Tip);
    }

    [Fact]
    public void Entries_keep_the_order_they_were_added()
    {
        var icons = new TrayIcons();
        Apply(icons, Req(0, 0x5, window: 0x3));
        Apply(icons, Req(0, 0x5, window: 0x1));
        Apply(icons, Req(1, 0x4, window: 0x3, tip: "x"));
        Assert.Equal([(nint)0x3, 0x1], icons.Entries.Select(e => e.Window));
    }

    [Fact]
    public void No_more_than_256_icons()
    {
        var icons = new TrayIcons();
        for (uint i = 1; i <= 300; i++)
            Apply(icons, Req(0, 0x5, window: i));
        Assert.Equal(TrayWire.MaxIcons, icons.Entries.Count);
    }
}

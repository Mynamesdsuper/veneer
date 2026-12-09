using Veneer.Core.Tray;

namespace Veneer.Core.Tests.Tray;

// Sequences measured against Explorer in spike 10a (docs/decisions.md).
public class TrayClicksTests
{
    [Fact]
    public void Version_4_left_click_ends_with_select() =>
        Assert.Equal(
            [(0x201u, (nint)0x0390064E, (nint)0x10201), (0x202u, 0x0390064E, 0x10202), (0x400u, 0x0390064E, 0x10400)],
            TrayClicks.Messages(4, 1, TrayClick.Left, 0x64E, 0x390));

    [Fact]
    public void Version_0_left_click_carries_the_id() =>
        Assert.Equal([(0x201u, (nint)1, (nint)0x201), (0x202u, 1, 0x202)], TrayClicks.Messages(0, 1, TrayClick.Left, 9, 9));

    [Fact]
    public void Version_0_right_click() =>
        Assert.Equal([(0x204u, (nint)1, (nint)0x204), (0x205u, 1, 0x205)], TrayClicks.Messages(0, 1, TrayClick.Right, 9, 9));

    [Fact]
    public void Version_4_right_click_ends_with_context_menu() =>
        Assert.Equal([(0x204u, (nint)0x00090009, (nint)0x20204), (0x205u, 0x00090009, 0x20205), (0x7Bu, 0x00090009, 0x2007B)],
            TrayClicks.Messages(4, 2, TrayClick.Right, 9, 9));

    [Fact]
    public void Version_0_double_click() =>
        Assert.Equal([(0x203u, (nint)1, (nint)0x203), (0x202u, 1, 0x202)], TrayClicks.Messages(0, 1, TrayClick.Double, 9, 9));

    [Fact]
    public void Version_4_double_click_ends_with_select() =>
        Assert.Equal([(0x203u, (nint)0x00090009, (nint)0x10203), (0x202u, 0x00090009, 0x10202), (0x400u, 0x00090009, 0x10400)],
            TrayClicks.Messages(4, 1, TrayClick.Double, 9, 9));

    [Fact]
    public void Negative_coordinates_keep_16_bits_each() =>
        Assert.Equal((nint)0x0005FFF6, TrayClicks.Messages(4, 1, TrayClick.Left, -10, 5)[0].WParam);
}

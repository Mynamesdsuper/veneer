using Veneer.Core.Desktop;

namespace Veneer.Core.Tests.Desktop;

public class DesktopLevelTests
{
    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    public void Desktop_in_front_raises(string cls) =>
        Assert.Equal(DesktopLevel.Raised, DesktopLevelRule.Decide(cls, false, DesktopLevel.Rest));

    [Fact]
    public void Own_window_in_front_changes_nothing() =>
        Assert.Null(DesktopLevelRule.Decide("HwndWrapper[Veneer]", true, DesktopLevel.Raised));

    [Fact]
    public void Other_app_in_front_rests() =>
        Assert.Equal(DesktopLevel.Rest, DesktopLevelRule.Decide("Notepad", false, DesktopLevel.Raised));

    [Fact]
    public void Empty_class_changes_nothing() =>
        Assert.Null(DesktopLevelRule.Decide("", false, DesktopLevel.Raised));
}

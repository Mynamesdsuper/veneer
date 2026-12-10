using Veneer.Core;
using Xunit;

namespace Veneer.Core.Tests;

public class FullScreenTests
{
    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.ScreenSketch_11.2609.15.0_x64__8wekyb3d8bbwe\SnippingTool\SnippingTool.exe", true)]
    [InlineData(@"C:\Windows\SystemApps\ScreenClippingHost.exe", true)]
    [InlineData(@"C:\Games\snippingtool.EXE", true)]
    [InlineData(@"C:\Games\Rayman\Rayman.exe", false)]
    [InlineData(null, false)]
    public void Only_capture_overlays_are_ignored(string? exe, bool overlay) =>
        Assert.Equal(overlay, FullScreen.IsOverlay(exe));
}

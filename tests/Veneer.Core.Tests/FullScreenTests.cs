using Veneer.Core;
using Xunit;

namespace Veneer.Core.Tests;

public class FullScreenTests
{
    const string Own = @"C:\Users\me\Veneer\Veneer.App.exe";

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Microsoft.ScreenSketch_11.2609.15.0_x64__8wekyb3d8bbwe\SnippingTool\SnippingTool.exe", "XamlWindow", true)]
    [InlineData(@"C:\Windows\SystemApps\ScreenClippingHost.exe", "Windows.UI.Core.CoreWindow", true)]
    [InlineData(@"C:\Games\snippingtool.EXE", "x", true)]
    [InlineData(@"C:\Windows\explorer.exe", "Progman", true)]
    [InlineData(@"C:\Windows\explorer.exe", "WorkerW", true)]
    [InlineData(@"c:\users\me\veneer\veneer.app.exe", "HwndWrapper[Veneer.App;;1]", true)]
    [InlineData(null, "Progman", true)]
    [InlineData(@"C:\Games\Rayman\Rayman.exe", "Rayman", false)]
    [InlineData(@"C:\Windows\explorer.exe", "CabinetWClass", false)]
    [InlineData(null, "", false)]
    public void Only_windows_that_are_not_full_screen_apps_are_ignored(string? exe, string className, bool ignored) =>
        Assert.Equal(ignored, FullScreen.Ignored(exe, className, Own));
}

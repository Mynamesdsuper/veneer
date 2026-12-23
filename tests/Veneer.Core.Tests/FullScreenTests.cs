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
    [InlineData(@"C:\Windows\explorer.exe", "Shell_TrayWnd", true)]
    public void Only_windows_that_are_not_full_screen_apps_are_ignored(string? exe, string className, bool ignored) =>
        Assert.Equal(ignored, FullScreen.Ignored(exe, className, Own, coversScreen: true));

    [Fact] // seen live: Terminal, just minimized by "show desktop", hid the bars for 7-13 s
    public void A_window_that_does_not_cover_its_screen_is_ignored() =>
        Assert.True(FullScreen.Ignored(@"C:\Program Files\WindowsApps\WindowsTerminal.exe", "CASCADIA_HOSTING_WINDOW_CLASS", Own, coversScreen: false));
}

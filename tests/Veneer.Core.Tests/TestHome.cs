using System.Runtime.CompilerServices;

namespace Veneer.Core.Tests;

/// <summary>
/// Points <c>VENEER_HOME</c> at a throwaway folder before any test touches <see cref="AppPaths"/>, so tests never
/// write into the author's real <c>%APPDATA%\Veneer</c> (the log, above all).
/// </summary>
static class TestHome
{
    [ModuleInitializer]
    internal static void Init()
    {
        var home = Path.Combine(Path.GetTempPath(), "veneer-tests-" + Environment.ProcessId);
        Environment.SetEnvironmentVariable("VENEER_HOME", home);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            Log.Flush();
            try { Directory.Delete(home, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        };
    }
}

public class TestHomeTests
{
    [Fact]
    public void Tests_never_use_the_real_app_data_folder() =>
        Assert.StartsWith(Path.GetTempPath(), AppPaths.Root, StringComparison.OrdinalIgnoreCase);
}

using Veneer.Core.Profiles;

namespace Veneer.Core.Tests.Profiles;

public class ProfileStoreTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "veneer-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Weather_and_grid_settings_default_off_and_round_trip()
    {
        var store = new ProfileStore(dir);
        Assert.False(store.WeatherEnabled);
        Assert.False(store.DesktopGrid);

        store.WeatherEnabled = true;
        store.DesktopGrid = true;

        Assert.True(new ProfileStore(dir).WeatherEnabled);
        Assert.True(new ProfileStore(dir).DesktopGrid);
        Assert.False(new ProfileStore(dir).CheckForUpdates);
    }
}

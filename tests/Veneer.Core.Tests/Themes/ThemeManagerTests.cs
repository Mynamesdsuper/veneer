using Veneer.Core.Themes;

namespace Veneer.Core.Tests.Themes;

public class ThemeManagerTests
{
    [Fact]
    public void Starts_with_the_built_in_theme()
    {
        using var m = new ThemeManager();
        Assert.Same(BuiltInTheme.Theme, m.Current);
        Assert.Null(m.Reload());
    }

    [Fact]
    public void Failed_load_keeps_the_previous_theme()
    {
        using var good = new TempTheme();
        using var bad = new TempTheme("{ broken");
        using var m = new ThemeManager();

        Assert.True(m.Apply(good.Root).Success);
        var r = m.Apply(bad.Root);

        Assert.False(r.Success);
        Assert.Equal("com.example.sample", m.Current.Id);
        Assert.Same(r, m.LastResult);
    }

    [Fact]
    public void After_dispose_nothing_reloads_and_apply_refuses()
    {
        using var t = new TempTheme();
        var m = new ThemeManager(TimeSpan.FromMilliseconds(10));
        m.Apply(t.Root);
        int loads = 0;
        m.Loaded += _ => loads++;

        m.Dispose();
        m.Dispose(); // twice is fine
        t.Write("theme.json", TempTheme.Sample); // a change after Dispose must not reload or throw

        Thread.Sleep(200);
        Assert.Null(m.Reload());
        Assert.Equal(0, loads);
        Assert.Throws<ObjectDisposedException>(() => m.Apply(t.Root));
    }

    [Fact]
    public void An_empty_overrides_path_does_not_throw()
    {
        using var t = new TempTheme();
        using var m = new ThemeManager();

        var r = m.Apply(t.Root, overridesPath: "");

        Assert.True(r.Success);
        Assert.Contains(r.Warnings, w => w.Path == "overrides");
    }

    [Fact]
    public async Task Edited_theme_reloads_by_itself()
    {
        using var t = new TempTheme();
        using var m = new ThemeManager(TimeSpan.FromMilliseconds(50));
        var reloaded = new TaskCompletionSource<ThemeLoadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        m.Apply(t.Root);
        m.Loaded += r => { if (r.Theme?.Name == "Edited") reloaded.TrySetResult(r); };

        t.Write("theme.json", TempTheme.Sample.Replace("\"name\": \"Sample\"", "\"name\": \"Edited\""));

        var result = await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(result.Success);
        Assert.Equal("Edited", m.Current.Name);
    }

    // Installing a newer version puts another folder in its place: the watcher would stay with the old one.
    [Fact]
    public async Task A_theme_whose_folder_was_replaced_is_still_watched()
    {
        using var t = new TempTheme();
        using var newer = new TempTheme();
        using var m = new ThemeManager(TimeSpan.FromMilliseconds(50));
        var reloaded = new TaskCompletionSource<ThemeLoadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        m.Apply(t.Root);
        string old = t.Root + ".old";
        Directory.Move(t.Root, old);
        Directory.Move(newer.Root, t.Root);
        Directory.CreateDirectory(newer.Root); // for its Dispose
        Directory.Delete(old, recursive: true);
        await Task.Delay(300); // the old folder's own events

        m.Reload();
        m.Loaded += r => { if (r.Theme?.Name == "Edited") reloaded.TrySetResult(r); };
        t.Write("theme.json", TempTheme.Sample.Replace("\"name\": \"Sample\"", "\"name\": \"Edited\""));

        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Edited_overrides_reload_by_itself()
    {
        using var t = new TempTheme();
        string overrides = t.Write("../" + Path.GetFileName(t.Root) + "-user/overrides.json", "{}");
        using var m = new ThemeManager(TimeSpan.FromMilliseconds(50));
        var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        m.Apply(t.Root, overridesPath: overrides);
        m.Loaded += r => { if (r.Theme?.Surfaces[1] is DockSurface { IconSize: 64 }) reloaded.TrySetResult(); };

        File.WriteAllText(overrides, """{ "surfaces": [ { "id": "dock", "iconSize": 64 } ] }""");

        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Directory.Delete(Path.GetDirectoryName(overrides)!, recursive: true);
    }
}

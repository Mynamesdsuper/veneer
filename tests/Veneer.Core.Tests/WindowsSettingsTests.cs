using Veneer.Core.Settings;
using Veneer.Core.Themes;

namespace Veneer.Core.Tests;

public class WindowsSettingsTests
{
    [Fact]
    public void Missing_preferences_mean_everything_from_the_theme()
    {
        var warnings = new List<string>();
        Assert.Equal(new WindowsPreferences(), WindowsPreferences.Parse(null, warnings));
        Assert.Equal(new WindowsPreferences(SettingSource.Theme, SettingSource.Theme, AppearanceChoice.Theme), WindowsPreferences.Parse("{}", warnings));
        Assert.Empty(warnings);
    }

    [Fact]
    public void Preferences_round_trip_and_read_any_case()
    {
        var prefs = new WindowsPreferences(SettingSource.System, SettingSource.Theme, AppearanceChoice.Dark);
        var warnings = new List<string>();

        Assert.Equal(prefs, WindowsPreferences.Parse(prefs.Serialize(), warnings));
        Assert.Equal(AppearanceChoice.System, WindowsPreferences.Parse("""{ "appearance": "SYSTEM" }""", warnings).Appearance);
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("""{ "wallpaper": "blue", "accent": "system" }""")]
    [InlineData("""{ "wallpaper": 1, "accent": "system" }""")]
    [InlineData("""{ "wallpaper": "1", "accent": "system" }""")]
    public void A_bad_value_falls_back_alone(string json)
    {
        var warnings = new List<string>();
        var prefs = WindowsPreferences.Parse(json, warnings);

        Assert.Equal(SettingSource.Theme, prefs.Wallpaper);
        Assert.Equal(SettingSource.System, prefs.Accent); // the valid value is kept
        Assert.Contains("wallpaper", Assert.Single(warnings));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("[]")]
    public void A_broken_file_gives_the_defaults(string json)
    {
        var warnings = new List<string>();
        Assert.Equal(new WindowsPreferences(), WindowsPreferences.Parse(json, warnings));
        Assert.Single(warnings);
    }

    [Theory]
    [InlineData(null, AppearanceChoice.Theme, null)]
    [InlineData(Appearance.Dark, AppearanceChoice.Theme, true)]
    [InlineData(Appearance.Light, AppearanceChoice.Theme, false)]
    [InlineData(Appearance.System, AppearanceChoice.Theme, null)]
    [InlineData(Appearance.Dark, AppearanceChoice.Light, false)]
    [InlineData(Appearance.Light, AppearanceChoice.Dark, true)]
    [InlineData(Appearance.Dark, AppearanceChoice.System, null)]
    public void Desired_dark_mode(Appearance? theme, AppearanceChoice choice, bool? expected) =>
        Assert.Equal(expected, WindowsSettingsPlan.DesiredDark(theme, choice));

    [Theory]
    [InlineData(true, false, "dark")]
    [InlineData(false, true, "light")]
    [InlineData(null, true, "dark")]
    [InlineData(null, false, "light")]
    public void Variant_follows_the_mode_veneer_sets_or_windows(bool? desired, bool windowsDark, string expected) =>
        Assert.Equal(expected, WindowsSettingsPlan.Variant(desired, windowsDark));

    [Fact]
    public void Plan_takes_only_what_comes_from_the_theme()
    {
        using var t = new Themes.TempTheme();
        var theme = ThemeLoader.Load(t.Root).Theme!;

        var all = WindowsSettingsPlan.For(theme, new WindowsPreferences());
        Assert.EndsWith("wallpaper.jpg", all.Wallpaper);
        Assert.Equal(new ThemeColor(0xFF, 0x0A, 0x84, 0xFF), all.Accent);
        Assert.False(all.Dark); // the sample theme says "light"

        var none = WindowsSettingsPlan.For(theme, new WindowsPreferences(SettingSource.System, SettingSource.System, AppearanceChoice.System));
        Assert.Equal(new WindowsPlan(null, null, null), none);
    }

    [Fact]
    public void Snapshot_round_trips_with_missing_values()
    {
        var snapshot = new WindowsSnapshot(
            new WallpaperSnapshot([new MonitorWallpaper(@"\\?\DISPLAY#1", @"C:\Users\x\Pictures\a.jpg")], 4),
            new AccentSnapshot(0xFFA73A8E, 0xFFC14DA9,
            [
                new SavedValue(@"Software\Microsoft\Windows\DWM", "AccentColor", "DWord", -4108887, null, null),
                new SavedValue(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette", "Binary", null, "AQID", null),
                new SavedValue(@"Control Panel\Desktop", "AutoColorization", null, null, null, null),
            ]),
            null);

        var back = WindowsSnapshot.Parse(snapshot.Serialize())!;

        Assert.Equal(snapshot.Wallpaper!.Monitors, back.Wallpaper!.Monitors);
        Assert.Equal(snapshot.Accent!.Values, back.Accent!.Values);
        Assert.False(back.Accent.Values[2].Existed);
        Assert.Null(back.Appearance);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ \"Wallpaper\": ")]
    [InlineData("{ \"Wallpaper\": 3 }")]
    public void A_damaged_snapshot_reads_as_null(string? text) => Assert.Null(WindowsSnapshot.Parse(text));

    static WallpaperSnapshot Shows(params string[] files) => new([.. files.Select((f, i) => new MonitorWallpaper($"m{i}", f))], 4);

    static AccentSnapshot Accent(uint color, bool automatic = false) =>
        new(0, color, [new SavedValue(@"Control Panel\Desktop", "AutoColorization", "DWord", automatic ? 1 : 0, null, null)]);

    [Fact]
    public void The_first_change_saves_the_users_own_wallpaper_and_later_themes_do_not()
    {
        var s = WindowsSnapshot.Empty.BeforeWallpaper(Shows("mine.jpg"), "a.jpg");
        Assert.Equal("mine.jpg", s.Wallpaper!.Monitors[0].Path);

        s = WindowsSnapshot.Parse(s.BeforeWallpaper(Shows("A.jpg"), "b.jpg").Serialize())!;
        Assert.Equal("mine.jpg", s.Wallpaper!.Monitors[0].Path);
        Assert.False(s.IsUsersWallpaper(Shows("a.jpg"))); // stopped between saving and changing: still Veneer's
        Assert.False(s.IsUsersWallpaper(Shows("b.jpg", "b.jpg")));
    }

    [Fact]
    public void A_wallpaper_picked_while_a_theme_is_on_becomes_the_one_to_give_back()
    {
        var s = WindowsSnapshot.Empty.BeforeWallpaper(Shows("old.jpg"), "theme.jpg");
        Assert.True(s.IsUsersWallpaper(Shows("new.jpg")));

        s = s.BeforeWallpaper(Shows("new.jpg"), "theme.jpg");
        Assert.Equal("new.jpg", s.Wallpaper!.Monitors[0].Path);
        Assert.False(s.IsUsersWallpaper(Shows("theme.jpg")));
    }

    [Fact]
    public void When_in_doubt_the_saved_wallpaper_stays()
    {
        var s = WindowsSnapshot.Empty.BeforeWallpaper(Shows("mine.jpg"), "theme.jpg");
        Assert.False(s.IsUsersWallpaper(Shows("new.jpg", "theme.jpg"))); // one monitor only
        Assert.False(s.IsUsersWallpaper(Shows("")));
        Assert.False(s.IsUsersWallpaper(Shows()));
        string copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        Assert.False(s.IsUsersWallpaper(Shows(copy))); // Windows' own copy of whatever was set

        // A file from an earlier Veneer does not say what was set: what is on screen counts as Veneer's.
        var old = new WindowsSnapshot(Shows("mine.jpg"), Accent(1), null);
        Assert.False(old.IsUsersWallpaper(Shows("x.jpg")));
        Assert.False(old.IsUsersAccent(Accent(2)));
        old = old.BeforeWallpaper(Shows("x.jpg"), "y.jpg").BeforeAccent(Accent(2), 3);
        Assert.Equal("mine.jpg", old.Wallpaper!.Monitors[0].Path);
        Assert.Equal(1u, old.Accent!.PreferenceAccent);
        Assert.False(old.IsUsersWallpaper(Shows("x.jpg")));
        Assert.False(old.IsUsersAccent(Accent(2)));
        Assert.True(old.IsUsersWallpaper(Shows("z.jpg")));
    }

    [Fact]
    public void An_accent_picked_while_a_theme_is_on_becomes_the_one_to_give_back()
    {
        var s = WindowsSnapshot.Empty.BeforeAccent(Accent(1), 10);
        s = s.BeforeAccent(Accent(10), 11);
        Assert.Equal(1u, s.Accent!.PreferenceAccent);
        Assert.False(s.IsUsersAccent(Accent(20, automatic: true))); // Windows took it from the theme's wallpaper
        Assert.True(s.IsUsersAccent(Accent(20)));
        Assert.Equal(20u, s.BeforeAccent(Accent(20), 11).Accent!.PreferenceAccent);
    }
}

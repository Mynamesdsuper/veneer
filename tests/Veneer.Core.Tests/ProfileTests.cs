using Veneer.Core.Identity;
using Veneer.Core.Settings;
using Veneer.Core.Profiles;
using Veneer.Core.Themes;

namespace Veneer.Core.Tests;

public class ProfileTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "veneer-tests", Guid.NewGuid().ToString("N"));

    ProfileStore Store => new(dir);

    public void Dispose()
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }

    [Theory]
    [InlineData("Work")]
    [InlineData("Gaming 2")]
    [InlineData("été")]
    public void Accepts_plain_folder_names(string name) => Assert.Null(FolderName.Problem(name));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData(@"..\x")]
    [InlineData("a/b")]
    [InlineData(@"C:\x")]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("name.")]
    [InlineData(" name")]
    [InlineData("a*b")]
    public void Rejects_paths_and_names_windows_refuses(string name) => Assert.NotNull(FolderName.Problem(name));

    [Fact]
    public void Rejects_too_long_names() => Assert.NotNull(FolderName.Problem(new string('a', FolderName.MaxLength + 1)));

    [Fact]
    public void Default_exists_and_is_active_on_a_new_install()
    {
        Assert.Equal(["default"], Store.Names());
        Assert.Equal("default", Store.Active);
    }

    [Fact]
    public void Profile_file_round_trips_and_bad_values_fall_back()
    {
        var warnings = new List<string>();
        Assert.Equal("mytheme", Profile.Parse(new Profile("mytheme").Serialize(), warnings).Theme);
        Assert.Empty(warnings);

        Assert.Equal(Profile.DefaultTheme, Profile.Parse("""{ "theme": "..\\..\\evil" }""", warnings).Theme);
        Assert.Equal(Profile.DefaultTheme, Profile.Parse("""{ "theme": 3 }""", warnings).Theme);
        Assert.Equal(Profile.DefaultTheme, Profile.Parse("not json", warnings).Theme);
        Assert.Equal(Profile.DefaultTheme, Profile.Parse(null, warnings).Theme);
        Assert.Equal(3, warnings.Count);
    }

    [Fact]
    public void Create_switch_and_next()
    {
        Assert.Null(Store.Create("Work"));
        Assert.NotNull(Store.Create("work")); // names are case-insensitive, like folders
        Assert.Equal(["default", "Work"], Store.Names());

        Store.SetActive("work");
        Assert.Equal("Work", Store.Active); // the spelling on disk
        Assert.Equal("default", Store.Next("Work"));
        Assert.Equal("Work", Store.Next("default"));
    }

    [Fact]
    public void Active_falls_back_to_default_when_its_folder_is_gone_or_the_file_is_bad()
    {
        Store.Create("Work");
        Store.SetActive("Work");
        Directory.Delete(Store.Folder("Work"), recursive: true);
        Assert.Equal("default", Store.Active);

        File.WriteAllText(Path.Combine(dir, ProfileStore.SettingsFileName), "{ broken");
        Assert.Equal("default", Store.Active);
    }

    [Fact]
    public void Pin_import_flag_and_active_profile_share_the_settings_file()
    {
        Assert.False(Store.PinImportOffered);
        Store.Create("Work");
        Store.SetActive("Work");
        Store.PinImportOffered = true;
        Assert.True(Store.PinImportOffered);
        Assert.Equal("Work", Store.Active);

        Store.SetActive("default");
        Assert.True(Store.PinImportOffered); // switching profiles keeps the flag

        File.WriteAllText(Path.Combine(dir, ProfileStore.SettingsFileName), "{ broken");
        Assert.False(Store.PinImportOffered);
    }

    [Fact]
    public void Lens_starts_on_widgets_only()
    {
        Assert.Equal(new GlassSwitches(Widgets: true, Bars: false, Dock: false), Store.GlassSwitches);
        Assert.Equal(GlassSwitches.Default, Store.GlassSwitches);
    }

    [Fact]
    public void Lens_switches_round_trip_and_keep_the_other_settings()
    {
        Store.IdentityTone = IdentityTone.Mist;
        foreach (var value in new[] { GlassSwitches.AllOn, GlassSwitches.AllOff, new(false, true, false), new(true, false, true), new(false, false, false, Windows: true) })
        {
            Store.GlassSwitches = value;
            Assert.Equal(value, Store.GlassSwitches);
        }

        Assert.Equal(IdentityTone.Mist, Store.IdentityTone);
    }

    [Theory]
    [InlineData("""{ "lens": 5 }""", true, false, false)]
    [InlineData("""{ "lens": { "bars": "yes", "dock": true } }""", true, false, true)]
    [InlineData("""{ "lens": { "widgets": false, "bars": null } }""", false, false, false)]
    public void Lens_ignores_wrongly_typed_switches(string json, bool widgets, bool bars, bool dock)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), json);
        Assert.Equal(new GlassSwitches(widgets, bars, dock), Store.GlassSwitches);
    }

    [Fact]
    public void Identity_defaults_to_tone_and_sage()
    {
        Assert.Equal(IdentityStyle.Tone, Store.IdentityStyle);
        Assert.Equal(IdentityTone.Sage, Store.IdentityTone);
    }

    [Fact]
    public void Identity_round_trips()
    {
        foreach (var style in Enum.GetValues<IdentityStyle>())
        {
            Store.IdentityStyle = style;
            Assert.Equal(style, Store.IdentityStyle);
        }

        foreach (var tone in Enum.GetValues<IdentityTone>())
        {
            Store.IdentityTone = tone;
            Assert.Equal(tone, Store.IdentityTone);
        }

        Store.IdentityTone = IdentityTone.Lavender;
        Assert.Contains("\"identityTone\": \"lavender\"", File.ReadAllText(Path.Combine(dir, "settings.json")));
    }

    [Theory]
    [InlineData("""{ "identityStyle": 3, "identityTone": "teal" }""")]
    [InlineData("""{ "identityStyle": null, "identityTone": ["sage"] }""")]
    [InlineData("""{ "identityStyle": "", "identityTone": "1" }""")]
    public void Identity_ignores_unknown_or_wrongly_typed_values(string json)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), json);
        Assert.Equal(IdentityStyle.Tone, Store.IdentityStyle);
        Assert.Equal(IdentityTone.Sage, Store.IdentityTone);
    }

    [Fact]
    public void Identity_reads_any_case()
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "settings.json"), """{ "identityStyle": "Layers", "identityTone": "MIST" }""");
        Assert.Equal(IdentityStyle.Layers, Store.IdentityStyle);
        Assert.Equal(IdentityTone.Mist, Store.IdentityTone);
    }

    [Fact]
    public void Show_desktop_corner_is_on_until_the_user_turns_it_off()
    {
        Assert.True(Store.ShowDesktopCorner);
        Store.ShowDesktopCorner = false;
        Assert.False(Store.ShowDesktopCorner);
        Store.ShowDesktopCorner = true;
        Assert.True(Store.ShowDesktopCorner);

        File.WriteAllText(Path.Combine(dir, ProfileStore.SettingsFileName), """{ "showDesktopCorner": "no" }""");
        Assert.True(Store.ShowDesktopCorner); // a bad value keeps the default
    }

    [Fact]
    public void Update_check_is_off_until_turned_on_and_keeps_its_time_and_announced_version()
    {
        Assert.False(Store.CheckForUpdates);
        Assert.Null(Store.LastUpdateCheck);
        Assert.Null(Store.UpdateAnnounced);

        var at = new DateTimeOffset(2026, 12, 3, 21, 15, 0, TimeSpan.FromHours(1));
        Store.CheckForUpdates = true;
        Store.LastUpdateCheck = at;
        Store.UpdateAnnounced = "0.2.0";

        Assert.True(Store.CheckForUpdates);
        Assert.Equal(at, Store.LastUpdateCheck);
        Assert.Equal("0.2.0", Store.UpdateAnnounced);

        File.WriteAllText(Path.Combine(dir, ProfileStore.SettingsFileName), """{ "checkForUpdates": "yes", "lastUpdateCheck": "yesterday" }""");
        Assert.False(Store.CheckForUpdates); // a bad value keeps it off
        Assert.Null(Store.LastUpdateCheck);
    }

    [Fact]
    public void Settings_written_from_two_threads_keep_both_keys()
    {
        Parallel.For(0, 40, i =>
        {
            if (i % 3 == 0)
                Store.UpdateAnnounced = $"0.{i}.0";
            else if (i % 3 == 1)
                Store.ShowDesktopCorner = false;
            else
                _ = Store.LastUpdateCheck; // a read in progress must not make a write fail
        });

        Assert.NotNull(Store.UpdateAnnounced);
        Assert.False(Store.ShowDesktopCorner);
    }

    [Fact]
    public void Duplicate_copies_theme_overrides_and_windows_preferences()
    {
        Store.Save("default", new Profile("other"));
        File.WriteAllText(Store.OverridesPath("default"), "{}");
        File.WriteAllText(Store.PreferencesPath("default"), """{ "wallpaper": "system" }""");

        Assert.Null(Store.Duplicate("default", "Copy"));

        Assert.Equal("other", Store.Load("Copy", []).Theme);
        Assert.True(File.Exists(Store.OverridesPath("Copy")));
        Assert.True(File.Exists(Store.PreferencesPath("Copy")));
        Assert.NotNull(Store.Duplicate("default", "Copy"));
        Assert.NotNull(Store.Duplicate("missing", "Copy 2"));
    }

    [Fact]
    public void Rename_keeps_the_active_profile_active_and_allows_case_changes()
    {
        Store.Create("Work");
        Store.SetActive("Work");

        Assert.Null(Store.Rename("Work", "Office"));
        Assert.Equal("Office", Store.Active);

        Assert.Null(Store.Rename("Office", "OFFICE"));
        Assert.Equal("OFFICE", Store.Active);
        Assert.NotNull(Store.Rename("OFFICE", "default"));
        Assert.NotNull(Store.Rename("OFFICE", @"..\x"));
    }

    string SettingsFile => Path.Combine(dir, ProfileStore.SettingsFileName);

    [Theory]
    [InlineData("""{ "profile": "Work" "checkForUpdates": true }""")] // a missing comma
    [InlineData("""{ "profile": "Work", "profile": "Home" }""")]
    [InlineData("[]")]
    public void A_broken_settings_file_never_throws_and_is_kept_before_it_is_rewritten(string broken)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(SettingsFile, broken);

        Assert.Equal("default", Store.Active);
        Assert.False(Store.CheckForUpdates);
        Assert.Equal(broken, File.ReadAllText(SettingsFile)); // reading changes nothing: the user may still be editing it

        Store.DesktopGrid = true;

        Assert.True(Store.DesktopGrid);
        Assert.Equal(broken, File.ReadAllText(SettingsFile + ".bad"));
    }

    [Fact]
    public void A_locked_settings_file_is_not_written()
    {
        Store.CheckForUpdates = true;
        string before = File.ReadAllText(SettingsFile);
        // Unreadable but replaceable: only the read tells that the other settings would be lost.
        using (new FileStream(SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Delete))
            Assert.ThrowsAny<IOException>(() => Store.DesktopGrid = true);

        Assert.Equal(before, File.ReadAllText(SettingsFile));
    }

    [Fact]
    public void Rename_puts_the_folder_back_when_the_active_profile_cannot_be_saved()
    {
        Store.Create("Work");
        Store.SetActive("Work");
        using (new FileStream(SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => Store.Rename("Work", "Office"));

        Assert.Equal("Work", Store.Active);
        Assert.False(Store.Exists("Office"));
    }

    [Fact]
    public void Default_can_be_renamed_before_its_folder_exists()
    {
        Assert.Null(Store.Rename("default", "Home"));
        Assert.Equal("Home", Store.Active);
        Assert.Contains("Home", Store.Names());
    }

    [Fact]
    public void Delete_refuses_the_active_profile()
    {
        Store.Create("Work");
        Assert.NotNull(Store.Delete("default")); // active
        Assert.Null(Store.Delete("Work"));
        Assert.False(Directory.Exists(Store.Folder("Work")));
        Assert.NotNull(Store.Delete("Work"));
    }

    [Fact]
    public void Theme_folders_prefer_the_users_copy_and_ignore_bad_names()
    {
        string user = Path.Combine(dir, "themes"), bundled = Path.Combine(dir, "bundled");
        WriteTheme(user, "aqua", "My Aqua");
        WriteTheme(bundled, "aqua", "Aqua");
        WriteTheme(bundled, "strip", null);
        Directory.CreateDirectory(Path.Combine(bundled, "empty"));

        Assert.Equal(Path.Combine(user, "aqua"), ThemeFolders.Find("aqua", [user, bundled]));
        Assert.Equal(Path.Combine(bundled, "strip"), ThemeFolders.Find("strip", [user, bundled]));
        Assert.Null(ThemeFolders.Find("empty", [user, bundled]));
        Assert.Null(ThemeFolders.Find(@"..\bundled\aqua", [user]));

        var list = ThemeFolders.List([user, bundled]);
        Assert.Equal(["aqua", "strip"], list.Select(t => t.Name));
        Assert.Equal(["My Aqua", "strip"], list.Select(t => t.DisplayName));
    }

    static void WriteTheme(string root, string name, string? displayName)
    {
        Directory.CreateDirectory(Path.Combine(root, name));
        File.WriteAllText(Path.Combine(root, name, ThemeLoader.ThemeFileName), displayName is null ? "{}" : $$"""{ "name": "{{displayName}}" }""");
    }
}

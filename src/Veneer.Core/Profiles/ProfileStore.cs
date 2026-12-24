using System.Text.Json;
using System.Text.Json.Nodes;
using Veneer.Core.Settings;

namespace Veneer.Core.Profiles;

/// <summary>
/// The user's profiles: one folder each under <c>profiles\</c> (<c>profile.json</c>, <c>overrides.json</c>,
/// <c>windows.json</c>), and the active one in <c>settings.json</c>. The <c>default</c> profile always exists.
/// Methods that change profiles return an error message for the user, or null on success.
/// </summary>
public sealed class ProfileStore(string root)
{
    public const string DefaultName = "default";
    public const string SettingsFileName = "settings.json";

    string ProfilesFolder => Path.Combine(root, "profiles");

    string SettingsPath => Path.Combine(root, SettingsFileName);

    public string Folder(string name) => Path.Combine(ProfilesFolder, name);

    public string OverridesPath(string name) => Path.Combine(Folder(name), "overrides.json");

    public string WidgetsPath(string name) => Path.Combine(Folder(name), Widgets.WidgetState.FileName);

    public string PreferencesPath(string name) => Path.Combine(Folder(name), WindowsPreferences.FileName);

    /// <summary>The profile names, sorted, <c>default</c> included even before its folder exists.</summary>
    public IReadOnlyList<string> Names()
    {
        var names = Directory.Exists(ProfilesFolder)
            ? Directory.GetDirectories(ProfilesFolder).Select(Path.GetFileName).Where(FolderName.IsValid).Select(n => n!).ToList()
            : [];
        if (!names.Contains(DefaultName, StringComparer.OrdinalIgnoreCase))
            names.Add(DefaultName);
        return names.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public bool Exists(string name) => Names().Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The active profile: the one in <c>settings.json</c> if it still exists, otherwise <c>default</c>.</summary>
    public string Active
    {
        get
        {
            string? name = ReadSettings()?["profile"] is JsonValue p && p.TryGetValue(out string? s) ? s : null;
            // The folder's own spelling, so the name shown matches the one on disk.
            return Names().FirstOrDefault(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) ?? DefaultName;
        }
    }

    public void SetActive(string name) => WriteSetting("profile", name);

    /// <summary>Whether the first-run offer to import the Windows taskbar's pinned apps was already made.</summary>
    public bool PinImportOffered
    {
        get => ReadSettings()?["pinImportOffered"] is JsonValue v && v.TryGetValue(out bool b) && b;
        set => WriteSetting("pinImportOffered", value);
    }

    /// <summary>A click on the bottom-right screen corner shows the desktop, like on the Windows taskbar. On by default.</summary>
    public bool ShowDesktopCorner
    {
        get => ReadSettings()?["showDesktopCorner"] is not JsonValue v || !v.TryGetValue(out bool b) || b;
        set => WriteSetting("showDesktopCorner", value);
    }

    /// <summary>How Veneer's own windows look (Settings › General › Appearance). Default: glass and one tone.</summary>
    public Veneer.Core.Identity.IdentityStyle IdentityStyle
    {
        get => ReadName("identityStyle", Veneer.Core.Identity.IdentityStyle.Tone);
        set => WriteSetting("identityStyle", value.ToString().ToLowerInvariant());
    }

    /// <summary>The tone of Veneer's own windows and icons. Default: Sage, Veneer's face.</summary>
    public Veneer.Core.Identity.IdentityTone IdentityTone
    {
        get => ReadName("identityTone", Veneer.Core.Identity.IdentityTone.Sage);
        set => WriteSetting("identityTone", value.ToString().ToLowerInvariant());
    }

    /// <summary>Where the lens goes (Settings › Customize › Glass). Default: desktop widgets only.</summary>
    public Veneer.Core.Settings.GlassSwitches GlassSwitches
    {
        get
        {
            var saved = ReadSettings()?["lens"] as JsonObject;
            var d = Veneer.Core.Settings.GlassSwitches.Default;
            bool Switch(string key, bool fallback) => saved?[key] is JsonValue v && v.TryGetValue(out bool b) ? b : fallback;
            return new(Switch("widgets", d.Widgets), Switch("bars", d.Bars), Switch("dock", d.Dock), Switch("windows", d.Windows));
        }
        set => WriteSetting("lens", new JsonObject { ["widgets"] = value.Widgets, ["bars"] = value.Bars, ["dock"] = value.Dock, ["windows"] = value.Windows });
    }

    // An enum written by name, any case; anything else (a number, a typo, another type) is the default.
    T ReadName<T>(string key, T fallback) where T : struct, Enum =>
        ReadSettings()?[key] is JsonValue v && v.TryGetValue(out string? s)
            && Enum.GetNames<T>().FirstOrDefault(n => n.Equals(s, StringComparison.OrdinalIgnoreCase)) is { } name
            ? Enum.Parse<T>(name) : fallback;

    /// <summary>Once a day, ask GitHub whether a newer release exists (Settings › General). Off by default.</summary>
    public bool CheckForUpdates
    {
        get => ReadSettings()?["checkForUpdates"] is JsonValue v && v.TryGetValue(out bool b) && b;
        set => WriteSetting("checkForUpdates", value);
    }

    /// <summary>Weather cards may ask Open-Meteo (Settings › General). Off by default.</summary>
    public bool WeatherEnabled
    {
        get => ReadSettings()?["weatherEnabled"] is JsonValue v && v.TryGetValue(out bool b) && b;
        set => WriteSetting("weatherEnabled", value);
    }

    /// <summary>Desktop cards snap to a grid while they are moved. Off by default.</summary>
    public bool DesktopGrid
    {
        get => ReadSettings()?["desktopGrid"] is JsonValue v && v.TryGetValue(out bool b) && b;
        set => WriteSetting("desktopGrid", value);
    }

    /// <summary>When the update check last ran, successful or not.</summary>
    public DateTimeOffset? LastUpdateCheck
    {
        get => ReadSettings()?["lastUpdateCheck"] is JsonValue v && v.TryGetValue(out string? s)
            && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null;
        set => WriteSetting("lastUpdateCheck", value?.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The newest version the user was already told about, so each new release is announced once.</summary>
    public string? UpdateAnnounced
    {
        get => ReadSettings()?["updateAnnounced"] is JsonValue v && v.TryGetValue(out string? s) ? s : null;
        set => WriteSetting("updateAnnounced", value);
    }

    // Under the writers' lock: a read in progress would make the writer's file swap fail.
    JsonObject? ReadSettings()
    {
        try
        {
            using var _ = SettingsGate.EnterScope();
            return ParseSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"{SettingsFileName}: {e.Message}; using the defaults (profile \"{DefaultName}\")");
            return null;
        }
    }

    // Null: no file yet. A broken file throws JsonException; so does a key written twice, which would otherwise throw
    // something else at the first look at any key.
    JsonObject? ParseSettings() =>
        File.Exists(SettingsPath)
            ? JsonNode.Parse(File.ReadAllText(SettingsPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, AllowDuplicateProperties = false }) as JsonObject
                ?? throw new JsonException("not a JSON object")
            : null;

    // Keeps the other settings. A broken file is set aside first: the user's settings are still in it. A file that
    // cannot be read now (locked) throws and is not written, or the other settings would be lost.
    // Locked: the update check writes from a background thread, and a read-change-write must not lose another's key.
    void WriteSetting(string key, JsonNode? value)
    {
        lock (SettingsGate)
        {
            JsonObject settings;
            try
            {
                settings = ParseSettings() ?? [];
            }
            catch (JsonException e)
            {
                Log.Write($"{SettingsFileName} is broken ({e.Message}); kept as {SettingsFileName}.bad, starting from the defaults");
                File.Move(SettingsPath, SettingsPath + ".bad", overwrite: true);
                settings = [];
            }

            settings[key] = value;
            AtomicFile.Write(SettingsPath, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    static readonly Lock SettingsGate = new();

    public Profile Load(string name, List<string> warnings)
    {
        string file = Path.Combine(Folder(name), Profile.FileName);
        try
        {
            return Profile.Parse(File.Exists(file) ? File.ReadAllText(file) : null, warnings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"{Profile.FileName}: {e.Message}; using the defaults");
            return new Profile();
        }
    }

    public void Save(string name, Profile profile) => AtomicFile.Write(Path.Combine(Folder(name), Profile.FileName), profile.Serialize());

    /// <summary>A new profile with the default theme and no overrides.</summary>
    public string? Create(string name)
    {
        if (CheckNew(name) is { } error)
            return error;
        Save(name, new Profile());
        return null;
    }

    /// <summary>A copy of <paramref name="source"/>: theme, overrides and Windows preferences.</summary>
    public string? Duplicate(string source, string name)
    {
        if (!Exists(source))
            return Strings.ProfileMissing(source);
        if (CheckNew(name) is { } error)
            return error;
        Directory.CreateDirectory(Folder(name));
        if (Directory.Exists(Folder(source)))
        {
            foreach (string file in Directory.GetFiles(Folder(source)))
                File.Copy(file, Path.Combine(Folder(name), Path.GetFileName(file)));
        }

        return null;
    }

    public string? Rename(string name, string newName)
    {
        if (!Exists(name))
            return Strings.ProfileMissing(name);
        bool caseOnly = string.Equals(name, newName, StringComparison.OrdinalIgnoreCase);
        if ((caseOnly ? FolderName.Problem(newName) : CheckNew(newName)) is { } error)
            return error;
        if (name == newName)
            return null;
        bool wasActive = Active == name;
        Directory.CreateDirectory(Folder(name)); // "default" may not have a folder yet
        Directory.Move(Folder(name), Folder(newName));
        try
        {
            if (wasActive)
                SetActive(newName);
        }
        catch
        {
            Directory.Move(Folder(newName), Folder(name)); // else the active profile would point at nothing
            throw;
        }

        return null;
    }

    /// <summary>Deletes a profile and its files. The active profile and the last one cannot be deleted.</summary>
    public string? Delete(string name)
    {
        if (!Exists(name))
            return Strings.ProfileMissing(name);
        if (string.Equals(Active, name, StringComparison.OrdinalIgnoreCase))
            return Strings.ProfileDeleteActive;
        if (Names().Count == 1)
            return Strings.ProfileDeleteLast;
        if (Directory.Exists(Folder(name)))
            Directory.Delete(Folder(name), recursive: true);
        return null;
    }

    /// <summary>The profile after <paramref name="name"/> in the sorted list, wrapping around.</summary>
    public string Next(string name)
    {
        var names = Names();
        int i = names.ToList().FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        return names[(i + 1) % names.Count];
    }

    string? CheckNew(string name) =>
        FolderName.Problem(name) ?? (Exists(name) ? Strings.ProfileExists(name) : null);
}

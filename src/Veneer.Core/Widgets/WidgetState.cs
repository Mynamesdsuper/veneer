using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veneer.Core.Widgets;

/// <summary>
/// The widgets' own data in a profile (<c>widgets.json</c>): note text, photo folder, Focus timer, keyed by widget id.
/// User data, not theme data: it may hold absolute paths. <see cref="LoadAsync"/> reads the file in the background;
/// until it has, <see cref="Get"/> answers null and <see cref="Set"/> keeps nothing, so the UI thread never waits for
/// the disk and a file that could not be read (locked at login) is never overwritten. Writes are atomic, debounced and
/// run in the background.
/// </summary>
public sealed class WidgetState(string path)
{
    public const string FileName = "widgets.json";

    /// <summary>The longest note kept, in characters.</summary>
    public const int MaxNoteChars = 65536;

    static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);
    static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    readonly Lock gate = new();
    JsonObject? data;
    int generation;
    int written;
    bool unreadable;
    // Everything that touches the file runs here, one after another.
    Task pending = Task.CompletedTask;

    public static string CapNote(string text) => text.Length > MaxNoteChars ? text[..MaxNoteChars] : text;

    /// <summary>The file has been read (or found missing or broken and set aside).</summary>
    public bool IsLoaded
    {
        get
        {
            lock (gate)
                return data is not null;
        }
    }

    /// <summary>Raised once, on a background thread, when the file has been read.</summary>
    public event Action? Loaded;

    /// <summary>
    /// Reads the file in the background. A file that cannot be opened (locked, no access) leaves the state unloaded;
    /// calling this again tries again.
    /// </summary>
    public Task LoadAsync() => Enqueue(() =>
    {
        if (IsLoaded || Read() is not { } read)
            return;
        lock (gate)
            data = read;
        Loaded?.Invoke();
    });

    /// <summary>
    /// Moves the file: writes what is pending, runs <paramref name="move"/> (which renames the profile's folder) and,
    /// if it answers true, writes to <paramref name="newPath"/> from then on. No other read or write runs meanwhile, so
    /// a late write never brings the old folder back. Throws what <paramref name="move"/> throws.
    /// </summary>
    public Task MoveAsync(string newPath, Func<bool> move) => Enqueue(() =>
    {
        Write();
        if (move())
            path = newPath;
        Write(); // typed while the folder was moving
    });

    Task Enqueue(Action action)
    {
        lock (gate)
        {
            var run = pending.ContinueWith(_ => action(), TaskScheduler.Default);
            pending = run.ContinueWith(_ => { }, TaskScheduler.Default); // a failure is the caller's, not the queue's
            return run;
        }
    }

    public JsonObject? Get(string id)
    {
        lock (gate)
        {
            try
            {
                return data?[id] is JsonObject o ? (JsonObject)o.DeepClone() : null;
            }
            catch (InvalidOperationException)
            {
                return null; // not an object after all
            }
        }
    }

    /// <summary>Keeps <paramref name="value"/> for widget <paramref name="id"/>; false (nothing kept) before the load.</summary>
    public bool Set(string id, JsonObject value)
    {
        lock (gate)
        {
            if (data is null)
                return false;
            data[id] = value.DeepClone();
            Schedule();
            return true;
        }
    }

    public void Remove(string id)
    {
        lock (gate)
        {
            if (data?.Remove(id) == true)
                Schedule();
        }
    }

    /// <summary>Writes now what is not written yet (profile switch, exit).</summary>
    public Task FlushAsync()
    {
        lock (gate)
        {
            return written == generation ? pending : Enqueue(Write);
        }
    }

    void Schedule()
    {
        int mine = ++generation;
        _ = Task.Delay(Debounce).ContinueWith(_ =>
        {
            lock (gate)
            {
                if (mine != generation)
                    return; // a later change schedules its own write
                Enqueue(Write);
            }
        }, TaskScheduler.Default);
    }

    void Write()
    {
        string json;
        int at;
        lock (gate)
        {
            if (data is null || written == generation)
                return;
            json = data.ToJsonString(WriteOptions);
            at = generation;
        }

        try
        {
            AtomicFile.Write(path, json);
            lock (gate)
                written = Math.Max(written, at);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"widgets: cannot save {path}: {e.Message}");
        }
    }

    // The file's content, an empty object (missing or broken file, set aside), or null when it cannot be read now.
    JsonObject? Read()
    {
        if (!File.Exists(path))
            return [];
        try
        {
            // A duplicate key at any depth would throw on first access: find it here, not on the UI thread.
            if (JsonNode.Parse(File.ReadAllText(path), documentOptions: new() { AllowDuplicateProperties = false }) is JsonObject o)
                return o;

            SetAside("not a JSON object");
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            SetAside(e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!unreadable) // tried again and again: say it once
                Log.Write($"widgets: cannot read {path} now ({e.Message}); nothing is saved until it can be read");
            unreadable = true;
            return null;
        }

        return [];
    }

    // A broken file is kept next to the new one: the user's notes may still be in it.
    void SetAside(string why)
    {
        Log.Write($"widgets: {path} is broken ({why}); kept as {FileName}.bad, starting empty");
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"widgets: cannot set {path} aside: {e.Message}");
        }
    }
}

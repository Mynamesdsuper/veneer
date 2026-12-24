using System.Text.Json.Nodes;
using Veneer.Core.Profiles;
using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

public class WidgetStateTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "veneer-tests", Guid.NewGuid().ToString("N"));

    string FilePath => Path.Combine(dir, "profile", "widgets.json");

    async Task<WidgetState> Open()
    {
        var state = new WidgetState(FilePath);
        await state.LoadAsync();
        return state;
    }

    public void Dispose()
    {
        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public async Task Save_is_atomic_and_keeps_other_widgets()
    {
        var state = await Open();
        state.Set("note01", new JsonObject { ["text"] = "first" });
        state.Set("photo1", new JsonObject { ["folder"] = @"C:\Pictures" });
        await state.FlushAsync();

        var again = await Open();
        again.Set("note01", new JsonObject { ["text"] = "second" });
        await again.FlushAsync();

        var read = await Open();
        Assert.Equal("second", (string?)read.Get("note01")!["text"]);
        Assert.Equal(@"C:\Pictures", (string?)read.Get("photo1")!["folder"]);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task Writes_are_debounced_and_happen_without_flush()
    {
        var state = await Open();
        state.Set("note01", new JsonObject { ["text"] = "a" });
        state.Set("note01", new JsonObject { ["text"] = "ab" });
        for (int i = 0; i < 40 && !File.Exists(FilePath); i++)
            await Task.Delay(100);
        Assert.Equal("ab", (string?)(await Open()).Get("note01")!["text"]);
    }

    [Fact]
    public async Task Get_returns_a_copy()
    {
        var state = await Open();
        state.Set("note01", new JsonObject { ["text"] = "a" });
        state.Get("note01")!["text"] = "changed";
        Assert.Equal("a", (string?)state.Get("note01")!["text"]);
    }

    [Fact]
    public async Task Remove_deletes_the_entry()
    {
        var state = await Open();
        state.Set("note01", new JsonObject { ["text"] = "a" });
        state.Remove("note01");
        await state.FlushAsync();
        Assert.Null((await Open()).Get("note01"));
    }

    [Fact]
    public async Task Broken_file_is_set_aside()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{ broken");

        var state = await Open();
        Assert.Null(state.Get("note01"));
        Assert.Equal("{ broken", File.ReadAllText(FilePath + ".bad"));

        state.Set("note01", new JsonObject { ["text"] = "new" });
        await state.FlushAsync();
        Assert.Equal("new", (string?)(await Open()).Get("note01")!["text"]);
    }

    [Fact]
    public void Note_capped_at_64k()
    {
        Assert.Equal(WidgetState.MaxNoteChars, WidgetState.CapNote(new string('x', 70000)).Length);
        Assert.Equal(65536, WidgetState.MaxNoteChars);
        Assert.Equal("short", WidgetState.CapNote("short"));
    }

    [Fact]
    public async Task Nothing_is_read_or_written_before_the_load()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "note01": { "text": "kept" } }""");

        var state = new WidgetState(FilePath);
        Assert.Null(state.Get("note01")); // the UI thread never waits for the disk
        Assert.False(state.Set("note02", new JsonObject { ["text"] = "lost" }));
        await state.LoadAsync();
        Assert.Equal("kept", (string?)state.Get("note01")!["text"]);
        Assert.Null(state.Get("note02"));
    }

    [Fact]
    public async Task A_locked_file_is_never_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "note01": { "text": "precious" } }""");
        var state = new WidgetState(FilePath);
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await state.LoadAsync();
            Assert.False(state.IsLoaded);
            Assert.False(state.Set("focus1", new JsonObject { ["timer"] = 1 }));
            await state.FlushAsync();
        }

        Assert.Contains("precious", File.ReadAllText(FilePath));
        await state.LoadAsync(); // a later try reads it
        Assert.True(state.IsLoaded);
        Assert.Equal("precious", (string?)state.Get("note01")!["text"]);
    }

    [Fact]
    public async Task Duplicate_keys_are_set_aside_not_thrown()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "note01": { "text": "a" }, "note01": { "text": "b" } }""");
        var state = await Open();
        Assert.Null(state.Get("note01"));
        Assert.True(File.Exists(FilePath + ".bad"));
    }

    [Fact]
    public async Task Renaming_the_profile_keeps_the_last_words_and_leaves_no_old_folder()
    {
        var store = new ProfileStore(dir);
        store.Create("Work");
        store.SetActive("Work");
        var state = new WidgetState(store.WidgetsPath("Work"));
        await state.LoadAsync();
        state.Set("note01", new JsonObject { ["text"] = "first" });
        await state.FlushAsync();
        state.Set("note01", new JsonObject { ["text"] = "last words" }); // still waiting for its write

        await state.MoveAsync(store.WidgetsPath("Office"), () => store.Rename("Work", "Office") is null);

        Assert.Contains("last words", File.ReadAllText(store.WidgetsPath("Office")));
        state.Set("note01", new JsonObject { ["text"] = "after the rename" });
        await state.FlushAsync();
        await Task.Delay(700); // longer than the debounce: a late write must not bring the old folder back
        Assert.Contains("after the rename", File.ReadAllText(store.WidgetsPath("Office")));
        Assert.Equal(["default", "Office"], store.Names());
    }

    [Fact]
    public async Task A_refused_or_failed_rename_keeps_writing_in_the_old_place()
    {
        var state = await Open();
        string other = Path.Combine(dir, "other", "widgets.json");

        await state.MoveAsync(other, () => false);
        await Assert.ThrowsAsync<IOException>(() => state.MoveAsync(other, () => throw new IOException("busy")));
        state.Set("note01", new JsonObject { ["text"] = "kept" });
        await state.FlushAsync();

        Assert.Contains("kept", File.ReadAllText(FilePath));
        Assert.False(File.Exists(other));
    }

    [Fact]
    public async Task Loaded_is_raised_once_the_file_is_read()
    {
        var state = new WidgetState(FilePath);
        int raised = 0;
        state.Loaded += () => raised++;
        await state.LoadAsync();
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task A_duplicate_key_inside_a_widgets_data_is_a_broken_file()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "note01": { "text": "one", "text": "two" } }""");
        var state = await Open();
        Assert.Null(state.Get("note01"));
        Assert.True(File.Exists(FilePath + ".bad"));
    }
}

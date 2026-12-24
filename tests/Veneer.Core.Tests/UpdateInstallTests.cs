using System.IO.Compression;
using System.Security.Cryptography;
using Veneer.Core.Updates;

namespace Veneer.Core.Tests;

public class UpdateSignatureTests
{
    static readonly Version V = new(0, 2, 0);
    static readonly string Zip = UpdateSignature.ZipName(V);
    static readonly byte[] Hash = SHA256.HashData("the zip"u8);

    static (ECDsa Key, string Public) NewKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void A_signature_matches_only_its_own_version_file_and_hash()
    {
        var (key, pub) = NewKey();
        string sig = UpdateSignature.Sign(key, V, Zip, Hash);

        Assert.True(UpdateSignature.Verify(pub, V, Zip, Hash, sig));
        Assert.True(UpdateSignature.Verify(pub, V, Zip, Hash, sig + "\r\n")); // a .sig saved by an editor
        Assert.False(UpdateSignature.Verify(pub, new Version(0, 3, 0), Zip, Hash, sig)); // an old release passed off as new
        Assert.False(UpdateSignature.Verify(pub, V, "Veneer-0.2.0-win-arm64.zip", Hash, sig));
        Assert.False(UpdateSignature.Verify(pub, V, Zip, SHA256.HashData("other bytes"u8), sig));
    }

    [Fact]
    public void Another_key_a_changed_signature_or_junk_is_refused()
    {
        var (key, pub) = NewKey();
        var (_, otherPub) = NewKey();
        string sig = UpdateSignature.Sign(key, V, Zip, Hash);
        byte[] bytes = Convert.FromBase64String(sig);
        bytes[5] ^= 1;

        Assert.False(UpdateSignature.Verify(otherPub, V, Zip, Hash, sig));
        Assert.False(UpdateSignature.Verify(pub, V, Zip, Hash, Convert.ToBase64String(bytes)));
        Assert.False(UpdateSignature.Verify(pub, V, Zip, Hash, "not base64!"));
        Assert.False(UpdateSignature.Verify(pub, V, Zip, Hash, ""));
        Assert.False(UpdateSignature.Verify(pub, V, Zip, Hash, null));
        Assert.False(UpdateSignature.Verify(pub, V, Zip, Hash, new string('A', 4000)));
        Assert.False(UpdateSignature.Verify("", V, Zip, Hash, sig)); // no key built in: nothing installs
        Assert.False(UpdateSignature.Verify("bm90IGEga2V5", V, Zip, Hash, sig));
    }

    [Fact]
    public void Names_and_addresses_are_built_from_the_version()
    {
        Assert.Equal("Veneer-0.2.0-win-x64.zip", Zip);
        Assert.Equal("https://github.com/Mynamesdsuper/veneer/releases/download/v0.2.0/Veneer-0.2.0-win-x64.zip.sig",
            UpdateSignature.DownloadUrl(V, Zip + ".sig"));
    }

    [Fact]
    public void The_built_in_key_is_empty_or_a_P256_public_key()
    {
        if (UpdateSignature.PublicKey.Length == 0)
            return;
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(UpdateSignature.PublicKey), out _);
        Assert.Equal(256, key.KeySize);
    }
}

public class UpdateInstallTests : IDisposable
{
    readonly string work = Path.Combine(Path.GetTempPath(), "veneer-tests", Guid.NewGuid().ToString("N"));
    readonly string install, newFiles;

    public UpdateInstallTests()
    {
        install = Path.Combine(work, "Veneer");
        newFiles = Path.Combine(work, "new");
        Write(install, "Veneer.App.exe", "old");
        Write(install, "themes/aqua/theme.json", "old theme");
        Write(newFiles, "Veneer.App.exe", "new");
        Write(newFiles, "runtimes/x.dll", "new dll");
    }

    public void Dispose()
    {
        foreach (var file in new DirectoryInfo(work).EnumerateFiles("*", SearchOption.AllDirectories))
            file.Attributes = FileAttributes.Normal;
        Directory.Delete(work, recursive: true);
    }

    static void Write(string dir, string name, string text)
    {
        string path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    string Read(string name) => File.ReadAllText(Path.Combine(install, name));

    [Fact]
    public void Swap_puts_the_new_files_in_place_and_keeps_the_old_folder_until_commit()
    {
        UpdateInstall.Swap(newFiles, install);

        Assert.Equal("new", Read("Veneer.App.exe"));
        Assert.Equal("new dll", Read("runtimes/x.dll"));
        Assert.True(File.Exists(Path.Combine(UpdateInstall.OldFolder(install), "Veneer.App.exe")));

        UpdateInstall.Commit(install);
        Assert.False(Directory.Exists(UpdateInstall.OldFolder(install)));
    }

    [Fact]
    public void Rollback_brings_the_old_version_back_whole()
    {
        UpdateInstall.Swap(newFiles, install);
        UpdateInstall.Rollback(install);

        Assert.Equal("old", Read("Veneer.App.exe"));
        Assert.Equal("old theme", Read("themes/aqua/theme.json"));
        Assert.False(File.Exists(Path.Combine(install, "runtimes/x.dll")));
        Assert.False(Directory.Exists(UpdateInstall.OldFolder(install)));
    }

    [Fact]
    public void A_file_in_use_stops_the_swap_and_leaves_the_install_untouched()
    {
        using (File.Open(Path.Combine(install, "Veneer.App.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => UpdateInstall.Swap(newFiles, install));

        Assert.Equal("old", Read("Veneer.App.exe"));
        Assert.False(Directory.Exists(UpdateInstall.OldFolder(install)));
    }

    [Fact]
    public void A_failed_copy_rolls_back_by_itself()
    {
        Assert.ThrowsAny<IOException>(() => UpdateInstall.Swap(Path.Combine(work, "missing"), install));

        Assert.Equal("old", Read("Veneer.App.exe"));
        Assert.False(Directory.Exists(UpdateInstall.OldFolder(install)));
    }

    [Fact]
    public void A_folder_without_Veneer_is_never_moved_and_its_old_copy_is_kept()
    {
        File.Delete(Path.Combine(install, "Veneer.App.exe"));
        Write(UpdateInstall.OldFolder(install), "Veneer.App.exe", "the only good copy");

        Assert.Throws<IOException>(() => UpdateInstall.MoveAside(install));

        Assert.Equal("the only good copy", File.ReadAllText(Path.Combine(UpdateInstall.OldFolder(install), "Veneer.App.exe")));
    }

    [Fact]
    public void Rollback_can_be_retried_after_a_half_deleted_new_folder()
    {
        UpdateInstall.MoveAside(install);
        UpdateInstall.CopyIn(newFiles, install);
        File.Delete(Path.Combine(install, "Veneer.App.exe")); // a first attempt got this far

        UpdateInstall.Rollback(install);

        Assert.Equal("old", Read("Veneer.App.exe"));
    }

    [Fact]
    public void A_leftover_old_folder_from_an_earlier_update_is_replaced()
    {
        Write(UpdateInstall.OldFolder(install), "Veneer.App.exe", "older");

        UpdateInstall.Swap(newFiles, install);

        Assert.Equal("old", File.ReadAllText(Path.Combine(UpdateInstall.OldFolder(install), "Veneer.App.exe")));
    }

    [Fact]
    public void The_users_own_files_survive_an_update()
    {
        Write(install, "notes.txt", "mine");
        Write(install, "themes/mine/theme.json", "my theme");
        Directory.CreateDirectory(Path.Combine(install, "empty"));

        UpdateInstall.Swap(newFiles, install);
        // Already there before the new Veneer starts: its theme may be the user's.
        Assert.Equal("my theme", Read("themes/mine/theme.json"));

        UpdateInstall.Commit(install);
        Assert.Equal("mine", Read("notes.txt"));
        Assert.Equal("my theme", Read("themes/mine/theme.json"));
        Assert.True(Directory.Exists(Path.Combine(install, "empty")));
        Assert.Equal("new", Read("Veneer.App.exe"));
        Assert.False(Directory.Exists(UpdateInstall.OldFolder(install)));
    }

    [Fact]
    public void The_users_files_in_a_leftover_old_folder_survive_the_next_update()
    {
        Write(UpdateInstall.OldFolder(install), "Veneer.App.exe", "older");
        Write(UpdateInstall.OldFolder(install), "notes.txt", "mine");

        UpdateInstall.Swap(newFiles, install);
        UpdateInstall.Commit(install);

        Assert.Equal("mine", Read("notes.txt"));
    }

    [Fact]
    public void The_old_folder_stays_when_a_file_of_the_user_has_no_place_in_the_new_one()
    {
        Write(install, "runtimes", "a file where the new version has a folder");

        UpdateInstall.Swap(newFiles, install);

        Assert.Throws<IOException>(() => UpdateInstall.Commit(install));
        Assert.True(File.Exists(Path.Combine(UpdateInstall.OldFolder(install), "runtimes")));
    }

    static MemoryStream ZipOf(params string[] names)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (string name in names)
                using (var w = new StreamWriter(zip.CreateEntry(name).Open()))
                    w.Write("x");
        ms.Position = 0;
        return ms;
    }

    [Fact]
    public void Unpack_takes_program_files_but_still_refuses_paths_that_leave_the_folder()
    {
        string staging = Path.Combine(work, "staging");

        string root = UpdateInstall.Unpack(ZipOf("Veneer/Veneer.App.exe", "Veneer/Veneer.Core.dll", "Veneer/LICENSE"), staging);
        Assert.Equal(Path.Combine(staging, "Veneer"), root);
        Assert.True(File.Exists(Path.Combine(root, "Veneer.Core.dll")));

        Assert.Throws<InvalidDataException>(() => UpdateInstall.Unpack(ZipOf("Veneer/Veneer.App.exe", "../evil.dll"), staging));
        Assert.False(File.Exists(Path.Combine(work, "evil.dll")));
        Assert.Throws<InvalidDataException>(() => UpdateInstall.Unpack(ZipOf("Other/Veneer.App.exe"), staging));
    }

    [Fact]
    public void A_writable_folder_can_be_replaced()
    {
        Assert.True(UpdateInstall.CanReplace(install));
        Assert.Empty(Directory.GetFiles(install, ".veneer-write-test-*"));
    }

    void ReadOnly(string file) => File.SetAttributes(Path.Combine(install, file), FileAttributes.ReadOnly);

    [Fact]
    public void Rollback_works_with_a_read_only_file_of_the_user()
    {
        Write(install, "mine/pack.idx", "mine");
        ReadOnly("mine/pack.idx");
        UpdateInstall.Swap(newFiles, install);

        UpdateInstall.Rollback(install);

        Assert.Equal("old", Read("Veneer.App.exe"));
        Assert.Equal("mine", Read("mine/pack.idx"));
        Assert.Equal([install], Directory.GetDirectories(Path.GetDirectoryName(install)!, Path.GetFileName(install) + "*"));
    }

    [Fact]
    public void A_read_only_file_does_not_keep_the_old_folder()
    {
        Write(install, "mine/pack.idx", "mine");
        ReadOnly("mine/pack.idx");
        UpdateInstall.Swap(newFiles, install);

        UpdateInstall.Commit(install);

        Assert.Equal("mine", Read("mine/pack.idx"));
        Assert.False(Directory.Exists(UpdateInstall.OldFolder(install)));
    }

    [Fact]
    public void An_old_folder_that_must_stay_does_not_block_the_next_update()
    {
        // A file where the new version has a folder: it has no place there, so it stays in the old folder.
        Write(UpdateInstall.OldFolder(install), "themes/aqua", "mine");

        UpdateInstall.Swap(newFiles, install);

        Assert.Equal("new", Read("Veneer.App.exe"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(UpdateInstall.OldFolder(install), "Veneer.App.exe")));
        string kept = Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(install)!, Path.GetFileName(install) + ".old-*"));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(kept, "themes/aqua")));
    }
}

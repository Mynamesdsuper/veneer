using Veneer.Core.Themes;

namespace Veneer.Core.Updates;

/// <summary>
/// The file half of installing a downloaded release, run while no Veneer is running. The install folder is renamed to
/// <c>&lt;folder&gt;.old</c> (Windows refuses as a whole while any file in it is open, so a busy folder is never half
/// moved), the new files are copied in, and the old folder is either deleted once the new Veneer has started
/// (<see cref="Commit"/>) or put back (<see cref="Rollback"/>). Files the new version does not have may be the user's
/// (Veneer can be unzipped anywhere): they are copied over, and the old folder is never deleted while one is missing.
/// </summary>
public static class UpdateInstall
{
    /// <summary>A release unpacks to 159 MB in 278 files, the largest 25 MB (measured 2026-12-04); room to grow.</summary>
    public static ArchiveLimits Limits { get; } = new(MaxTotalBytes: 500L * 1024 * 1024, MaxFileBytes: 100L * 1024 * 1024, MaxFiles: 3000, AnyFileType: true);

    /// <summary>The most a release zip may weigh when downloaded (0.1.0: 67 MB).</summary>
    public const long MaxZipBytes = 300L * 1024 * 1024;

    /// <summary>The program's file name, which every release has at the top of its <c>Veneer</c> folder.</summary>
    public const string ExeName = "Veneer.App.exe";

    public static string OldFolder(string installDir) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir)) + ".old";

    /// <summary>
    /// Unpacks a verified release zip into <paramref name="staging"/> (emptied first) and returns the folder that holds
    /// <see cref="ExeName"/>, or throws <see cref="InvalidDataException"/> with the reason.
    /// </summary>
    public static string Unpack(Stream zip, string staging)
    {
        if (Directory.Exists(staging))
            Directory.Delete(staging, recursive: true);
        Directory.CreateDirectory(staging);
        if (ThemeArchive.Extract(zip, staging, Limits) is { Count: > 0 } errors)
            throw new InvalidDataException(string.Join("; ", errors.Select(e => e.ToString())));
        string root = Path.Combine(staging, "Veneer");
        return File.Exists(Path.Combine(root, ExeName)) ? root : throw new InvalidDataException($"the release has no Veneer/{ExeName}");
    }

    /// <summary>
    /// Moves <paramref name="installDir"/> aside and copies <paramref name="newFiles"/> in its place. On failure the
    /// old folder is back where it was and the exception is thrown.
    /// </summary>
    public static void Swap(string newFiles, string installDir)
    {
        MoveAside(installDir);
        try
        {
            CopyIn(newFiles, installDir);
        }
        catch
        {
            Rollback(installDir);
            throw;
        }
    }

    /// <summary>
    /// First half of <see cref="Swap"/>: renames the install folder to <see cref="OldFolder"/>. Changes nothing when it
    /// throws (a file in use), so it may be retried.
    /// </summary>
    public static void MoveAside(string installDir)
    {
        string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir)), old = OldFolder(dir);
        if (!File.Exists(Path.Combine(dir, ExeName)))
            throw new IOException($"{dir} holds no {ExeName}: nothing is moved");
        // A leftover from an earlier update that could not be deleted: the folder that just ran is newer and works.
        // It may still hold files of the user: what cannot go is kept under another name, never in the way.
        try
        {
            Commit(dir);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            string kept = FreeName(old);
            Log.Write($"update: {old} is kept as {kept}: {e.Message}");
            Directory.Move(old, kept);
        }

        Directory.Move(dir, old);
    }

    /// <summary>
    /// Second half of <see cref="Swap"/>: copies the new files in, then the files only the old folder has (before the
    /// new Veneer starts: its theme may be one of them). On failure, call <see cref="Rollback"/>.
    /// </summary>
    public static void CopyIn(string newFiles, string installDir)
    {
        string dir = Path.GetFullPath(installDir);
        CopyTree(newFiles, dir);
        CarryOver(OldFolder(dir), dir);
    }

    /// <summary>
    /// Puts the old folder back, then deletes the new files. They are renamed first: a file that cannot be deleted
    /// never keeps the old version from coming back.
    /// </summary>
    public static void Rollback(string installDir)
    {
        string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir)), old = OldFolder(dir), failed = FreeName(dir + ".failed");
        if (!Directory.Exists(old))
            throw new DirectoryNotFoundException($"{old} does not exist: nothing to put back");
        if (Directory.Exists(dir))
            Directory.Move(dir, failed);
        Directory.Move(old, dir);
        try
        {
            if (Directory.Exists(failed))
                DeleteTree(failed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"update: {failed} could not be deleted: {e.Message}");
        }
    }

    static string FreeName(string path) =>
        Enumerable.Range(2, 1000).Select(i => $"{path}-{i}").FirstOrDefault(p => !Path.Exists(p)) ?? $"{path}-{Guid.NewGuid():N}";

    // Windows refuses to delete a read-only file. Links are deleted as links, what they point to is not touched.
    static void DeleteTree(string dir)
    {
        foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                entry.Attributes &= ~FileAttributes.ReadOnly;
        }

        Directory.Delete(dir, recursive: true);
    }

    /// <summary>
    /// The new version started: the old folder is no longer needed. Throws, and keeps it, when it holds something that
    /// has no place in the new one.
    /// </summary>
    public static void Commit(string installDir)
    {
        string old = OldFolder(installDir);
        if (!Directory.Exists(old))
            return;
        if (!CarryOver(old, Path.GetFullPath(installDir)))
            throw new IOException($"{old} holds files that could not be carried over");
        DeleteTree(old);
    }

    // Copies what only the old folder has. False when something has no place in the new one: a file where that has a
    // folder (or the other way round), a link to a folder.
    static bool CarryOver(string from, string to)
    {
        bool all = true;
        foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            string target = Path.Combine(to, entry.Name);
            if (entry is FileInfo file)
            {
                if (Directory.Exists(target))
                    all = false;
                else if (!File.Exists(target))
                {
                    // Renamed once whole: a copy cut short must not pass for the file when the old folder is deleted.
                    string part = target + ".veneer-part";
                    file.CopyTo(part, overwrite: true);
                    File.Move(part, target);
                }
            }
            else if (entry.LinkTarget is not null || File.Exists(target))
            {
                all &= entry.LinkTarget is not null && Directory.Exists(target);
            }
            else
            {
                Directory.CreateDirectory(target);
                all &= CarryOver(entry.FullName, target);
            }
        }

        return all;
    }

    /// <summary>
    /// True when Veneer may replace <paramref name="installDir"/>: it and its parent folder (where <c>.old</c> goes)
    /// accept a new file. False for a folder like Program Files, which needs an administrator.
    /// </summary>
    public static bool CanReplace(string installDir)
    {
        string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDir));
        return Path.GetDirectoryName(dir) is { } parent && CanWrite(dir) && CanWrite(parent);
    }

    static bool CanWrite(string dir)
    {
        string probe = Path.Combine(dir, $".veneer-write-test-{Environment.ProcessId}");
        try
        {
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)));
    }
}

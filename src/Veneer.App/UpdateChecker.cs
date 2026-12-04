using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Profiles;
using Veneer.Core.Updates;

namespace Veneer.App;

/// <summary>
/// The opt-in update check: at most once a day, one request to GitHub's "latest release" API, nothing sent but the
/// request itself (User-Agent "Veneer/&lt;version&gt;"). A newer release is announced once. In release builds it is
/// then downloaded and its signature checked (<see cref="UpdateSignature"/>); a signed release waits in
/// <see cref="AppPaths.Updates"/> until the user picks "Restart to update" (<see cref="Apply"/>). Anything else (no
/// signature, a folder Veneer cannot write to) leaves only the notice with a link to the release page. Lives on the UI
/// thread; the network, the disk and the settings file are awaited, never waited for.
/// </summary>
sealed class UpdateChecker
{
    // Before Http: static initializers run in text order, and the client's User-Agent needs it.
    /// <summary>The running version, as the release tags write it.</summary>
    public static Version Current { get; } = typeof(UpdateChecker).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(0, 0, 0);

    static readonly HttpClient Http = CreateClient();
    static readonly HttpClient Downloads = CreateClient(TimeSpan.FromSeconds(30), int.MaxValue, api: false); // the timeout covers the answer's headers; Download times the body

#if DEBUG
    // Never replace a development build's output by itself: debug builds install only through the self-test steps.
    static readonly bool AutoInstall = false;

    // A throwaway key for trying the whole update in a sandbox (tools/release-signing reads the same variable).
    static string PublicKey => Environment.GetEnvironmentVariable("VENEER_UPDATE_TEST_KEY") is { Length: > 0 } k ? k : UpdateSignature.PublicKey;
#else
    static readonly bool AutoInstall = true;
    static string PublicKey => UpdateSignature.PublicKey;
#endif

    string? readyFolder;
    bool applying;

    readonly ProfileStore profiles;
    readonly Action<UpdateInfo> announce;
    readonly DispatcherTimer timer;
    bool enabled;

    public UpdateChecker(ProfileStore profiles, Action<UpdateInfo> announce)
    {
        this.profiles = profiles;
        this.announce = announce;
        timer = new DispatcherTimer(DispatcherPriority.Background);
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await Check();
        };
    }

    /// <summary>The newer release found by the last check, if any.</summary>
    public UpdateInfo? Available { get; private set; }

    /// <summary>Why the last check failed, or null.</summary>
    public string? Error { get; private set; }

    public DateTimeOffset? LastCheck { get; private set; }

    public bool Checking { get; private set; }

    /// <summary>Downloading and checking <see cref="Available"/>.</summary>
    public bool Preparing { get; private set; }

    /// <summary>A downloaded, signature-checked release, ready for <see cref="Apply"/>.</summary>
    public UpdateInfo? Ready { get; private set; }

    /// <summary>Why <see cref="Available"/> cannot be installed by Veneer itself, or null.</summary>
    public string? ManualReason { get; private set; }

    public bool Enabled => enabled;

    /// <summary>Available, Error, LastCheck, Checking, Preparing, Ready or ManualReason changed.</summary>
    public event Action? Changed;

    /// <summary>Reads the setting off the UI thread, then checks now or schedules the next check.</summary>
    public async Task Start()
    {
        (enabled, LastCheck) = await Task.Run(() => (profiles.CheckForUpdates, profiles.LastUpdateCheck));
        Schedule();
        _ = CleanUpLater();
    }

    public async Task SetEnabled(bool on)
    {
        enabled = on;
        await Disk("save the update setting", () => profiles.CheckForUpdates = on);
        Log.Write($"update check: {(on ? "on" : "off")}");
        Schedule();
    }

    /// <summary>Asks GitHub now (Settings › "Check now", or the daily timer).</summary>
    public async Task Check()
    {
        if (Checking)
            return;
        Checking = true;
        Changed?.Invoke();
        try
        {
            string json = await Http.GetStringAsync(UpdateCheck.LatestReleaseUrl);
            Available = UpdateCheck.Newer(json, Current);
            Error = null;
            Log.Write($"update check: {(Available is { } a ? $"{a.Version} is available" : $"{Current} is the latest")}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException)
        {
            Error = e is TaskCanceledException ? "no answer in time" : e.Message;
            Log.Write($"update check failed: {Error}");
        }

        var now = DateTimeOffset.Now;
        LastCheck = now;
        var found = Available;
        string? announced = null;
        await Disk("save the update check time", () =>
        {
            profiles.LastUpdateCheck = now; // failures count too: an offline PC retries tomorrow, not in a loop
            announced = profiles.UpdateAnnounced;
        });
        Checking = false;
        Changed?.Invoke();
        Schedule();
        if (found is not null && AutoInstall)
            await Prepare(found, name => Downloads.GetStreamAsync(UpdateSignature.DownloadUrl(found.Version, name)));
        if (found is not null && announced != found.Version.ToString())
        {
            announce(found);
            await Disk("save the announced version", () => profiles.UpdateAnnounced = found.Version.ToString());
        }
    }

    /// <summary>
    /// Downloads <paramref name="update"/>'s zip and signature through <paramref name="open"/> (a file name in, a stream
    /// out), checks the signature and unpacks the zip. Sets <see cref="Ready"/>, or <see cref="ManualReason"/>.
    /// </summary>
    async Task Prepare(UpdateInfo update, Func<string, Task<Stream>> open)
    {
        if (Preparing || Ready?.Version == update.Version)
            return;
        Preparing = true;
        ManualReason = null;
        Changed?.Invoke();
        string installDir = AppContext.BaseDirectory, key = PublicKey;
        try
        {
            readyFolder = await Task.Run(() => Download(update.Version, open, installDir, key));
            Ready = update;
            Log.Write($"update: {update.Version} is downloaded, signed and ready to install");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ManualReason = e switch
            {
                HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound } => "the release has no signature file",
                OperationCanceledException => "the download took too long",
                _ => e.Message,
            };
            Log.Write($"update: {update.Version} will not install by itself: {ManualReason}");
        }
        finally
        {
            Preparing = false;
            Changed?.Invoke();
        }
    }

    // Off the UI thread. Throws with a readable reason; nothing half-checked is ever left where Apply would use it.
    static async Task<string> Download(Version version, Func<string, Task<Stream>> open, string installDir, string key)
    {
        if (key.Length == 0)
            throw new InvalidDataException("this build of Veneer has no update key");
        if (!UpdateInstall.CanReplace(installDir))
            throw new InvalidDataException($"Veneer cannot write to its folder ({installDir})");

        string zipName = UpdateSignature.ZipName(version), dir = Path.Combine(AppPaths.Updates, version.ToString(3));
        string signature;
        await using (var sig = await open(zipName + ".sig"))
        using (var reader = new StreamReader(sig))
        {
            var buffer = new char[1024];
            signature = new string(buffer, 0, await reader.ReadBlockAsync(buffer));
        }

        Directory.CreateDirectory(dir);
        string zip = Path.Combine(dir, zipName);
        try
        {
            byte[] hash;
            using var slow = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            await using (var source = await open(zipName))
            await using (var target = File.Create(zip))
            {
                // Hashed while it is written; a download larger than any release is cut off.
                using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long total = 0;
                for (int read; (read = await source.ReadAsync(buffer, slow.Token)) > 0;)
                {
                    if ((total += read) > UpdateInstall.MaxZipBytes)
                        throw new InvalidDataException($"the download is larger than {UpdateInstall.MaxZipBytes / (1024 * 1024)} MB");
                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read));
                }

                hash = sha.GetHashAndReset();
            }

            if (!UpdateSignature.Verify(key, version, zipName, hash, signature))
                throw new InvalidDataException("the signature does not match the download");
            using var stream = File.OpenRead(zip);
            return UpdateInstall.Unpack(stream, Path.Combine(dir, "files"));
        }
        catch
        {
            TryDelete(() => Directory.Delete(dir, recursive: true));
            throw;
        }
        finally
        {
            TryDelete(() => { if (File.Exists(zip)) File.Delete(zip); });
        }
    }

    static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"update: could not delete a download: {e.Message}"); // the next start cleans up
        }
    }

    /// <summary>
    /// "Restart to update": starts the new version's update helper and, once it is listening, quits through
    /// <paramref name="quit"/> (the normal exit path, which gives the taskbar back).
    /// </summary>
    public async Task Apply(Action quit)
    {
        if (applying || Ready is not { } update || readyFolder is not { } folder)
            return;
        applying = true; // a second click must not start a second helper
        using var listening = new EventWaitHandle(false, EventResetMode.ManualReset, UpdateHelper.HelperReadyEvent);
        var info = new ProcessStartInfo(Path.Combine(folder, UpdateInstall.ExeName)) { UseShellExecute = false, WorkingDirectory = folder };
        info.ArgumentList.Add(UpdateHelper.Argument);
        info.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        info.ArgumentList.Add(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
        // The new Veneer starts as this one did (a self-test is not repeated).
        string[] args = Environment.GetCommandLineArgs()[1..];
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--self-test")
                i++;
            else
                info.ArgumentList.Add(args[i]);
        }

        try
        {
            using var helper = Process.Start(info);
            if (helper is not null && await Task.Run(() => listening.WaitOne(TimeSpan.FromSeconds(20))))
            {
                Log.Write($"update: installing {update.Version}, quitting");
                quit();
                return;
            }

            ManualReason = "the update helper did not start";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException)
        {
            ManualReason = $"the update helper did not start: {e.Message}";
        }

        Log.Write($"update: {ManualReason}");
        applying = false;
        Ready = null;
        Changed?.Invoke();
    }

    // Leftovers of an earlier download or update. Later, so an update helper that just started us has ended.
    async Task CleanUpLater()
    {
        await Task.Delay(TimeSpan.FromMinutes(2));
        if (Preparing || Ready is not null)
            return;
        await Disk("clean up old downloads", () =>
        {
            if (Directory.Exists(AppPaths.Updates))
                Directory.Delete(AppPaths.Updates, recursive: true);
        });
    }

#if DEBUG
    /// <summary>Self-test: downloads <paramref name="version"/> from a local folder of release files, as if from GitHub.</summary>
    public Task PrepareLocal(Version version, string folder)
    {
        Pretend(version);
        if (AppContext.BaseDirectory.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase))
        {
            Log.Write("update-local: refused, Veneer runs from its build output; copy it elsewhere first");
            return Task.CompletedTask;
        }

        return Prepare(Available!, name => Task.FromResult<Stream>(File.OpenRead(Path.Combine(folder, name))));
    }

    /// <summary>Self-test: acts as if GitHub had answered with <paramref name="version"/>, without the network.</summary>
    public void Pretend(Version version)
    {
        Available = new UpdateInfo(version, "https://github.com/Mynamesdsuper/veneer/releases/tag/v" + version);
        Changed?.Invoke();
        announce(Available);
    }
#endif

    void Schedule()
    {
        timer.Stop();
        if (!enabled)
            return;
        // shortcut: a sleeping PC fires the timer late, at wake-up; that is fine for a daily check.
        timer.Interval = UpdateCheck.DueIn(LastCheck, DateTimeOffset.Now);
        timer.Start();
    }

    // Off the UI thread; a locked or unwritable settings file is logged, never thrown into a timer tick.
    static Task Disk(string what, Action action) => Task.Run(() =>
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            Log.Write($"could not {what}: {e.Message}");
        }
    });

    static HttpClient CreateClient(TimeSpan? timeout = null, long buffer = 1 << 20, bool api = true)
    {
        var http = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = buffer };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Veneer/{Current}"); // GitHub refuses requests without one
        if (api)
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }
}

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Win32;
using Veneer.Core;
using Veneer.Interop;

namespace Veneer.Tools.Perf;

/// <summary>
/// Measures a Veneer run from outside. See README.md next to this file.
/// <code>
///   perf idle   --app &lt;Veneer.App.exe&gt; --home &lt;sandbox folder&gt; [--minutes 10] [--out artifacts/perf] [--hide-taskbar]
///   perf stress --app &lt;Veneer.App.exe&gt; --home &lt;sandbox folder&gt; [--minutes 15] [--windows 6] [--out ...] [--hide-taskbar]
///   perf window   internal: one short-lived test window (stress mode starts these)
/// </code>
/// </summary>
static class Program
{
    const string Usage = "usage: perf idle|stress --app <Veneer.App.exe> --home <sandbox folder> [--minutes N] [--windows N] [--out <folder>] [--hide-taskbar] [-- <more Veneer arguments>]";

    [STAThread]
    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if (args is ["window"])
            return TestWindow.Run();
        if (args.Length == 0 || args[0] is not ("idle" or "stress") || Value(args, "--app") is not { } app || Value(args, "--home") is not { } home)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        bool stress = args[0] == "stress";
        app = Path.GetFullPath(app);
        home = Path.GetFullPath(home);
        double minutes = double.Parse(Value(args, "--minutes") ?? (stress ? "15" : "10"), CultureInfo.InvariantCulture);
        int windows = int.Parse(Value(args, "--windows") ?? "6", CultureInfo.InvariantCulture);
        bool hideTaskbar = args.Contains("--hide-taskbar");
        string outDir = Path.Combine(Path.GetFullPath(Value(args, "--out") ?? Path.Combine("artifacts", "perf")), $"{args[0]}-{DateTime.Now:yyyyMMdd-HHmmss}");

        if (!File.Exists(app))
            return Fail($"no such file: {app}");
        string realHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Veneer");
        if (string.Equals(home.TrimEnd('\\'), realHome, StringComparison.OrdinalIgnoreCase))
            return Fail("--home must be a sandbox folder, not your real Veneer folder (its windows.json and settings.json are overwritten)");
        if (Process.GetProcessesByName("Veneer.App").Length > 0)
            return Fail("Veneer is already running: quit it first (Ctrl+Alt+Shift+Q)");

        PrepareHome(home);
        string log = Path.Combine(home, "logs", "veneer.log");
        long logStart = File.Exists(log) ? new FileInfo(log).Length : 0;

        double seconds = minutes * 60;
        var start = new ProcessStartInfo(app) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(app)! };
        start.ArgumentList.Add("--quit-after");
        start.ArgumentList.Add((seconds + 15).ToString(CultureInfo.InvariantCulture)); // Veneer ends itself, through its normal exit path
        if (!hideTaskbar)
            start.ArgumentList.Add("--keep-taskbar");
        foreach (string extra in args.SkipWhile(a => a != "--").Skip(1))
            start.ArgumentList.Add(extra); // e.g. -- --self-test "wait:120,gc" with a Debug build
        start.Environment["VENEER_HOME"] = home;

        Console.WriteLine($"{args[0]}: {minutes} min, taskbar {(hideTaskbar ? "hidden" : "kept")}, home {home}");
        using var veneer = Process.Start(start)!;
        var main = new Meter(veneer, 0);
        Meter? watchdog = null;
        var storm = stress ? new Storm(Environment.ProcessPath!, windows) : null;
        string? problem = null;

        var clock = Stopwatch.StartNew();
        for (int tick = 1; tick <= seconds; tick++)
        {
            Thread.Sleep(Math.Max(0, (int)(tick * 1000 - clock.Elapsed.TotalMilliseconds)));
            double t = clock.Elapsed.TotalSeconds;
            if (!main.Read(t))
            {
                problem = $"Veneer exited early, after {t:F0} s (exit code {SafeExitCode(veneer)})";
                break;
            }

            if (hideTaskbar && watchdog is null && FindWatchdog(veneer) is { } w)
                watchdog = new Meter(w, t);
            watchdog?.Read(t);
            storm?.Tick();
            if (tick % 60 == 0)
                Console.WriteLine($"  {tick / 60} min: {main.Samples[^1].PrivateBytes / 1048576.0:F1} MB private, {main.Samples[^1].Handles} handles, {main.Samples[^1].Gdi} GDI, {main.Samples[^1].User} USER{(storm is null ? "" : $", {storm.Started} windows so far")}");
        }

        storm?.Stop();
        if (problem is null && !veneer.WaitForExit(TimeSpan.FromSeconds(60)))
            problem = "Veneer did not quit within 60 s of --quit-after; it is still running (quit it with Ctrl+Alt+Shift+Q)";

        string newLog = ReadFrom(log, logStart);
        var stalls = newLog.Split('\n').Where(l => l.Contains("stall:")).Select(l => l.Trim()).ToList();
        string? exitLine = newLog.Split('\n').LastOrDefault(l => l.Contains("exit ("))?.Trim();

        Directory.CreateDirectory(outDir);
        main.WriteCsv(Path.Combine(outDir, "veneer.csv"));
        watchdog?.WriteCsv(Path.Combine(outDir, "watchdog.csv"));
        var report = new StringBuilder();
        bool grows = Report(report, args[0], minutes, app, hideTaskbar, storm, main, watchdog, stalls, exitLine, problem);
        File.WriteAllText(Path.Combine(outDir, "summary.md"), report.ToString());
        Console.WriteLine();
        Console.WriteLine(report);
        Console.WriteLine($"written to {outDir}");
        return problem is null && !grows && stalls.Count == 0 ? 0 : 1;
    }

    static void PrepareHome(string home)
    {
        string profile = Path.Combine(home, "profiles", "default");
        Directory.CreateDirectory(profile);
        // A measurement must not change the PC: leave the wallpaper, accent and light/dark mode to Windows.
        File.WriteAllText(Path.Combine(profile, "windows.json"), """{ "wallpaper": "system", "accent": "system", "appearance": "system" }""");
        // Default profile, and no first-run offer window to import taskbar pins.
        File.WriteAllText(Path.Combine(home, "settings.json"), """{ "pinImportOffered": true }""");
    }

    // The watchdog is a second Veneer.App, started by the measured one.
    static Process? FindWatchdog(Process veneer)
    {
        foreach (var p in Process.GetProcessesByName("Veneer.App"))
        {
            try
            {
                if (p.Id != veneer.Id && p.StartTime >= veneer.StartTime)
                    return p;
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }

            p.Dispose();
        }

        return null;
    }

    static bool Report(StringBuilder r, string mode, double minutes, string app, bool hideTaskbar, Storm? storm, Meter main, Meter? watchdog,
        List<string> stalls, string? exitLine, string? problem)
    {
        r.AppendLine($"# Veneer perf: {mode}, {minutes} min");
        r.AppendLine();
        r.AppendLine($"- Date: {DateTime.Now:yyyy-MM-dd HH:mm}");
        r.AppendLine($"- PC: {Machine()}");
        r.AppendLine($"- App: {app}");
        r.AppendLine($"- Taskbar: {(hideTaskbar ? "hidden (watchdog running)" : "kept (--keep-taskbar, no watchdog)")}");
        if (storm is not null)
            r.AppendLine($"- Test windows: {storm.Started} opened, minimized, restored and closed ({storm.Count} at a time)");
        r.AppendLine();

        bool grows = false;
        foreach (var (name, meter) in new[] { ("Veneer", main), ("Watchdog", watchdog) })
        {
            if (meter is null || meter.Samples.Count == 0)
                continue;
            var s = meter.Samples;
            r.AppendLine($"## {name}");
            r.AppendLine();
            r.AppendLine($"CPU (share of all {Environment.ProcessorCount} logical processors): average {PerfSummary.AverageCpu(s):F2}%, highest 1 s sample {PerfSummary.MaxCpu(s):F2}%");
            r.AppendLine();
            var trends = PerfSummary.Trends(s);
            if (trends.Count == 0)
            {
                r.AppendLine($"No trend verdict: the run is shorter than {PerfSummary.MinimumSeconds / 60:F0} min.");
                r.AppendLine();
                continue;
            }

            r.AppendLine("| Counter | Start | Minutes 2-3 | Last 3 min | Highest | Verdict |");
            r.AppendLine("|---|---|---|---|---|---|");
            foreach (var t in trends)
            {
                bool bytes = t.Name is "private memory" or "working set";
                string F(double v) => bytes ? $"{v / 1048576:F1} MB" : $"{v:F0}";
                r.AppendLine($"| {t.Name} | {F(t.Start)} | {F(t.Baseline)} | {F(t.End)} | {F(t.Max)} | {(!t.Judged ? "not judged" : t.Grows ? "**GROWS**" : "flat")} |");
                grows |= t.Grows;
            }

            r.AppendLine();
        }

        r.AppendLine("## Log");
        r.AppendLine();
        r.AppendLine($"- Stalls (UI thread silent for 1 s or more): {stalls.Count}");
        foreach (var line in stalls.Take(10))
            r.AppendLine($"  - `{line}`");
        r.AppendLine($"- Exit line: `{exitLine ?? "none"}`");
        r.AppendLine();
        bool judged = PerfSummary.Trends(main.Samples).Count > 0;
        r.AppendLine($"**Result: {(problem is not null ? problem : grows ? "a counter grows (see above)" : stalls.Count > 0 ? "the UI thread stalled" : judged ? "flat" : "no problem seen; too short for a trend verdict")}**");
        return grows;
    }

    static string Machine()
    {
        string cpu = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string ?? "unknown CPU";
        const string nt = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        string build = $"{Registry.GetValue(nt, "CurrentBuild", "?")}.{Registry.GetValue(nt, "UBR", "?")}";
        double ramGb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1073741824.0;
        var screen = Screen.PrimaryScreen!.Bounds;
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return $"{cpu.Trim()}, {Environment.ProcessorCount} logical processors, {ramGb:F0} GB RAM, Windows {Registry.GetValue(nt, "DisplayVersion", "?")} build {build}, "
             + $"primary display {screen.Width}×{screen.Height} at {g.DpiX / 96 * 100:F0}%, {Screen.AllScreens.Length} display(s)";
    }

    static string ReadFrom(string path, long offset)
    {
        if (!File.Exists(path))
            return "";
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(Math.Min(offset, stream.Length), SeekOrigin.Begin);
        return new StreamReader(stream).ReadToEnd();
    }

    static string SafeExitCode(Process p)
    {
        try
        {
            return p.ExitCode.ToString(CultureInfo.InvariantCulture);
        }
        catch (InvalidOperationException)
        {
            return "?";
        }
    }

    static int Fail(string message)
    {
        Console.Error.WriteLine($"perf: {message}");
        return 2;
    }

    static string? Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

/// <summary>Reads one process once a second.</summary>
sealed class Meter
{
    readonly Process process;
    TimeSpan lastCpu;
    double lastSeconds;

    public List<PerfSample> Samples { get; } = [];

    public Meter(Process process, double seconds)
    {
        this.process = process;
        lastCpu = Cpu() ?? TimeSpan.Zero;
        lastSeconds = seconds;
    }

    /// <summary>False once the process has exited.</summary>
    public bool Read(double seconds)
    {
        try
        {
            process.Refresh();
            if (process.HasExited || Cpu() is not { } cpu)
                return false;
            var (gdi, user) = ProcessCounters.GuiObjects(process);
            double elapsed = seconds - lastSeconds;
            double cpuPercent = elapsed > 0 ? (cpu - lastCpu).TotalSeconds / elapsed / Environment.ProcessorCount * 100 : 0;
            Samples.Add(new PerfSample(seconds, cpuPercent, process.WorkingSet64, process.PrivateMemorySize64, process.HandleCount, gdi, user));
            lastCpu = cpu;
            lastSeconds = seconds;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    TimeSpan? Cpu()
    {
        try
        {
            return process.TotalProcessorTime;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public void WriteCsv(string path)
    {
        var csv = new StringBuilder("seconds,cpu_percent,working_set_mb,private_mb,handles,gdi,user\n");
        foreach (var s in Samples)
            csv.AppendLine($"{s.Seconds:F1},{s.CpuPercent:F3},{s.WorkingSet / 1048576.0:F2},{s.PrivateBytes / 1048576.0:F2},{s.Handles},{s.Gdi},{s.User}");
        File.WriteAllText(path, csv.ToString());
    }
}

/// <summary>Keeps <c>count</c> test windows alive: each is its own process that opens, minimizes, restores and closes in about 3 s.</summary>
sealed class Storm(string self, int count)
{
    readonly List<Process> alive = [];

    public int Count => count;

    public int Started { get; private set; }

    public void Tick()
    {
        alive.RemoveAll(p =>
        {
            if (!p.HasExited)
                return false;
            p.Dispose();
            return true;
        });
        // at most two new ones a second, so they do not all open and close in step
        for (int i = 0; i < 2 && alive.Count < count; i++)
        {
            alive.Add(Process.Start(new ProcessStartInfo(self, "window") { UseShellExecute = false, CreateNoWindow = true })!);
            Started++;
        }
    }

    public void Stop()
    {
        foreach (var p in alive)
        {
            try
            {
                if (!p.HasExited)
                    p.Kill();
            }
            catch (InvalidOperationException)
            {
            }

            p.Dispose();
        }

        alive.Clear();
    }
}

/// <summary>One test window: shown, then minimized, restored and closed, one step a second.</summary>
static class TestWindow
{
    public static int Run()
    {
        var form = new Form
        {
            Text = $"Veneer perf window {Environment.ProcessId}",
            Size = new Size(360, 220),
            StartPosition = FormStartPosition.Manual,
            Location = new Point(Random.Shared.Next(100, 900), Random.Shared.Next(100, 500)),
        };
        int step = 0;
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) =>
        {
            switch (++step)
            {
                case 1: form.WindowState = FormWindowState.Minimized; break;
                case 2: form.WindowState = FormWindowState.Normal; break;
                default: timer.Stop(); form.Close(); break;
            }
        };
        form.Shown += (_, _) => timer.Start();
        Application.Run(form);
        return 0;
    }
}

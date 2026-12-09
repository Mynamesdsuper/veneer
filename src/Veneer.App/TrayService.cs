using System.Diagnostics;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Tray;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Veneer's side of the tray host: starts it while a bar has a <c>tray</c> module, restarts it when it dies (at most
/// 3 times in 10 minutes), and keeps the icon list it sends. UI thread only.
/// </summary>
sealed class TrayService(nint messageWindow, Dispatcher dispatcher) : IDisposable
{
    const int WM_COPYDATA = 0x004A;
    const int MaxRestarts = 3;
    static readonly TimeSpan RestartWindow = TimeSpan.FromMinutes(10);

    readonly Queue<DateTime> exits = new();
    Process? host;
    bool wanted;
    bool disposed;

    public IReadOnlyList<TrayEntry> Entries { get; private set; } = [];

    /// <summary>False once the host kept dying: the panel says so instead of staying empty.</summary>
    public bool Available { get; private set; } = true;

    public event Action? Changed;

    public void SetWanted(bool value)
    {
        wanted = value;
        if (value)
            Start();
        else
            Stop();
    }

    void Start()
    {
        if (host is not null || !Available || disposed)
            return;
        // Not before Explorer's taskbar exists: a host first would keep a starting Explorer from announcing itself.
        if (ExplorerTray.Find() == 0)
        {
            Log.Write("tray host waits for Explorer");
            return;
        }

        try
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!, $"{TrayHostProcess.Argument} {Environment.ProcessId} {messageWindow}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            host = Process.Start(start);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Write($"tray host not started: {e.Message}");
        }

        if (host is null)
            return;
        host.EnableRaisingEvents = true;
        host.Exited += OnExited;
        Log.Write($"tray host {host.Id} started");
    }

    void Stop()
    {
        if (host is not { } running)
            return;
        host = null;
        running.Exited -= OnExited;
        try
        {
            running.Kill(); // it holds no system state: apps' icons are in Explorer too
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // already gone
        }

        running.Dispose();
        SetEntries([]);
    }

    void OnExited(object? sender, EventArgs e) => dispatcher.BeginInvoke(() =>
    {
        if (!ReferenceEquals(sender, host))
            return;
        int code = host!.ExitCode;
        host.Dispose();
        host = null;
        SetEntries([]);
        if (code == TrayHostProcess.ExplorerEnded)
        {
            Log.Write("tray host left with Explorer; a new one starts when Explorer is back");
            return; // OnShellRestarted starts it
        }

        Log.Write($"tray host ended unexpectedly (code {code})");
        if (!wanted || disposed)
            return;
        var now = DateTime.UtcNow;
        exits.Enqueue(now);
        while (exits.Peek() < now - RestartWindow)
            exits.Dequeue();
        if (exits.Count > MaxRestarts)
        {
            Available = false;
            Log.Write($"tray host ended {exits.Count} times in {RestartWindow.TotalMinutes} minutes: not restarted");
            Changed?.Invoke();
            return;
        }

        Start();
    });

    /// <summary>Explorer is back (TaskbarCreated): start the host again if a bar wants it.</summary>
    public void OnShellRestarted()
    {
        if (wanted)
            Start();
    }

    /// <summary>The host's WM_COPYDATA. True when the message was the host's list.</summary>
    public bool WndProc(int msg, nint wParam, nint lParam)
    {
        if (msg != WM_COPYDATA || host is null || TrayActions.ProcessOf(wParam) != host.Id)
            return false;
        var (kind, data) = TrayActions.ReadCopyData(lParam);
        if (kind != TrayWire.Kind)
            return false;
        if (TrayWire.Decode(data) is { } list)
            dispatcher.BeginInvoke(() => SetEntries(list)); // let the host's send return at once
        else
            Log.Write($"tray host sent a list Veneer cannot read ({data.Length} bytes)");
        return true;
    }

    void SetEntries(IReadOnlyList<TrayEntry> list)
    {
        if (Entries.Count == 0 && list.Count == 0)
            return;
        if (list.Count != Entries.Count)
            Log.Write($"background apps: {list.Count} icon(s)");
        Entries = list;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        disposed = true;
        Stop();
    }

    /// <summary>At exit: no restart, but the host keeps running until Veneer's process ends (see App.Cleanup).</summary>
    public void Detach()
    {
        disposed = true;
        if (host is { } running)
            running.Exited -= OnExited;
    }
}

// Block 12a spike: can a widget window live on the desktop: above the wallpaper and the icons, below every app
// window, still there after Win+D / show desktop, with Wallpaper Engine running, and after an Explorer restart?
// No code in other processes and no SetParent into Explorer's windows (a parent in another process shares the input
// queue: our UI thread could wait for Explorer). Throwaway code. Usage:
//   DesktopWidgets [--mode desktop|bottom|normal] [--raise-on-show-desktop] [--noactivate] [--seconds N] [--slot N]
//     desktop  keep the window directly above the shell's desktop window (WM_WINDOWPOSCHANGING)
//     bottom   HWND_BOTTOM (expected: hidden behind the desktop window)
//     normal   a plain window, no z-order handling
//     --raise-on-show-desktop  while the desktop is the foreground window (Win+D, click on the desktop), lift the
//                              widget to the top without activating it; back down when an app comes to the front
//     --raise-topmost  raise as HWND_TOPMOST instead of HWND_TOP
//     --trace-shell  log every WinEvent on Progman, WorkerW and Shell_TrayWnd (what does Win+D send?)
// Logs every change of: visible, minimized, on top at its center (WindowFromPoint), its place above the desktop
// window (0 = directly above, -1 = below it), the foreground window's class, the desktop window's handle.
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

static class Program
{
    public static readonly Stopwatch Clock = Stopwatch.StartNew();
    public static void Log(string text) => Console.WriteLine($"{Clock.Elapsed.TotalSeconds,8:0.000}  {text}");

    [STAThread]
    static void Main(string[] args)
    {
        string mode = "desktop";
        int seconds = 0, slot = 0;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--mode") mode = args[++i];
            else if (args[i] == "--seconds") seconds = int.Parse(args[++i]);
            else if (args[i] == "--slot") slot = int.Parse(args[++i]); // 200 px lower per slot, to compare runs side by side
        Widget.Trace = args.Contains("--trace-shell");
        Widget.RaiseTopmost = args.Contains("--raise-topmost");
        var widget = new Widget(mode, args.Contains("--raise-on-show-desktop"), args.Contains("--noactivate"), slot);
        Log($"mode {mode}, raise on show desktop {widget.RaiseOnShowDesktop}, noactivate {widget.NoActivate}");
        if (seconds > 0)
        {
            var quit = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
            quit.Tick += (_, _) => Application.Exit();
            quit.Start();
        }
        Application.Run(widget);
        Log("quit");
    }
}

sealed class Widget : Form
{
    const int WM_WINDOWPOSCHANGING = 0x0046, WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint GW_HWNDNEXT = 2, GW_HWNDPREV = 3, GA_ROOT = 2;
    const uint EVENT_SYSTEM_FOREGROUND = 0x0003, WINEVENT_OUTOFCONTEXT = 0;
    static readonly IntPtr HWND_TOP = 0, HWND_BOTTOM = 1, HWND_TOPMOST = -1;

    [StructLayout(LayoutKind.Sequential)]
    struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);

    public readonly bool RaiseOnShowDesktop, NoActivate;
    public static bool Trace, RaiseTopmost; // RaiseTopmost: raised = HWND_TOPMOST (the shell re-raises the desktop over HWND_TOP)
    readonly string mode;
    readonly int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    readonly WinEventProc onForeground; // kept: the hook holds only a native pointer
    readonly IntPtr hook;
    readonly System.Windows.Forms.Timer poll = new() { Interval = 250 }; // spike only: the real thing must not poll
    bool raised;
    string Tag => $"{mode}{(RaiseOnShowDesktop ? " + raise" : "")}";
    string last = "";
    int clicks;

    public Widget(string mode, bool raiseOnShowDesktop, bool noActivate, int slot)
    {
        this.mode = mode;
        RaiseOnShowDesktop = raiseOnShowDesktop;
        NoActivate = noActivate;
        Text = "Veneer desktop widget spike";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        var work = Screen.PrimaryScreen!.WorkingArea;
        Bounds = new Rectangle(work.Right - 340, work.Top + 120 + 200 * slot, 300, 170);
        BackColor = Color.FromArgb(40, 60, 70);
        var label = new Label
        {
            Dock = DockStyle.Top, Height = 70, ForeColor = Color.White, Font = new Font("Segoe UI", 11),
            Text = $"{Tag}\nclick me: 0", TextAlign = ContentAlignment.MiddleCenter,
        };
        label.Click += (_, _) => { label.Text = $"{Tag}\nclick me: {++clicks}"; Program.Log($"click {clicks}"); };
        var note = new TextBox { Dock = DockStyle.Bottom, Font = new Font("Segoe UI", 11), PlaceholderText = "type here (keyboard test)" };
        note.TextChanged += (_, _) => Program.Log($"typed: {note.Text}");
        Controls.Add(note);
        Controls.Add(label);

        onForeground = (_, ev, hwnd, obj, _, _, _) =>
        {
            if (ev == EVENT_SYSTEM_FOREGROUND) OnForeground(hwnd);
            else if (Trace && obj == 0 && hwnd != 0 && ClassOf(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd")
                Program.Log($"event 0x{ev:X4} on {ClassOf(hwnd)} {hwnd:X}");
        };
        // Trace: every event on the desktop's own windows, to find what Win+D sends (spike only: wide hook).
        hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, onForeground, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (Trace)
        {
            var system = SetWinEventHook(0x0001, 0x0017, 0, onForeground, 0, 0, WINEVENT_OUTOFCONTEXT);
            var objects = SetWinEventHook(0x8000, 0x8020, 0, onForeground, 0, 0, WINEVENT_OUTOFCONTEXT);
            Program.Log($"hooks: foreground {hook:X}, system {system:X}, objects {objects:X}");
        }
        poll.Tick += (_, _) => Report("poll");
        poll.Start();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= WS_EX_TOOLWINDOW | (NoActivate ? WS_EX_NOACTIVATE : 0); // no Alt+Tab, no taskbar button
            return p;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Settle("shown");
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        UnhookWinEvent(hook);
        base.OnFormClosed(e);
    }

    static IntPtr Raised => RaiseTopmost ? HWND_TOPMOST : HWND_TOP;
    // Placing after a non-topmost window also drops the topmost flag, so lowering needs no HWND_NOTOPMOST step.
    IntPtr ZAnchor() => mode == "bottom" ? HWND_BOTTOM : GetWindow(GetShellWindow(), GW_HWNDPREV);

    void Settle(string why)
    {
        if (mode == "normal") return;
        SetWindowPos(Handle, raised ? Raised : ZAnchor(), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        Report(why);
    }

    void OnForeground(IntPtr hwnd)
    {
        string cls = ClassOf(hwnd);
        bool desktop = cls is "Progman" or "WorkerW";
        if (RaiseOnShowDesktop && desktop != raised && hwnd != Handle)
        {
            raised = desktop;
            Settle(raised ? "raised (desktop in front)" : "lowered (app in front)");
        }
        Report($"foreground {cls}");
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_WINDOWPOSCHANGING && mode != "normal")
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(m.LParam);
            if ((pos.flags & SWP_NOZORDER) == 0)
            {
                var want = raised ? Raised : ZAnchor();
                if (want == Handle) pos.flags |= SWP_NOZORDER; // already where it belongs
                else pos.hwndInsertAfter = want;
                Marshal.StructureToPtr(pos, m.LParam, false);
            }
        }
        else if (m.Msg == WM_MOUSEACTIVATE && NoActivate)
        {
            m.Result = MA_NOACTIVATE;
            return;
        }
        else if (m.Msg == taskbarCreated)
        {
            Program.Log("TaskbarCreated (Explorer restarted)");
            Settle("after Explorer restart");
        }
        base.WndProc(ref m);
    }

    void Report(string why)
    {
        var shell = GetShellWindow();
        var center = new POINT { X = Left + Width / 2, Y = Top + Height / 2 };
        var atCenter = GetAncestor(WindowFromPoint(center), GA_ROOT);
        string state = $"visible {IsWindowVisible(Handle)}, minimized {IsIconic(Handle)}, " +
                       $"on top at center {(atCenter == Handle ? "yes" : "no: " + ClassOf(atCenter))}, " +
                       $"place above desktop {Place(shell)}, foreground {ClassOf(GetForegroundWindow())}, " +
                       $"desktop window {shell:X}";
        if (state == last) return;
        last = state;
        Program.Log($"[{why}] {state}");
    }

    // Number of visible top-level windows between this one and the desktop window; -1 = below it, -2 = not found.
    int Place(IntPtr shell)
    {
        int between = 0;
        for (var h = GetWindow(Handle, GW_HWNDNEXT); h != 0; h = GetWindow(h, GW_HWNDNEXT))
        {
            if (h == shell) return between;
            if (IsWindowVisible(h)) between++;
        }
        for (var h = GetWindow(Handle, GW_HWNDPREV); h != 0; h = GetWindow(h, GW_HWNDPREV))
            if (h == shell) return -1;
        return -2;
    }

    static string ClassOf(IntPtr hwnd)
    {
        if (hwnd == 0) return "(none)";
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }
}

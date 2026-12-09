// Phase 10a spike: can Veneer see and use other apps' notification-area icons with no hooks and no DLLs in other
// processes? Shell_NotifyIcon sends WM_COPYDATA to the first top-level "Shell_TrayWnd" window. We create a second
// one, topmost, on its own thread; it records the icons and passes every message on to Explorer's taskbar, so the
// taskbar keeps working and nothing is lost when we quit. Throwaway code. Usage:
//   TrayHost [--broadcast] [--seconds N] [--own-icon] [--balloon]
//     --broadcast  send "TaskbarCreated" so running apps add their icons again (that is how we learn the ones that exist)
//     --seconds N  quit after N seconds (default: when the panel closes)
//     --own-icon   add, change and remove an icon of our own (goes through our host like any app's)
//     --balloon    with --own-icon: also show a balloon, to check that Explorer still shows notifications
// The panel shows the icons: left click, right click and double click are passed on to the app.
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static unsafe class Program
{
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static void Log(string text) => Console.WriteLine($"{Clock.ElapsedMilliseconds,7} ms  {text}");

    [STAThread]
    static int Main(string[] args)
    {
        int seconds = 0;
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--seconds") seconds = int.Parse(args[++i]);

        if (args.Contains("--no-host")) { AppBarCheck("without our host"); return 0; }
        if (args is ["--app", var version]) return TestApp.Run(uint.Parse(version));
        var panel = new Panel();
        _ = panel.Handle; // the host thread calls BeginInvoke on it before Application.Run
        var host = new Host(panel);
        host.Start();
        Log($"host 0x{host.Hwnd:X}; first Shell_TrayWnd is ours: {Native.FindWindowW("Shell_TrayWnd", null) == host.Hwnd}; Explorer's 0x{host.Explorer():X}");

        AppBarCheck("before broadcast");
        if (args.Contains("--broadcast"))
        {
            int msg = Native.RegisterWindowMessageW("TaskbarCreated");
            Log($"broadcast TaskbarCreated (0x{msg:X}): {Native.SendNotifyMessageW(0xFFFF, (uint)msg, 0, 0)}");
        }

        // After our host exists, so their icons come to us.
        if (args.Contains("--test-apps"))
            foreach (var v in new[] { "0", "4" })
                Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--app {v}") { UseShellExecute = false });
        OwnIcon? own = args.Contains("--own-icon") ? new OwnIcon(panel, args.Contains("--balloon")) : null;
        if (seconds > 0)
        {
            var t = new System.Windows.Forms.Timer { Interval = seconds * 1000 };
            t.Tick += (_, _) => panel.Close();
            t.Start();
        }
        Application.Run(panel);
        own?.Dispose();
        AppBarCheck("at the end");
        host.Stop();
        Log($"after stop: first Shell_TrayWnd 0x{Native.FindWindowW("Shell_TrayWnd", null):X}; taken back by events {host.Retaken} times, lost and seen by the 2 s check {host.LostTop} times; icons seen {host.Seen}");
        return 0;
    }

    // SHAppBarMessage also goes to "Shell_TrayWnd" (WM_COPYDATA, dwData 0): it must still get Explorer's answer.
    static void AppBarCheck(string when)
    {
        var abd = new Native.APPBARDATA { cbSize = (uint)sizeof(Native.APPBARDATA) };
        nint state = Native.SHAppBarMessage(4 /* ABM_GETSTATE */, ref abd);
        nint pos = Native.SHAppBarMessage(5 /* ABM_GETTASKBARPOS */, ref abd);
        Log($"app bar check {when}: state {state}, taskbar pos ok {pos} rect ({abd.rc.Left},{abd.rc.Top},{abd.rc.Right},{abd.rc.Bottom})");
    }

    public sealed class TrayIcon
    {
        public required string Key;
        public nint Hwnd;
        public uint Id, CallbackMessage, Version;
        public string Tip = "";
        public bool Hidden;
        public Bitmap? Image;
    }

    // The fake "Shell_TrayWnd": its own thread, so a busy UI thread never makes other apps wait.
    sealed class Host(Panel panel)
    {
        public nint Hwnd;
        public int LostTop, Seen, Retaken;
        Native.WinEventProc? winEvent; // kept alive like proc
        readonly int taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
        readonly Dictionary<string, TrayIcon> icons = [];
        Native.WndProc? proc; // kept alive: the window keeps a pointer to it
        Thread? thread;
        System.Threading.Timer? watch;

        uint ExplorerPid() { Native.GetWindowThreadProcessId(Explorer(), out uint pid); return pid; }

        public nint Explorer()
        {
            nint w = 0;
            while ((w = Native.FindWindowExW(0, w, "Shell_TrayWnd", null)) != 0)
                if (w != Hwnd) return w;
            return 0;
        }

        public void Start()
        {
            var ready = new ManualResetEventSlim();
            thread = new Thread(() =>
            {
                proc = WndProc;
                var wc = new Native.WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(Native.WNDCLASSEXW), lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc),
                    hInstance = Native.GetModuleHandleW(null), lpszClassName = (char*)Marshal.StringToHGlobalUni("Shell_TrayWnd"),
                };
                Log($"RegisterClassEx: {Native.RegisterClassExW(ref wc)}");
                // WS_EX_TOPMOST | WS_EX_TOOLWINDOW, WS_POPUP, never shown. FindWindow walks the z-order, hidden windows too.
                Hwnd = Native.CreateWindowExW(0x8 | 0x80, "Shell_TrayWnd", "", 0x80000000, 0, 0, 0, 0, 0, 0, wc.hInstance, 0);
                Top("start");
                // Take first place back as soon as Explorer moves its taskbar: no polling, events only.
                Native.GetWindowThreadProcessId(Explorer(), out uint explorerPid);
                winEvent = (_, ev, w, _, _, _, _) =>
                {
                    if (Native.FindWindowW("Shell_TrayWnd", null) is var first && first != Hwnd && first != 0)
                    {
                        Retaken++;
                        Top($"event 0x{ev:X} on 0x{w:X}");
                    }
                };
                Native.SetWinEventHook(0x0003, 0x0003, 0, winEvent, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, any process
                Native.SetWinEventHook(0x8002, 0x8004, 0, winEvent, explorerPid, 0, 0); // OBJECT_SHOW..OBJECT_REORDER, Explorer only
                ready.Set();
                while (Native.GetMessageW(out var m, 0, 0, 0) > 0)
                {
                    Native.TranslateMessage(ref m);
                    Native.DispatchMessageW(ref m);
                }
            }) { IsBackground = true, Name = "tray host" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
            // Diagnostic only: how often does Explorer's taskbar get in front of ours?
            watch = new System.Threading.Timer(_ =>
            {
                if (Native.FindWindowW("Shell_TrayWnd", null) is var first && first != Hwnd)
                {
                    LostTop++;
                    Log($"LOST first place to 0x{first:X} (visible {Native.IsWindowVisible(first)}); taking it back");
                    Native.PostMessageW(Hwnd, 0x8000 /* WM_APP */, 0, 0);
                }
            }, null, 2000, 2000);
        }

        public void Stop()
        {
            watch?.Dispose();
            Native.PostMessageW(Hwnd, 0x0010 /* WM_CLOSE */, 0, 0);
            thread?.Join(3000);
        }

        void Top(string why) => Log($"topmost ({why}): {Native.SetWindowPos(Hwnd, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x2 | 0x1 | 0x10 /* NOMOVE NOSIZE NOACTIVATE */)}");

        nint WndProc(nint hwnd, uint msg, nint w, nint l)
        {
            switch (msg)
            {
                case 0x004A: // WM_COPYDATA
                    try { return CopyData(w, l); }
                    catch (Exception ex) { Log($"COPYDATA failed: {ex}"); return 0; } // never let it escape into native code
                case 0x0002: // WM_DESTROY
                    Native.PostQuitMessage(0);
                    return 0;
                case 0x8000:
                    Top("taken back");
                    return 0;
            }
            if (msg == taskbarCreated)
            {
                Log("TaskbarCreated received (Explorer restarted, or our own broadcast)");
                Top("TaskbarCreated");
                return 0;
            }
            if (msg == 0x0111 /* WM_COMMAND */ || msg >= 0x0400 /* WM_USER */)
            {
                // Unknown traffic for the taskbar: log it to learn what exists. Only WM_COMMAND is passed on (no pointers).
                Log($"other message 0x{msg:X} w 0x{w:X} l 0x{l:X} from the outside");
                if (msg == 0x0111 && Explorer() is var e and not 0)
                    Native.PostMessageW(e, msg, w, l);
            }
            return Native.DefWindowProcW(hwnd, msg, w, l);
        }

        nint CopyData(nint sender, nint l)
        {
            var cds = (Native.COPYDATASTRUCT*)l;
            if (cds->dwData == 1)
                Record((byte*)cds->lpData, cds->cbData, sender);
            else
                Log($"WM_COPYDATA kind {cds->dwData} ({cds->cbData} bytes) from 0x{sender:X}: words {string.Join(" ", Enumerable.Range(0, (int)cds->cbData / 4).Select(i => ((uint*)cds->lpData)[i].ToString("X")))}");
            // Pass it on unchanged: Windows copies the data again for Explorer. Its answer goes back to the app.
            var explorer = Explorer();
            if (explorer == 0)
                return cds->dwData == 1 ? 1 : 0;
            var ok = Native.SendMessageTimeoutW(explorer, 0x004A, sender, l, 0x2 /* SMTO_ABORTIFHUNG */, 4000, out var result);
            if (cds->dwData != 1) Log($"  Explorer answered 0x{result:X} (ok {ok}); our pid {Environment.ProcessId}, Explorer pid {ExplorerPid()}");
            // An add for an icon Explorer already has (after our TaskbarCreated) fails there; some apps then retry every
            // second for ever. The icon is on the taskbar already, so tell the app it worked.
            if (cds->dwData == 1 && result == 0 && *(uint*)((byte*)cds->lpData + 4) == 0)
            {
                Log("  Explorer refused the add (already there): answering yes");
                result = 1;
            }
            if (ok == 0)
                    Log($"  forward to Explorer FAILED (error {Marshal.GetLastWin32Error()})");
            return result;
        }

        // Shell_NotifyIcon's payload: int signature, uint NIM_ message, then NOTIFYICONDATAW with 32-bit handles.
        static Bitmap Small(Icon ico)
        {
            int s = Native.GetSystemMetrics(49 /* SM_CXSMICON */);
            using var big = ico.ToBitmap();
            var b = new Bitmap(s, s);
            using var g = Graphics.FromImage(b);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(big, 0, 0, s, s);
            return b;
        }

        void Record(byte* p, uint size, nint sender)
        {
            uint sig = *(uint*)p, nim = *(uint*)(p + 4);
            byte* n = p + 8;
            uint flags = *(uint*)(n + 12);
            nint hwnd = (nint)(*(uint*)(n + 4));
            uint id = *(uint*)(n + 8);
            Guid guid = (flags & 0x20) != 0 ? *(Guid*)(n + 936) : Guid.Empty;
            string key = guid != Guid.Empty ? guid.ToString() : $"{hwnd:X}/{id}";
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            string exe = "?";
            try { exe = Process.GetProcessById((int)pid).ProcessName; } catch { }

            icons.TryGetValue(key, out var icon);
            switch (nim)
            {
                case 0 or 1: // NIM_ADD, NIM_MODIFY
                    icon ??= new TrayIcon { Key = key };
                    // GUID icons may send hWnd 0 in later calls: keep the window we know.
                    if (hwnd != 0) { icon.Hwnd = hwnd; icon.Id = id; }
                    if ((flags & 0x1) != 0) icon.CallbackMessage = *(uint*)(n + 16);
                    if ((flags & 0x4) != 0) icon.Tip = new string((char*)(n + 24));
                    if ((flags & 0x8) != 0)
                    {
                        uint state = *(uint*)(n + 280), mask = *(uint*)(n + 284);
                        if ((mask & 1) != 0) icon.Hidden = (state & 1) != 0;
                    }
                    if ((flags & 0x2) != 0 && *(uint*)(n + 20) is var h and not 0)
                    {
                        // The handle belongs to the app and may be destroyed later: copy it now.
                        nint copy = Native.CopyIcon((nint)h);
                        if (copy != 0)
                        {
                            // Native size: the app gives the small icon for the system DPI; scaling it up blurs it.
                            // Apps send 16, 32 or odd sizes: draw them all at the small-icon size, like the taskbar.
                            using (var ico = Icon.FromHandle(copy)) icon.Image = Small(ico);
                            Native.DestroyIcon(copy);
                        }
                    }
                    if ((flags & 0x10) != 0)
                        Log($"  balloon: \"{new string((char*)(n + 804))}\"");
                    if (nim == 0) Seen++;
                    icons[key] = icon;
                    break;
                case 2: // NIM_DELETE
                    icons.Remove(key);
                    break;
                case 4: // NIM_SETVERSION
                    if (icon is not null) icon.Version = *(uint*)(n + 800);
                    break;
            }
            Log($"NIM {nim} sig 0x{sig:X} size {size} {exe} key {key} flags 0x{flags:X} tip \"{icon?.Tip}\" hidden {icon?.Hidden} v{icon?.Version} image {icon?.Image is not null}");
            var snapshot = icons.Values.ToList();
            if (panel.IsHandleCreated && !panel.IsDisposed) panel.BeginInvoke(() => panel.Show(snapshot));
        }
    }

    // The test panel: one button per icon. Clicks reach the app the way the taskbar sends them.
    sealed class Panel : Form
    {
        readonly FlowLayoutPanel flow = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(40, 40, 48) };
        readonly ToolTip tips = new();

        public Panel()
        {
            Text = "TrayHost spike: background apps";
            Size = new Size(420, 260);
            StartPosition = FormStartPosition.Manual;
            Location = new Point(Screen.PrimaryScreen!.WorkingArea.Right - 440, Screen.PrimaryScreen.WorkingArea.Bottom - 280);
            TopMost = true;
            Controls.Add(flow);
        }

        public void Show(List<TrayIcon> icons)
        {
            flow.SuspendLayout();
            flow.Controls.Clear();
            foreach (var icon in icons.Where(i => !i.Hidden))
            {
                var b = new PictureBox { Size = new Size(44, 44), Image = icon.Image, SizeMode = PictureBoxSizeMode.CenterImage, Margin = new Padding(4) };
                tips.SetToolTip(b, icon.Tip);
                b.MouseUp += (_, e) => Click(icon, e.Button == MouseButtons.Right ? 1 : 0, b);
                b.DoubleClick += (_, _) => Click(icon, 2, b);
                flow.Controls.Add(b);
            }
            flow.ResumeLayout();
        }

        static void Click(TrayIcon icon, int kind, Control at)
        {
            Native.GetWindowThreadProcessId(icon.Hwnd, out uint pid);
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint fgPid);
            bool allowed = Native.AllowSetForegroundWindow(pid); // the app's window or menu needs to come to the front
            Log($"allow foreground for pid {pid}: {allowed} (error {Marshal.GetLastWin32Error()}); foreground pid {fgPid}, ours {Environment.ProcessId}");
            var c = at.PointToScreen(new Point(at.Width / 2, at.Height / 2));
            uint[] mouse = kind switch { 1 => [0x204, 0x205], 2 => [0x203, 0x202], _ => [0x201, 0x202] };
            foreach (var m in mouse) Post(icon, m, c);
            if (icon.Version >= 4)
                Post(icon, kind == 1 ? 0x7Bu /* WM_CONTEXTMENU */ : 0x400u /* NIN_SELECT */, c);
            Log($"click kind {kind} sent to \"{icon.Tip}\" (v{icon.Version}, message 0x{icon.CallbackMessage:X})");
        }

        static void Post(TrayIcon icon, uint mouse, Point at)
        {
            // Version 4: wParam = anchor x/y, lParam = event | id << 16. Older: wParam = id, lParam = event.
            nint w = icon.Version >= 4 ? (nint)(uint)((at.X & 0xFFFF) | (at.Y << 16)) : (nint)icon.Id;
            nint l = icon.Version >= 4 ? (nint)(uint)(mouse | (icon.Id << 16)) : (nint)mouse;
            Native.PostMessageW(icon.Hwnd, icon.CallbackMessage, w, l);
        }
    }

    // A stand-in for a real app (its own process): logs every tray callback and, on a left click or a double click,
    // shows its window and tries to come to the front, the way apps do. Tells us what arrives and whether it may.
    static class TestApp
    {
        public static int Run(uint version)
        {
            var form = new Form { Text = $"TrayHost test app v{version}", Size = new Size(360, 160), StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = true };
            var owner = new Callback(version, form);
            owner.CreateHandle(new CreateParams());
            var data = new Native.NOTIFYICONDATAW
            {
                cbSize = (uint)sizeof(Native.NOTIFYICONDATAW), hWnd = owner.Handle, uID = 1,
                uFlags = 0x1 | 0x2 | 0x4, uCallbackMessage = 0x8123, hIcon = (version == 4 ? SystemIcons.Shield : SystemIcons.Question).Handle,
            };
            data.SetTip($"TrayHost test app v{version}");
            Log($"[app v{version}] add {Native.Shell_NotifyIconW(0, ref data)}");
            if (version == 4)
            {
                data.uTimeoutOrVersion = 4;
                Log($"[app v{version}] set version {Native.Shell_NotifyIconW(4, ref data)}");
            }
            var quit = new System.Windows.Forms.Timer { Interval = 300_000 };
            quit.Tick += (_, _) => Application.ExitThread();
            quit.Start();
            Application.Run();
            Native.Shell_NotifyIconW(2, ref data);
            return 0;
        }

        sealed class Callback(uint version, Form form) : NativeWindow
        {
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x8123)
                {
                    uint ev = (uint)(m.LParam & 0xFFFF);
                    Log($"[app v{version}] callback event 0x{ev:X} w 0x{m.WParam:X} l 0x{m.LParam:X}");
                    if (ev == (version == 4 ? 0x400u : 0x202u) || ev == 0x203)
                    {
                        form.Show();
                        bool ok = Native.SetForegroundWindow(form.Handle);
                        Log($"[app v{version}] SetForegroundWindow {ok}, in front now: {Native.GetForegroundWindow() == form.Handle}");
                    }
                }
                base.WndProc(ref m);
            }
        }
    }

    // An icon of our own, added with the normal Shell_NotifyIcon from the UI thread: it reaches our host like any app's.
    sealed class OwnIcon : IDisposable
    {
        readonly NativeWindow owner = new();
        Native.NOTIFYICONDATAW data;

        public OwnIcon(Form form, bool balloon)
        {
            owner.CreateHandle(new CreateParams());
            data = new Native.NOTIFYICONDATAW
            {
                cbSize = (uint)sizeof(Native.NOTIFYICONDATAW), hWnd = owner.Handle, uID = 7,
                uFlags = 0x1 | 0x2 | 0x4, uCallbackMessage = 0x8001, hIcon = SystemIcons.Information.Handle,
            };
            data.SetTip("TrayHost own icon");
            Log($"own NIM_ADD: {Native.Shell_NotifyIconW(0, ref data)}");
            data.uTimeoutOrVersion = 4;
            Log($"own NIM_SETVERSION 4: {Native.Shell_NotifyIconW(4, ref data)}");
            data.SetTip("TrayHost own icon, changed");
            Log($"own NIM_MODIFY: {Native.Shell_NotifyIconW(1, ref data)}");
            if (balloon)
            {
                data.uFlags = 0x10;
                data.SetInfo("TrayHost spike", "Explorer still shows notifications.");
                Log($"own balloon: {Native.Shell_NotifyIconW(1, ref data)}");
            }
        }

        public void Dispose()
        {
            Log($"own NIM_DELETE: {Native.Shell_NotifyIconW(2, ref data)}");
            owner.DestroyHandle();
        }
    }
}

static unsafe class Native
{
    public delegate nint WndProc(nint hwnd, uint msg, nint w, nint l);
    public delegate void WinEventProc(nint hook, uint ev, nint hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32")] public static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32")] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] public static extern int GetSystemMetrics(int index);
    [DllImport("user32")] public static extern nint GetForegroundWindow();

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public nint hwnd; public uint message; public nint wParam, lParam; public uint time; public int x, y; }
    [StructLayout(LayoutKind.Sequential)] public struct COPYDATASTRUCT { public nint dwData; public uint cbData; public nint lpData; }
    [StructLayout(LayoutKind.Sequential)] public struct APPBARDATA { public uint cbSize; public nint hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public nint lParam; }
    [StructLayout(LayoutKind.Sequential)]
    public struct WNDCLASSEXW
    {
        public uint cbSize, style; public nint lpfnWndProc; public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground; public char* lpszMenuName, lpszClassName; public nint hIconSm;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATAW
    {
        public uint cbSize; public nint hWnd; public uint uID, uFlags, uCallbackMessage; public nint hIcon;
        public fixed char szTip[128]; public uint dwState, dwStateMask; public fixed char szInfo[256];
        public uint uTimeoutOrVersion; public fixed char szInfoTitle[64]; public uint dwInfoFlags; public Guid guidItem; public nint hBalloonIcon;
        public void SetTip(string s) { fixed (char* p = szTip) Copy(s, p, 128); }
        public void SetInfo(string title, string text) { fixed (char* t = szInfoTitle) Copy(title, t, 64); fixed (char* p = szInfo) Copy(text, p, 256); }
        static void Copy(string s, char* dst, int max) { int n = Math.Min(s.Length, max - 1); for (int i = 0; i < n; i++) dst[i] = s[i]; dst[n] = '\0'; }
    }

    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindowW(string cls, string? name);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint FindWindowExW(nint parent, nint after, string cls, string? name);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessageW(string name);
    [DllImport("user32")] public static extern bool SendNotifyMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] public static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32", SetLastError = true)] public static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint w, nint l, uint flags, uint timeout, out nint result);
    [DllImport("user32")] public static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern nint CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32")] public static extern nint DefWindowProcW(nint hwnd, uint msg, nint w, nint l);
    [DllImport("user32")] public static extern int GetMessageW(out MSG m, nint hwnd, uint min, uint max);
    [DllImport("user32")] public static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32")] public static extern nint DispatchMessageW(ref MSG m);
    [DllImport("user32")] public static extern void PostQuitMessage(int code);
    [DllImport("user32")] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32", SetLastError = true)] public static extern bool AllowSetForegroundWindow(uint pid);
    [DllImport("user32")] public static extern nint CopyIcon(nint icon);
    [DllImport("user32")] public static extern bool DestroyIcon(nint icon);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandleW(string? name);
    [DllImport("shell32")] public static extern nint SHAppBarMessage(uint msg, ref APPBARDATA data);
    [DllImport("shell32")] public static extern bool Shell_NotifyIconW(uint msg, ref NOTIFYICONDATAW data);
}

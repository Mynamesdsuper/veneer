// Phase 9d spike: can a plain shell hook window (RegisterShellHookWindow: no hooks, no DLLs in other processes)
// answer HSHELL_GETMINRECT, so Windows' own minimize animation goes to a rect we choose (the dock icon)?
// Throwaway code. Usage:
//   GetMinRect [--rounds N] [--no-answer] [--animate]
//                                           --animate: turn the minimize animation on for this session only
//                                           (no registry write) and put it back at the end.
//                                           Hook window + red marker at the target; starts a child that
//                                           minimizes and restores its own window N times, then both quit.
//   GetMinRect --child N                    the test window (another process, like a real app).
// Prints every shell hook message it gets. Watch whether the blue window shrinks into the red box.
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class Program
{
    const int HSHELL_GETMINRECT = 5;
    const uint SPI_GETANIMATION = 0x0048, SPI_SETANIMATION = 0x0049;

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct SHELLHOOKINFO { public IntPtr hwnd; public RECT rc; }
    [StructLayout(LayoutKind.Sequential)] struct ANIMATIONINFO { public uint cbSize; public int iMinAnimate; }
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public ushort PartitionId;
        public IntPtr RegionSize; public uint State, Protect, Type;
    }

    [DllImport("user32")] static extern bool RegisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32")] static extern bool DeregisterShellHookWindow(IntPtr hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32")] static extern bool SystemParametersInfo(uint action, uint param, ref ANIMATIONINFO info, uint winIni);
    [DllImport("kernel32")] static extern IntPtr VirtualQuery(IntPtr address, out MEMORY_BASIC_INFORMATION info, IntPtr length);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    static readonly Rectangle Target = new(Screen.PrimaryScreen!.Bounds.Width / 2 - 100, 60, 200, 200);
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--child", var n])
            return Child(int.Parse(n));

        int rounds = 3;
        bool answer = !args.Contains("--no-answer");
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--rounds") rounds = int.Parse(args[++i]);

        var anim = new ANIMATIONINFO { cbSize = (uint)Marshal.SizeOf<ANIMATIONINFO>() };
        SystemParametersInfo(SPI_GETANIMATION, anim.cbSize, ref anim, 0);
        Log($"minimize animation on: {anim.iMinAnimate != 0}; answer GETMINRECT: {answer}; target {Target}");
        int original = anim.iMinAnimate;
        if (args.Contains("--animate") && original == 0)
        {
            // Session only: no SPIF_UPDATEINIFILE, so nothing is written to the registry. Put back in finally.
            anim.iMinAnimate = 1;
            Log($"turned on for this session: {SystemParametersInfo(SPI_SETANIMATION, anim.cbSize, ref anim, 0)}");
        }
        try { return Run(rounds, answer); }
        finally
        {
            if (anim.iMinAnimate != original)
            {
                anim.iMinAnimate = original;
                Log($"restored to {original}: {SystemParametersInfo(SPI_SETANIMATION, anim.cbSize, ref anim, 0)}");
            }
        }
    }

    static int Run(int rounds, bool answer)
    {

        var hook = new HookWindow(answer);
        var marker = new Form
        {
            FormBorderStyle = FormBorderStyle.None, BackColor = Color.Red, TopMost = true, ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Bounds = Target, TransparencyKey = Color.Lime,
        };
        // A hollow frame: a topmost solid box would hide the window shrinking into it.
        marker.Controls.Add(new Panel { BackColor = Color.Lime, Bounds = new Rectangle(8, 8, Target.Width - 16, Target.Height - 16) });
        marker.Shown += (_, _) =>
        {
            var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--child {rounds}") { UseShellExecute = false })!;
            Log($"child pid {child.Id}");
            child.EnableRaisingEvents = true;
            child.Exited += (_, _) => marker.BeginInvoke(() => { hook.Dispose(); marker.Close(); });
        };
        Application.Run(marker);
        Log($"GETMINRECT seen {hook.MinRectCount} times");
        return 0;
    }

    // Another process, like a real app: minimize and restore our own window, 3 s apart.
    static int Child(int rounds)
    {
        var form = new Form
        {
            Text = "GetMinRect test window", BackColor = Color.SteelBlue, StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(200, 300, 700, 450),
        };
        int step = 0;
        var timer = new System.Windows.Forms.Timer { Interval = 3000 };
        timer.Tick += (_, _) =>
        {
            if (step >= rounds * 2) { form.Close(); return; }
            form.WindowState = step++ % 2 == 0 ? FormWindowState.Minimized : FormWindowState.Normal;
        };
        form.Shown += (_, _) => timer.Start();
        Application.Run(form);
        return 0;
    }

    static void Log(string text) => Console.WriteLine($"{Clock.ElapsedMilliseconds,6} ms  {text}");

    sealed class HookWindow : NativeWindow, IDisposable
    {
        readonly int shellMessage = RegisterWindowMessage("SHELLHOOK");
        readonly bool answer;
        public int MinRectCount;

        public HookWindow(bool answer)
        {
            this.answer = answer;
            CreateHandle(new CreateParams { Caption = "GetMinRect hook" }); // hidden top-level window
            Log($"RegisterShellHookWindow: {RegisterShellHookWindow(Handle)} (message {shellMessage:X})");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == shellMessage)
            {
                int code = (int)m.WParam;
                if (code == HSHELL_GETMINRECT)
                {
                    MinRectCount++;
                    m.Result = Answer(m.LParam);
                    return;
                }
                Log($"shell code 0x{code:X} lParam 0x{m.LParam:X}");
            }
            base.WndProc(ref m);
        }

        // lParam should point to a SHELLHOOKINFO in our process. Check that it is committed, writable memory before
        // touching it: a bad pointer would be an access violation .NET cannot catch.
        IntPtr Answer(IntPtr p)
        {
            bool ok = VirtualQuery(p, out var mbi, Marshal.SizeOf<MEMORY_BASIC_INFORMATION>()) != 0
                && mbi.State == 0x1000 /* MEM_COMMIT */ && (mbi.Protect & 0x66) != 0 /* RW, WC, ERW, EWC */;
            if (!ok)
            {
                Log($"GETMINRECT lParam 0x{p:X} is not writable memory in this process");
                return IntPtr.Zero;
            }
            var info = Marshal.PtrToStructure<SHELLHOOKINFO>(p);
            GetWindowThreadProcessId(info.hwnd, out uint pid);
            var r = info.rc;
            Log($"GETMINRECT hwnd 0x{info.hwnd:X} pid {pid} given rect ({r.Left},{r.Top},{r.Right},{r.Bottom})");
            if (!answer)
                return IntPtr.Zero;
            info.rc = new RECT { Left = Target.Left, Top = Target.Top, Right = Target.Right, Bottom = Target.Bottom };
            Marshal.StructureToPtr(info, p, false);
            return 1;
        }

        public void Dispose()
        {
            DeregisterShellHookWindow(Handle);
            DestroyHandle();
        }
    }
}

// Spike 13a: how much real glass can Veneer have, and what does it cost?
//   host   the host backdrop as GlassPlate uses it today (Windows' own blur)
//   frost  host backdrop through our own effects (extra blur, saturation) + edge light, no pixels read
//   bend   host backdrop through a transform: can the compositor distort it without reading pixels?
//   lens   Windows Graphics Capture of the monitor behind the plate, bent by a pixel shader
// Usage: Glass <mode> [--scene still|moving|none] [--at x,y] [--size w,h] [--seconds n] [--shot file] [--blur s] [--sat s]
//        [--rim px] [--depth px] [--no-present] [--gpu]
//        lens --tune: sliders for every value, stays open until closed; values go to artifacts/glass-values.txt
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Glass;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Performance;
using Windows.Win32.UI.WindowsAndMessaging;
using WinRT;

Thread.CurrentThread.SetApartmentState(ApartmentState.Unknown);
Thread.CurrentThread.SetApartmentState(ApartmentState.STA); // WPF text in the tuner
string mode = args.FirstOrDefault() ?? "host";
string Arg(string name, string fallback) { int i = Array.IndexOf(args, name); return i < 0 ? fallback : args[i + 1]; }
float Num(string name, float fallback) => float.Parse(Arg(name, fallback.ToString(System.Globalization.CultureInfo.InvariantCulture)), System.Globalization.CultureInfo.InvariantCulture);
int[] Pair(string name, string fallback) => [.. Arg(name, fallback).Split(',').Select(int.Parse)];

Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
int[] at = Pair("--at", "500,300"), size = Pair("--size", "456,216");
var plate = new Rectangle(at[0], at[1], size[0], size[1]);
float radius = Num("--radius", 40);

Form? scene = null;
if (Arg("--scene", "still") is var kind && kind != "none")
{
    scene = new Scene(Rectangle.Inflate(plate, 120, 100), kind == "moving", kind == "text");
    scene.Show();
}

using var window = new PlateWindow { Bounds = plate };
_ = window.Handle;
Native.EnsureDispatcherQueue();
var compositor = new Compositor();
compositor.As<Native.ICompositorDesktopInterop>().CreateDesktopWindowTarget(window.Handle, true, out nint raw);
var target = DesktopWindowTarget.FromAbi(raw);
var root = compositor.CreateContainerVisual();
root.RelativeSizeAdjustment = Vector2.One;
target.Root = root;

LensRenderer? lens = null;
if (mode == "lens")
{
    PInvoke.SetWindowDisplayAffinity((HWND)window.Handle, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
    var monitor = PInvoke.MonitorFromWindow((HWND)window.Handle, Windows.Win32.Graphics.Gdi.MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
    var look = new LensParams { Radius = radius, Rim = Num("--rim", 24), Depth = Num("--depth", 30), Ior = 1.5f, Spread = Num("--spread", 0.02f), Saturation = Num("--sat", 1.3f), Tint = new(0.05f, 0.08f, 0.12f, Num("--tint", 0.15f)), EdgeLight = Num("--edge", 0.6f), Sigma = Num("--blur", 2.5f), Outward = args.Contains("--out") ? 1 : -1, Soft = Num("--soft", 0), Corner = args.Contains("--out") ? 1 : 0 };
    unsafe
    {
        nint item = (nint)monitor.Value;
        bool wallpaper = args.Contains("--wallpaper"); // only Explorer's desktop window: wallpaper and icons, no other app
        if (wallpaper)
        {
            item = Native.GetShellWindow();
            PInvoke.SetWindowDisplayAffinity((HWND)window.Handle, WINDOW_DISPLAY_AFFINITY.WDA_NONE); // not in that picture anyway
        }
        lens = new LensRenderer(item, wallpaper, plate.Location, plate.Size, look, !args.Contains("--no-present"), Num("--interval", 0), args.Contains("--skip"));
        Console.WriteLine(lens.Border);
        compositor.As<Native.ICompositorInterop>().CreateCompositionSurfaceForSwapChain((nint)lens.SwapChain, out nint surface);
        var sprite = compositor.CreateSpriteVisual();
        sprite.RelativeSizeAdjustment = Vector2.One;
        sprite.Brush = compositor.CreateSurfaceBrush(MarshalInterface<ICompositionSurface>.FromAbi(surface));
        root.Children.InsertAtTop(sprite);
    }
}
else
{
    Native.SetAccent(window.Handle, 5);
    var backdrop = compositor.CreateHostBackdropBrush();
    CompositionBrush brush = backdrop;
    if (mode is "frost" or "bend")
    {
        Windows.Graphics.Effects.IGraphicsEffectSource source = new CompositionEffectSourceParameter("back");
        if (mode == "bend") source = D2DEffect.Transform(source, [0.5f, 0, 0, 0.5f, 0, 0]); // half size: unmistakable if it works
        if (Num("--blur", 0) is > 0 and var sigma) source = D2DEffect.Blur(source, sigma);
        source = D2DEffect.Saturation(source, Num("--sat", 1.6f));
        var effect = compositor.CreateEffectFactory((Windows.Graphics.Effects.IGraphicsEffect)source).CreateBrush();
        effect.SetSourceParameter("back", backdrop);
        brush = effect;
    }

    var clip = compositor.CreateRoundedRectangleGeometry();
    clip.CornerRadius = new(radius);
    clip.Size = new(plate.Width, plate.Height);
    var glass = compositor.CreateSpriteVisual();
    glass.RelativeSizeAdjustment = Vector2.One;
    glass.Brush = brush;
    glass.Clip = compositor.CreateGeometricClip(clip);
    root.Children.InsertAtTop(glass);
    if (mode == "frost")
    {
        var line = compositor.CreateRoundedRectangleGeometry();
        line.CornerRadius = new(radius - 1);
        line.Offset = new(1);
        line.Size = new(plate.Width - 2, plate.Height - 2);
        var light = compositor.CreateLinearGradientBrush();
        light.EndPoint = new(0, 1);
        foreach (var (stop, alpha) in new[] { (0f, 150), (0.2f, 40), (0.8f, 40), (1f, 130) })
            light.ColorStops.Add(compositor.CreateColorGradientStop(stop, Windows.UI.Color.FromArgb((byte)alpha, 255, 255, 255)));
        var shape = compositor.CreateSpriteShape(line);
        shape.FillBrush = compositor.CreateColorBrush(Windows.UI.Color.FromArgb((byte)(Num("--tint", 0.15f) * 255), 13, 20, 31));
        shape.StrokeBrush = light;
        shape.StrokeThickness = 2;
        var shapes = compositor.CreateShapeVisual();
        shapes.RelativeSizeAdjustment = Vector2.One;
        shapes.Shapes.Add(shape);
        root.Children.InsertAtTop(shapes);
    }
}

window.Show();
PInvoke.SetWindowPos((HWND)window.Handle, (HWND)(-1), plate.X, plate.Y, plate.Width, plate.Height, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

int composed = 0;
bool done = false;
new Thread(() => { while (!done) { PInvoke.DwmFlush(); composed++; } }) { IsBackground = true }.Start();
using var gpu = args.Contains("--gpu") ? new GpuMeter() : null;

if (args.Contains("--tune") && lens is not null)
{
    using var tuner = new Tuner(window, lens, scene as Scene, Arg("--save", "artifacts/glass-values.txt"), Arg("--preset", "Curve"), Arg("--shot", "") is { Length: > 0 } f ? () => { Shot(scene!.Bounds, f); } : null);
    Application.Run(tuner);
    lens.Dispose();
    return;
}

float seconds = Num("--seconds", 4);
int skipDrawn = 0, skipFrames = 0, skipComposed = 0;
var clock = Stopwatch.StartNew();
After(1000, () => { gpu?.Start(); skipFrames = lens?.Frames ?? 0; skipDrawn = lens?.Drawn ?? 0; skipComposed = composed; clock.Restart(); }); // the first second is start-up
After((int)(1000 + seconds * 1000), () =>
{
    double s = clock.Elapsed.TotalSeconds;
    Console.WriteLine($"{mode}: {(composed - skipComposed) / s:0} compositions/s");
    if (lens is not null)
    {
        Console.WriteLine($"  capture frames/s {(lens.Frames - skipFrames) / s:0}, GPU ms per frame {Stats(lens.GpuMs)}, capture-to-present ms {Stats(lens.LagMs)}");
        Console.WriteLine($"  drawn/s {(lens.Drawn - skipDrawn) / s:0}, frames with nothing changed near the plate {lens.Untouched}, last dirty: {lens.LastDirty}");
        lens.Dispose();
        PInvoke.SetWindowDisplayAffinity((HWND)window.Handle, WINDOW_DISPLAY_AFFINITY.WDA_NONE); // frozen picture: can be shot now
    }
    gpu?.Print();
    if (args.Contains("--wallpaper")) PrintPlate(window.Bounds);
    if (Arg("--shot", "") is { Length: > 0 } file && scene is not null)
        After(300, () => { Shot(scene.Bounds, file); Application.Exit(); }); // only our own scene, never the author's desktop
    else
        Application.Exit();
});
Application.Run();
done = true;

static string Stats(List<double> v)
{
    if (v.Count == 0) return "-";
    var sorted = v.Skip(v.Count / 5).Order().ToArray();
    return $"median {sorted[sorted.Length / 2]:0.00} p99 {sorted[(int)(sorted.Length * 0.99)]:0.00}";
}

static void After(int ms, Action action)
{
    var t = new System.Windows.Forms.Timer { Interval = ms };
    t.Tick += (_, _) => { t.Dispose(); action(); };
    t.Start();
}

// Is there a real picture in the plate? Two numbers, nothing saved: it is the author's wallpaper.
static void PrintPlate(Rectangle area)
{
    using var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bitmap)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
    var seen = new HashSet<int>();
    double light = 0; int n = 0;
    for (int x = 40; x < area.Width - 40; x += 8) for (int y = 40; y < area.Height - 40; y += 8) { var c = bitmap.GetPixel(x, y); seen.Add(c.ToArgb()); light += c.GetBrightness(); n++; }
    Console.WriteLine($"  plate: {seen.Count} colours in {n} points, mean brightness {light / n:0.00}");
}

static void Shot(Rectangle area, string file)
{
    // Never a picture of somebody else's window: every point must belong to this process.
    for (int x = area.Left + 4; x < area.Right; x += 16)
        for (int y = area.Top + 4; y < area.Bottom; y += 16)
        {
            GetWindowThreadProcessId(WindowFromPoint(new Point(x, y)), out int owner);
            if (owner != Environment.ProcessId) { Console.WriteLine($"  NO SHOT: another program's window at {x},{y}"); return; }
        }
    using var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(bitmap)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
    bitmap.Save(file, ImageFormat.Png);
}

[DllImport("user32.dll")] static extern nint WindowFromPoint(Point p);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out int pid);

sealed class PlateWindow : Form
{
    public PlateWindow() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; }
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get { var c = base.CreateParams; c.ExStyle |= 0x00200000 /* NOREDIRECTIONBITMAP */ | 0x08000000 /* NOACTIVATE */ | 0x80 /* TOOLWINDOW */; return c; }
    }
}

/// <summary>A test picture of our own: sky, soft clouds, thin diagonal cables, text and a hard black/white edge.</summary>
sealed class Scene : Form
{
    float shift;
    public bool Moving;
    public bool text;
    public Scene(Rectangle bounds, bool moving, bool text)
    {
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; DoubleBuffered = true;
        Bounds = bounds;
        this.text = text;
        Moving = moving;
        {
            var t = new System.Windows.Forms.Timer { Interval = 15 };
            t.Tick += (_, _) => { if (Moving) { shift += 2; Invalidate(); } };
            t.Start();
        }
    }
    protected override bool ShowWithoutActivation => true;
    // TopMost is ignored by WinForms for a window shown without activation: ask for it in the style.
    protected override CreateParams CreateParams { get { var c = base.CreateParams; c.ExStyle |= 0x8 /* TOPMOST */ | 0x08000000 /* NOACTIVATE */; return c; } }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (text) // lines of text and colored bars, to judge the rim against the demos
        {
            g.Clear(Color.White);
            using var body = new Font("Segoe UI", 11, FontStyle.Bold);
            for (int i = 0; i < Height / 30 + 1; i++)
            {
                if (i % 4 == 0) { using var bar = new SolidBrush(i % 8 == 0 ? Color.FromArgb(30, 110, 240) : Color.FromArgb(235, 100, 50)); g.FillRectangle(bar, 8, i * 30 + 2, Width - 16, 26); }
                g.DrawString("The quick brown fox jumps over the lazy dog, again and again and again and again.", body, i % 4 == 0 ? Brushes.White : Brushes.Black, 16, i * 30 + 4);
            }
            return;
        }
        using (var sky = new LinearGradientBrush(ClientRectangle, Color.FromArgb(20, 122, 199), Color.FromArgb(120, 200, 225), 90f)) g.FillRectangle(sky, ClientRectangle);
        using var cloud = new SolidBrush(Color.FromArgb(235, 225, 205));
        for (int i = 0; i < 9; i++) g.FillEllipse(cloud, 40 + i * 37, 210 + 30 * MathF.Sin(i * 1.7f), 95, 70);
        using var cable = new Pen(Color.FromArgb(30, 50, 90), 2);
        for (int i = -6; i < 14; i++) g.DrawLine(cable, 0, 60 * i + 300 + shift % 60, Width, 60 * i + shift % 60);
        g.FillRectangle(Brushes.White, Width - 260, 40, 70, Height - 80);
        g.FillRectangle(Brushes.Black, Width - 190, 40, 70, Height - 80);
        using var font = new Font("Segoe UI", 20);
        g.DrawString("Sphinx of black quartz", font, Brushes.White, 130, 120);
        using var red = new SolidBrush(Color.FromArgb(200, 60, 40));
        g.FillRectangle(red, 200, 60, 26, Height - 120);
    }
}

/// <summary>GPU 3D/compute load by process, from Windows' performance counters.</summary>
sealed unsafe class GpuMeter : IDisposable
{
    PDH_HQUERY query; PDH_HCOUNTER counter;
    readonly Dictionary<string, List<double>> samples = [];
    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    public GpuMeter()
    {
        PDH_HQUERY q; PInvoke.PdhOpenQuery(null, 0, &q); query = q;
        PDH_HCOUNTER c;
        fixed (char* path = @"\GPU Engine(*)\Utilization Percentage") PInvoke.PdhAddEnglishCounter(q, path, 0, &c);
        counter = c;
        PInvoke.PdhCollectQueryData(q);
        timer.Tick += (_, _) => Sample();
    }
    public void Start() => timer.Start();
    void Sample()
    {
        PInvoke.PdhCollectQueryData(query);
        uint bytes = 0, count = 0;
        PInvoke.PdhGetFormattedCounterArray(counter, PDH_FMT.PDH_FMT_DOUBLE, &bytes, &count, null);
        var buffer = new byte[bytes];
        var sum = new Dictionary<string, double>();
        fixed (byte* b = buffer)
        {
            var items = (PDH_FMT_COUNTERVALUE_ITEM_W*)b;
            if (PInvoke.PdhGetFormattedCounterArray(counter, PDH_FMT.PDH_FMT_DOUBLE, &bytes, &count, items) != 0) return;
            for (int i = 0; i < count; i++)
            {
                string[] parts = items[i].szName.ToString().Split('_'); // pid_1234_luid_..._engtype_3D
                string name;
                try { name = Process.GetProcessById(int.Parse(parts[1])).ProcessName; } catch { continue; }
                sum[name] = sum.GetValueOrDefault(name) + items[i].FmtValue.Anonymous.doubleValue;
            }
        }
        foreach (string name in new[] { "Glass", "dwm", "wallpaper64" })
            (samples.TryGetValue(name, out var l) ? l : samples[name] = []).Add(sum.GetValueOrDefault(name));
    }
    public void Print() => Console.WriteLine("  GPU % " + string.Join(", ", samples.Select(s => $"{s.Key} {s.Value.Average():0.0}")));
    public void Dispose() => timer.Dispose();
}

static class Native
{
    [DllImport("user32.dll")] public static extern nint GetShellWindow();
    static nint queue;
    public static void EnsureDispatcherQueue()
    {
        var o = new QueueOptions { Size = 12, ThreadType = 2, Apartment = 2 };
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(o, out queue));
    }

    public static unsafe void SetAccent(nint hwnd, int state)
    {
        var accent = new Accent { State = state };
        var data = new Data { Attribute = 19, Pointer = (nint)(&accent), Size = sizeof(Accent) };
        SetWindowCompositionAttribute(hwnd, ref data);
    }

    struct QueueOptions { public int Size, ThreadType, Apartment; }
    struct Accent { public int State, Flags; public uint Color; public int Animation; }
    struct Data { public int Attribute; public nint Pointer; public int Size; }
    [DllImport("CoreMessaging.dll")] static extern int CreateDispatcherQueueController(QueueOptions options, out nint controller);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(nint hwnd, ref Data data);

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool topmost, out nint target);
        void EnsureOnThread(uint threadId);
    }

    [ComImport, Guid("25297D5C-3AD4-4C9C-B5CF-E36A38512330"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ICompositorInterop
    {
        void CreateCompositionSurfaceForHandle(nint handle, out nint surface);
        void CreateCompositionSurfaceForSwapChain(nint swapChain, out nint surface);
        void CreateGraphicsDevice(nint device, out nint graphics);
    }
}

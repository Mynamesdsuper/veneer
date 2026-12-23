using System.Numerics;
using System.Runtime.InteropServices;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Veneer.Interop;

/// <summary>
/// A blurred glass plate with rounded corners of any radius, drawn by the composition engine under a per-pixel
/// transparent window (WPF: AllowsTransparency). DWM's own backdrops (system backdrop, composition-attribute blur)
/// always fill the whole window rectangle and ignore window regions and per-pixel alpha, so above the native 8 px
/// radius they leave square corners. Here a host-backdrop brush is clipped to a rounded rectangle, and the glass tint
/// and the edge are composition shapes on top of it: the window's own WPF content is hidden by this tree.
/// </summary>
public sealed class GlassPlate
{
    static nint queueController; // the UI thread's dispatcher queue, kept for the app's lifetime
    static Compositor? compositor;

    readonly DesktopWindowTarget target;
    readonly ContainerVisual root;
    readonly ContainerVisual frame; // what SetBounds is relative to: the window, or during a move the window it goes to
    bool rebased, gliding;
    readonly CompositionRoundedRectangleGeometry clip, outline;
    readonly float edge;

    /// <param name="fill">Glass tint over the blur.</param>
    /// <param name="border">Edge color; with <paramref name="highlight"/>, the edge fades from it (top) to this (bottom).</param>
    /// <param name="edgePx">Edge thickness in physical pixels (0 for none).</param>
    public GlassPlate(nint hwnd, float cornerRadiusPx, ThemeColor? fill, ThemeColor? border, ThemeColor? highlight, float edgePx)
    {
        EnsureDispatcherQueue();
        compositor ??= new Compositor();
        // A host-backdrop brush draws black until the window opts in (undocumented ACCENT_ENABLE_HOSTBACKDROP).
        SurfaceWindow.SetAccent(hwnd, 5, 0);

        compositor.As<ICompositorDesktopInterop>().CreateDesktopWindowTarget(hwnd, false, out nint raw);
        target = DesktopWindowTarget.FromAbi(raw);
        Marshal.Release(raw); // FromAbi holds its own reference

        root = compositor.CreateContainerVisual();
        root.RelativeSizeAdjustment = Vector2.One;
        frame = compositor.CreateContainerVisual();
        frame.RelativeSizeAdjustment = Vector2.One;
        root.Children.InsertAtTop(frame);

        clip = compositor.CreateRoundedRectangleGeometry();
        clip.CornerRadius = new Vector2(cornerRadiusPx);
        var blur = compositor.CreateSpriteVisual();
        blur.RelativeSizeAdjustment = Vector2.One;
        blur.Brush = compositor.CreateHostBackdropBrush();
        blur.Clip = compositor.CreateGeometricClip(clip);
        frame.Children.InsertAtTop(blur);

        // The edge is stroked on a rectangle inset by half its thickness, so it lies inside the plate like a WPF Border.
        edge = border is null && highlight is null ? 0 : edgePx;
        outline = compositor.CreateRoundedRectangleGeometry();
        outline.CornerRadius = new Vector2(Math.Max(0, cornerRadiusPx - edge / 2));
        outline.Offset = new Vector2(edge / 2);
        var shape = compositor.CreateSpriteShape(outline);
        if (fill is { } f)
            shape.FillBrush = compositor.CreateColorBrush(ToColor(f));
        if (edge > 0)
        {
            shape.StrokeThickness = edge;
            shape.StrokeBrush = highlight is { } top
                ? Gradient(top, border ?? top with { A = 0 })
                : compositor.CreateColorBrush(ToColor(border!.Value));
        }

        var shapes = compositor.CreateShapeVisual();
        shapes.RelativeSizeAdjustment = Vector2.One;
        shapes.Shapes.Add(shape);
        frame.Children.InsertAtTop(shapes);
        target.Root = root;
    }

    /// <summary>The whole plate (blur, tint and edge) fades with this: 1 opaque, 0 gone.</summary>
    public float Opacity
    {
        set => root.Opacity = value;
    }

    /// <summary>Call after every resize, with the window size in physical pixels: the plate fills the window.</summary>
    public void Resize(int width, int height) => SetBounds(0, 0, width, height);

    /// <summary>
    /// Draws the plate at this rectangle inside its window (physical pixels). Only composition values change: no window
    /// resize and no WPF redraw, so it is cheap enough for every animation frame.
    /// </summary>
    public void SetBounds(int x, int y, int width, int height)
    {
        if (gliding)
        {
            gliding = false;
            foreach (var shape in new[] { clip, outline })
            {
                shape.StopAnimation(nameof(shape.Offset));
                shape.StopAnimation(nameof(shape.Size));
            }
        }

        clip.Offset = new Vector2(x, y);
        clip.Size = new Vector2(width, height);
        outline.Offset = new Vector2(x + edge / 2, y + edge / 2);
        outline.Size = new Vector2(Math.Max(0, width - edge), Math.Max(0, height - edge));
    }

    /// <summary>
    /// Moves the plate from one rectangle to another (inside its window, physical pixels) with the easing of
    /// <see cref="SurfaceLayout.EaseSoft"/>. DWM runs it by itself, one step per display refresh, whatever the UI thread
    /// does. The next <see cref="SetBounds"/> ends it.
    /// </summary>
    public void Glide(PixelRect from, PixelRect to, TimeSpan duration)
    {
        gliding = true;
        var compositor = GlassPlate.compositor!;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(1f / 3, (float)SurfaceLayout.SoftStart), new Vector2(2f / 3, 1)); // exactly EaseSoft
        void Run(CompositionRoundedRectangleGeometry shape, float inset)
        {
            void Animate(string property, Vector2 start, Vector2 end)
            {
                var animation = compositor.CreateVector2KeyFrameAnimation();
                animation.InsertKeyFrame(0, start);
                animation.InsertKeyFrame(1, end, ease);
                animation.Duration = duration;
                shape.StartAnimation(property, animation);
            }

            Vector2 At(PixelRect r) => new(r.Left + inset / 2, r.Top + inset / 2);
            Vector2 Size(PixelRect r) => new(Math.Max(0, r.Width - inset), Math.Max(0, r.Height - inset));
            Animate(nameof(shape.Offset), At(from), At(to));
            Animate(nameof(shape.Size), Size(from), Size(to));
        }

        Run(clip, 0);
        Run(outline, edge);
    }

    /// <summary>
    /// Before the window moves from <paramref name="from"/> to <paramref name="to"/> (screen, physical pixels): from now
    /// on <see cref="SetBounds"/> is relative to <paramref name="to"/>, and the plate stays at the same screen place in
    /// either window. A window move shows at once, these values only when committed (<see cref="CommitAsync"/>): move the
    /// window after the commit, and DWM never draws the plate where it was meant for the other window. A point of the
    /// window fixed on screen by the move carries the plate (a fraction of the window size, so DWM follows the size).
    /// </summary>
    public void Rebase(PixelRect from, PixelRect to)
    {
        float x = Fixed(from.Left, from.Width, to.Left, to.Width), y = Fixed(from.Top, from.Height, to.Top, to.Height);
        frame.RelativeSizeAdjustment = Vector2.Zero;
        frame.Size = new Vector2(Math.Max(from.Width, to.Width), Math.Max(from.Height, to.Height)); // covers both windows
        frame.RelativeOffsetAdjustment = new Vector3(x, y, 0);
        frame.Offset = new Vector3(-x * to.Width, -y * to.Height, 0);
        rebased = true;
    }

    /// <summary>Back to <see cref="SetBounds"/> relative to the window. Call once the window has moved (a frame later).</summary>
    public void Settle()
    {
        if (!rebased)
            return;
        frame.RelativeSizeAdjustment = Vector2.One;
        frame.Size = Vector2.Zero;
        frame.RelativeOffsetAdjustment = Vector3.Zero;
        frame.Offset = Vector3.Zero;
        rebased = false;
    }

    // The fraction of the window size whose point keeps its screen place from (l0, s0) to (l1, s1). A move without a
    // size change has none: 0, the plate moves with the window.
    static float Fixed(int l0, int s0, int l1, int s1) => s0 == s1 ? 0 : (float)(l1 - l0) / (s0 - s1);

    /// <summary>Completes once every composition change made so far on this thread has been handed to DWM.</summary>
    public static Task CommitAsync() => compositor?.RequestCommitAsync().AsTask() ?? Task.CompletedTask;

    static CompositionLinearGradientBrush Gradient(ThemeColor top, ThemeColor bottom)
    {
        var brush = compositor!.CreateLinearGradientBrush();
        brush.StartPoint = new Vector2(0, 0);
        brush.EndPoint = new Vector2(0, 1);
        brush.ColorStops.Add(compositor.CreateColorGradientStop(0, ToColor(top)));
        brush.ColorStops.Add(compositor.CreateColorGradientStop(1, ToColor(bottom)));
        return brush;
    }

    static Windows.UI.Color ToColor(ThemeColor c) => Windows.UI.Color.FromArgb(c.A, c.R, c.G, c.B);

    static void EnsureDispatcherQueue()
    {
        if (queueController != 0 || Windows.System.DispatcherQueue.GetForCurrentThread() is not null)
            return;
        var options = new DispatcherQueueOptions { Size = Marshal.SizeOf<DispatcherQueueOptions>(), ThreadType = 2 /* DQTYPE_THREAD_CURRENT */, ApartmentType = 2 /* DQTAT_COM_STA */ };
        Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out queueController));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DispatcherQueueOptions
    {
        public int Size;
        public int ThreadType;
        public int ApartmentType;
    }

    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

    [ComImport, Guid("29E691FA-4567-4DCA-B319-D0F207EB6807"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICompositorDesktopInterop
    {
        void CreateDesktopWindowTarget(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out nint target);

        void EnsureOnThread(uint threadId);
    }
}

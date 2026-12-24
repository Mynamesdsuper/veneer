using System.Runtime.InteropServices;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;

namespace Veneer.Interop.Lens;

/// <summary>The sides of a plate that have a rim. A bar on the screen edge has only the one facing the desktop.</summary>
[Flags]
public enum LensSides
{
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
    All = 15,
}

/// <summary>One plate's look, in physical pixels.</summary>
/// <param name="Scale">Physical pixels per device-independent pixel.</param>
/// <param name="Inside">For text on the glass: the tint grows from its own alpha at the edge to this one (0 to 1) within 16 DIP.</param>
public readonly record struct LensLook(
    float Scale,
    float Radius,
    float Rim,
    float Strength,
    float Rainbow,
    float PointerLight,
    float EdgeLight,
    float Blur,
    float Saturation,
    float Shadow,
    ThemeColor Tint,
    LensSides Sides,
    float Inside = 0);

/// <summary>What changes from one moment to the next: the plate's stretch, and the pointer (on screen) with its light.</summary>
public readonly record struct LensPose(float ScaleX, float ScaleY, int PointerX, int PointerY, float Light)
{
    public static LensPose Still { get; } = new(1, 1, 0, 0, 0);
}

/// <summary>One surface's lens: a picture the size of its window, drawn by its <see cref="LensSource"/>.</summary>
public sealed unsafe class LensPlate : IDisposable
{
    internal readonly record struct State(PixelRect Window, PixelRect Plate, LensLook Look, LensPose Pose);

    readonly LensSource owner;
    readonly Lock gate = new();
    readonly TaskCompletionSource drawn = new(TaskCreationOptions.RunContinuationsAsynchronously);
    State? state;
    bool changed, hidden;

    internal IDXGISwapChain1* Chain;
    internal ID3D11RenderTargetView* Back;
    internal readonly ID3D11Texture2D*[] Textures = new ID3D11Texture2D*[3]; // blurred, half way (both half size), as captured
    internal readonly ID3D11ShaderResourceView*[] Sources = new ID3D11ShaderResourceView*[3];
    internal readonly ID3D11RenderTargetView*[] Targets = new ID3D11RenderTargetView*[3];
    internal (int Width, int Height) SourceSize;

    internal LensPlate(LensSource owner, int width, int height)
    {
        this.owner = owner;
        Width = width;
        Height = height;
    }

    /// <summary>The size of the picture: the surface's window. Another size needs another plate.</summary>
    public int Width { get; }

    public int Height { get; }

    /// <summary>
    /// An <c>IDXGISwapChain1</c> with a reference of its own: valid until <see cref="Dispose"/>, whatever happens to the source.
    /// </summary>
    public nint SwapChain { get; private set; }

    /// <summary>Done once there is a picture to show. Never, when the source is paused or lost first.</summary>
    public Task Drawn => drawn.Task;

    /// <summary>
    /// Where the window is on screen, where the plate is inside it (not stretched), and how it looks. Drawn soon by the source's own thread;
    /// this returns at once.
    /// </summary>
    public void Set(PixelRect window, PixelRect plate, in LensLook look, in LensPose pose)
    {
        lock (gate)
        {
            var next = new State(window, plate, look, pose);
            if (next == state)
                return;
            (state, changed) = (next, true);
        }

        owner.Wake();
    }

    /// <summary>True while its window is hidden: it is not drawn, and a source whose plates are all hidden rests.</summary>
    public bool Hidden
    {
        get
        {
            lock (gate)
                return hidden;
        }
        set
        {
            lock (gate)
            {
                if (hidden == value)
                    return;
                hidden = value;
                changed |= state is not null; // whatever was behind it has changed meanwhile
            }

            owner.Wake();
        }
    }

    /// <summary>
    /// For a window that other apps' windows can cover: asked on the source's thread before drawing, true while nothing of
    /// it can be seen. Uncovering it changes the screen, and that new picture draws it.
    /// </summary>
    public Func<bool>? Covered { get; set; }

    /// <summary>
    /// What to draw now, or null: hidden, covered, or nothing changed since the last call and there is no
    /// <paramref name="newPicture"/> behind it.
    /// </summary>
    internal State? Take(Func<State, bool> newPicture)
    {
        lock (gate)
        {
            if (hidden || state is not { } s || !changed && !newPicture(s) || Covered?.Invoke() == true)
                return null;
            changed = false;
            return state;
        }
    }

    internal State? Now
    {
        get
        {
            lock (gate)
                return hidden ? null : state;
        }
    }

    internal void KeepChain()
    {
        SwapChain = (nint)Chain;
        Marshal.AddRef(SwapChain);
    }

    internal void MarkDrawn() => drawn.TrySetResult();

    /// <summary>On the thread that shows it, after it stopped showing it.</summary>
    public void Dispose()
    {
        owner.Remove(this);
        if (SwapChain != 0)
            Marshal.Release(SwapChain);
        SwapChain = 0;
    }

    internal void ReleaseBuffers()
    {
        for (int i = 0; i < 3; i++)
        {
            LensSource.Release(ref Sources[i]);
            LensSource.Release(ref Targets[i]);
            LensSource.Release(ref Textures[i]);
        }

        SourceSize = default;
    }

    internal void ReleaseAll()
    {
        ReleaseBuffers();
        LensSource.Release(ref Back);
        LensSource.Release(ref Chain);
    }
}

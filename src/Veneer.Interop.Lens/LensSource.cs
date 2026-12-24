using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Veneer.Core.Layout;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Com;
using Windows.Win32.System.WinRT.Direct3D11;
using Windows.Win32.System.WinRT.Graphics.Capture;
using WinRT;

namespace Veneer.Interop.Lens;

/// <summary>
/// Captures one window (Explorer's desktop: wallpaper and icons, no other app) or the primary monitor (for bars and
/// docks, only when the user turned that on) and draws it, bent, into every <see cref="LensPlate"/>. The pixels never leave the graphics card. One thread of its own does all the drawing and
/// sleeps while neither the picture nor a plate changes.
/// </summary>
public sealed unsafe class LensSource : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Constants // Lens.hlsl, cbuffer P
    {
        public Vector2 Centre, HalfSize, Scale, Margin, Source, Target, Mouse;
        public float Presence, Dpi, Radius, Rim, Strength, Rainbow, PointerLight, EdgeLight, Shadow, Saturation;
        public Vector4 Tint;
        public float Sigma, Frost;
        public Vector2 Dir;
        public Vector4 Valid;
        public Vector4 Inside; // x only
    }

    static readonly Guid GraphicsCaptureItemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    static readonly Guid Frame2Id = new("37869CFA-2B48-5EBF-9AFB-DFFD805DEFDB"); // IDirect3D11CaptureFrame2: Windows 11 24H2

    const int LateMs = 100;

    readonly nint window, monitor; // one of the two
    readonly Func<bool> covered;
    readonly AutoResetEvent wake = new(false);
    readonly Lock plateGate = new();
    readonly List<LensPlate> plates = [], removed = [];

    ID3D11Device* device;
    ID3D11Device4* watched; // the same device, telling when the graphics card was reset
    uint watch;
    ID3D11DeviceContext* context;
    ID3D11VertexShader* vertex;
    ID3D11PixelShader* blur, lens;
    ID3D11Buffer* constants;
    ID3D11SamplerState* sampler;
    IDXGIFactory2* factory;
    IDirect3DDevice? winrtDevice;

    ID3D11Texture2D* last; // the last captured picture, so that a moved plate can be drawn at once
    (int Width, int Height) lastSize;
    (int X, int Y) origin; // of the captured window, on screen
    GraphicsCaptureItem? item;
    Direct3D11CaptureFramePool? pool;
    GraphicsCaptureSession? session;
    volatile bool paused, disposed, closed;
    List<PixelRect>? dirty = []; // what the newest picture changed; null: this Windows does not tell
    readonly List<PixelRect> drawnLast = []; // the windows whose drawing comes back as a changed picture
    bool echoDue, lateDue, quiet;
    long lateAt; // Environment.TickCount64
    int drawn;

    LensSource(nint window, nint monitor, Func<bool> covered)
    {
        this.window = window;
        this.monitor = monitor;
        this.covered = covered;
    }

    /// <summary>
    /// Everything slow (device, shader compiler, capture) happens away from the caller's thread. Throws when this PC
    /// cannot do it. <paramref name="covered"/> is asked on the source's thread before drawing a new picture: true
    /// while no plate can be seen.
    /// </summary>
    public static Task<LensSource> ForWindowAsync(nint window, Func<bool> covered) => OpenAsync(window, 0, covered);

    /// <summary>
    /// The same for the primary monitor. Every window of a surface that shows this must be left out of captures, or it
    /// sees itself.
    /// </summary>
    public static Task<LensSource> ForMonitorAsync(nint monitor) => OpenAsync(0, monitor, () => false);

    static Task<LensSource> OpenAsync(nint window, nint monitor, Func<bool> covered) => Task.Run(() =>
    {
        var source = new LensSource(window, monitor, covered);
        try
        {
            source.CreateDevice();
        }
        catch
        {
            source.ReleaseDevice();
            throw;
        }

        new Thread(source.Run) { IsBackground = true, Name = "Veneer lens" }.Start();
        return source;
    });

    /// <summary>The source stopped for good (Explorer or the graphics device is gone). Raised once, on its own thread.</summary>
    public event Action<string>? Lost;

    /// <summary>Plates drawn since the start.</summary>
    public int Drawn => drawn;

    /// <summary>
    /// While true no picture is taken, and Windows makes no new ones. The capture itself stays open: Windows (build 26300)
    /// loses one screen-size texture (8 MB at 1920x1080) for good each time one is closed, in whatever order.
    /// </summary>
    public bool Paused
    {
        get => paused;
        set
        {
            if (paused == value)
                return;
            paused = value;
            Wake();
        }
    }

    /// <summary>A plate for a window of this size. Call <see cref="LensPlate.Set"/> next: nothing is drawn before.</summary>
    public Task<LensPlate> AddAsync(int width, int height) => Task.Run(() =>
    {
        var plate = new LensPlate(this, width, height);
        lock (plateGate)
        {
            // Under the gate, so the device cannot be released meanwhile.
            ObjectDisposedException.ThrowIf(disposed || device is null, this);
            try
            {
                CreateChain(plate);
            }
            catch
            {
                plate.ReleaseAll();
                throw;
            }

            plate.KeepChain();
            plates.Add(plate);
        }

        return plate;
    });

    internal void Remove(LensPlate plate)
    {
        lock (plateGate)
        {
            if (plates.Remove(plate))
                removed.Add(plate);
        }

        Wake();
    }

    /// <summary>For the self-test: ends as if the captured window were gone.</summary>
    public void Fail()
    {
        closed = true;
        Wake();
    }

    internal void Wake() => wake.Set();

    public void Dispose()
    {
        disposed = true;
        Wake();
    }

    // ----- the source's thread -----

    void Run()
    {
        string? reason = null;
        try
        {
            int wait = Timeout.Infinite;
            while (true)
            {
                wake.WaitOne(wait);
                wait = Timeout.Infinite;
                if (disposed)
                    break;
                if (closed)
                    throw new InvalidOperationException("the captured window is gone");
                device->GetDeviceRemovedReason(); // throws when it is; with a still screen nothing else would tell
                bool fresh = false;
                if (!paused && AnyShown())
                {
                    if (session is null)
                        StartCapture();
                    if (last is not null && covered()) // the first picture always: the plates wait for it
                        // As when paused, the untaken frames fill the pool and Windows sends no more. No event tells
                        // that the plates can be seen again, so look once a second.
                        // shortcut: only while an app covers them; replace with a window event if one is ever watched.
                        wait = 1000;
                    else
                        fresh = TakeFrame();
                }

                if (monitor == 0)
                    Draw(fresh ? _ => true : _ => false);
                else
                    DrawMonitor(fresh);
                if (lateDue)
                    wait = (int)Math.Max(0, lateAt - Environment.TickCount64);
            }
        }
        catch (Exception e)
        {
            reason = e.Message;
        }

        Close();
        if (reason is not null)
            Lost?.Invoke(reason);
    }

    bool AnyShown()
    {
        lock (plateGate)
            return plates.Exists(p => !p.Hidden);
    }

    // Our own drawing comes back as a changed picture of the monitor, though the plate itself is left out of it. That echo
    // is ignored once per drawing, or a still screen would be drawn for ever. A real change that came with it is caught by
    // one late drawing, whose own echo ends it.
    void DrawMonitor(bool fresh)
    {
        bool Touches(LensPlate.State s)
        {
            int m = Margin(s.Look);
            var near = new PixelRect(s.Window.Left - m, s.Window.Top - m, s.Window.Right + m, s.Window.Bottom + m);
            return dirty is null || dirty.Exists(r => r.Left < near.Right && r.Right > near.Left && r.Top < near.Bottom && r.Bottom > near.Top);
        }

        bool Ours(PixelRect r) => drawnLast.Exists(w => r.Left >= w.Left && r.Top >= w.Top && r.Right <= w.Right && r.Bottom <= w.Bottom);

        if (fresh && echoDue && (dirty is null || dirty.Exists(Ours)))
        {
            echoDue = false;
            if (dirty is null || !OthersTouch())
            {
                if (!quiet)
                    (lateDue, lateAt) = (true, Environment.TickCount64 + LateMs);
                (quiet, fresh) = (false, false);
            }
        }

        bool late = lateDue && Environment.TickCount64 >= lateAt;
        if (late)
        {
            (lateDue, quiet) = (false, !fresh);
            dirty = fresh && dirty is not null ? [.. dirty, .. drawnLast] : [.. drawnLast];
            fresh = true;
        }

        int before = drawn;
        Draw(fresh ? Touches : _ => false);
        if (drawn == before)
            return;
        echoDue = true;
        if (!late)
            (lateDue, quiet) = (false, false);

        bool OthersTouch()
        {
            var all = dirty!;
            dirty = all.FindAll(r => !Ours(r));
            lock (plateGate)
            {
                bool any = plates.Exists(p => p.Now is { } s && Touches(s));
                dirty = all;
                return any;
            }
        }
    }

    void Close()
    {
        try
        {
            StopCapture();
        }
        catch (Exception)
        {
            // The device is gone and the session with it.
        }

        lock (plateGate)
        {
            disposed = true;
            // Unbind, release, flush: in any other order a swap chain never goes away and keeps the device with it.
            context->ClearState();
            foreach (var plate in plates.Concat(removed))
                plate.ReleaseAll();
            context->Flush();
            plates.Clear();
            removed.Clear();
            ReleaseDevice();
        }

        FreeCaptured();
    }

    // The capture's managed wrappers keep its pictures (and the whole device) in video memory until they are collected,
    // and an idle app never collects.
    static void FreeCaptured()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    void StartCapture()
    {
        using var interopFactory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem", typeof(IGraphicsCaptureItemInterop).GUID);
        Guid id = GraphicsCaptureItemId;
        void* raw;
        var interop = (IGraphicsCaptureItemInterop*)interopFactory.ThisPtr;
        if (monitor == 0)
            interop->CreateForWindow((HWND)window, &id, &raw);
        else
            interop->CreateForMonitor((HMONITOR)monitor, &id, &raw);
        try
        {
            item = GraphicsCaptureItem.FromAbi((nint)raw);
        }
        finally
        {
            Marshal.Release((nint)raw); // FromAbi holds its own reference
        }

        item.Closed += OnClosed;
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
        pool.FrameArrived += OnFrameArrived;
        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        session.IsBorderRequired = false; // no yellow frame around the desktop
        session.StartCapture();
    }

    void OnClosed(GraphicsCaptureItem sender, object args)
    {
        closed = true;
        Wake();
    }

    void OnFrameArrived(Direct3D11CaptureFramePool sender, object args) => Wake();

    void StopCapture()
    {
        if (item is not null)
            item.Closed -= OnClosed;
        if (pool is not null)
            pool.FrameArrived -= OnFrameArrived;
        session?.Dispose();
        pool?.Dispose();
        (session, pool, item) = (null, null, null);
    }

    // The parts of the picture that changed since the one before; null when this Windows does not tell.
    static List<PixelRect>? ChangedBy(Direct3D11CaptureFrame frame)
    {
        if (Marshal.QueryInterface(((IWinRTObject)frame).NativeObject.ThisPtr, in Frame2Id, out nint frame2) != 0)
            return null;
        nint view = 0;
        try
        {
            // By hand: the projection of the SDK this targets has no DirtyRegions. After IInspectable's six slots:
            // IDirect3D11CaptureFrame2.DirtyRegions; IVectorView<RectInt32>.GetAt, .Size.
            if (((delegate* unmanaged<nint, nint*, int>)(*(void***)frame2)[6])(frame2, &view) != 0 || view == 0)
                return null;
            var methods = *(void***)view;
            uint count;
            if (((delegate* unmanaged<nint, uint*, int>)methods[7])(view, &count) != 0)
                return null;
            var list = new List<PixelRect>((int)count);
            for (uint i = 0; i < count; i++)
            {
                Windows.Graphics.RectInt32 r;
                if (((delegate* unmanaged<nint, uint, Windows.Graphics.RectInt32*, int>)methods[6])(view, i, &r) != 0)
                    return null;
                list.Add(new PixelRect(r.X, r.Y, r.X + r.Width, r.Y + r.Height));
            }

            return list;
        }
        finally
        {
            if (view != 0)
                Marshal.Release(view);
            Marshal.Release(frame2);
        }
    }

    // Copies the newest captured picture. False: there is none.
    bool TakeFrame()
    {
        Direct3D11CaptureFrame? frame = null;
        dirty = [];
        while (pool!.TryGetNextFrame() is { } next)
        {
            frame?.Dispose();
            frame = next;
            if (monitor != 0)
                dirty = ChangedBy(next) is { } changed && dirty is not null ? [.. dirty, .. changed] : null;
        }

        if (frame is null)
            return false;
        using (frame)
        {
            var size = (frame.ContentSize.Width, frame.ContentSize.Height);
            using var access = ((IWinRTObject)frame.Surface).NativeObject.As(typeof(IDirect3DDxgiInterfaceAccess).GUID);
            Guid id = typeof(ID3D11Texture2D).GUID;
            void* raw;
            ((IDirect3DDxgiInterfaceAccess*)access.ThisPtr)->GetInterface(&id, &raw);
            var captured = (ID3D11Texture2D*)raw;
            try
            {
                D3D11_TEXTURE2D_DESC full;
                captured->GetDesc(&full);
                if (last is null || lastSize != ((int)full.Width, (int)full.Height))
                {
                    Release(ref last);
                    full.BindFlags = D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE;
                    full.MiscFlags = 0;
                    ID3D11Texture2D* copy;
                    device->CreateTexture2D(&full, null, &copy);
                    last = copy;
                    lastSize = ((int)full.Width, (int)full.Height);
                }

                context->CopyResource((ID3D11Resource*)last, (ID3D11Resource*)captured);
            }
            finally
            {
                captured->Release();
            }

            if (size != lastSize && size.Width > 0 && size.Height > 0)
                pool.Recreate(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, frame.ContentSize); // resolution change
            RECT r;
            if (monitor == 0 && PInvoke.GetWindowRect((HWND)window, &r)) // the primary monitor is at 0, 0
                origin = (r.left, r.top);
        }

        return true;
    }

    void Draw(Func<LensPlate.State, bool> isNew)
    {
        LensPlate[] now;
        lock (plateGate)
        {
            now = [.. plates];
            if (removed.Count > 0)
            {
                context->ClearState();
                foreach (var gone in removed)
                    gone.ReleaseAll();
                removed.Clear();
                context->Flush();
            }
        }

        if (last is null)
            return;
        bool first = true;
        foreach (var plate in now)
        {
            if (plate.Take(isNew) is not { } state)
                continue;
            if (first)
                drawnLast.Clear();
            first = false;
            drawnLast.Add(state.Window);
            Draw(plate, state);
            Interlocked.Increment(ref drawn);
            plate.MarkDrawn();
        }
    }

    // How far outside its window a plate looks. A bar on the screen edge does not: a maximized window ends right there, and
    // its first rows bent into the bar would make the bar seem to end above its edge light.
    static int Margin(in LensLook look) => look.Sides != LensSides.All ? 0 : (int)MathF.Ceiling(look.Strength * (1 + look.Rainbow) + 3 * look.Blur) + 2;

    void Draw(LensPlate plate, in LensPlate.State s)
    {
        var look = s.Look;
        int margin = Margin(look);
        var size = (Width: plate.Width + 2 * margin, Height: plate.Height + 2 * margin);
        if (plate.SourceSize != size)
            CreateBuffers(plate, size.Width, size.Height);

        // The part of the picture behind the window and its margin. Beyond the screen the shader repeats the edge.
        int x = s.Window.Left - origin.X - margin, y = s.Window.Top - origin.Y - margin;
        int left = Math.Max(0, x), top = Math.Max(0, y), right = Math.Min(lastSize.Width, x + size.Width), bottom = Math.Min(lastSize.Height, y + size.Height);
        if (right <= left || bottom <= top)
            return; // off the captured picture (a resolution change under way): the next picture or move draws it
        var box = new D3D11_BOX { left = (uint)left, top = (uint)top, right = (uint)right, bottom = (uint)bottom, front = 0, back = 1 };
        context->CopySubresourceRegion((ID3D11Resource*)plate.Textures[2], 0, (uint)(left - x), (uint)(top - y), 0, (ID3D11Resource*)last, 0, &box);

        // A side without a rim lies far outside the window, and nothing of it is seen.
        float Off(LensSides side) => look.Sides.HasFlag(side) ? 0 : 4000;
        Vector2 low = new(s.Plate.Left - Off(LensSides.Left), s.Plate.Top - Off(LensSides.Top));
        Vector2 high = new(s.Plate.Right + Off(LensSides.Right), s.Plate.Bottom + Off(LensSides.Bottom));
        Vector2 source = new(size.Width, size.Height), half = new(Half(size.Width), Half(size.Height));
        var c = new Constants
        {
            Centre = (low + high) / 2,
            HalfSize = (high - low) / 2,
            Scale = new(s.Pose.ScaleX, s.Pose.ScaleY),
            Margin = new(margin),
            Source = source,
            Mouse = new(s.Pose.PointerX - s.Window.Left, s.Pose.PointerY - s.Window.Top),
            Presence = s.Pose.Light,
            Dpi = look.Scale,
            Radius = look.Radius,
            Rim = MathF.Max(look.Rim, 1),
            Strength = look.Strength,
            Rainbow = look.Rainbow,
            PointerLight = look.PointerLight,
            EdgeLight = look.EdgeLight,
            Shadow = look.Shadow,
            Saturation = look.Saturation,
            Tint = new Vector4(look.Tint.R, look.Tint.G, look.Tint.B, look.Tint.A) / 255,
            Sigma = MathF.Max(look.Blur, 0.01f),
            Frost = MathF.Min(1, look.Blur / look.Scale / 2), // a blur below 2 is mixed with the sharp picture
            Inside = new(look.Inside, 0, 0, 0),
            Valid = new(left - x, top - y, right - x, bottom - y),
        };
        Pass(blur, plate.Sources[2], null, plate.Targets[1], c with { Target = half, Dir = new(1, 0) });
        Pass(blur, plate.Sources[1], null, plate.Targets[0], c with { Target = half, Dir = new(0, 1) });
        Pass(lens, plate.Sources[2], plate.Sources[0], plate.Back, c with { Target = new(plate.Width, plate.Height) });
        plate.Chain->Present(0, 0).ThrowOnFailure(); // a removed or reset device shows up here
    }

    void Pass(ID3D11PixelShader* shader, ID3D11ShaderResourceView* sharp, ID3D11ShaderResourceView* blurred, ID3D11RenderTargetView* to, Constants c)
    {
        context->UpdateSubresource((ID3D11Resource*)constants, 0, null, &c, 0, 0);
        var from = stackalloc ID3D11ShaderResourceView*[2] { null, null };
        context->PSSetShaderResources(0, 2, from);
        context->OMSetRenderTargets(1, &to, null);
        var view = new D3D11_VIEWPORT { Width = c.Target.X, Height = c.Target.Y, MaxDepth = 1 };
        context->RSSetViewports(1, &view);
        context->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        context->VSSetShader(vertex, null, 0);
        context->PSSetShader(shader, null, 0);
        var cb = constants;
        context->PSSetConstantBuffers(0, 1, &cb);
        var s = sampler;
        context->PSSetSamplers(0, 1, &s);
        from[0] = sharp;
        from[1] = blurred;
        context->PSSetShaderResources(0, 2, from);
        context->Draw(3, 0);
    }

    // ----- Direct3D objects -----

    void CreateDevice()
    {
        ID3D11Device* d;
        ID3D11DeviceContext* c;
        PInvoke.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, default, D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            null, 0, 7 /* D3D11_SDK_VERSION */, &d, null, &c).ThrowOnFailure();
        device = d;
        context = c;
        Guid device4 = typeof(ID3D11Device4).GUID;
        void* newer;
        ((IUnknown*)device)->QueryInterface(&device4, &newer).ThrowOnFailure();
        watched = (ID3D11Device4*)newer;
        uint cookie;
        watched->RegisterDeviceRemovedEvent((HANDLE)wake.SafeWaitHandle.DangerousGetHandle(), &cookie);
        watch = cookie;

        using (var stream = typeof(LensSource).Assembly.GetManifestResourceStream("Lens.hlsl")!)
        using (var reader = new StreamReader(stream))
        {
            byte[] source = Encoding.ASCII.GetBytes(reader.ReadToEnd());
            ID3DBlob* code = Compile(source, "vs", "vs_5_0");
            ID3D11VertexShader* v;
            device->CreateVertexShader(code->GetBufferPointer(), code->GetBufferSize(), null, &v);
            vertex = v;
            code->Release();
            blur = PixelShader(source, "blur");
            lens = PixelShader(source, "lens");
        }

        var cb = new D3D11_BUFFER_DESC { ByteWidth = (uint)sizeof(Constants), BindFlags = D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER };
        ID3D11Buffer* buffer;
        device->CreateBuffer(&cb, null, &buffer);
        constants = buffer;
        const D3D11_TEXTURE_ADDRESS_MODE clamp = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP;
        var sd = new D3D11_SAMPLER_DESC { Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_LINEAR, AddressU = clamp, AddressV = clamp, AddressW = clamp, MaxLOD = float.MaxValue };
        ID3D11SamplerState* s;
        device->CreateSamplerState(&sd, &s);
        sampler = s;

        IDXGIDevice* dxgi = null;
        IDXGIAdapter* adapter = null;
        try
        {
            Guid id = typeof(IDXGIDevice).GUID;
            void* raw;
            ((IUnknown*)device)->QueryInterface(&id, &raw).ThrowOnFailure();
            dxgi = (IDXGIDevice*)raw;
            dxgi->GetAdapter(&adapter);
            id = typeof(IDXGIFactory2).GUID;
            adapter->GetParent(&id, &raw);
            factory = (IDXGIFactory2*)raw;

            Windows.Win32.System.WinRT.IInspectable* wrapped;
            PInvoke.CreateDirect3D11DeviceFromDXGIDevice(dxgi, &wrapped).ThrowOnFailure();
            winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi((nint)wrapped);
            wrapped->Release();
        }
        finally
        {
            Release(ref adapter);
            Release(ref dxgi);
        }
    }

    ID3D11PixelShader* PixelShader(byte[] source, string entry)
    {
        ID3DBlob* code = Compile(source, entry, "ps_5_0");
        ID3D11PixelShader* shader;
        device->CreatePixelShader(code->GetBufferPointer(), code->GetBufferSize(), null, &shader);
        code->Release();
        return shader;
    }

    static ID3DBlob* Compile(byte[] source, string entry, string target)
    {
        byte[] e = Encoding.ASCII.GetBytes(entry + '\0'), t = Encoding.ASCII.GetBytes(target + '\0');
        ID3DBlob* code = null, errors = null;
        fixed (byte* ps = source, pe = e, pt = t)
        {
            HRESULT hr = PInvoke.D3DCompile(ps, (nuint)source.Length, default, null, null, new PCSTR(pe), new PCSTR(pt), 1 << 15 /* D3DCOMPILE_OPTIMIZATION_LEVEL3 */, 0, &code, &errors);
            string? message = errors is null ? null : Marshal.PtrToStringAnsi((nint)errors->GetBufferPointer());
            Release(ref errors);
            if (hr.Failed)
                throw new InvalidOperationException($"lens shader \"{entry}\": {message ?? hr.ToString()}");
        }

        return code;
    }

    void CreateChain(LensPlate plate)
    {
        var desc = new DXGI_SWAP_CHAIN_DESC1
        {
            Width = (uint)plate.Width,
            Height = (uint)plate.Height,
            Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc = new() { Count = 1 },
            BufferUsage = DXGI_USAGE.DXGI_USAGE_RENDER_TARGET_OUTPUT,
            BufferCount = 2,
            SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL,
            AlphaMode = DXGI_ALPHA_MODE.DXGI_ALPHA_MODE_PREMULTIPLIED,
        };
        IDXGISwapChain1* chain;
        factory->CreateSwapChainForComposition((IUnknown*)device, &desc, null, &chain);
        plate.Chain = chain;
        Guid id = typeof(ID3D11Texture2D).GUID;
        void* raw;
        chain->GetBuffer(0, &id, &raw); // Direct3D 11 keeps buffer 0 the one to draw into after every Present
        var texture = (ID3D11Texture2D*)raw;
        ID3D11RenderTargetView* view;
        device->CreateRenderTargetView((ID3D11Resource*)texture, null, &view);
        plate.Back = view;
        texture->Release();
    }

    static int Half(int size) => (size + 1) / 2;

    void CreateBuffers(LensPlate plate, int width, int height)
    {
        plate.ReleaseBuffers();
        var desc = new D3D11_TEXTURE2D_DESC
        {
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc = new() { Count = 1 },
            BindFlags = D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET,
        };
        for (int i = 0; i < 3; i++)
        {
            (desc.Width, desc.Height) = i == 2 ? ((uint)width, (uint)height) : ((uint)Half(width), (uint)Half(height));
            ID3D11Texture2D* texture;
            device->CreateTexture2D(&desc, null, &texture);
            plate.Textures[i] = texture;
            ID3D11ShaderResourceView* source;
            device->CreateShaderResourceView((ID3D11Resource*)texture, null, &source);
            plate.Sources[i] = source;
            ID3D11RenderTargetView* target;
            device->CreateRenderTargetView((ID3D11Resource*)texture, null, &target);
            plate.Targets[i] = target;
        }

        plate.SourceSize = (width, height);
    }

    void ReleaseDevice()
    {
        Release(ref last);
        Release(ref sampler);
        Release(ref constants);
        Release(ref lens);
        Release(ref blur);
        Release(ref vertex);
        Release(ref factory);
        winrtDevice?.Dispose();
        winrtDevice = null;
        Release(ref context);
        if (watch != 0)
            watched->UnregisterDeviceRemoved(watch);
        watch = 0;
        Release(ref watched);
        Release(ref device);
    }

    internal static void Release<T>(ref T* pointer) where T : unmanaged
    {
        if (pointer is null)
            return;
        ((IUnknown*)pointer)->Release();
        pointer = null;
    }
}

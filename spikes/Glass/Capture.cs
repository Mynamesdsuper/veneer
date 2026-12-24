using System.IO;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.System.WinRT.Direct3D11;
using Windows.Win32.System.WinRT.Graphics.Capture;
using WinRT;

namespace Glass;

[StructLayout(LayoutKind.Sequential)]
struct LensParams
{
    public Vector2 Plate, Margin, Source;
    public float Radius, Rim, Depth, Ior, Spread, Saturation;
    public Vector4 Tint;
    public float EdgeLight, Sigma;
    public Vector2 Dir;
    public float Outward, Soft, Corner, Pad;
    public Vector2 Mouse;
    public float MouseLight, Clear;
    public float Bulge, Pad1, Pad2, Pad3;
}

/// <summary>Captures one monitor or window and draws the part behind the plate through the lens shader. Pixels stay on the GPU.</summary>
sealed unsafe class LensRenderer : IDisposable
{
    readonly ID3D11Device* device;
    readonly ID3D11DeviceContext* context;
    readonly ID3D11VertexShader* vs;
    readonly ID3D11PixelShader* blur, lens;
    readonly ID3D11Buffer* constants;
    readonly ID3D11SamplerState* sampler;
    readonly ID3D11Texture2D*[] tex = new ID3D11Texture2D*[3]; // blurred, half way, as captured
    readonly ID3D11ShaderResourceView*[] srv = new ID3D11ShaderResourceView*[3];
    readonly ID3D11RenderTargetView*[] rtv = new ID3D11RenderTargetView*[3];
    readonly ID3D11RenderTargetView* back;
    readonly ID3D11Query* disjoint, start, end;
    readonly Direct3D11CaptureFramePool pool;
    readonly GraphicsCaptureSession session;
    readonly object gate = new();
    ID3D11Texture2D* last; // the whole last capture, so that a move or a new value can be drawn at once
    Point origin; // plate's top left inside the captured item
    readonly bool present, skip;
    LensParams p;
    bool stopped, queried, echoDue;

    public IDXGISwapChain1* SwapChain { get; }
    public int Frames, Drawn, Untouched;
    public string LastDirty = "";
    public readonly List<double> GpuMs = [], LagMs = [];
    public string Border = "";

    public LensRenderer(nint item, bool isWindow, Point origin, Size plate, LensParams look, bool present, float intervalMs, bool skip)
    {
        (this.origin, this.present, this.skip, p) = (origin, present, skip, look);
        const int margin = 64;
        p.Plate = new(plate.Width, plate.Height);
        p.Margin = new(margin);
        p.Source = p.Plate + 2 * p.Margin;

        ID3D11Device* d; ID3D11DeviceContext* c;
        PInvoke.D3D11CreateDevice(null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, default, D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT, null, 0, 7, &d, null, &c).ThrowOnFailure();
        device = d; context = c;

        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Lens.hlsl"));
        ID3DBlob* b = Compile(source, "vs", "vs_5_0");
        ID3D11VertexShader* v; device->CreateVertexShader(b->GetBufferPointer(), b->GetBufferSize(), null, &v); vs = v;
        ID3D11PixelShader* ps;
        b = Compile(source, "blur", "ps_5_0"); device->CreatePixelShader(b->GetBufferPointer(), b->GetBufferSize(), null, &ps); blur = ps;
        b = Compile(source, "lens", "ps_5_0"); device->CreatePixelShader(b->GetBufferPointer(), b->GetBufferSize(), null, &ps); lens = ps;

        var cb = new D3D11_BUFFER_DESC { ByteWidth = (uint)(sizeof(LensParams) + 15 & ~15), BindFlags = D3D11_BIND_FLAG.D3D11_BIND_CONSTANT_BUFFER };
        ID3D11Buffer* buffer; device->CreateBuffer(&cb, null, &buffer); constants = buffer;
        var sd = new D3D11_SAMPLER_DESC { Filter = D3D11_FILTER.D3D11_FILTER_MIN_MAG_MIP_LINEAR, AddressU = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP, AddressV = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP, AddressW = D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP, MaxLOD = float.MaxValue };
        ID3D11SamplerState* s; device->CreateSamplerState(&sd, &s); sampler = s;

        var td = new D3D11_TEXTURE2D_DESC { Width = (uint)p.Source.X, Height = (uint)p.Source.Y, MipLevels = 1, ArraySize = 1, Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, SampleDesc = new() { Count = 1 }, BindFlags = D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET };
        for (int i = 0; i < 3; i++)
        {
            ID3D11Texture2D* t; device->CreateTexture2D(&td, null, &t); tex[i] = t;
            ID3D11ShaderResourceView* r; device->CreateShaderResourceView((ID3D11Resource*)t, null, &r); srv[i] = r;
            ID3D11RenderTargetView* w; device->CreateRenderTargetView((ID3D11Resource*)t, null, &w); rtv[i] = w;
        }

        IDXGIDevice* dxgi = Query<IDXGIDevice>(device);
        IDXGIAdapter* adapter; dxgi->GetAdapter(&adapter);
        Guid factoryId = typeof(IDXGIFactory2).GUID; void* f; adapter->GetParent(&factoryId, &f);
        var sc = new DXGI_SWAP_CHAIN_DESC1 { Width = (uint)plate.Width, Height = (uint)plate.Height, Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, SampleDesc = new() { Count = 1 }, BufferUsage = DXGI_USAGE.DXGI_USAGE_RENDER_TARGET_OUTPUT, BufferCount = 2, SwapEffect = DXGI_SWAP_EFFECT.DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL, AlphaMode = DXGI_ALPHA_MODE.DXGI_ALPHA_MODE_PREMULTIPLIED };
        IDXGISwapChain1* chain; ((IDXGIFactory2*)f)->CreateSwapChainForComposition((Windows.Win32.System.Com.IUnknown*)device, &sc, null, &chain);
        SwapChain = chain;
        Guid texId = typeof(ID3D11Texture2D).GUID; void* bb; chain->GetBuffer(0, &texId, &bb);
        ID3D11RenderTargetView* br; device->CreateRenderTargetView((ID3D11Resource*)bb, null, &br); back = br;

        ID3D11Query* q;
        var qd = new D3D11_QUERY_DESC { Query = D3D11_QUERY.D3D11_QUERY_TIMESTAMP_DISJOINT }; device->CreateQuery(&qd, &q); disjoint = q;
        qd.Query = D3D11_QUERY.D3D11_QUERY_TIMESTAMP; device->CreateQuery(&qd, &q); start = q; device->CreateQuery(&qd, &q); end = q;

        Windows.Win32.System.WinRT.IInspectable* rawDevice;
        PInvoke.CreateDirect3D11DeviceFromDXGIDevice(dxgi, &rawDevice).ThrowOnFailure();
        var winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi((nint)rawDevice);

        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem", typeof(IGraphicsCaptureItemInterop).GUID);
        var interop = (IGraphicsCaptureItemInterop*)factory.ThisPtr;
        Guid itemId = new("79C3F95B-31F7-4EC2-A464-632EF5D30760"); void* rawItem;
        if (isWindow) interop->CreateForWindow((HWND)item, &itemId, &rawItem);
        else interop->CreateForMonitor((Windows.Win32.Graphics.Gdi.HMONITOR)item, &itemId, &rawItem);
        var target = GraphicsCaptureItem.FromAbi((nint)rawItem);

        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, target.Size);
        session = pool.CreateCaptureSession(target);
        session.IsCursorCaptureEnabled = false;
        try { session.IsBorderRequired = false; Border = "IsBorderRequired=false accepted without RequestAccessAsync"; }
        catch (Exception e) { Border = "IsBorderRequired=false refused: " + e.Message; }
        try { if (intervalMs > 0) session.MinUpdateInterval = TimeSpan.FromMilliseconds(intervalMs); }
        catch (Exception e) { Border += "; MinUpdateInterval refused: " + e.Message; }
        pool.FrameArrived += (_, _) => OnFrame();
        session.StartCapture();
    }

    static T* Query<T>(void* unknown) where T : unmanaged
    {
        Guid id = typeof(T).GUID; void* result;
        ((Windows.Win32.System.Com.IUnknown*)unknown)->QueryInterface(&id, &result).ThrowOnFailure();
        return (T*)result;
    }

    static ID3DBlob* Compile(string source, string entry, string target)
    {
        byte[] text = Encoding.ASCII.GetBytes(source), e = Encoding.ASCII.GetBytes(entry + '\0'), t = Encoding.ASCII.GetBytes(target + '\0');
        ID3DBlob* code, errors;
        fixed (byte* pt = text, pe = e, ptt = t)
        {
            HRESULT hr = PInvoke.D3DCompile(pt, (nuint)text.Length, default, null, null, new PCSTR(pe), new PCSTR(ptt), 1 << 15 /* optimization level 3 */, 0, &code, &errors);
            if (hr.Failed)
                throw new InvalidOperationException(errors is null ? hr.ToString() : Marshal.PtrToStringAnsi((nint)errors->GetBufferPointer()));
        }
        return code;
    }

    void OnFrame()
    {
        lock (gate)
        {
            if (stopped) return;
            using var frame = pool.TryGetNextFrame();
            if (frame is null) return;
            Frames++;
            var near = new Rectangle(origin.X - (int)p.Margin.X, origin.Y - (int)p.Margin.Y, (int)p.Source.X, (int)p.Source.Y);
            var dirty = frame.DirtyRegions.Select(r => new Rectangle(r.X, r.Y, r.Width, r.Height)).ToArray();
            LastDirty = string.Join(" ", dirty.Take(4));
            bool touched = dirty.Any(near.IntersectsWith);
            if (!touched) Untouched++;
            // Our own Present comes back as a changed plate, even though the plate is excluded from the picture. Ignored once
            // per drawing, or a still desktop would be redrawn for ever.
            // shortcut: a real change that lies inside the plate and arrives with the echo waits for the next change; the product needs a late redraw.
            bool echo = echoDue && dirty.Where(near.IntersectsWith).All(r => r == new Rectangle(origin, new((int)p.Plate.X, (int)p.Plate.Y)));
            if (echo) echoDue = false;
            if (!present || skip && Drawn > 0 && (!touched || echo)) return;
            echoDue = true;
            Drawn++;

            ReadTimes();
            using var access = ((IWinRTObject)frame.Surface).NativeObject.As(typeof(IDirect3DDxgiInterfaceAccess).GUID);
            Guid texId = typeof(ID3D11Texture2D).GUID; void* raw;
            ((IDirect3DDxgiInterfaceAccess*)access.ThisPtr)->GetInterface(&texId, &raw);
            var captured = (ID3D11Texture2D*)raw;

            if (last is null)
            {
                D3D11_TEXTURE2D_DESC full; captured->GetDesc(&full);
                full.BindFlags = D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE; full.MiscFlags = 0;
                ID3D11Texture2D* t; device->CreateTexture2D(&full, null, &t); last = t; lastSize = new((int)full.Width, (int)full.Height);
            }
            context->CopyResource((ID3D11Resource*)last, (ID3D11Resource*)captured);
            captured->Release();
            Render();
            LagMs.Add(Stopwatch.GetElapsedTime(0).TotalMilliseconds - frame.SystemRelativeTime.TotalMilliseconds);
        }
    }

    /// <summary>New values or a new place, drawn at once from the last capture.</summary>
    public void Change(Func<LensParams, LensParams> change, Point? place = null)
    {
        lock (gate)
        {
            p = change(p);
            origin = place ?? origin;
            if (!stopped && last is not null) { echoDue = true; Render(); }
        }
    }

    Size lastSize;

    void Render()
    {
        {
            bool time = !queried;
            if (time) { context->Begin((ID3D11Asynchronous*)disjoint); context->End((ID3D11Asynchronous*)start); }
            int m = (int)p.Margin.X, left = Math.Max(0, origin.X - m), top = Math.Max(0, origin.Y - m);
            var box = new D3D11_BOX { left = (uint)left, top = (uint)top, right = (uint)Math.Clamp(lastSize.Width, 1, origin.X - m + (int)p.Source.X), bottom = (uint)Math.Clamp(lastSize.Height, 1, origin.Y - m + (int)p.Source.Y), front = 0, back = 1 };
            context->CopySubresourceRegion((ID3D11Resource*)tex[2], 0, (uint)(left - origin.X + m), (uint)(top - origin.Y + m), 0, (ID3D11Resource*)last, 0, &box);

            Draw(blur, srv[2], rtv[1], p.Source, new(1, 0));
            Draw(blur, srv[1], rtv[0], p.Source, new(0, 1));
            Draw(lens, srv[0], back, p.Plate, default);
            if (time) { context->End((ID3D11Asynchronous*)end); context->End((ID3D11Asynchronous*)disjoint); queried = true; }
            SwapChain->Present(0, 0);
        }
    }

    void Draw(ID3D11PixelShader* shader, ID3D11ShaderResourceView* from, ID3D11RenderTargetView* to, Vector2 size, Vector2 dir)
    {
        p.Dir = dir;
        fixed (LensParams* data = &p) context->UpdateSubresource((ID3D11Resource*)constants, 0, null, data, 0, 0);
        ID3D11ShaderResourceView* none = null;
        context->PSSetShaderResources(0, 1, &none);
        context->OMSetRenderTargets(1, &to, null);
        var view = new D3D11_VIEWPORT { Width = size.X, Height = size.Y, MaxDepth = 1 };
        context->RSSetViewports(1, &view);
        context->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        context->VSSetShader(vs, null, 0);
        context->PSSetShader(shader, null, 0);
        var cb = constants; context->PSSetConstantBuffers(0, 1, &cb);
        var s = sampler; context->PSSetSamplers(0, 1, &s);
        context->PSSetShaderResources(0, 1, &from);
        context->Draw(3, 0);
    }

    void ReadTimes()
    {
        if (!queried) return;
        D3D11_QUERY_DATA_TIMESTAMP_DISJOINT dj = default; ulong a = 0, b = 0;
        context->GetData((ID3D11Asynchronous*)disjoint, &dj, (uint)sizeof(D3D11_QUERY_DATA_TIMESTAMP_DISJOINT), 0);
        if (dj.Frequency == 0) return; // not ready yet: nothing written
        context->GetData((ID3D11Asynchronous*)start, &a, 8, 0);
        context->GetData((ID3D11Asynchronous*)end, &b, 8, 0);
        if (!dj.Disjoint) GpuMs.Add((b - a) * 1000.0 / dj.Frequency);
        queried = false;
    }

    /// <summary>Stops capturing and leaves the last picture on screen.</summary>
    public void Dispose()
    {
        lock (gate) { stopped = true; }
        session.Dispose();
        pool.Dispose();
    }
}

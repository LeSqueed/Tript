// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Tript.Desktop.Player.Mpv;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Tript.Desktop.Player;

// The Windows video path, zero-copy end to end: d3d11va decodes on our D3D11 device, mpv renders
// that frame into a shared texture on the same device, and Avalonia's compositor (ANGLE on D3D11)
// imports the texture by NT handle and draws it. Frames never touch system memory.
//
// mpv's render call blocks until the frame's display time, so it runs on a thread of its own and
// the UI thread only hands finished textures to the compositor. A small ring of textures, each
// guarded by its keyed mutex (0 = ours to render into, 1 = the compositor's to read), lets mpv
// render the next frame while the compositor still shows the last one.
[SupportedOSPlatform("windows")]
internal sealed class D3D11VideoView : Control, IVideoOutput
{
    private const int RingSize = 3;
    private const uint AcquireTimeoutMs = 100;

    private readonly AutoResetEvent _wake = new(false);
    private Thread? _renderThread;
    private volatile bool _stopping;
    private GCHandle _self;
    private nint _render;

    private ID3D11Device? _device;
    private Compositor? _compositor;
    private ICompositionGpuInterop? _interop;
    private CompositionDrawingSurface? _surface;
    private CompositionSurfaceVisual? _visual;

    // Written on the UI thread, read on the render thread.
    private volatile int _wantedWidth;
    private volatile int _wantedHeight;
    private volatile bool _redraw;

    // Replaced on the UI thread while the render thread waits for it; read by the render thread.
    private RingTexture[] _ring = [];
    private int _next;
    private long _rendered;
    private long _skipped;

    public MpvPlayer? Player { get; init; }

    public event Action? Ready;
    public event Action<string>? Log;

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Player is null)
            return;

        _compositor = ElementComposition.GetElementVisual(this)?.Compositor;
        if (_compositor is null)
            return;

        _interop = await _compositor.TryGetCompositionGpuInterop();
        if (_interop is null || !_interop.SupportedImageHandleTypes.Contains(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureNtHandle))
        {
            Log?.Invoke("the compositor cannot import D3D11 textures; no video output");
            return;
        }

        try
        {
            _device = CreateDevice(_interop.DeviceLuid);
        }
        catch (Exception exception)
        {
            Log?.Invoke($"D3D11 device creation failed: {exception.Message}");
            return;
        }

        if (!CreateRenderContext())
            return;

        _surface = _compositor.CreateDrawingSurface();
        _visual = _compositor.CreateSurfaceVisual();
        _visual.Surface = _surface;
        ElementComposition.SetElementChildVisual(this, _visual);
        UpdateSize();

        _renderThread = new Thread(RenderLoop) { IsBackground = true, Name = "mpv render" };
        _renderThread.Start();
        Log?.Invoke("render context on D3D11");
        Ready?.Invoke();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _stopping = true;
        _wake.Set();
        _renderThread?.Join();
        _renderThread = null;
        Log?.Invoke($"{_rendered} frames rendered, {_skipped} skipped while the compositor held the texture");

        if (_render != nint.Zero)
        {
            // No update callback runs after this returns, so the GCHandle can go too.
            LibMpv.mpv_render_context_free(_render);
            _render = nint.Zero;
        }
        if (_self.IsAllocated)
            _self.Free();

        ElementComposition.SetElementChildVisual(this, null);
        ReleaseRing(_ring);
        _ring = [];
        _surface?.Dispose();
        _surface = null;
        _visual = null;
        _device?.Dispose();
        _device = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateSize();
    }

    private void UpdateSize()
    {
        if (_visual is null)
            return;
        _visual.Size = new Vector(Bounds.Width, Bounds.Height);
        // ANGLE samples the imported D3D11 texture with GL's bottom-left origin, so the compositor
        // would show it upside down; mirror the visual vertically about its own height.
        _visual.CenterPoint = new Vector3D(0, Bounds.Height / 2, 0);
        _visual.Scale = new Vector3D(1, -1, 1);
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        _wantedWidth = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
        _wantedHeight = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));
        _redraw = true;
        _wake.Set();
    }

    // The device must be on the adapter the compositor draws with, or its NT handles cannot be opened.
    private static ID3D11Device CreateDevice(byte[]? compositorLuid)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? adapter = null;
        for (uint i = 0; factory.EnumAdapters1(i, out var candidate).Success; i++)
        {
            var luid = candidate.Description1.Luid;
            if (compositorLuid is { Length: 8 } &&
                BitConverter.ToUInt32(compositorLuid, 0) == luid.LowPart &&
                BitConverter.ToInt32(compositorLuid, 4) == luid.HighPart)
            {
                adapter = candidate;
                break;
            }
            candidate.Dispose();
        }

        try
        {
            // Not single-threaded: d3d11va decodes on this device from mpv's decoder thread.
            D3D11.D3D11CreateDevice(adapter, adapter is null ? DriverType.Hardware : DriverType.Unknown,
                DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
                [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0],
                out var device).CheckError();
            return device!;
        }
        finally
        {
            adapter?.Dispose();
        }
    }

    private unsafe bool CreateRenderContext()
    {
        _self = GCHandle.Alloc(this);
        var init = new MpvD3D11InitParams { Device = _device!.NativePointer };
        var apiType = Marshal.StringToCoTaskMemUTF8("d3d11");
        try
        {
            var parameters = stackalloc MpvRenderParam[]
            {
                new() { Type = MpvRenderParamType.ApiType, Data = apiType },
                new() { Type = MpvRenderParamType.D3D11InitParams, Data = (nint)(&init) },
                new() { Type = MpvRenderParamType.Invalid },
            };
            nint render;
            var result = LibMpv.mpv_render_context_create(&render, Player!.Handle, parameters);
            if (result < 0)
            {
                Log?.Invoke($"mpv_render_context_create (d3d11) failed: {LibMpv.ErrorString(result)}");
                _self.Free();
                return false;
            }
            _render = render;
        }
        finally
        {
            Marshal.FreeCoTaskMem(apiType);
        }

        LibMpv.mpv_render_context_set_update_callback(_render, &OnMpvUpdate, GCHandle.ToIntPtr(_self));
        return true;
    }

    private void RenderLoop()
    {
        while (true)
        {
            _wake.WaitOne();
            if (_stopping)
                return;

            var flags = LibMpv.mpv_render_context_update(_render);
            var resized = _ring.Length == 0 || _ring[0].Width != _wantedWidth || _ring[0].Height != _wantedHeight;
            if (resized && !Resize(_wantedWidth, _wantedHeight))
                return;
            if ((flags & 1) == 0 && !resized && !_redraw)
                continue;
            _redraw = false;

            var slot = _ring[_next];
            _next = (_next + 1) % _ring.Length;
            // Fails only if the compositor still holds this texture three frames on; skip the frame.
            if (!slot.Acquire(0, AcquireTimeoutMs))
            {
                _skipped++;
                continue;
            }
            _rendered++;
            RenderInto(slot);
            slot.ReleaseTo(1);

            Dispatcher.UIThread.Post(() => Present(slot), DispatcherPriority.Render);
        }
    }

    private unsafe void RenderInto(RingTexture slot)
    {
        var fbo = new MpvD3D11Fbo { Texture = slot.Texture.NativePointer };
        var parameters = stackalloc MpvRenderParam[]
        {
            new() { Type = MpvRenderParamType.D3D11Fbo, Data = (nint)(&fbo) },
            new() { Type = MpvRenderParamType.Invalid },
        };
        LibMpv.mpv_render_context_render(_render, parameters);
    }

    private async void Present(RingTexture slot)
    {
        if (_surface is null || slot.Image is null || slot.Released || slot.Image.ImportCompleted.IsFaulted)
            return;
        try
        {
            // The compositor acquires key 1 to read and hands the texture back with key 0.
            await _surface.UpdateWithKeyedMutexAsync(slot.Image, 1, 0);
        }
        catch (Exception exception)
        {
            Log?.Invoke($"present failed: {exception.Message}");
        }
    }

    // Runs on the render thread. Textures are made here; importing them is the compositor's job and
    // happens on the UI thread, which this waits for so the ring is complete before rendering. The
    // wait gives up when the view is being detached: OnDetachedFromVisualTree joins this thread on the
    // UI thread, so a blocking Invoke here would deadlock a close that lands during a resize.
    private bool Resize(int width, int height)
    {
        var ring = new RingTexture[RingSize];
        for (var i = 0; i < RingSize; i++)
            ring[i] = RingTexture.Create(_device!, width, height);

        var imported = Dispatcher.UIThread.InvokeAsync(() =>
        {
            // Detached while this waited: the view released the ring it had, so this one goes too.
            if (_surface is null)
            {
                ReleaseRing(ring);
                return;
            }
            foreach (var slot in ring)
            {
                slot.Image = _interop!.ImportImage(
                    new PlatformHandle(slot.Shared.Handle, KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureNtHandle),
                    new PlatformGraphicsExternalImageProperties
                    {
                        Width = width,
                        Height = height,
                        Format = PlatformGraphicsExternalImageFormat.B8G8R8A8UNorm,
                    });
                slot.Shared.Imported(slot.Image.ImportCompleted,
                    exception => Log?.Invoke($"texture import failed: {exception.Message}"));
            }
            ReleaseRing(_ring);
            _ring = ring;
        }).GetTask();

        while (!imported.Wait(50))
        {
            if (_stopping)
                return false;
        }
        _next = 0;
        return true;
    }

    // UI thread only: the imported images belong to the compositor.
    private static void ReleaseRing(RingTexture[] ring)
    {
        foreach (var slot in ring)
            slot.Release();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMpvUpdate(nint context)
    {
        var view = (D3D11VideoView)GCHandle.FromIntPtr(context).Target!;
        view._wake.Set();
    }

    private sealed class RingTexture
    {
        private RingTexture(ID3D11Texture2D texture, IDXGIKeyedMutex mutex, nint sharedHandle, int width, int height)
        {
            Texture = texture;
            Mutex = mutex;
            Shared = new SharedHandleLifetime(sharedHandle, handle => CloseHandle(handle));
            Width = width;
            Height = height;
        }

        public ID3D11Texture2D Texture { get; }
        public IDXGIKeyedMutex Mutex { get; }
        public SharedHandleLifetime Shared { get; }
        public int Width { get; }
        public int Height { get; }
        public ICompositionImportedGpuImage? Image { get; set; }
        public bool Released { get; private set; }

        public static RingTexture Create(ID3D11Device device, int width, int height)
        {
            var texture = device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
                MiscFlags = ResourceOptionFlags.SharedKeyedMutex | ResourceOptionFlags.SharedNTHandle,
            });
            using var resource = texture.QueryInterface<IDXGIResource1>();
            var handle = resource.CreateSharedHandle(null, Vortice.DXGI.SharedResourceFlags.Read | Vortice.DXGI.SharedResourceFlags.Write, null);
            return new RingTexture(texture, texture.QueryInterface<IDXGIKeyedMutex>(), handle, width, height);
        }

        // Vortice's AcquireSync hides the HRESULT, and WAIT_TIMEOUT (0x102) is a success code, so a
        // timeout would pass for an acquired mutex. Called through the vtable to see it: IUnknown (3),
        // IDXGIObject (4) and IDXGIDeviceSubObject (1) come first, so AcquireSync is slot 8.
        public unsafe bool Acquire(ulong key, uint milliseconds)
        {
            var self = Mutex.NativePointer;
            var vtable = *(void***)self;
            var hr = ((delegate* unmanaged[Stdcall]<nint, ulong, uint, int>)vtable[8])(self, key, milliseconds);
            return hr == 0;
        }

        public void ReleaseTo(ulong key) => Mutex.ReleaseSync(key);

        public void Release()
        {
            if (Released)
                return;
            Released = true;
            Image?.DisposeAsync();
            Mutex.Dispose();
            Texture.Dispose();
            Shared.Release();
        }

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(nint handle);
    }
}

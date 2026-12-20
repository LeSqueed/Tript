// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Egl;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;
using Tript.Desktop.Player.Mpv;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Tript.Desktop.Player;

// The Windows video path, zero-copy end to end: d3d11va decodes on our D3D11 device, mpv renders
// that frame into a shared texture on the same device, and Avalonia's compositor (ANGLE on D3D11)
// opens the texture by NT handle and draws it in place. Frames never touch system memory.
//
// mpv's render call blocks until the frame's display time, so it runs on a thread of its own. A ring
// of three textures, each guarded by its keyed mutex, lets mpv render the next frame while the
// compositor shows the last one; FrameHandoff decides which texture each side may use.
//
// The frame is drawn by a custom visual rather than a CompositionDrawingSurface: a surface update
// copies the texture into a newly allocated one on every frame, which cost about 10% of a core at
// 60 fps.
//
// Each texture is opened on ANGLE's device as soon as it is created, before mpv first takes its keyed
// mutex. Opened after that, the driver (seen on AMD) never frees it, about 30 MB a ring at 1440p,
// lost on every resize.
[SupportedOSPlatform("windows")]
internal sealed class D3D11VideoView : Control, IVideoOutput
{
    private const int RingSize = 3;
    private const uint AcquireTimeoutMs = 100;
    private const int AngleDeviceWaitMs = 2000;

    private readonly AutoResetEvent _wake = new(false);
    private readonly FrameHandoff<RingTexture> _handoff = new();
    private readonly ConcurrentQueue<RingTexture[]> _retiring = new();
    private AngleDevice _angle = new();
    private Thread? _renderThread;
    private volatile bool _stopping;
    private GCHandle _self;
    private nint _render;

    private ID3D11Device? _device;
    private CompositionCustomVisual? _visual;

    // Written on the UI thread, read on the render thread.
    private volatile int _wantedWidth;
    private volatile int _wantedHeight;
    private volatile bool _redraw;

    // Render thread only.
    private RingTexture[] _ring = [];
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

        var compositor = ElementComposition.GetElementVisual(this)?.Compositor;
        if (compositor is null)
            return;

        var interop = await compositor.TryGetCompositionGpuInterop();
        if (interop is null || !interop.SupportedImageHandleTypes.Contains(KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureNtHandle))
        {
            Log?.Invoke("the compositor cannot import D3D11 textures; no video output");
            return;
        }

        try
        {
            _device = CreateDevice(interop.DeviceLuid);
        }
        catch (Exception exception)
        {
            Log?.Invoke($"D3D11 device creation failed: {exception.Message}");
            return;
        }

        if (!CreateRenderContext())
            return;

        _angle = new AngleDevice();
        _visual = compositor.CreateCustomVisual(new VideoVisualHandler(_handoff, _angle, line => Log?.Invoke(line)));
        ElementComposition.SetElementChildVisual(this, _visual);
        UpdateSize();
        // The first draw finds ANGLE's device, which the render thread waits for before its first ring.
        _visual.SendHandlerMessage(FindDevice.Instance);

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

        // The handler releases the ring on the compositor thread, which may still be drawing it.
        if (_visual is not null)
        {
            SendRetired();
            _visual.SendHandlerMessage(new RetiredRing(_ring, Final: true));
            ElementComposition.SetElementChildVisual(this, null);
            _visual = null;
        }
        _ring = [];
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

            if (_ring.Length == 0)
                _angle.Wait(AngleDeviceWaitMs, () => _stopping);
            if (_stopping)
                return;
            var flags = LibMpv.mpv_render_context_update(_render);
            var resized = _ring.Length == 0 || _ring[0].Width != _wantedWidth || _ring[0].Height != _wantedHeight;
            if (resized)
                Resize(_wantedWidth, _wantedHeight);
            if ((flags & 1) == 0 && !resized && !_redraw)
                continue;
            _redraw = false;

            // The compositor never holds a slot it was not handed, so neither should fail.
            var slot = _handoff.BeginDraw(_ring);
            if (slot is null || !slot.Acquire(0, AcquireTimeoutMs))
            {
                _handoff.CancelDraw();
                _skipped++;
                continue;
            }
            _rendered++;
            RenderInto(slot);
            slot.ReleaseTo(0);
            _handoff.EndDraw(slot);

            Dispatcher.UIThread.Post(() => _visual?.SendHandlerMessage(slot), DispatcherPriority.Render);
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

    // Runs on the render thread. The new textures are opened on ANGLE's device before mpv uses them
    // (or, without that device, by the compositor when it first draws them); the old ring goes to the
    // compositor to be released once none of it is on screen.
    private void Resize(int width, int height)
    {
        var ring = new RingTexture[RingSize];
        var angle = _angle.Device;
        for (var i = 0; i < RingSize; i++)
        {
            ring[i] = RingTexture.Create(_device!, width, height);
            if (angle is not null)
                ring[i].OpenOn(angle);
        }
        if (_ring.Length > 0)
        {
            _retiring.Enqueue(_ring);
            Dispatcher.UIThread.Post(SendRetired);
        }
        _ring = ring;
    }

    // UI thread. Also called on detach, so a ring replaced just before it still reaches the handler.
    private void SendRetired()
    {
        while (_visual is { } visual && _retiring.TryDequeue(out var ring))
            visual.SendHandlerMessage(new RetiredRing(ring, Final: false));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMpvUpdate(nint context)
    {
        var view = (D3D11VideoView)GCHandle.FromIntPtr(context).Target!;
        view._wake.Set();
    }

    private sealed record RetiredRing(RingTexture[] Slots, bool Final);

    private sealed class FindDevice
    {
        public static readonly FindDevice Instance = new();
    }

    // ANGLE's D3D11 device, found by the compositor on its first draw and used by the render thread to
    // open new textures. Owned by the handler, which disposes it after the render thread has stopped.
    private sealed class AngleDevice
    {
        private readonly ManualResetEventSlim _found = new(false);
        private volatile ID3D11Device1? _device;

        public ID3D11Device1? Device => _device;

        public void Publish(ID3D11Device1? device)
        {
            _device = device;
            _found.Set();
        }

        public void Wait(int milliseconds, Func<bool> stopping)
        {
            for (var waited = 0; waited < milliseconds && !stopping() && !_found.Wait(50); waited += 50)
            {
            }
        }
    }

    // Runs on the compositor's render thread. Draws the shown slot straight from the shared texture,
    // opened once per slot on ANGLE's D3D11 device and bound to a GL texture of the compositor's
    // context, the way Avalonia imports images itself, through its public EGL types.
    private sealed class VideoVisualHandler(FrameHandoff<RingTexture> handoff, AngleDevice angle, Action<string> log) : CompositionCustomVisualHandler
    {
        private const int GlTexture2D = 0x0DE1;
        private const int GlRgba = 0x1908;
        private const int GlRgba8 = 0x8058;
        private const int EglDeviceExt = 0x322C;
        private const int EglD3D11DeviceAngle = 0x33A1;
        private const int EglD3DTextureAngle = 0x33A3;
        private const int EglTextureInternalFormatAngle = 0x345D;
        private const int EglWidth = 0x3057;
        private const int EglHeight = 0x3056;
        private const int EglTextureFormat = 0x3080;
        private const int EglTextureRgba = 0x305E;
        private const int EglTextureTarget = 0x3081;
        private const int EglTexture2D = 0x305F;
        private const int EglBackBuffer = 0x3084;
        private const int EglNone = 0x3038;
        private const uint D3D11CreateDeviceSingleThreaded = 0x1;

        private readonly List<RingTexture> _retired = [];
        private EglContext? _egl;
        private ID3D11Device1? _angleDevice;
        private bool _final;
        private bool _reported;
        private bool _findDevice;

        public override void OnMessage(object message)
        {
            switch (message)
            {
                case FindDevice:
                    _findDevice = true;
                    Invalidate();
                    break;
                case RingTexture slot when !_final:
                    if (handoff.Offer(slot))
                        Invalidate();
                    break;
                case RetiredRing retired:
                    handoff.Forget(retired.Slots);
                    _retired.AddRange(retired.Slots);
                    if (retired.Final)
                    {
                        _final = true;
                        handoff.Clear();
                        ReleaseRetired(null);
                        _angleDevice?.Dispose();
                        _angleDevice = null;
                        angle.Publish(null);
                    }
                    break;
            }
        }

        public override void OnRender(ImmediateDrawingContext context)
        {
            var slot = _final ? null : handoff.Show();
            if (_retired.Count > 0)
                ReleaseRetired(slot);
            if (!_findDevice && (slot is null || slot.ImportFailed))
                return;
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature)
                return;
            using var lease = feature.Lease();
            if (lease.GrContext is not { } gr)
                return;
            if (_findDevice)
                FindAngleDevice(lease);
            if (slot is null || slot.ImportFailed)
                return;
            if (slot.Image is null && !Import(slot, lease, gr))
                return;

            // FrameHandoff keeps mpv off the shown slot, so this only waits for its GPU work.
            if (!slot.Compositor!.Acquire(0, AcquireTimeoutMs))
                return;
            try
            {
                var size = EffectiveSize;
                lease.SkCanvas.DrawImage(slot.Image, SKRect.Create((float)size.X, (float)size.Y),
                    new SKSamplingOptions(SKFilterMode.Linear), null);
                // The draw must reach the GPU before the texture goes back to mpv.
                gr.Flush();
                _egl!.GlInterface.Flush();
            }
            finally
            {
                slot.Compositor.ReleaseTo(0);
            }
        }

        private void FindAngleDevice(ISkiaSharpApiLease lease)
        {
            _findDevice = false;
            try
            {
                using var platform = lease.TryLeasePlatformGraphicsApi();
                if (platform?.Context is not EglContext egl)
                    throw new NotSupportedException("the compositor does not draw with EGL");
                _egl = egl;
                _angleDevice ??= OpenAngleDevice(egl);
            }
            catch (Exception exception)
            {
                log($"ANGLE's device is not available, textures are opened late: {exception.Message}");
            }
            // The render thread opens textures on it from its own thread, which a single-threaded device forbids.
            angle.Publish(_angleDevice is { } device && ((uint)device.CreationFlags & D3D11CreateDeviceSingleThreaded) == 0 ? device : null);
        }

        private bool Import(RingTexture slot, ISkiaSharpApiLease lease, GRContext gr)
        {
            try
            {
                // Leasing the platform API resets Skia's GL state afterwards, which binding the texture changes.
                using (var platform = lease.TryLeasePlatformGraphicsApi())
                {
                    if (platform?.Context is not EglContext egl)
                        throw new NotSupportedException("the compositor does not draw with EGL");
                    _egl = egl;
                    _angleDevice ??= OpenAngleDevice(egl);
                    if (slot.Compositor is null && !slot.Shared.TryImport(handle => slot.Compositor = SharedTexture.Open(_angleDevice, handle)))
                    {
                        slot.ImportFailed = true;
                        return false;
                    }
                    slot.Surface = egl.Display.CreatePBufferFromClientBuffer(EglD3DTextureAngle, slot.Compositor!.Texture.NativePointer,
                    [
                        EglWidth, slot.Width, EglHeight, slot.Height, EglTextureFormat, EglTextureRgba,
                        EglTextureTarget, EglTexture2D, EglTextureInternalFormatAngle, GlRgba, EglNone, EglNone,
                    ]);
                    var gl = egl.GlInterface;
                    slot.TextureId = gl.GenTexture();
                    gl.BindTexture(GlTexture2D, slot.TextureId);
                    if (egl.EglInterface.BindTexImage(egl.Display.Handle, slot.Surface.DangerousGetHandle(), EglBackBuffer) == 0)
                        throw new InvalidOperationException($"eglBindTexImage failed (0x{egl.EglInterface.GetError():X})");
                }
                slot.Backend = new GRBackendTexture(slot.Width, slot.Height, false,
                    new GRGlTextureInfo(GlTexture2D, (uint)slot.TextureId, GlRgba8));
                slot.Image = SKImage.FromTexture(gr, slot.Backend, GRSurfaceOrigin.TopLeft, SKColorType.Rgba8888)
                    ?? throw new InvalidOperationException("Skia cannot draw the opened texture");
                return true;
            }
            catch (Exception exception)
            {
                slot.ImportFailed = true;
                if (!_reported)
                    log($"texture import failed: {exception.Message}");
                _reported = true;
                return false;
            }
        }

        private static ID3D11Device1 OpenAngleDevice(EglContext egl)
        {
            var eglApi = egl.EglInterface;
            if (!eglApi.QueryDisplayAttribExt(egl.Display.Handle, EglDeviceExt, out var device) ||
                !eglApi.QueryDeviceAttribExt(device, EglD3D11DeviceAngle, out var d3d) || d3d == 0)
                throw new NotSupportedException("ANGLE does not expose its D3D11 device");
            // ANGLE owns that reference; the query adds one of ours.
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, typeof(ID3D11Device1).GUID, out var device1));
            return new ID3D11Device1(device1);
        }

        private void ReleaseRetired(RingTexture? shown)
        {
            using var current = _egl?.EnsureCurrent();
            for (var i = _retired.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_retired[i], shown))
                    continue;
                _retired[i].Release(_egl);
                _retired.RemoveAt(i);
            }
        }
    }

    // A ring texture opened on another device, with that device's view of its keyed mutex.
    private sealed class SharedTexture(ID3D11Texture2D texture) : IDisposable
    {
        public ID3D11Texture2D Texture { get; } = texture;
        public IDXGIKeyedMutex Mutex { get; } = texture.QueryInterface<IDXGIKeyedMutex>();

        public static SharedTexture Open(ID3D11Device1 device, nint handle) =>
            new(device.OpenSharedResource1<ID3D11Texture2D>(handle));

        public bool Acquire(ulong key, uint milliseconds) => AcquireSync(Mutex, key, milliseconds);

        public void ReleaseTo(ulong key) => Mutex.ReleaseSync(key);

        public void Dispose()
        {
            Mutex.Dispose();
            Texture.Dispose();
        }
    }

    // Vortice's AcquireSync hides the HRESULT, and WAIT_TIMEOUT (0x102) is a success code, so a
    // timeout would pass for an acquired mutex. Called through the vtable to see it: IUnknown (3),
    // IDXGIObject (4) and IDXGIDeviceSubObject (1) come first, so AcquireSync is slot 8.
    private static unsafe bool AcquireSync(IDXGIKeyedMutex mutex, ulong key, uint milliseconds)
    {
        var self = mutex.NativePointer;
        var vtable = *(void***)self;
        var hr = ((delegate* unmanaged[Stdcall]<nint, ulong, uint, int>)vtable[8])(self, key, milliseconds);
        return hr == 0;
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

        // Set by the render thread before the slot is first handed over, else by the compositor.
        public SharedTexture? Compositor { get; set; }

        // Compositor thread only.
        public EglSurface? Surface { get; set; }
        public int TextureId { get; set; }
        public GRBackendTexture? Backend { get; set; }
        public SKImage? Image { get; set; }
        public bool ImportFailed { get; set; }

        private bool _released;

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

        public bool Acquire(ulong key, uint milliseconds) => AcquireSync(Mutex, key, milliseconds);

        public void ReleaseTo(ulong key) => Mutex.ReleaseSync(key);

        public void OpenOn(ID3D11Device1 device) =>
            Shared.TryImport(handle => Compositor = SharedTexture.Open(device, handle));

        // On the compositor thread with its context current, once the slot is off screen.
        public void Release(EglContext? egl)
        {
            if (_released)
                return;
            _released = true;
            Image?.Dispose();
            Backend?.Dispose();
            if (TextureId != 0 && egl is not null)
                egl.GlInterface.DeleteTexture(TextureId);
            Surface?.Dispose();
            // A texture mpv drew last is not freed unless ANGLE's side takes the mutex once after it
            // (a slot can be retired before it was ever shown). mpv is done with a retired ring.
            if (Compositor is { } compositor && compositor.Acquire(0, 0))
                compositor.ReleaseTo(0);
            Compositor?.Dispose();
            Mutex.Dispose();
            Texture.Dispose();
            Shared.Release();
        }

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(nint handle);
    }
}

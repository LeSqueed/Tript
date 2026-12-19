// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using Tript.Desktop.Player.Mpv;

namespace Tript.Desktop.Player;

// The OpenGL video path (Linux, and any platform without D3D11). Draws an MpvPlayer's video with
// libmpv's OpenGL render API straight into the control's
// framebuffer: no frame is copied through managed memory, and nothing is drawn unless mpv says a
// new frame is due (its update callback), so a paused or idle player costs no GPU time.
internal sealed unsafe class MpvVideoView : OpenGlControlBase, IVideoOutput
{
    private GlInterface? _gl;
    private GCHandle _self;
    private nint _render;

    public MpvPlayer? Player { get; init; }

    public event Action? Ready;
    public event Action<string>? Log;

    protected override void OnOpenGlInit(GlInterface gl)
    {
        if (Player is null)
            return;

        _gl = gl;
        _self = GCHandle.Alloc(this);
        var context = GCHandle.ToIntPtr(_self);

        var init = new MpvOpenGlInitParams
        {
            GetProcAddress = &GetProcAddress,
            GetProcAddressContext = context,
        };
        var apiType = Marshal.StringToCoTaskMemUTF8("opengl");
        try
        {
            var parameters = stackalloc MpvRenderParam[]
            {
                new() { Type = MpvRenderParamType.ApiType, Data = apiType },
                new() { Type = MpvRenderParamType.OpenGlInitParams, Data = (nint)(&init) },
                new() { Type = MpvRenderParamType.Invalid },
            };
            nint render;
            var result = LibMpv.mpv_render_context_create(&render, Player.Handle, parameters);
            if (result < 0)
            {
                Log?.Invoke($"mpv_render_context_create failed: {LibMpv.ErrorString(result)} ({GlVersion})");
                _self.Free();
                return;
            }
            _render = render;
        }
        finally
        {
            Marshal.FreeCoTaskMem(apiType);
        }

        LibMpv.mpv_render_context_set_update_callback(_render, &OnMpvUpdate, context);
        Log?.Invoke($"render context on {GlVersion.Type} {GlVersion.Major}.{GlVersion.Minor}");
        Ready?.Invoke();
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_render == nint.Zero)
            return;

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var fbo = new MpvOpenGlFbo
        {
            Fbo = fb,
            Width = Math.Max(1, (int)(Bounds.Width * scaling)),
            Height = Math.Max(1, (int)(Bounds.Height * scaling)),
        };
        var flipY = 1;
        var parameters = stackalloc MpvRenderParam[]
        {
            new() { Type = MpvRenderParamType.OpenGlFbo, Data = (nint)(&fbo) },
            new() { Type = MpvRenderParamType.FlipY, Data = (nint)(&flipY) },
            new() { Type = MpvRenderParamType.Invalid },
        };
        LibMpv.mpv_render_context_render(_render, parameters);
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        if (_render != nint.Zero)
        {
            // Frees with the context current, and guarantees no update callback runs afterwards.
            LibMpv.mpv_render_context_free(_render);
            _render = nint.Zero;
        }
        if (_self.IsAllocated)
            _self.Free();
        _gl = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint GetProcAddress(nint context, byte* name)
    {
        var view = (MpvVideoView)GCHandle.FromIntPtr(context).Target!;
        return view._gl?.GetProcAddress(Marshal.PtrToStringUTF8((nint)name)!) ?? nint.Zero;
    }

    // Called by mpv on its own thread whenever a new frame (or a redraw) is due.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMpvUpdate(nint context)
    {
        var view = (MpvVideoView)GCHandle.FromIntPtr(context).Target!;
        Dispatcher.UIThread.Post(view.RequestNextFrameRendering, DispatcherPriority.Render);
    }
}

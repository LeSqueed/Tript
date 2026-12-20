// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Reflection;
using System.Runtime.InteropServices;

namespace Tript.Desktop.Player.Mpv;

// The subset of libmpv's client and render API the player uses. Layouts and ids follow client.h,
// render.h and render_gl.h of the pinned build (third_party/libmpv-*/include/mpv).
internal static unsafe partial class LibMpv
{
    private const string Library = "mpv";

    // Windows ships libmpv-2.dll beside the binary; Linux takes the distribution's libmpv.so.2.
    private static readonly string[] Candidates = OperatingSystem.IsWindows()
        ? ["libmpv-2.dll", "mpv-2.dll"]
        : ["libmpv.so.2", "libmpv.so"];

    static LibMpv() => NativeLibrary.SetDllImportResolver(typeof(LibMpv).Assembly, Resolve);

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library)
            return nint.Zero;

        foreach (var candidate in Candidates)
        {
            if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
                return handle;
        }

        throw new DllNotFoundException(OperatingSystem.IsWindows()
            ? "libmpv-2.dll was not found beside Tript."
            : "libmpv.so.2 was not found; install libmpv (libmpv2 on Debian/Ubuntu, mpv-libs on Fedora).");
    }

    internal static string? ErrorString(int error) => Marshal.PtrToStringUTF8(mpv_error_string(error));

    [LibraryImport(Library)]
    internal static partial nint mpv_create();

    [LibraryImport(Library)]
    internal static partial int mpv_initialize(nint ctx);

    [LibraryImport(Library)]
    internal static partial void mpv_terminate_destroy(nint ctx);

    [LibraryImport(Library)]
    internal static partial nint mpv_error_string(int error);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int mpv_set_option_string(nint ctx, string name, string data);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int mpv_set_property_string(nint ctx, string name, string data);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int mpv_get_property(nint ctx, string name, MpvFormat format, void* data);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint mpv_get_property_string(nint ctx, string name);

    [LibraryImport(Library)]
    internal static partial void mpv_free(nint data);

    [LibraryImport(Library)]
    internal static partial int mpv_command(nint ctx, nint* args);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int mpv_observe_property(nint ctx, ulong replyUserdata, string name, MpvFormat format);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int mpv_request_log_messages(nint ctx, string minLevel);

    [LibraryImport(Library)]
    internal static partial MpvEvent* mpv_wait_event(nint ctx, double timeout);

    [LibraryImport(Library)]
    internal static partial void mpv_wakeup(nint ctx);

    [LibraryImport(Library)]
    internal static partial int mpv_render_context_create(nint* result, nint mpv, MpvRenderParam* parameters);

    [LibraryImport(Library)]
    internal static partial void mpv_render_context_set_update_callback(nint ctx,
        delegate* unmanaged[Cdecl]<nint, void> callback, nint callbackContext);

    [LibraryImport(Library)]
    internal static partial ulong mpv_render_context_update(nint ctx);

    [LibraryImport(Library)]
    internal static partial int mpv_render_context_render(nint ctx, MpvRenderParam* parameters);

    [LibraryImport(Library)]
    internal static partial void mpv_render_context_free(nint ctx);
}

internal enum MpvFormat
{
    None = 0,
    String = 1,
    OsdString = 2,
    Flag = 3,
    Int64 = 4,
    Double = 5,
    Node = 6,
    NodeArray = 7,
    NodeMap = 8,
    ByteArray = 9,
}

internal enum MpvEventId
{
    None = 0,
    Shutdown = 1,
    LogMessage = 2,
    CommandReply = 5,
    StartFile = 6,
    EndFile = 7,
    FileLoaded = 8,
    VideoReconfig = 17,
    AudioReconfig = 18,
    Seek = 20,
    PlaybackRestart = 21,
    PropertyChange = 22,
    QueueOverflow = 24,
}

internal enum MpvRenderParamType
{
    Invalid = 0,
    ApiType = 1,
    OpenGlInitParams = 2,
    OpenGlFbo = 3,
    FlipY = 4,
    AdvancedControl = 10,
    D3D11InitParams = 21,
    D3D11Fbo = 22,
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvEvent
{
    public MpvEventId EventId;
    public int Error;
    public ulong ReplyUserdata;
    public nint Data;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventProperty
{
    public nint Name;
    public MpvFormat Format;
    public nint Data;
}

// mpv_node: an 8-byte union followed by its format.
[StructLayout(LayoutKind.Sequential)]
internal struct MpvNode
{
    public nint Value;
    public MpvFormat Format;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvNodeList
{
    public int Count;
    public MpvNode* Values;
    public nint* Keys;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvEventLogMessage
{
    public nint Prefix;
    public nint Level;
    public nint Text;
    public int LogLevel;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvRenderParam
{
    public MpvRenderParamType Type;
    public nint Data;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MpvOpenGlInitParams
{
    public delegate* unmanaged[Cdecl]<nint, byte*, nint> GetProcAddress;
    public nint GetProcAddressContext;
}

// render_d3d11.h (not shipped in the dev package; taken from mpv at the build's commit).
[StructLayout(LayoutKind.Sequential)]
internal struct MpvD3D11InitParams
{
    public nint Device;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvD3D11Fbo
{
    public nint Texture;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MpvOpenGlFbo
{
    public int Fbo;
    public int Width;
    public int Height;
    public int InternalFormat;
}

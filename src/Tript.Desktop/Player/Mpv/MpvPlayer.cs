// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Tript.Desktop.Player.Mpv;

// One libmpv instance: owns the client handle and the thread that drains its event queue. Video is
// not drawn here; MpvVideoView attaches a render context to Handle. Events are raised on the event
// thread, so subscribers marshal to the UI thread themselves.
internal sealed unsafe class MpvPlayer : IDisposable
{
    private const ulong TimePosId = 1;
    private const ulong DurationId = 2;
    private const ulong PauseId = 3;
    private const ulong EofId = 4;
    private const ulong HwdecId = 5;
    private const ulong TrackListId = 8;
    private const ulong AidId = 9;
    private const ulong CurrentAudioId = 10;
#if TRIPT_TRAINING
    private const ulong WidthId = 6;
    private const ulong HeightId = 7;
    private int _videoWidth;
    private int _videoHeight;
#endif

    private readonly Thread _events;
    private volatile bool _disposing;
    private bool _disposed;

    public MpvPlayer()
    {
        Handle = LibMpv.mpv_create();
        if (Handle == nint.Zero)
            throw new InvalidOperationException("mpv_create failed.");

        // vo=libmpv: frames go only to the render API. Nothing user-level (config files, scripts,
        // key bindings, OSC, ytdl) is loaded, so behaviour does not depend on a local mpv install.
        SetOption("vo", "libmpv");
        // Spike knobs: TRIPT_DESKTOP_HWDEC overrides the decoder choice, TRIPT_DESKTOP_MPV_LOG the
        // log level, so decoder paths can be compared without a rebuild.
        SetOption("hwdec", Environment.GetEnvironmentVariable("TRIPT_DESKTOP_HWDEC") is { Length: > 0 } hwdec ? hwdec : "auto-safe");
        SetOption("keep-open", "yes");
        SetOption("idle", "yes");
        SetOption("config", "no");
        SetOption("load-scripts", "no");
        SetOption("input-default-bindings", "no");
        SetOption("osc", "no");
        SetOption("ytdl", "no");
        SetOption("terminal", "no");
        Check(LibMpv.mpv_initialize(Handle), "mpv_initialize");

        Observe(TimePosId, "time-pos", MpvFormat.Double);
        Observe(DurationId, "duration", MpvFormat.Double);
        Observe(PauseId, "pause", MpvFormat.Flag);
        Observe(EofId, "eof-reached", MpvFormat.Flag);
        Observe(HwdecId, "hwdec-current", MpvFormat.String);
        Observe(TrackListId, "track-list", MpvFormat.Node);
        Observe(AidId, "aid", MpvFormat.String);
        Observe(CurrentAudioId, "current-tracks/audio", MpvFormat.Node);
#if TRIPT_TRAINING
        // The source frame size, for the player's "Label frame" capture (video.videoWidth/Height).
        Observe(WidthId, "width", MpvFormat.Int64);
        Observe(HeightId, "height", MpvFormat.Int64);
#endif
        LibMpv.mpv_request_log_messages(Handle,
            Environment.GetEnvironmentVariable("TRIPT_DESKTOP_MPV_LOG") is { Length: > 0 } level ? level : "warn");

        _events = new Thread(EventLoop) { IsBackground = true, Name = "mpv events" };
        _events.Start();
    }

    internal nint Handle { get; }

    public event Action<double>? PositionChanged;
    public event Action<double>? DurationChanged;
    public event Action<bool>? PausedChanged;
    public event Action<bool>? EndReachedChanged;
    public event Action<string>? HardwareDecoderChanged;

    // The track list and the path it belongs to (read when the change arrives, so a list that
    // outlived its file can be told apart from the next file's).
    public event Action<string?, JsonNode?>? TracksChanged;

    public event Action<string>? AudioIdChanged;

    public event Action<string>? CurrentAudioChanged;
#if TRIPT_TRAINING

    public event Action<int, int>? VideoSizeChanged;
#endif
    public event Action<string>? Log;

    public void Load(string path) => Command("loadfile", path);

    public void TogglePause() => Command("cycle", "pause");

    // Keyframe seeks while scrubbing keep up with the pointer; an exact seek lands where it was asked.
    public void Seek(double seconds, bool exact) =>
        Command("seek", seconds.ToString(CultureInfo.InvariantCulture), exact ? "absolute+exact" : "absolute+keyframes");

    public void SetProperty(string name, string value)
    {
        var result = LibMpv.mpv_set_property_string(Handle, name, value);
        if (result < 0)
            Log?.Invoke($"property {name} failed: {LibMpv.ErrorString(result)}");
    }

    public string? GetString(string name)
    {
        var value = LibMpv.mpv_get_property_string(Handle, name);
        if (value == nint.Zero)
            return null;
        try
        {
            return Marshal.PtrToStringUTF8(value);
        }
        finally
        {
            LibMpv.mpv_free(value);
        }
    }

    public void SeekRelative(double seconds) =>
        Command("seek", seconds.ToString(CultureInfo.InvariantCulture), "relative+exact");

    public void Command(params string[] args)
    {
        var native = stackalloc nint[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++)
                native[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            native[args.Length] = nint.Zero;
            var result = LibMpv.mpv_command(Handle, native);
            if (result < 0)
                Log?.Invoke($"command {args[0]} failed: {LibMpv.ErrorString(result)}");
        }
        finally
        {
            for (var i = 0; i < args.Length; i++)
                Marshal.FreeCoTaskMem(native[i]);
        }
    }

    private void SetOption(string name, string value) =>
        Check(LibMpv.mpv_set_option_string(Handle, name, value), $"option {name}");

    private void Observe(ulong id, string name, MpvFormat format) =>
        Check(LibMpv.mpv_observe_property(Handle, id, name, format), $"observe {name}");

    private static void Check(int result, string what)
    {
        if (result < 0)
            throw new InvalidOperationException($"mpv {what} failed: {LibMpv.ErrorString(result)}");
    }

    private void EventLoop()
    {
        while (!_disposing)
        {
            var ev = LibMpv.mpv_wait_event(Handle, -1);
            switch (ev->EventId)
            {
                case MpvEventId.Shutdown:
                    return;
                case MpvEventId.PropertyChange:
                    OnPropertyChange(ev->ReplyUserdata, (MpvEventProperty*)ev->Data);
                    break;
                case MpvEventId.LogMessage:
                    var log = (MpvEventLogMessage*)ev->Data;
                    Log?.Invoke($"[{Marshal.PtrToStringUTF8(log->Prefix)}] {Marshal.PtrToStringUTF8(log->Text)?.TrimEnd()}");
                    break;
            }
        }
    }

    private void OnPropertyChange(ulong id, MpvEventProperty* property)
    {
#if TRIPT_TRAINING
        if (id is WidthId or HeightId)
        {
            var value = property->Format == MpvFormat.Int64 ? (int)*(long*)property->Data : 0;
            if (id == WidthId)
                _videoWidth = value;
            else
                _videoHeight = value;
            VideoSizeChanged?.Invoke(_videoWidth, _videoHeight);
            return;
        }
#endif
        if (property->Format == MpvFormat.None)
            return;

        switch (id)
        {
            case TimePosId:
                PositionChanged?.Invoke(*(double*)property->Data);
                break;
            case DurationId:
                DurationChanged?.Invoke(*(double*)property->Data);
                break;
            case PauseId:
                PausedChanged?.Invoke(*(int*)property->Data != 0);
                break;
            case EofId:
                EndReachedChanged?.Invoke(*(int*)property->Data != 0);
                break;
            case HwdecId:
                HardwareDecoderChanged?.Invoke(Marshal.PtrToStringUTF8(*(nint*)property->Data) ?? "");
                break;
            case TrackListId when property->Format == MpvFormat.Node:
                TracksChanged?.Invoke(GetString("path"), ToJson((MpvNode*)property->Data));
                break;
            case AidId when property->Format == MpvFormat.String:
                AudioIdChanged?.Invoke(Marshal.PtrToStringUTF8(*(nint*)property->Data) ?? "");
                break;
            case CurrentAudioId when property->Format == MpvFormat.Node:
                CurrentAudioChanged?.Invoke(ToJson((MpvNode*)property->Data)?.ToJsonString() ?? "none");
                break;
        }
    }

    // mpv owns the node and frees it after the event, so it is copied out here.
    internal static JsonNode? ToJson(MpvNode* node)
    {
        switch (node->Format)
        {
            case MpvFormat.String:
            case MpvFormat.OsdString:
                return JsonValue.Create(Marshal.PtrToStringUTF8(node->Value));
            case MpvFormat.Flag:
                return JsonValue.Create((int)node->Value != 0);
            case MpvFormat.Int64:
                return JsonValue.Create((long)node->Value);
            case MpvFormat.Double:
                return JsonValue.Create(BitConverter.Int64BitsToDouble(node->Value));
            case MpvFormat.NodeArray:
            {
                var list = (MpvNodeList*)node->Value;
                var array = new JsonArray();
                for (var i = 0; i < list->Count; i++)
                    array.Add(ToJson(&list->Values[i]));
                return array;
            }
            case MpvFormat.NodeMap:
            {
                var list = (MpvNodeList*)node->Value;
                var map = new JsonObject();
                for (var i = 0; i < list->Count; i++)
                {
                    if (Marshal.PtrToStringUTF8(list->Keys[i]) is { } key)
                        map[key] = ToJson(&list->Values[i]);
                }
                return map;
            }
            default:
                return null;
        }
    }

    // The render context (MpvVideoView) must be freed before this runs.
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _disposing = true;
        LibMpv.mpv_wakeup(Handle);
        _events.Join();
        LibMpv.mpv_terminate_destroy(Handle);
    }
}

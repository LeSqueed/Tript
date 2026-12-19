// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Serilog;
using Tript.App;
using Tript.App.Content;

namespace Tript.Desktop.Backend;

// Runs the app host in-process on its own thread, as Tript.Shell does.
internal sealed class BackendHost : IDisposable
{
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(5);

    private readonly AppHost _host;
    private readonly Thread _thread;
    private int _stopped;

    private BackendHost(AppHost host)
    {
        _host = host;
        Bridge = new BackendBridge(host.Ipc);
        _thread = new Thread(Run) { IsBackground = true, Name = "Tript.Desktop.Host" };
    }

    public BackendBridge Bridge { get; }

    // The shell duties (tray, hotkeys, notifications, pickers) talk to the host directly, as Tript.Shell does.
    internal AppHost Host => _host;

    public ThumbnailStore Thumbnails => _host.Thumbnails;

    public string RecordingRoot => _host.EffectiveRoot;

    public static BackendHost Start(AppOptions options)
    {
        var backend = new BackendHost(Tript.App.Program.BuildApp(options));
        backend._thread.Start();
        return backend;
    }

    // The same rule the content server applies to a request path, so the player opens nothing
    // outside the recording folder.
    public string? ResolveRecording(string wirePath) => ContentServer.ResolveWithinRoot(RecordingRoot, wirePath);

    // Returns false when the host had to be abandoned; the caller then ends the process.
    public bool Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
            return true;

        _host.Ipc.RequestShutdown();
        var joined = _thread.Join(StopWait);
        Bridge.Dispose();
        if (!joined)
        {
            Log.Fatal("Tript.Desktop: the app host did not stop within {Seconds}s", StopWait.TotalSeconds);
            return false;
        }
        _host.Dispose();
        return true;
    }

    public void Dispose() => Stop();

    private void Run()
    {
        try
        {
            _host.Run();
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Tript.Desktop: the app host failed");
        }
    }
}

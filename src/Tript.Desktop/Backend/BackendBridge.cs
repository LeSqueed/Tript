// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Threading.Channels;
using Avalonia.Threading;
using Serilog;
using Tript.App;
using Tript.App.Ipc;

namespace Tript.Desktop.Backend;

// Carries the host's JSON envelopes to the UI thread and the UI's commands to the host.
internal sealed class BackendBridge : IDisposable
{
    private const string AudioLevels = "audioLevels";

    private readonly IpcServer _ipc;
    private readonly Channel<Frame> _frames = Channel.CreateUnbounded<Frame>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly IDisposable _subscription;
    private readonly Thread _reader;
    private readonly Action<Action> _post;

    public BackendBridge(IpcServer ipc, Action<Action>? post = null)
    {
        _ipc = ipc;
        _post = post ?? (action => Dispatcher.UIThread.Post(action));
        // Broadcast runs under the server lock and often under AppHost locks too: queue and return.
        _subscription = ipc.AttachLocalClient(Enqueue);
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "Tript.Desktop.Bridge" };
        _reader.Start();
    }

    // Raised on the UI thread, in arrival order.
    public event Action<string, JsonElement>? Received;

    public void Send(string method, object? parameters = null)
    {
        JsonElement? element = parameters is null ? null : JsonSerializer.SerializeToElement(parameters, Wire.Options);
        _ = Task.Run(() => _ipc.DispatchLocalAsync(method, element, Enqueue));
    }

    private void Enqueue(string method, JsonElement content) => _frames.Writer.TryWrite(new Frame(method, content));

    private void ReadLoop()
    {
        var reader = _frames.Reader;
        var batch = new List<Frame>();
        try
        {
            while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            {
                batch.Clear();
                Frame? latestLevels = null;
                while (reader.TryRead(out var frame))
                {
                    if (frame.Method == AudioLevels)
                        latestLevels = frame;
                    else
                        batch.Add(frame);
                }
                if (latestLevels is not null)
                    batch.Add(latestLevels);

                var delivery = batch.ToArray();
                _post(() => Deliver(delivery));
            }
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Tript.Desktop: the backend bridge stopped");
        }
    }

    private void Deliver(Frame[] frames)
    {
        foreach (var frame in frames)
        {
            try
            {
                Received?.Invoke(frame.Method, frame.Content);
            }
            catch (Exception exception)
            {
                Log.Warning(exception, "Tript.Desktop: handling a {Method} message failed", frame.Method);
            }
        }
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _frames.Writer.TryComplete();
        _reader.Join(TimeSpan.FromSeconds(2));
    }

    private sealed record Frame(string Method, JsonElement Content);
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.Concurrent;
using System.Text.Json;
using Tript.Settings;
using Xunit;

namespace Tript.App.Tests;

public sealed class IpcLocalClientTests : IDisposable
{
    private readonly string _root;
    private readonly AppHost _host;

    public IpcLocalClientTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "tript-ipc-local", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        var settingsPath = Path.Combine(_root, "settings.json");
        var settings = new SettingsStore(new SettingsFileProvider(settingsPath));
        settings.Load();
        settings.Save();
        _host = new AppHost(new AppOptions
        {
            ContentRoot = _root,
            SettingsPath = settingsPath,
            WebRoot = _root,
            FakeRecorder = true,
            WebUi = false,
        }, settings, runtime: null, new RecordingSessionTracker(),
            storageProbe: AmpleStorage.Probe);
    }

    [Fact]
    public void AnAttachedLocalClient_ReceivesEveryBroadcast()
    {
        var received = new ConcurrentQueue<(string Method, JsonElement Content)>();
        using var client = _host.Ipc.AttachLocalClient((method, content) => received.Enqueue((method, content)));

        _host.Ipc.Broadcast("warning", new { message = "hello" });

        var frame = Assert.Single(received);
        Assert.Equal("warning", frame.Method);
        Assert.Equal("hello", frame.Content.GetProperty("message").GetString());
    }

    [Fact]
    public void ADisposedLocalClient_ReceivesNothingMore()
    {
        var count = 0;
        var client = _host.Ipc.AttachLocalClient((_, _) => Interlocked.Increment(ref count));
        _host.Ipc.Broadcast("warning", new { message = "one" });

        client.Dispose();
        _host.Ipc.Broadcast("warning", new { message = "two" });

        Assert.Equal(1, Volatile.Read(ref count));
    }

    [Fact]
    public void AThrowingLocalClient_DoesNotStopTheBroadcastReachingOthers()
    {
        var count = 0;
        using var failing = _host.Ipc.AttachLocalClient((_, _) => throw new InvalidOperationException("boom"));
        using var healthy = _host.Ipc.AttachLocalClient((_, _) => Interlocked.Increment(ref count));

        _host.Ipc.Broadcast("warning", new { message = "hello" });

        Assert.Equal(1, Volatile.Read(ref count));
    }

    [Fact]
    public async Task DispatchingNewConnection_BroadcastsTheInitialSnapshotToTheLocalClient()
    {
        var methods = new ConcurrentQueue<string>();
        using var client = _host.Ipc.AttachLocalClient((method, _) => methods.Enqueue(method));

        await _host.Ipc.DispatchLocalAsync("NewConnection", null, (_, _) => { });

        Assert.Contains("state", methods);
        Assert.Contains("settings", methods);
        Assert.Contains("gameList", methods);
    }

    [Fact]
    public async Task ADirectReply_GoesOnlyToTheCaller()
    {
        var replies = new List<(string Method, JsonElement Content)>();
        var broadcasts = new ConcurrentQueue<string>();
        using var client = _host.Ipc.AttachLocalClient((method, _) => broadcasts.Enqueue(method));
        var parameters = JsonSerializer.SerializeToElement(new { requestId = "r1", query = "" });

        await _host.Ipc.DispatchLocalAsync("SearchGames", parameters, (method, content) => replies.Add((method, content)));

        var reply = Assert.Single(replies);
        Assert.Equal("gameSearchResults", reply.Method);
        Assert.Equal("r1", reply.Content.GetProperty("requestId").GetString());
        Assert.DoesNotContain("gameSearchResults", broadcasts);
    }

    [Fact]
    public async Task AFailingCommand_RepliesWithAnErrorInsteadOfThrowing()
    {
        var replies = new List<(string Method, JsonElement Content)>();
        var parameters = JsonSerializer.SerializeToElement(new { requestId = "r1", query = "" });

        await _host.Ipc.DispatchLocalAsync("SearchGames", parameters, (method, content) =>
        {
            if (method != "error")
                throw new InvalidOperationException("the reply failed");
            replies.Add((method, content));
        });

        var reply = Assert.Single(replies);
        Assert.Equal("error", reply.Method);
        Assert.Contains("the reply failed", reply.Content.GetProperty("message").GetString());
    }

    [Fact]
    public async Task AnUnknownMethod_IsIgnored()
    {
        var replies = 0;

        await _host.Ipc.DispatchLocalAsync("NoSuchCommand", null, (_, _) => replies++);

        Assert.Equal(0, replies);
    }

    public void Dispose()
    {
        _host.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

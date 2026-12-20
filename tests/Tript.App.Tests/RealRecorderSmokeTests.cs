// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Tript.Obs;
using Xunit;
using Xunit.Sdk;

namespace Tript.App.Tests;

[Collection(AppHostCollection.Name)]
public sealed class RealRecorderSmokeTests : IDisposable
{
    private readonly AppHostCollectionFixture _fixture;
    private readonly string _contentRoot;
    private readonly string _settingsPath;

    public RealRecorderSmokeTests(AppHostCollectionFixture fixture)
    {
        _fixture = fixture;
        _contentRoot = fixture.NewContentRoot(nameof(RealRecorderSmokeTests));
        _settingsPath = fixture.NewSettingsPath(nameof(RealRecorderSmokeTests));
    }

    public void Dispose()
    {
    }

    [SkippableFact]
    public async Task Real_recording_writes_an_mp4()
    {
        if (!CanRunRealRecording(out var reason))
            throw new Xunit.SkipException(reason);

        var host = AppHostDriver.StartReal(_contentRoot, _settingsPath);
        await using var _ = host;

        await host.ConnectWebSocketAsync();
        await DrainUntil(host, "gameList");

        await host.SendAsync("""{"method":"StartRecording"}""");
        var (startMethod, startContent) = await DrainUntilState(host);
        Assert.True(startContent.GetProperty("state").GetProperty("recording").GetBoolean());

        await Task.Delay(TimeSpan.FromSeconds(4));

        await host.SendAsync("""{"method":"StopRecording"}""");
        var (stopMethod, stopContent) = await DrainUntilState(host);
        Assert.False(stopContent.GetProperty("state").GetProperty("recording").GetBoolean());

        var files = Directory.GetFiles(_contentRoot, "*.mp4", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        var recorded = files.Single();
        Assert.True(new FileInfo(recorded).Length > 0, "The recorded file is empty.");

        await host.ShutdownAsync();
    }

    private static bool CanRunRealRecording(out string reason)
    {
        reason = string.Empty;

        var display = Environment.GetEnvironmentVariable("DISPLAY");
        if (string.IsNullOrWhiteSpace(display))
        {
            reason = "No DISPLAY set; the real recorder needs an X server.";
            return false;
        }

        if (MuxerHelper.ResolveSystemHelper(ObsRuntimeLocator.Discover().ModuleBinaryDir) is null)
        {
            reason = "No obs-ffmpeg-mux helper on this machine; the ffmpeg_muxer plugin cannot record.";
            return false;
        }

        return true;
    }

    private static async Task DrainPushes(AppHostDriver host, int count)
    {
        for (var i = 0; i < count; i++)
            await host.ReceiveAsyncParsed();
    }

    private static async Task DrainUntil(AppHostDriver host, string method)
    {
        for (var i = 0; i < 10; i++)
        {
            var (m, _) = await host.ReceiveAsyncParsed();
            if (m == method)
                return;
        }

        throw new InvalidOperationException($"The host never pushed '{method}'.");
    }

    private static async Task<(string Method, JsonElement Content)> DrainUntilState(AppHostDriver host)
    {
        for (var i = 0; i < 10; i++)
        {
            var (m, content) = await host.ReceiveAsyncParsed();
            if (m == "state")
                return (m, content);
        }

        throw new InvalidOperationException("The host never pushed 'state'.");
    }
}

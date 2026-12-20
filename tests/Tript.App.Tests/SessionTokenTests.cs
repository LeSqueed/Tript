// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Net;
using System.Net.WebSockets;
using Xunit;

namespace Tript.App.Tests;

[Collection(AppHostCollection.Name)]
public sealed class SessionTokenTests : IDisposable
{
    private readonly AppHostCollectionFixture _fixture;
    private readonly string _contentRoot;
    private readonly string _settingsPath;

    private const string WrongToken = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string ShortToken = "0123";

    public SessionTokenTests(AppHostCollectionFixture fixture)
    {
        _fixture = fixture;
        _contentRoot = fixture.NewContentRoot(nameof(SessionTokenTests));
        _settingsPath = fixture.NewSettingsPath(nameof(SessionTokenTests));
    }

    public void Dispose()
    {
    }

    [Fact]
    public async Task The_control_socket_refuses_a_handshake_without_the_token()
    {
        var host = Start();
        await using var _ = host;

        foreach (var query in new[] { "", $"?k={WrongToken}", $"?k={ShortToken}" })
        {
            var refused = await ConnectAsync($"ws://localhost:{host.ControlPort}/{query}", origin: null);
            Assert.Equal(HttpStatusCode.Forbidden, refused);
        }

        var accepted = await ConnectAsync(
            host.WithToken($"ws://localhost:{host.ControlPort}/"), origin: null);
        Assert.Null(accepted);

        await host.ShutdownAsync();
    }

    [Fact]
    public async Task A_correct_token_with_any_origin_is_still_refused()
    {
        var host = Start();
        await using var _ = host;

        foreach (var origin in new[] { "https://evil.example", "http://localhost:8892", "null" })
        {
            var refused = await ConnectAsync(host.WithToken($"ws://localhost:{host.ControlPort}/"), origin);
            Assert.Equal(HttpStatusCode.Forbidden, refused);
        }

        await host.ShutdownAsync();
    }

    [Fact]
    public void The_printed_url_carries_a_token_of_full_length()
    {
        var host = Start();
        using var _ = host;

        Assert.Equal($"ws://localhost:{host.ControlPort}/?k={host.Token}", host.ControlUrl);

        Assert.Equal(64, host.Token.Length);
        Assert.All(host.Token, c => Assert.True(Uri.IsHexDigit(c), "the token must be URL-safe"));
    }

    [Fact]
    public async Task Every_launch_gets_its_own_token()
    {
        string first;
        var host = Start();
        await using (host)
        {
            first = host.Token;
            await host.ShutdownAsync();
        }

        var second = Start();
        await using (second)
        {
            Assert.NotEqual(first, second.Token);
            await second.ShutdownAsync();
        }
    }

    [SkippableFact]
    public void The_token_comparison_uses_a_fixed_time_api()
    {
        var source = RepoFile("src/Tript.App/SessionToken.cs");
        Skip.If(source is null, "the app sources are not next to this test run");

        var text = File.ReadAllText(source!);
        Assert.Contains("CryptographicOperations.FixedTimeEquals", text, StringComparison.Ordinal);
        Assert.DoesNotContain("string.Equals", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SequenceEqual", text, StringComparison.Ordinal);
    }

    private AppHostDriver Start() => AppHostDriver.StartFake(_contentRoot, _settingsPath);

    private static async Task<HttpStatusCode?> ConnectAsync(string url, string? origin)
    {
        using var socket = new ClientWebSocket();
        if (origin is not null)
            socket.Options.SetRequestHeader("Origin", origin);

        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await socket.ConnectAsync(new Uri(url), deadline.Token);
            return null;
        }
        catch (WebSocketException exception)
        {
            return exception.Message.Contains("403", StringComparison.Ordinal)
                ? HttpStatusCode.Forbidden
                : throw new Xunit.Sdk.XunitException($"the handshake failed for another reason: {exception.Message}");
        }
    }

    private static string? RepoFile(string relativePath)
    {
        var directory = new DirectoryInfo(Path.GetDirectoryName(typeof(SessionTokenTests).Assembly.Location)!);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }

        return null;
    }
}

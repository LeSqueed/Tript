// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Diagnostics;
using Tript.App.Content;
using Tript.Media;
using Xunit;
using Xunit.Sdk;

namespace Tript.App.Tests;

public sealed class ThumbnailCacheTests : IDisposable
{
    private readonly string _root;

    public ThumbnailCacheTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "tript-app-tests", nameof(ThumbnailCacheTests),
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(2, 10)]
    [InlineData(3, 20)]
    [InlineData(9, 1280)]
    [InlineData(10, 1440)]
    [InlineData(100, 1440)]
    public void CooldownAfter_DoublesPerRepeatedFailure_UpToADay(int failures, int expectedMinutes)
    {
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), ThumbnailStore.CooldownAfter(failures));
    }

    [SkippableFact]
    public async Task Ensure_RunsTheExtractorOnce_AndServesTheCachedFileAfterwards()
    {
        var video = WriteVideo("session-1.mp4");
        var extractor = new CountingExtractor();
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);

        var first = await store.EnsureAsync(video);
        var second = await store.EnsureAsync(video);
        var third = await store.EnsureAsync(video);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(first, third);
        Assert.Equal(1, extractor.Calls);

        Assert.Equal(Path.Combine(_root, "metadata", "thumbnails", "session-1.mp4.jpg"), first);
        Assert.True(File.Exists(first));
        Assert.False(File.Exists(Path.Combine(_root, "sessions", "session-1.mp4.jpg")));
    }

    [SkippableFact]
    public async Task Ensure_ReturnsNull_WhenTheExtractorCannotProduceAnImage()
    {
        var video = WriteVideo("session-1.mp4");
        var extractor = new CountingExtractor { Succeed = false };
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);

        Assert.Null(await store.EnsureAsync(video));
        Assert.Null(store.GetOrQueue(video));
        await Task.Delay(100);
        Assert.Equal(1, extractor.Calls);

        Assert.Empty(Directory.Exists(ThumbnailRoot)
            ? Directory.GetFiles(ThumbnailRoot)
            : []);
    }

    [SkippableFact]
    public async Task Ensure_ReturnsNull_WithoutAnExtractor_AndWorksOnceOneBecomesAvailable()
    {
        var video = WriteVideo("session-1.mp4");
        IThumbnailExtractor? extractor = null;
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);

        Assert.Null(await store.EnsureAsync(video));

        extractor = new CountingExtractor();

        Assert.NotNull(await store.EnsureAsync(video));
    }

    [SkippableFact]
    public async Task Ensure_RegeneratesWhenTheVideoIsNewerThanTheCachedImage()
    {
        var video = WriteVideo("session-1.mp4");
        var extractor = new CountingExtractor();
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);

        var cached = await store.EnsureAsync(video);
        Assert.NotNull(cached);
        Assert.Equal(1, extractor.Calls);

        File.SetLastWriteTimeUtc(video, File.GetLastWriteTimeUtc(cached) + TimeSpan.FromSeconds(5));

        Assert.Equal(cached, await store.EnsureAsync(video));
        Assert.Equal(2, extractor.Calls);
    }

    [SkippableFact]
    public async Task Delete_RemovesTheCachedImage()
    {
        var video = WriteVideo("session-1.mp4");
        using var store = new ThumbnailStore(ThumbnailRoot, () => new CountingExtractor());

        var cached = await store.EnsureAsync(video);
        Assert.NotNull(cached);
        Assert.True(File.Exists(cached));

        Assert.True(store.Delete("session-1.mp4"));
        Assert.False(File.Exists(cached));

        Assert.True(store.Delete("never-seen.mp4"));
    }

    [SkippableFact]
    public async Task Ensure_ReturnsNull_WhenTheCacheDirectoryCannotBeCreated()
    {
        var video = WriteVideo("session-1.mp4");

        var inTheWay = Path.Combine(_root, "blocked");
        File.WriteAllText(inTheWay, "in the way");

        using var store = new ThumbnailStore(Path.Combine(inTheWay, "thumbnails"), () => new CountingExtractor());

        Assert.Null(await store.EnsureAsync(video));
    }

    [Fact]
    public async Task Cache_misses_return_immediately_and_coalesce_while_extraction_is_blocked()
    {
        var video = WriteVideo("slow.mp4");
        var extractor = new BlockingExtractor();
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);

        Assert.Null(store.GetOrQueue(video));
        Assert.True(extractor.Entered.Wait(TimeSpan.FromSeconds(2)), "the background worker did not start");

        var stopwatch = Stopwatch.StartNew();
        for (var index = 0; index < 20; index++)
            Assert.Null(store.GetOrQueue(video));
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1),
            $"cache misses waited on extraction for {stopwatch.Elapsed}");
        Assert.Equal(1, extractor.Calls);

        var completion = store.EnsureAsync(video);
        Assert.False(completion.IsCompleted);
        extractor.Release.Set();
        Assert.NotNull(await completion.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(1, extractor.Calls);
    }

    [Fact]
    public async Task HoldForRemoval_QueuesNoExtractionUntilReleased()
    {
        var video = WriteVideo("being-deleted.mp4");
        var extractor = new CountingExtractor();
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);

        using (store.HoldForRemoval(Path.GetFileName(video), TimeSpan.FromSeconds(1)))
        {
            Assert.Null(await store.EnsureAsync(video).WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(0, extractor.Calls);
        }

        Assert.NotNull(await store.EnsureAsync(video).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(1, extractor.Calls);
    }

    [Fact]
    public async Task HoldForRemoval_WaitsForARunningExtractionToLetGoOfTheVideo()
    {
        var video = WriteVideo("in-use.mp4");
        var extractor = new BlockingExtractor();
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);

        _ = store.EnsureAsync(video);
        Assert.True(extractor.Entered.Wait(TimeSpan.FromSeconds(2)), "the background worker did not start");

        var holdTask = Task.Run(() => store.HoldForRemoval(Path.GetFileName(video), TimeSpan.FromSeconds(10)));
        Assert.NotSame(holdTask, await Task.WhenAny(holdTask, Task.Delay(TimeSpan.FromMilliseconds(300))));

        extractor.Release.Set();
        (await holdTask.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public async Task HoldForRemoval_OverlappingHoldsOnOneName_KeepBlockingUntilTheLastIsReleased()
    {
        var video = WriteVideo("twice.mp4");
        var extractor = new CountingExtractor();
        using var store = new ThumbnailStore(ThumbnailRoot, () => extractor);
        var name = Path.GetFileName(video);

        var first = store.HoldForRemoval(name, TimeSpan.Zero);
        var second = store.HoldForRemoval(name, TimeSpan.Zero);
        first.Dispose();

        Assert.Null(await store.EnsureAsync(video).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(0, extractor.Calls);

        second.Dispose();
        Assert.NotNull(await store.EnsureAsync(video).WaitAsync(TimeSpan.FromSeconds(2)));
    }

    private string ThumbnailRoot => Path.Combine(_root, "metadata", "thumbnails");

    private string WriteVideo(string name)
    {
        var path = Path.Combine(_root, "sessions", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "not really a video; the extractor is a fake here");
        return path;
    }

    private sealed class CountingExtractor : IThumbnailExtractor
    {
        internal int Calls { get; private set; }

        internal bool Succeed { get; init; } = true;

        public bool TryExtract(string sourcePath, string destinationPath)
        {
            Calls++;
            if (!Succeed)
                return false;

            File.WriteAllBytes(destinationPath, [0xFF, 0xD8, 0xFF, 0xD9]);
            return true;
        }
    }

    private sealed class BlockingExtractor : IThumbnailExtractor
    {
        internal ManualResetEventSlim Entered { get; } = new(false);
        internal ManualResetEventSlim Release { get; } = new(false);
        internal int Calls => Volatile.Read(ref _calls);
        private int _calls;

        public bool TryExtract(string sourcePath, string destinationPath)
        {
            Interlocked.Increment(ref _calls);
            Entered.Set();
            Release.Wait(TimeSpan.FromSeconds(10));
            File.WriteAllBytes(destinationPath, [0xFF, 0xD8, 0xFF, 0xD9]);
            return true;
        }
    }
}

[Collection(AppHostCollection.Name)]
public sealed class ThumbnailDeletionTests
{
    private readonly string _contentRoot;
    private readonly string _settingsPath;

    public ThumbnailDeletionTests(AppHostCollectionFixture fixture)
    {
        _contentRoot = fixture.NewContentRoot(nameof(ThumbnailDeletionTests));
        _settingsPath = fixture.NewSettingsPath(nameof(ThumbnailDeletionTests));
    }

    [Fact]
    public async Task DeleteContent_removes_the_cached_thumbnail()
    {
        var source = Path.Combine(_contentRoot, "sessions", "source.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "video");

        var cached = Path.Combine(_contentRoot, "metadata", "thumbnails", "source.mp4.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(cached)!);
        await File.WriteAllBytesAsync(cached, [0xFF, 0xD8, 0xFF, 0xD9]);
        await File.WriteAllTextAsync($"{cached}.version", ThumbnailStore.CacheVersion);
        File.SetLastWriteTimeUtc(cached, DateTime.UtcNow.AddMinutes(5));

        var host = AppHostDriver.StartFake(_contentRoot, _settingsPath);
        await using var _ = host;
        await host.ConnectWebSocketAsync();
        await DrainPushes(host, 3);

        await host.SendAsync(
            """{"method":"DeleteContent","parameters":{"fileName":"sessions/source.mp4","contentType":"recording"}}""");
        var (method, _) = await host.ReceiveAsyncParsed();
        Assert.Equal("content", method);

        Assert.False(File.Exists(source), "the video must be deleted");
        Assert.False(File.Exists(cached), "the cached thumbnail must be deleted with its video");

        await host.ShutdownAsync();
    }

    private static async Task DrainPushes(AppHostDriver host, int count)
    {
        for (var i = 0; i < count; i++)
            await host.ReceiveAsyncParsed();
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.ViewModels;
using Xunit;

namespace Tript.Desktop.Tests;

public sealed class ThumbnailCacheTests
{
    private sealed class Pixels(string path, int width) : IDisposable
    {
        public string Path { get; } = path;
        public int Width { get; } = width;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    // A loader whose loads finish only when the test says so, synchronously on the test thread as they
    // would on the UI thread.
    private sealed class Loader
    {
        public List<(string Path, int Width, TaskCompletionSource<Pixels?> Result, CancellationToken Token)> Calls { get; } = [];

        public Task<Pixels?> Load(string path, int width, CancellationToken token)
        {
            var result = new TaskCompletionSource<Pixels?>();
            Calls.Add((path, width, result, token));
            return result.Task;
        }

        public Pixels Finish(int call)
        {
            var (path, width, result, _) = Calls[call];
            var pixels = new Pixels(path, width);
            result.SetResult(pixels);
            return pixels;
        }
    }

    private static async Task Settle() => await Task.Delay(20);

    [Fact]
    public async Task ALoadedThumbnailIsAppliedAndServedFromTheCache()
    {
        var loader = new Loader();
        var cache = new ThumbnailCache<Pixels>(loader.Load);
        Pixels? shown = null;

        cache.Load("a.mp4", ThumbnailWidths.Card, pixels => shown = pixels);
        var loaded = loader.Finish(0);
        await Settle();
        Pixels? again = null;
        cache.Load("a.mp4", ThumbnailWidths.Card, pixels => again = pixels);

        Assert.Same(loaded, shown);
        Assert.Same(loaded, again);
        Assert.Single(loader.Calls);
        Assert.Equal(ThumbnailWidths.Card, loader.Calls[0].Width);
    }

    [Fact]
    public async Task TheSamePathAtAnotherWidthIsItsOwnEntry()
    {
        var loader = new Loader();
        var cache = new ThumbnailCache<Pixels>(loader.Load);

        cache.Load("a.mp4", ThumbnailWidths.Card, _ => { });
        cache.Load("a.mp4", ThumbnailWidths.Tile, _ => { });
        loader.Finish(0);
        loader.Finish(1);
        await Settle();

        Assert.Equal(2, cache.Count);
        Assert.Equal([ThumbnailWidths.Card, ThumbnailWidths.Tile], loader.Calls.Select(call => call.Width));
    }

    [Fact]
    public async Task KeepDisposesEveryBitmapNoLongerShown()
    {
        var loader = new Loader();
        var cache = new ThumbnailCache<Pixels>(loader.Load);
        foreach (var path in new[] { "a.mp4", "b.mp4", "c.mp4" })
            cache.Load(path, ThumbnailWidths.Card, _ => { });
        var a = loader.Finish(0);
        var b = loader.Finish(1);
        var c = loader.Finish(2);
        await Settle();

        cache.Keep([("b.mp4", ThumbnailWidths.Card), ("a.mp4", ThumbnailWidths.Tile)]);

        Assert.True(a.Disposed);
        Assert.False(b.Disposed);
        Assert.True(c.Disposed);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public async Task PagingThroughALibraryKeepsOnlyOnePageDecoded()
    {
        var loader = new Loader();
        var cache = new ThumbnailCache<Pixels>(loader.Load);
        var all = new List<Pixels>();

        for (var page = 0; page < 60; page++)
        {
            var paths = Enumerable.Range(page * 12, 12).Select(index => $"{index}.mp4").ToList();
            cache.Reset();
            cache.Keep(paths.Select(path => (path, ThumbnailWidths.Card)));
            foreach (var path in paths)
                cache.Load(path, ThumbnailWidths.Card, _ => { });
            for (var call = loader.Calls.Count - 12; call < loader.Calls.Count; call++)
                all.Add(loader.Finish(call));
            await Settle();
        }

        Assert.Equal(12, cache.Count);
        Assert.Equal(12, all.Count(pixels => !pixels.Disposed));
    }

    [Fact]
    public async Task ALoadThatArrivesAfterAResetIsDisposedNotShown()
    {
        var loader = new Loader();
        var cache = new ThumbnailCache<Pixels>(loader.Load);
        Pixels? shown = null;

        cache.Load("a.mp4", ThumbnailWidths.Card, pixels => shown = pixels);
        cache.Reset();
        var late = loader.Finish(0);
        await Settle();

        Assert.Null(shown);
        Assert.True(late.Disposed);
        Assert.Equal(0, cache.Count);
        Assert.True(loader.Calls[0].Token.IsCancellationRequested);
    }

    [Fact]
    public async Task ASecondLoadOfACachedKeyIsDisposedAndTheCachedOneShown()
    {
        var loader = new Loader();
        var cache = new ThumbnailCache<Pixels>(loader.Load);
        Pixels? first = null;
        Pixels? second = null;

        cache.Load("a.mp4", ThumbnailWidths.Card, pixels => first = pixels);
        cache.Load("a.mp4", ThumbnailWidths.Card, pixels => second = pixels);
        var kept = loader.Finish(0);
        await Settle();
        var duplicate = loader.Finish(1);
        await Settle();

        Assert.Same(kept, first);
        Assert.Same(kept, second);
        Assert.True(duplicate.Disposed);
        Assert.False(kept.Disposed);
    }

    [Fact]
    public async Task ACancelledLoadIsIgnored()
    {
        var cache = new ThumbnailCache<Pixels>((_, _, token) => Task.FromCanceled<Pixels?>(new CancellationToken(true)));
        Pixels? shown = null;

        cache.Load("a.mp4", ThumbnailWidths.Card, pixels => shown = pixels);
        await Settle();

        Assert.Null(shown);
        Assert.Equal(0, cache.Count);
    }
}

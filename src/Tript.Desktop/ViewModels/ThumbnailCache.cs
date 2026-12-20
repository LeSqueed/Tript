// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.ViewModels;

// Decode widths in pixels. Thumbnails are stored 480 wide, so a card never needs more; preview tiles
// and playlist rows are under 120 px wide, so 240 covers 200% scaling.
internal static class ThumbnailWidths
{
    public const int Card = 480;
    public const int Tile = 240;
}

// The decoded thumbnails a page shows, kept across rebuilds so filtering does not reload them.
// A decoded bitmap holds native pixels the GC does not see, so every one that leaves the cache, or
// arrives when nobody wants it any more, is disposed instead of waiting for a finalizer.
internal sealed class ThumbnailCache<T>(Func<string, int, CancellationToken, Task<T?>> loader)
    where T : class, IDisposable
{
    private readonly Dictionary<(string Path, int Width), T> _cache = new();
    private CancellationTokenSource _loads = new();

    public int Count => _cache.Count;

    public void Reset()
    {
        _loads.Cancel();
        _loads.Dispose();
        _loads = new CancellationTokenSource();
    }

    public void Load(string path, int width, Action<T> apply)
    {
        if (_cache.TryGetValue((path, width), out var cached))
        {
            apply(cached);
            return;
        }
        _ = LoadAsync((path, width), apply, _loads.Token);
    }

    // Drop (and dispose) every bitmap whose key is not listed.
    public void Keep(IEnumerable<(string Path, int Width)> keys)
    {
        var keep = keys.ToHashSet();
        foreach (var stale in _cache.Keys.Where(key => !keep.Contains(key)).ToList())
        {
            _cache.Remove(stale, out var bitmap);
            bitmap?.Dispose();
        }
    }

    private async Task LoadAsync((string Path, int Width) key, Action<T> apply, CancellationToken cancellationToken)
    {
        T? bitmap;
        try
        {
            bitmap = await loader(key.Path, key.Width, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (bitmap is null)
            return;
        if (cancellationToken.IsCancellationRequested)
        {
            bitmap.Dispose();
            return;
        }
        if (_cache.TryGetValue(key, out var cached))
        {
            bitmap.Dispose();
            apply(cached);
            return;
        }
        _cache[key] = bitmap;
        apply(bitmap);
    }
}

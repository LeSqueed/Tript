// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Avalonia.Media.Imaging;
using Tript.App;
using Tript.Desktop.Toasts;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Tests;

internal static class Fixtures
{
    public const double Now = 1787011200;
    public const double Hour = 3600;
    public const double Day = 24 * Hour;
    public const long Gigabyte = 1024L * 1024 * 1024;

    public static readonly ThumbnailLoader NoThumbnails = (_, _, _) => Task.FromResult<Bitmap?>(null);

    public static ContentItem Item(string fileName, string contentType = "recording", string? filePath = null) => new()
    {
        ContentType = contentType,
        FileName = fileName,
        FilePath = filePath ?? $"sessions/{fileName}",
    };

    public static ContentItem With(this ContentItem item, Action<ContentItem> edit)
    {
        edit(item);
        return item;
    }

    // The web tests' `{ ...item, field }` spread.
    public static ContentItem Copy(this ContentItem item, Action<ContentItem>? edit = null)
    {
        var copy = JsonSerializer.Deserialize<ContentItem>(JsonSerializer.Serialize(item, Wire.Options), Wire.Options)!;
        edit?.Invoke(copy);
        return copy;
    }

    public static JsonElement Json(object? value) =>
        value is null ? JsonSerializer.SerializeToElement<object?>(null) : JsonSerializer.SerializeToElement(value, value.GetType(), Wire.Options);

    public static JsonElement RawJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}

// vi.useFakeTimers for IToastTimers: callbacks run in due order as the clock advances.
internal sealed class ManualTimers : IToastTimers
{
    private readonly List<Pending> _pending = [];
    private long _now;
    private long _sequence;

    public int Count => _pending.Count;

    public IDisposable After(int milliseconds, Action callback)
    {
        var pending = new Pending(this, _now + milliseconds, _sequence++, callback);
        _pending.Add(pending);
        return pending;
    }

    public void Advance(int milliseconds)
    {
        var target = _now + milliseconds;
        while (_pending.Where(timer => timer.Due <= target).OrderBy(timer => timer.Due).ThenBy(timer => timer.Sequence)
                   .FirstOrDefault() is { } next)
        {
            _pending.Remove(next);
            _now = next.Due;
            next.Callback();
        }
        _now = target;
    }

    private sealed class Pending(ManualTimers owner, long due, long sequence, Action callback) : IDisposable
    {
        public long Due { get; } = due;

        public long Sequence { get; } = sequence;

        public Action Callback { get; } = callback;

        public void Dispose() => owner._pending.Remove(this);
    }
}

internal sealed record Opened(
    ContentItem Item,
    IReadOnlyList<ContentItem> Results,
    bool SessionOrigin,
    bool FromSessions,
    Func<IReadOnlyList<ContentItem>, List<ContentItem>>? Rebuild);

internal sealed class FakeLibraryHost : ILibraryHost
{
    public HostPreferences Preferences { get; } = new() { RetentionHours = 24 };

    public double NowSeconds { get; set; } = Fixtures.Now;

    public List<(string Method, object? Parameters)> Sent { get; } = [];

    public List<Opened> Opened { get; } = [];

    public int StorageSettingsOpened { get; private set; }

    public void Send(string method, object? parameters = null) => Sent.Add((method, parameters));

    public void OpenInPlayer(ContentItem item, IReadOnlyList<ContentItem> results, bool sessionOrigin, bool fromSessions,
        Func<IReadOnlyList<ContentItem>, List<ContentItem>>? rebuild) =>
        Opened.Add(new Opened(item, results, sessionOrigin, fromSessions, rebuild));

    public void OpenStorageSettings() => StorageSettingsOpened++;
}

internal sealed class FakeBackend : IBackendClient
{
    public event Action<string, JsonElement>? Received;

    public List<(string Method, object? Parameters)> Sent { get; } = [];

    public void Send(string method, object? parameters = null) => Sent.Add((method, parameters));

    public Task<Bitmap?> LoadThumbnailAsync(string wirePath, int decodeWidth, CancellationToken cancellationToken) => Task.FromResult<Bitmap?>(null);

    public string? ResolveRecording(string wirePath) => $"rec:{wirePath}";

    public void Push(string method, object? content) => Received?.Invoke(method, Fixtures.Json(content));
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Avalonia.Media.Imaging;
using Serilog;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Backend;

internal sealed class BackendClient(BackendHost host) : IBackendClient
{
    private const int ThumbnailDecodeWidth = 640;

    public event Action<string, JsonElement>? Received
    {
        add => host.Bridge.Received += value;
        remove => host.Bridge.Received -= value;
    }

    public void Send(string method, object? parameters = null) => host.Bridge.Send(method, parameters);

    public string? ResolveRecording(string wirePath) => host.ResolveRecording(wirePath);

    public async Task<Bitmap?> LoadThumbnailAsync(string wirePath, CancellationToken cancellationToken)
    {
        var video = host.ResolveRecording(wirePath);
        if (video is null || !File.Exists(video))
            return null;

        var cached = await host.Thumbnails.EnsureAsync(video).WaitAsync(cancellationToken).ConfigureAwait(false);
        if (cached is null)
            return null;

        try
        {
            return await Task.Run(() =>
            {
                using var stream = File.OpenRead(cached);
                return Bitmap.DecodeToWidth(stream, ThumbnailDecodeWidth);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                             or InvalidOperationException)
        {
            Log.Debug(exception, "Tript.Desktop: thumbnail {Path} could not be decoded", cached);
            return null;
        }
    }
}

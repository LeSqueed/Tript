// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;

namespace Tript.Desktop.Player.Model;

internal sealed record ClipJobResult(string Title, ContentItem? Item, string? Error);

// useClipJobs.ts: the host cuts one clip at a time, so clips are sent one by one, each after the
// previous one's importProgress says it finished.
internal sealed class ClipJobQueue(Action<string, object?> send, Action<ClipJobResult> finished)
{
    private readonly Queue<CreateClipParameters> _queued = new();
    private CreateClipParameters? _active;

    public event Action? CountChanged;

    public int Count => _queued.Count + (_active is null ? 0 : 1);

    public void Enqueue(CreateClipParameters parameters)
    {
        _queued.Enqueue(parameters);
        StartNext();
        CountChanged?.Invoke();
    }

    public void ApplyImportProgress(string? id, string? status, ContentItem? content, string? error)
    {
        if (_active is not { } active || id != active.Id || status is not ("done" or "error"))
            return;
        _active = null;
        finished(status == "done"
            ? new ClipJobResult(active.Title, content, null)
            : new ClipJobResult(active.Title, null, error ?? "Clip creation failed"));
        StartNext();
        CountChanged?.Invoke();
    }

    private void StartNext()
    {
        if (_active is not null || !_queued.TryDequeue(out var next))
            return;
        _active = next;
        send("CreateClip", next);
    }
}

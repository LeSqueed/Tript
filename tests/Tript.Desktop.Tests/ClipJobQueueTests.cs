// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Player.Model;
using Xunit;

namespace Tript.Desktop.Tests;

// useClipJobs.test.ts. The connection-state cases are not ported: the native queue lives in the
// same process as the host and has no connection to lose.
public sealed class ClipJobQueueTests
{
    private readonly List<(string Method, object? Parameters)> _sent = [];
    private readonly List<ClipJobResult> _finished = [];
    private readonly ClipJobQueue _queue;

    public ClipJobQueueTests() =>
        _queue = new ClipJobQueue((method, parameters) => _sent.Add((method, parameters)), _finished.Add);

    [Fact]
    public void SendsOneClipAtATimeAndStartsTheNextWhenTheFirstFinishes()
    {
        var counts = 0;
        _queue.CountChanged += () => counts++;
        _queue.Enqueue(Clip("a"));
        _queue.Enqueue(Clip("b"));
        Assert.Equal(["a"], CreateClipIds());
        Assert.Equal(2, _queue.Count);

        _queue.ApplyImportProgress("b", "done", null, null);
        Assert.Equal(["a"], CreateClipIds());

        var created = new ContentItem { FilePath = "clips/a.mp4" };
        _queue.ApplyImportProgress("a", "done", created, null);
        Assert.Equal(["a", "b"], CreateClipIds());
        Assert.Equal(1, _queue.Count);
        Assert.Equal(new ClipJobResult("Clip a", created, null), _finished[^1]);

        _queue.ApplyImportProgress("b", "error", null, "disk full");
        Assert.Equal(0, _queue.Count);
        Assert.Equal(new ClipJobResult("Clip b", null, "disk full"), _finished[^1]);
        Assert.Equal(4, counts);
    }

    [Fact]
    public void ImportingProgressDoesNotAdvance()
    {
        _queue.Enqueue(Clip("a"));
        _queue.Enqueue(Clip("b"));
        _queue.ApplyImportProgress("a", "importing", null, null);
        Assert.Equal(["a"], CreateClipIds());
        Assert.Empty(_finished);
    }

    [Fact]
    public void AnErrorWithNoMessageStillReportsOne()
    {
        _queue.Enqueue(Clip("a"));
        _queue.ApplyImportProgress("a", "error", null, null);
        Assert.Equal(new ClipJobResult("Clip a", null, "Clip creation failed"), Assert.Single(_finished));
    }

    private List<string> CreateClipIds() =>
        _sent.Where(entry => entry.Method == "CreateClip")
            .Select(entry => ((CreateClipParameters)entry.Parameters!).Id)
            .ToList();

    private static CreateClipParameters Clip(string id) => new()
    {
        Id = id,
        Type = "clip",
        FileName = "session.mp4",
        FilePath = "sessions/session.mp4",
        Title = $"Clip {id}",
        StartTime = 0,
        EndTime = 5,
        OutputMode = "combine",
    };
}

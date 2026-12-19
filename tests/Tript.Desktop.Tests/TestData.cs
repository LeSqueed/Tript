// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using Tript.App;
using Tript.Desktop.Player.Model;
using Xunit;

namespace Tript.Desktop.Tests;

internal static class TestData
{
    public static TimelineRegion Region(string id, double start, double end) => new(id, start, end);

    public static ContentItem Session(int n = 1, string filePath = "sessions/2026-08-01/session-1.mp4") => new()
    {
        ContentType = "recording",
        FileName = $"session-{n}.mp4",
        FilePath = filePath,
        Title = $"Session {n}",
        StartTime = 0,
        EndTime = 100,
    };

    public static BookmarkItem Bookmark(string id, string type, double time, string? label = null, string? subtype = null) =>
        new() { Id = id, Type = type, Time = time, Label = label, Subtype = subtype };

    // The payload as it goes on the wire, so assertions read like the web tests' toEqual.
    public static JsonNode? Wire(object? payload) =>
        payload is null ? null : JsonSerializer.SerializeToNode(payload, payload.GetType(), Tript.App.Wire.Options);

    public static void AssertWire(object expected, object? actual)
    {
        var want = JsonSerializer.SerializeToNode(expected, expected.GetType(), Tript.App.Wire.Options);
        var got = Wire(actual);
        Assert.True(JsonNode.DeepEquals(want, got), $"expected {want?.ToJsonString()}\n     got {got?.ToJsonString()}");
    }

    public static (double Start, double End)[] Spans(IEnumerable<TimelineRegion> regions) =>
        regions.Select(region => (region.Start, region.End)).ToArray();

    public static (double Start, double End)[] Spans(IEnumerable<ClipSegment> segments) =>
        segments.Select(segment => (segment.StartTime, segment.EndTime)).ToArray();
}

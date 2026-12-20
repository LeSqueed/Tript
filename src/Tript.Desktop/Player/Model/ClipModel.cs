// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Tript.App;

namespace Tript.Desktop.Player.Model;

internal sealed record TimelineRegion(string Id, double Start, double End);

internal readonly record struct ClipBounds(double Seconds, bool Known);

internal enum ClipMode
{
    Combine,
    Separate,
}

// Mirrors the removed React UI's src/components/player/clipModel.ts. Every edit goes through the same gates,
// so a region always satisfies 0 <= start < end <= the measured media length.
internal static class ClipModel
{
    public const double DefaultRegionSeconds = 10;
    public const double MinRegionSeconds = 0.25;

    public static ClipBounds ResolveClipBounds(double? mediaDuration, double? metadataDuration)
    {
        if (mediaDuration is { } media && double.IsFinite(media) && media > 0)
            return new ClipBounds(media, true);
        if (metadataDuration is { } metadata && double.IsFinite(metadata) && metadata > 0)
            return new ClipBounds(metadata, false);
        return new ClipBounds(0, false);
    }

    public static double MarkableDuration(ClipBounds bounds) => bounds.Known ? bounds.Seconds : 0;

    private static double? Clippable(double duration) =>
        double.IsFinite(duration) && duration >= MinRegionSeconds ? duration : null;

    public static TimelineRegion? ReconcileRegion(TimelineRegion region, double duration)
    {
        if (Clippable(duration) is not { } d || !double.IsFinite(region.Start) || !double.IsFinite(region.End))
            return null;
        var lo = Math.Max(0, Math.Min(region.Start, region.End));
        var hi = Math.Min(Math.Max(region.Start, region.End), d);
        if (hi - lo < MinRegionSeconds)
            return null;
        return lo == region.Start && hi == region.End ? region : region with { Start = lo, End = hi };
    }

    public static IReadOnlyList<TimelineRegion> ReconcileRegions(IReadOnlyList<TimelineRegion> regions, double duration)
    {
        var next = new List<TimelineRegion>(regions.Count);
        var changed = false;
        foreach (var region in regions)
        {
            var fitted = ReconcileRegion(region, duration);
            if (fitted is null)
            {
                changed = true;
                continue;
            }
            if (!ReferenceEquals(fitted, region))
                changed = true;
            next.Add(fitted);
        }
        return changed ? next : regions;
    }

    public static TimelineRegion BuildDefaultRegion(double cursorTime, double duration, string id,
        double seconds = DefaultRegionSeconds)
    {
        var d = Clippable(duration) ?? 0;
        var length = Math.Min(double.IsFinite(seconds) ? Math.Max(0, seconds) : 0, d);
        var center = ClampTime(cursorTime, d);
        var start = center - length / 2;
        if (start < 0)
            start = 0;
        if (start + length > d)
            start = Math.Max(0, d - length);
        return new TimelineRegion(id, start, start + length);
    }

    public static string NewRegionId() => NewId("region");

    public static string NewClipId() => NewId("clip");

    private static string NewId(string prefix) => string.Create(CultureInfo.InvariantCulture,
        $"{prefix}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():x}-{Guid.NewGuid().ToString("N")[..6]}");

    public static double ClampTime(double time, double duration)
    {
        var d = double.IsFinite(duration) ? Math.Max(0, duration) : 0;
        if (!double.IsFinite(time))
            return 0;
        return Math.Min(Math.Max(0, time), d);
    }

    public static IReadOnlyList<TimelineRegion> AddRegion(IReadOnlyList<TimelineRegion> regions, TimelineRegion region)
    {
        var next = regions.ToList();
        var containing = next.FindIndex(existing => existing.Start <= region.Start && existing.End >= region.End);
        if (containing >= 0)
        {
            next[containing] = region;
            return next;
        }
        var trimmed = new List<TimelineRegion>();
        foreach (var existing in next)
        {
            if (!Overlaps(existing, region))
            {
                trimmed.Add(existing);
                continue;
            }
            if (existing.Start < region.Start)
                trimmed.Add(existing with { End = region.Start });
            if (existing.End > region.End)
                trimmed.Add(existing with { Start = region.End });
        }
        trimmed.RemoveAll(piece => piece.End <= piece.Start);
        trimmed.Add(region);
        return trimmed;
    }

    public static (double Start, double End)? NormalizeRegionBounds(double start, double end, double duration)
    {
        if (Clippable(duration) is not { } d || !double.IsFinite(start) || !double.IsFinite(end))
            return null;
        var lo = ClampTime(Math.Min(start, end), d);
        var hi = ClampTime(Math.Max(start, end), d);
        if (hi - lo < MinRegionSeconds)
            return null;
        return (lo, hi);
    }

    public static TimelineRegion MoveRegionBy(TimelineRegion region, double deltaSeconds, double duration)
    {
        if (Clippable(duration) is not { } d || ReconcileRegion(region, d) is not { } baseRegion
            || !double.IsFinite(deltaSeconds))
            return region;
        var length = Math.Max(0, baseRegion.End - baseRegion.Start);
        var start = Math.Min(Math.Max(0, baseRegion.Start + deltaSeconds), Math.Max(0, d - length));
        return baseRegion with { Start = start, End = start + length };
    }

    public static TimelineRegion ResizeRegionStart(TimelineRegion region, double time, double duration)
    {
        if (Clippable(duration) is not { } d || ReconcileRegion(region, d) is not { } baseRegion
            || !double.IsFinite(time))
            return region;
        var ceiling = baseRegion.End - MinRegionSeconds;
        if (ceiling < 0)
            return baseRegion;
        return baseRegion with { Start = Math.Min(ClampTime(time, d), ceiling) };
    }

    public static TimelineRegion ResizeRegionEnd(TimelineRegion region, double time, double duration)
    {
        if (Clippable(duration) is not { } d || ReconcileRegion(region, d) is not { } baseRegion
            || !double.IsFinite(time))
            return region;
        var floor = baseRegion.Start + MinRegionSeconds;
        if (floor > d)
            return baseRegion;
        return baseRegion with { End = Math.Max(ClampTime(time, d), floor) };
    }

    public static bool Overlaps(TimelineRegion a, TimelineRegion b) => a.Start < b.End && b.Start < a.End;

    public static IReadOnlyList<TimelineRegion> RemoveRegion(IReadOnlyList<TimelineRegion> regions, string id) =>
        regions.Where(region => region.Id != id).ToList();

    public static List<ClipSegment> RegionsToSegments(IEnumerable<TimelineRegion> regions, double duration) =>
        regions.Select(region => ReconcileRegion(region, duration))
            .OfType<TimelineRegion>()
            .Select(region => new ClipSegment { StartTime = region.Start, EndTime = region.End })
            .ToList();

    public static bool IsInsideRegion(TimelineRegion region, double time) => time > region.Start && time < region.End;

    public static string ModeName(ClipMode mode) => mode == ClipMode.Separate ? "separate" : "combine";

    public static CreateClipParameters? BuildRegionClipPayload(TimelineRegion region, ContentItem session,
        double duration, string id, string title, ClipMode outputMode,
        Dictionary<string, double>? audioTrackVolumes = null, List<string>? mutedAudioTracks = null)
    {
        var segments = RegionsToSegments([region], duration);
        if (segments.Count == 0)
            return null;
        return Payload(session, id, title, segments, ModeName(outputMode), audioTrackVolumes, mutedAudioTracks);
    }

    public static CreateClipParameters? BuildCombineClipPayload(IEnumerable<TimelineRegion> regions,
        ContentItem session, double duration, string id, string title,
        Dictionary<string, double>? audioTrackVolumes = null, List<string>? mutedAudioTracks = null)
    {
        var segments = RegionsToSegments(regions, duration);
        if (segments.Count == 0)
            return null;
        return Payload(session, id, title, segments, "combine", audioTrackVolumes, mutedAudioTracks);
    }

    private static CreateClipParameters Payload(ContentItem session, string id, string title,
        List<ClipSegment> segments, string outputMode, Dictionary<string, double>? volumes, List<string>? muted) => new()
        {
            Id = id,
            Type = "clip",
            Game = null,
            IgdbId = null,
            FileName = session.FileName,
            FilePath = session.FilePath,
            Title = title,
            StartTime = segments[0].StartTime,
            EndTime = segments[^1].EndTime,
            Segments = segments,
            OutputMode = outputMode,
            AudioTrackVolumes = volumes,
            MutedAudioTracks = muted,
        };
}

// clipLoop.ts: looping the selected segment while it plays, and moving the playhead when the
// looping segment is edited under it.
internal static class ClipLoop
{
    public const double CrossStepSeconds = 2;
    public const double EditEpsilonSeconds = 1e-4;

    public static (TimelineRegion? Region, bool ShouldLoopBack) Decide(double currentTime, double previousTime,
        bool playing, IReadOnlyList<TimelineRegion> regions, string? selectedRegionId)
    {
        if (!playing || selectedRegionId is null)
            return (null, false);
        var selected = regions.FirstOrDefault(region => region.Id == selectedRegionId);
        if (selected is null)
            return (null, false);
        var crossedEnd = previousTime < selected.End && currentTime >= selected.End
            && currentTime - previousTime < CrossStepSeconds;
        var inside = currentTime > selected.Start && currentTime < selected.End;
        if (!crossedEnd && !inside)
            return (null, false);
        return (selected, crossedEnd);
    }

    public static double? EditSeek(TimelineRegion? previous, TimelineRegion? next, double currentTime)
    {
        if (previous is null || next is null || previous.Id != next.Id)
            return null;
        var startDelta = next.Start - previous.Start;
        var endDelta = next.End - previous.End;
        var startMoved = Math.Abs(startDelta) > EditEpsilonSeconds;
        var endMoved = Math.Abs(endDelta) > EditEpsilonSeconds;
        if (!startMoved && !endMoved)
            return null;
        if (currentTime < previous.Start || currentTime > previous.End)
            return null;
        if (endMoved && currentTime >= next.End)
            return next.Start;
        var slid = startMoved && endMoved && Math.Abs(startDelta - endDelta) <= EditEpsilonSeconds;
        if (!slid && startDelta > EditEpsilonSeconds && currentTime < next.Start)
            return next.Start;
        return null;
    }
}

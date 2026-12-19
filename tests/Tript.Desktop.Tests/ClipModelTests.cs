// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Player.Model;
using Xunit;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests;

// clipModel.test.ts
public sealed class ClipModelTests
{
    private const double Epsilon = 1e-9;

    private static readonly ContentItem SessionItem = Session();

    private static readonly double[] Durations = [0, 0.1, 0.25, 1, 3, 8, 10, 100];

    private static readonly double[] Times =
    [
        -1000, -0.1, 0, 0.05, 0.25, 2.5, 7.9, 8, 9.99, 100, 1_000_000,
        double.NaN, double.PositiveInfinity, double.NegativeInfinity,
    ];

    private static readonly TimelineRegion[] AdversarialRegions =
    [
        Region("inside", 10, 20),
        Region("at-zero", 0, ClipModel.MinRegionSeconds),
        Region("negative-start", -50, 20),
        Region("both-negative", -50, -10),
        Region("inverted", 60, 20),
        Region("zero-length", 30, 30),
        Region("sliver", 30, 30.1),
        Region("straddles-end", 90, 400),
        Region("entirely-beyond", 200, 300),
        Region("the-whole-placeholder", 0, 120),
        Region("nan-start", double.NaN, 40),
        Region("infinite-end", 10, double.PositiveInfinity),
    ];

    [Fact]
    public void DefaultRegionIsCentredOnTheCursor() =>
        Assert.Equal(Region("r1", 37, 47), ClipModel.BuildDefaultRegion(42, 100, "r1"));

    [Theory]
    [InlineData(2, 0, 10)]
    [InlineData(98, 90, 100)]
    [InlineData(0, 0, 10)]
    public void DefaultRegionIsClampedIntoTheSession(double cursor, double start, double end)
    {
        var region = ClipModel.BuildDefaultRegion(cursor, 100, "r1");
        Assert.Equal(start, region.Start);
        Assert.Equal(end, region.End);
    }

    [Fact]
    public void DefaultRegionAlwaysHasALength()
    {
        var region = ClipModel.BuildDefaultRegion(50, 10, "r1");
        Assert.True(region.End - region.Start > 0);
    }

    [Fact]
    public void AddRegionAppendsInInsertionOrder()
    {
        var list = ClipModel.AddRegion([], Region("a", 10, 20));
        var next = ClipModel.AddRegion(list, Region("b", 40, 50));
        Assert.Equal([Region("a", 10, 20), Region("b", 40, 50)], next);
    }

    [Fact]
    public void AddRegionReplacesARegionThatContainsTheNewOne()
    {
        var next = ClipModel.AddRegion([Region("a", 10, 20), Region("b", 40, 50)], Region("a", 11, 19));
        Assert.Equal(2, next.Count);
        Assert.Equal(Region("a", 11, 19), next[0]);
    }

    [Fact]
    public void AddRegionTrimsOverlapFromAnExistingRegion() =>
        Assert.Equal([Region("a", 10, 20), Region("b", 20, 40)],
            ClipModel.AddRegion([Region("a", 10, 30)], Region("b", 20, 40)));

    [Fact]
    public void RemoveRegionDropsById() =>
        Assert.Equal([Region("a", 10, 20)], ClipModel.RemoveRegion([Region("a", 10, 20), Region("b", 40, 50)], "b"));

    [Fact]
    public void AddRegionLeavesTheInputUntouched()
    {
        IReadOnlyList<TimelineRegion> original = [Region("a", 10, 30)];
        var next = ClipModel.AddRegion(original, Region("b", 20, 40));
        Assert.Equal([Region("a", 10, 30)], original);
        Assert.NotSame(original, next);
    }

    [Fact]
    public void MoveSlidesAndPreservesLength()
    {
        Assert.Equal(Region("a", 35, 45), ClipModel.MoveRegionBy(Region("a", 30, 40), 5, 100));
        Assert.Equal(Region("a", 18, 28), ClipModel.MoveRegionBy(Region("a", 30, 40), -12, 100));
    }

    [Fact]
    public void MoveClampsTheWholeRegionAtTheEdges()
    {
        Assert.Equal(Region("a", 0, 10), ClipModel.MoveRegionBy(Region("a", 5, 15), -20, 100));
        Assert.Equal(Region("a", 90, 100), ClipModel.MoveRegionBy(Region("a", 80, 90), 40, 100));
    }

    [Fact]
    public void MoveIgnoresANonFiniteDelta() =>
        Assert.Equal(Region("a", 30, 40), ClipModel.MoveRegionBy(Region("a", 30, 40), double.NaN, 100));

    [Fact]
    public void ResizeMovesOnlyTheDraggedEdge()
    {
        Assert.Equal(Region("a", 25, 40), ClipModel.ResizeRegionStart(Region("a", 30, 40), 25, 100));
        Assert.Equal(Region("a", 30, 55), ClipModel.ResizeRegionEnd(Region("a", 30, 40), 55, 100));
    }

    [Fact]
    public void ResizeClampsTheEdgesIntoTheSession()
    {
        Assert.Equal(Region("a", 0, 40), ClipModel.ResizeRegionStart(Region("a", 30, 40), -10, 100));
        Assert.Equal(Region("a", 30, 100), ClipModel.ResizeRegionEnd(Region("a", 30, 40), 500, 100));
    }

    [Fact]
    public void ResizeParksAnEdgeAgainstTheOtherInsteadOfInverting()
    {
        var start = ClipModel.ResizeRegionStart(Region("a", 30, 40), 90, 100);
        Assert.Equal(40 - ClipModel.MinRegionSeconds, start.Start);
        Assert.Equal(40, start.End);
        var end = ClipModel.ResizeRegionEnd(Region("a", 30, 40), 2, 100);
        Assert.Equal(30, end.Start);
        Assert.Equal(30 + ClipModel.MinRegionSeconds, end.End);
    }

    [Fact]
    public void ResizeLeavesARegionWithNoRoomAtTheEndUntouched() =>
        Assert.Equal(Region("a", 99.9, 100), ClipModel.ResizeRegionEnd(Region("a", 99.9, 100), 50, 100));

    [Fact]
    public void ResizeIgnoresANonFiniteTime()
    {
        Assert.Equal(Region("a", 30, 40), ClipModel.ResizeRegionStart(Region("a", 30, 40), double.NaN, 100));
        Assert.Equal(Region("a", 30, 40), ClipModel.ResizeRegionEnd(Region("a", 30, 40), double.NaN, 100));
    }

    [Fact]
    public void NormalizeOrdersAndClampsBounds()
    {
        Assert.Equal((20, 60), ClipModel.NormalizeRegionBounds(60, 20, 100));
        Assert.Equal((0, 100), ClipModel.NormalizeRegionBounds(-30, 500, 100));
    }

    [Fact]
    public void NormalizeRefusesASpanShorterThanTheMinimum()
    {
        Assert.Null(ClipModel.NormalizeRegionBounds(40, 40, 100));
        Assert.Null(ClipModel.NormalizeRegionBounds(40, 40 + ClipModel.MinRegionSeconds / 2, 100));
        Assert.Equal((40, 40 + ClipModel.MinRegionSeconds), ClipModel.NormalizeRegionBounds(40, 40 + ClipModel.MinRegionSeconds, 100));
    }

    [Fact]
    public void NormalizeRefusesNonFiniteBounds()
    {
        Assert.Null(ClipModel.NormalizeRegionBounds(double.NaN, 40, 100));
        Assert.Null(ClipModel.NormalizeRegionBounds(10, double.PositiveInfinity, 100));
    }

    [Fact]
    public void SegmentsKeepInsertionOrder() =>
        Assert.Equal([(40, 50), (10, 20)],
            Spans(ClipModel.RegionsToSegments([Region("a", 40, 50), Region("b", 10, 20)], 100)));

    [Fact]
    public void CombineSendsOneClipCarryingEveryRegion()
    {
        var payload = ClipModel.BuildCombineClipPayload([Region("a", 10, 20), Region("b", 40, 50)], SessionItem, 100, "c1", "My clip");
        Assert.NotNull(payload);
        Assert.Equal("c1", payload.Id);
        Assert.Equal("clip", payload.Type);
        Assert.Equal("sessions/2026-08-01/session-1.mp4", payload.FilePath);
        Assert.Equal("My clip", payload.Title);
        Assert.Equal("combine", payload.OutputMode);
        Assert.Equal([(10, 20), (40, 50)], Spans(payload.Segments));
        Assert.Equal(10, payload.StartTime);
        Assert.Equal(50, payload.EndTime);
    }

    [Fact]
    public void SeparateBuildsOneClipPerRegion()
    {
        var payloads = new[] { Region("a", 10, 20), Region("b", 40, 50) }
            .Select(region => ClipModel.BuildRegionClipPayload(region, SessionItem, 100, $"clip-{region.Id}", "My clip", ClipMode.Separate))
            .ToList();
        Assert.Equal(2, payloads.Count);
        Assert.All(payloads, payload => Assert.Equal("separate", payload!.OutputMode));
        Assert.Equal("clip-a", payloads[0]!.Id);
        Assert.Equal((10d, 20d), (payloads[0]!.StartTime, payloads[0]!.EndTime));
        Assert.Equal([(10, 20)], Spans(payloads[0]!.Segments));
        Assert.Equal("clip-b", payloads[1]!.Id);
        Assert.Equal((40d, 50d), (payloads[1]!.StartTime, payloads[1]!.EndTime));
        Assert.Equal([(40, 50)], Spans(payloads[1]!.Segments));
    }

    [Fact]
    public void PayloadIsShapedLikeCreateClipParameters()
    {
        var payload = ClipModel.BuildCombineClipPayload([Region("a", 10, 20)], SessionItem, 100, "c1", "X");
        AssertWire(new
        {
            id = "c1",
            type = "clip",
            fileName = "session-1.mp4",
            filePath = "sessions/2026-08-01/session-1.mp4",
            title = "X",
            startTime = 10d,
            endTime = 20d,
            segments = new[] { new { startTime = 10d, endTime = 20d } },
            outputMode = "combine",
        }, payload);
        // The web asserts the key set; nulls are left off the wire here, so check the declared shape.
        Assert.Equal(
            ["audioTrackVolumes", "endTime", "fileName", "filePath", "game", "id", "igdbId", "mutedAudioTracks",
                "outputMode", "segments", "startTime", "title", "type"],
            typeof(CreateClipParameters).GetProperties()
                .Select(property => char.ToLowerInvariant(property.Name[0]) + property.Name[1..])
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void OverlapAndInsideUseOpenIntervals()
    {
        Assert.True(ClipModel.Overlaps(Region("a", 10, 30), Region("b", 20, 40)));
        Assert.False(ClipModel.Overlaps(Region("a", 10, 20), Region("b", 20, 40)));
        Assert.False(ClipModel.Overlaps(Region("a", 10, 20), Region("b", 40, 50)));
        var r = Region("a", 10, 20);
        Assert.True(ClipModel.IsInsideRegion(r, 15));
        Assert.False(ClipModel.IsInsideRegion(r, 10));
        Assert.False(ClipModel.IsInsideRegion(r, 20));
        Assert.False(ClipModel.IsInsideRegion(r, 5));
    }

    // ---- The bounds invariant: 0 <= start < end <= duration ----

    [Fact]
    public void NoEditPutsARegionOutsideTheMedia()
    {
        foreach (var duration in Durations)
        {
            foreach (var subject in AdversarialRegions)
            {
                foreach (var time in Times)
                {
                    var start = ClipModel.ResizeRegionStart(subject, time, duration);
                    if (start != subject)
                        AssertInBounds(start, duration, $"ResizeRegionStart({subject.Id}, {time}, {duration})");
                    var end = ClipModel.ResizeRegionEnd(subject, time, duration);
                    if (end != subject)
                        AssertInBounds(end, duration, $"ResizeRegionEnd({subject.Id}, {time}, {duration})");
                    var moved = ClipModel.MoveRegionBy(subject, time, duration);
                    if (moved != subject)
                        AssertInBounds(moved, duration, $"MoveRegionBy({subject.Id}, {time}, {duration})");
                }
            }
        }
    }

    [Fact]
    public void AnInBoundsRegionStaysInBoundsAfterAnyEdit()
    {
        foreach (var duration in Durations)
        {
            foreach (var subject in InBoundsRegionsFor(duration))
            {
                foreach (var time in Times)
                {
                    AssertInBounds(ClipModel.ResizeRegionStart(subject, time, duration), duration, $"ResizeRegionStart({subject.Id}, {time}, {duration})");
                    AssertInBounds(ClipModel.ResizeRegionEnd(subject, time, duration), duration, $"ResizeRegionEnd({subject.Id}, {time}, {duration})");
                    AssertInBounds(ClipModel.MoveRegionBy(subject, time, duration), duration, $"MoveRegionBy({subject.Id}, {time}, {duration})");
                }
            }
        }
    }

    [Fact]
    public void NormalizeEitherRefusesOrReturnsASpanInsideTheMedia()
    {
        foreach (var duration in Durations.Append(double.NaN).Append(double.PositiveInfinity))
        {
            foreach (var start in Times)
            {
                foreach (var end in Times)
                {
                    if (ClipModel.NormalizeRegionBounds(start, end, duration) is { } bounds)
                        AssertInBounds(Region("n", bounds.Start, bounds.End), duration, $"NormalizeRegionBounds({start}, {end}, {duration})");
                }
            }
        }
    }

    [Fact]
    public void DefaultSegmentFitsInsideShortMedia()
    {
        foreach (var duration in Durations)
        {
            foreach (var cursor in Times)
            {
                var proposal = ClipModel.BuildDefaultRegion(cursor, duration, "d");
                if (duration >= ClipModel.MinRegionSeconds)
                {
                    AssertInBounds(proposal, duration, $"BuildDefaultRegion({cursor}, {duration})");
                    Assert.Equal(Math.Min(ClipModel.DefaultRegionSeconds, duration), proposal.End - proposal.Start, 9);
                }
                else
                {
                    Assert.Equal(Region("d", 0, 0), proposal);
                }
            }
        }
    }

    [Fact]
    public void EverySegmentThatReachesAPayloadIsInsideTheMedia()
    {
        foreach (var duration in Durations)
        {
            var payload = ClipModel.BuildCombineClipPayload(AdversarialRegions, SessionItem, duration, "c1", "X");
            if (payload is null)
            {
                Assert.True(duration < ClipModel.MinRegionSeconds);
                continue;
            }
            Assert.NotEmpty(payload.Segments);
            foreach (var segment in payload.Segments)
                AssertInBounds(Region("s", segment.StartTime, segment.EndTime), duration, $"combine segment (duration {duration})");
            Assert.Equal(payload.Segments[0].StartTime, payload.StartTime);
            Assert.Equal(payload.Segments[^1].EndTime, payload.EndTime);
            AssertInBounds(Region("p", payload.StartTime, payload.EndTime), duration, "combine span");

            foreach (var subject in AdversarialRegions)
            {
                if (ClipModel.BuildRegionClipPayload(subject, SessionItem, duration, "c2", "X", ClipMode.Separate) is not { } single)
                    continue;
                var segment = Assert.Single(single.Segments);
                AssertInBounds(Region("s", segment.StartTime, segment.EndTime), duration, $"separate segment {subject.Id} (duration {duration})");
            }
        }
    }

    [Fact]
    public void ClampTimeNeverLeavesTheMedia()
    {
        foreach (var duration in Durations.Append(double.NaN).Append(double.PositiveInfinity))
        {
            foreach (var time in Times)
            {
                var clamped = ClipModel.ClampTime(time, duration);
                Assert.True(double.IsFinite(clamped));
                Assert.True(clamped >= 0);
                Assert.True(clamped <= (double.IsFinite(duration) ? Math.Max(0, duration) : 0));
            }
        }
    }

    // ---- A duration that was a placeholder ----

    [Fact]
    public void AStaleOversizedRegionIsNotEditedIntoAnother()
    {
        var stale = Region("stale", 200, 300);
        Assert.Equal(stale, ClipModel.ResizeRegionStart(stale, 50, 100));
        Assert.Equal(stale, ClipModel.ResizeRegionEnd(stale, 50, 100));
        Assert.Equal(stale, ClipModel.MoveRegionBy(stale, -5, 100));
        Assert.Null(ClipModel.ReconcileRegion(stale, 100));
        Assert.Empty(ClipModel.RegionsToSegments([stale], 100));
    }

    [Fact]
    public void ARegionStraddlingTheRealEndIsTruncated()
    {
        var straddling = Region("s", 90, 400);
        Assert.Equal(Region("s", 95, 100), ClipModel.ResizeRegionStart(straddling, 95, 100));
        Assert.Equal([(90, 100)], Spans(ClipModel.RegionsToSegments([straddling], 100)));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-10)]
    public void ADurationThatIsNotANumberRefusesEveryEdit(double duration)
    {
        Assert.Null(ClipModel.NormalizeRegionBounds(10, 20, duration));
        Assert.Equal(Region("a", 10, 20), ClipModel.ResizeRegionStart(Region("a", 10, 20), 15, duration));
        Assert.Equal(Region("a", 10, 20), ClipModel.ResizeRegionEnd(Region("a", 10, 20), 15, duration));
        Assert.Equal(Region("a", 10, 20), ClipModel.MoveRegionBy(Region("a", 10, 20), 5, duration));
        Assert.Empty(ClipModel.RegionsToSegments([Region("a", 10, 20)], duration));
        Assert.Null(ClipModel.BuildCombineClipPayload([Region("a", 10, 20)], SessionItem, duration, "c", "X"));
    }

    // ---- Reconciling against a shorter real duration ----

    [Fact]
    public void ReconcileKeepsAFittingRegionByIdentity()
    {
        var fits = Region("a", 10, 20);
        Assert.Same(fits, ClipModel.ReconcileRegion(fits, 100));
        IReadOnlyList<TimelineRegion> list = [Region("a", 10, 20), Region("b", 40, 50)];
        Assert.Same(list, ClipModel.ReconcileRegions(list, 100));
    }

    [Fact]
    public void ReconcileTruncatesARegionStraddlingTheEnd() =>
        Assert.Equal(Region("a", 5, 8), ClipModel.ReconcileRegion(Region("a", 5, 20), 8));

    [Fact]
    public void ReconcileDropsARegionBeyondTheEnd()
    {
        Assert.Null(ClipModel.ReconcileRegion(Region("a", 37, 47), 8));
        Assert.Null(ClipModel.ReconcileRegion(Region("a", 8, 20), 8));
        Assert.Null(ClipModel.ReconcileRegion(Region("a", 7.9, 20), 8));
    }

    [Fact]
    public void ReconcileListKeepsOrderAndDropsWhatCannotFit() =>
        Assert.Equal([Region("a", 1, 3), Region("c", 5, 8)],
            ClipModel.ReconcileRegions([Region("a", 1, 3), Region("b", 37, 47), Region("c", 5, 20)], 8));

    [Theory]
    [InlineData(0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ReconcileDropsEverythingWithNoUsableDuration(double duration) =>
        Assert.Empty(ClipModel.ReconcileRegions([Region("a", 1, 3)], duration));

    [Fact]
    public void ReconcileIsIdempotent()
    {
        var once = ClipModel.ReconcileRegions([Region("a", 5, 20), Region("b", 37, 47)], 8);
        Assert.Same(once, ClipModel.ReconcileRegions(once, 8));
    }

    // ---- Which duration is authoritative ----

    [Fact]
    public void ClipBoundsPreferTheMedia()
    {
        Assert.Equal(new ClipBounds(8, true), ClipModel.ResolveClipBounds(8, 100));
        Assert.Equal(new ClipBounds(140, true), ClipModel.ResolveClipBounds(140, 100));
    }

    [Fact]
    public void ClipBoundsFallBackToTheMetadata()
    {
        Assert.Equal(new ClipBounds(100, false), ClipModel.ResolveClipBounds(null, 100));
        Assert.Equal(new ClipBounds(100, false), ClipModel.ResolveClipBounds(double.NaN, 100));
        Assert.Equal(new ClipBounds(100, false), ClipModel.ResolveClipBounds(double.PositiveInfinity, 100));
    }

    [Fact]
    public void ClipBoundsAnswerNothingKnownRatherThanAPlaceholder()
    {
        Assert.Equal(new ClipBounds(0, false), ClipModel.ResolveClipBounds(null, null));
        Assert.Equal(new ClipBounds(0, false), ClipModel.ResolveClipBounds(null, 0));
        Assert.Equal(new ClipBounds(0, false), ClipModel.ResolveClipBounds(0, null));
    }

    [Fact]
    public void MarkableDurationIsTheMeasuredLengthOnly()
    {
        Assert.Equal(9.13, ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(9.13, 100)));
        Assert.Equal(140, ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(140, 100)));
        Assert.Equal(0, ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(null, 100)));
        Assert.Equal(0, ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(double.NaN, 100)));
        Assert.Equal(0, ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(double.PositiveInfinity, 100)));
        Assert.Equal(0, ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(null, null)));
    }

    [Fact]
    public void NoMarkingGestureReachesPastAnUnmeasuredLength()
    {
        var bound = ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(null, 100));
        var proposal = ClipModel.BuildDefaultRegion(95, bound, "r1");
        Assert.True(proposal.End - proposal.Start < ClipModel.MinRegionSeconds);
        Assert.True(proposal.End <= 9.13);
        Assert.Null(ClipModel.NormalizeRegionBounds(proposal.Start, proposal.End, bound));
        Assert.Null(ClipModel.NormalizeRegionBounds(90, 100, bound));
        Assert.Equal(0, ClipModel.ClampTime(95, bound));
        Assert.Null(ClipModel.ReconcileRegion(Region("r1", 90, 100), bound));
        Assert.Empty(ClipModel.RegionsToSegments([Region("r1", 90, 100)], bound));
    }

    [Fact]
    public void GesturesAreBoundedByTheMeasuredLength()
    {
        var bound = ClipModel.MarkableDuration(ClipModel.ResolveClipBounds(9.13, 100));
        Assert.Equal(Region("r1", 0, 9.13), ClipModel.BuildDefaultRegion(95, bound, "r1"));
        Assert.Null(ClipModel.NormalizeRegionBounds(90, 100, bound));
        Assert.Equal((5, 9.13), ClipModel.NormalizeRegionBounds(5, 100, bound));
    }

    private static IEnumerable<TimelineRegion> InBoundsRegionsFor(double duration) =>
        new[]
        {
            Region("whole", 0, duration),
            Region("head", 0, ClipModel.MinRegionSeconds),
            Region("tail", duration - ClipModel.MinRegionSeconds, duration),
            Region("middle", duration / 4, duration / 2),
        }.Where(candidate => candidate.Start >= 0 && candidate.End <= duration
            && candidate.End - candidate.Start >= ClipModel.MinRegionSeconds);

    private static void AssertInBounds(TimelineRegion subject, double duration, string label)
    {
        var detail = $"{label} -> [{subject.Start}, {subject.End}] within [0, {duration}]";
        Assert.True(double.IsFinite(subject.Start), detail);
        Assert.True(double.IsFinite(subject.End), detail);
        Assert.True(subject.Start >= 0, detail);
        Assert.True(subject.End <= duration, detail);
        Assert.True(subject.End - subject.Start >= ClipModel.MinRegionSeconds - Epsilon, detail);
    }
}

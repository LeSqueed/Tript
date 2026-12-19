// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Player.Model;
using Xunit;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests;

// clipLoop.test.ts, plus RegionLooper, which runs the loop decision against every engine sample.
public sealed class ClipLoopTests
{
    [Fact]
    public void DoesNotLoopWhilePaused() =>
        AssertNoLoop(ClipLoop.Decide(30, 20, false, [Region("r1", 10, 50)], "r1"));

    [Fact]
    public void DoesNotLoopWithNoSelection() =>
        AssertNoLoop(ClipLoop.Decide(30, 20, true, [Region("r1", 10, 50)], null));

    [Fact]
    public void DoesNotLoopInsideASegmentThatIsNotSelected() =>
        AssertNoLoop(ClipLoop.Decide(65, 64, true, [Region("r1", 10, 50), Region("r2", 60, 70)], "r1"));

    [Fact]
    public void DoesNotLoopWhenTheSelectedSegmentIsGone() =>
        AssertNoLoop(ClipLoop.Decide(30, 20, true, [Region("r1", 10, 50)], "gone"));

    [Fact]
    public void InsideTheSelectedSegmentPlaysNormally()
    {
        var (region, loopBack) = ClipLoop.Decide(30, 20, true, [Region("r1", 10, 50)], "r1");
        Assert.Equal(Region("r1", 10, 50), region);
        Assert.False(loopBack);
    }

    [Fact]
    public void CrossingTheEndLoopsBack()
    {
        var (region, loopBack) = ClipLoop.Decide(50, 49, true, [Region("r1", 10, 50)], "r1");
        Assert.Equal(Region("r1", 10, 50), region);
        Assert.True(loopBack);
    }

    [Fact]
    public void ASeekPastTheEndResumesNormalPlayback() =>
        AssertNoLoop(ClipLoop.Decide(51, 45, true, [Region("r1", 10, 50)], "r1"));

    [Fact]
    public void BeforeTheStartResumesNormalPlayback() =>
        AssertNoLoop(ClipLoop.Decide(5, 4, true, [Region("r1", 10, 50)], "r1"));

    [Fact]
    public void AJumpLandingExactlyOnTheEndDoesNotLoop() =>
        Assert.False(ClipLoop.Decide(50, 10, true, [Region("r1", 10, 50)], "r1").ShouldLoopBack);

    [Fact]
    public void EndDraggedBeforeThePlayheadLoopsBack() =>
        Assert.Equal(37, ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 37, 44), 46));

    [Fact]
    public void EndDraggedLaterLeavesThePlayhead() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 37, 54), 42));

    [Fact]
    public void StartDraggedPastThePlayheadBringsIt() =>
        Assert.Equal(44, ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 44, 47), 42));

    [Fact]
    public void StartDraggedEarlierLeavesThePlayhead() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 20, 47), 42));

    [Fact]
    public void StartDraggedLaterButBehindThePlayheadLeavesIt() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 40, 47), 42));

    [Fact]
    public void StartDraggedOntoThePlayheadDoesNotMoveIt() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 42, 47), 42));

    [Fact]
    public void UnmovedBoundsProduceNoSeek() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 37, 47), 42));

    [Fact]
    public void DeselectingNeverSeeks() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), null, 42));

    [Fact]
    public void SelectionMovingToAnotherSegmentNeverSeeks() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r2", 10, 20), 42));

    [Fact]
    public void TheFirstEvaluationOnlyBaselines() =>
        Assert.Null(ClipLoop.EditSeek(null, Region("r1", 37, 47), 42));

    [Fact]
    public void AnEditToASegmentThePlayheadLeftNeverPullsItIn()
    {
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 37, 44), 90));
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 44, 47), 10));
    }

    [Fact]
    public void SlidingTheSegmentForwardPastThePlayheadLeavesIt() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 43, 53), 42));

    [Fact]
    public void SlidingTheSegmentBehindThePlayheadClosesTheLoop() =>
        Assert.Equal(20, ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 20, 30), 42));

    [Fact]
    public void ASubMillisecondWobbleIsNotAnEdit() =>
        Assert.Null(ClipLoop.EditSeek(Region("r1", 37, 47), Region("r1", 37.00001, 47), 37.000005));

    [Fact]
    public void LooperSeeksBackWhenPlaybackCrossesTheSelectedEnd()
    {
        var looper = new RegionLooper();
        looper.SetRegions([Region("r1", 10, 50)], "r1");
        Assert.Null(looper.Observe(49.9, true));
        Assert.Equal(10, looper.Observe(50.02, true));
        // The loop-back is the new baseline, so the next sample near the start is ordinary playback.
        Assert.Null(looper.Observe(10.02, true));
    }

    [Fact]
    public void LooperNeedsAPreviousSampleAndForgetsItOnReset()
    {
        var looper = new RegionLooper();
        looper.SetRegions([Region("r1", 10, 50)], "r1");
        Assert.Null(looper.Observe(50.02, true));
        looper.Observe(49.9, true);
        looper.Reset();
        Assert.Null(looper.Observe(50.02, true));
    }

    [Fact]
    public void LooperDoesNotLoopWhilePausedOrUnselected()
    {
        var looper = new RegionLooper();
        looper.SetRegions([Region("r1", 10, 50)], "r1");
        looper.Observe(49.9, false);
        Assert.Null(looper.Observe(50.02, false));
        looper.SetRegions([Region("r1", 10, 50)], null);
        looper.Observe(49.9, true);
        Assert.Null(looper.Observe(50.02, true));
    }

    private static void AssertNoLoop((TimelineRegion? Region, bool ShouldLoopBack) decision)
    {
        Assert.Null(decision.Region);
        Assert.False(decision.ShouldLoopBack);
    }
}

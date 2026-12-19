// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Player.Model;
using Xunit;

namespace Tript.Desktop.Tests;

// timelineModel.test.ts, plus useTimelineWindow's follow/reset behaviour.
public sealed class TimelineModelTests
{
    private const double Left = 10;
    private const double Width = 100;

    [Fact]
    public void ZoomCentresOnTheFocus() =>
        Assert.Equal(new TimelineWindow(20, 60), TimelineModel.Zoom(50, 60, 120));

    [Fact]
    public void ZoomClampsAtTheStart() =>
        Assert.Equal(new TimelineWindow(0, 60), TimelineModel.Zoom(5, 60, 120));

    [Fact]
    public void ZoomClampsAtTheEnd() =>
        Assert.Equal(new TimelineWindow(60, 60), TimelineModel.Zoom(118, 60, 120));

    [Fact]
    public void ZoomNeverExceedsTheSession() =>
        Assert.Equal(new TimelineWindow(0, 120), TimelineModel.Zoom(60, 500, 120));

    [Fact]
    public void ZoomNeverShrinksBelowTheMinimum() =>
        Assert.Equal(new TimelineWindow(59.5, TimelineModel.MinWindowSeconds), TimelineModel.Zoom(60, 0.2, 120));

    [Fact]
    public void ZoomOutAtTheEdgeKeepsThePlayheadInside() =>
        Assert.Equal(0, TimelineModel.Zoom(0, 60, 120).Start);

    [Fact]
    public void ZoomWithNoDurationIsEmpty() =>
        Assert.Equal(new TimelineWindow(0, 0), TimelineModel.Zoom(10, 60, 0));

    [Fact]
    public void ClampWindowPullsAStaleWindowBackIn() =>
        Assert.Equal(new TimelineWindow(60, 60), TimelineModel.ClampWindow(new TimelineWindow(200, 60), 120));

    [Fact]
    public void ClampWindowShrinksAnOversizedWindow() =>
        Assert.Equal(new TimelineWindow(0, 120), TimelineModel.ClampWindow(new TimelineWindow(10, 500), 120));

    [Fact]
    public void ClampWindowLeavesAValidWindow() =>
        Assert.Equal(new TimelineWindow(30, 60), TimelineModel.ClampWindow(new TimelineWindow(30, 60), 120));

    [Fact]
    public void PanPreservesTheWindowSize() =>
        Assert.Equal(new TimelineWindow(40, 60), TimelineModel.Pan(new TimelineWindow(30, 60), 10, 120));

    [Fact]
    public void PanClampsAtTheStart() =>
        Assert.Equal(new TimelineWindow(0, 60), TimelineModel.Pan(new TimelineWindow(10, 60), -20, 120));

    [Fact]
    public void PanClampsAtTheEnd() =>
        Assert.Equal(new TimelineWindow(60, 60), TimelineModel.Pan(new TimelineWindow(50, 60), 50, 120));

    [Fact]
    public void PositionMapsToTime() =>
        Assert.Equal(40, TimelineModel.PositionToTime(60, Left, Width, 20, 40));

    [Fact]
    public void TimeMapsToPosition() =>
        Assert.Equal(60, TimelineModel.TimeToPosition(40, Left, Width, 20, 40));

    [Fact]
    public void PositionAndTimeRoundTrip()
    {
        var time = TimelineModel.PositionToTime(55, Left, Width, 10, 50);
        Assert.Equal(55, TimelineModel.TimeToPosition(time, Left, Width, 10, 50), 9);
    }

    [Fact]
    public void PositionClampsOutsideTheBar()
    {
        Assert.Equal(20, TimelineModel.PositionToTime(0, Left, Width, 20, 40));
        Assert.Equal(60, TimelineModel.PositionToTime(1000, Left, Width, 20, 40));
    }

    [Theory]
    [InlineData(75, "1:15")]
    [InlineData(3661, "1:01:01")]
    [InlineData(5, "0:05")]
    [InlineData(-3, "0:00")]
    [InlineData(double.NaN, "0:00")]
    public void FormatsTime(double seconds, string expected) =>
        Assert.Equal(expected, TimelineModel.FormatTime(seconds));

    [Theory]
    [InlineData(60, 10)]
    [InlineData(120, 30)]
    public void PicksASensibleTickInterval(double window, double interval) =>
        Assert.Equal(interval, TimelineModel.NiceTickInterval(window));

    [Fact]
    public void RulerTicksFallOnTheIntervalInsideTheWindow() =>
        Assert.Equal([30, 40, 50, 60, 70, 80], TimelineModel.RulerTicks(new TimelineWindow(25, 60)));

    [Fact]
    public void WindowStartsFullyZoomedOutAndFollowsTheDuration()
    {
        var state = new TimelineWindowState();
        state.Reset("a.mp4", 100);
        Assert.Equal(new TimelineWindow(0, 100), state.Window);
        state.Follow("a.mp4", 42, 140);
        Assert.Equal(new TimelineWindow(0, 140), state.Window);
    }

    [Fact]
    public void AnAdjustedWindowKeepsItsSizeAndFollowsThePlayhead()
    {
        var state = new TimelineWindowState();
        state.Reset("a.mp4", 100);
        state.Adjust(new TimelineWindow(0, 20));
        state.Follow("a.mp4", 50, 100);
        Assert.Equal(new TimelineWindow(40, 20), state.Window);
        // The real duration arriving keeps the user's zoom.
        state.Follow("a.mp4", 50, 140);
        Assert.Equal(new TimelineWindow(40, 20), state.Window);
    }

    [Fact]
    public void AnotherItemResetsTheWindow()
    {
        var state = new TimelineWindowState();
        state.Reset("a.mp4", 100);
        state.Adjust(new TimelineWindow(10, 20));
        state.Follow("b.mp4", 50, 80);
        Assert.Equal(new TimelineWindow(0, 80), state.Window);
        state.Follow("b.mp4", 60, 80);
        Assert.Equal(new TimelineWindow(0, 80), state.Window);
    }
}

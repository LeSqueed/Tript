// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Player;
using Xunit;

namespace Tript.Desktop.Tests;

public sealed class FrameHandoffTests
{
    private sealed class Slot(string name)
    {
        public override string ToString() => name;
    }

    private readonly FrameHandoff<Slot> _handoff = new();
    private readonly Slot[] _ring = [new("a"), new("b"), new("c")];

    private Slot Produce()
    {
        var slot = _handoff.BeginDraw(_ring)!;
        _handoff.EndDraw(slot);
        return slot;
    }

    [Fact]
    public void NothingIsShownBeforeAFrameArrives() => Assert.Null(_handoff.Show());

    [Fact]
    public void AnOfferedFrameIsShownAndStaysShown()
    {
        var first = Produce();

        Assert.True(_handoff.Offer(first));
        Assert.Same(first, _handoff.Show());
        Assert.Same(first, _handoff.Show());
    }

    [Fact]
    public void TheProducerNeverDrawsIntoTheShownOrQueuedFrame()
    {
        for (var frame = 0; frame < 20; frame++)
        {
            var shown = Produce();
            _handoff.Offer(shown);
            _handoff.Show();
            var queued = Produce();
            _handoff.Offer(queued);

            var next = _handoff.BeginDraw(_ring);

            Assert.NotNull(next);
            Assert.NotSame(shown, next);
            Assert.NotSame(queued, next);
            _handoff.EndDraw(next);
            _handoff.Offer(next);
            _handoff.Show();
        }
    }

    [Fact]
    public void ALateAnnouncementOfAnOlderFrameIsIgnored()
    {
        var older = Produce();
        var newer = Produce();

        Assert.True(_handoff.Offer(newer));
        Assert.False(_handoff.Offer(older));
        Assert.Same(newer, _handoff.Show());
        Assert.False(_handoff.Offer(older));
    }

    [Fact]
    public void ASlotBeingDrawnAgainIsNotQueued()
    {
        var first = Produce();
        var second = Produce();
        var third = Produce();
        Assert.True(_handoff.Offer(third));
        Assert.Same(third, _handoff.Show());

        // The announcement of first is late: the producer has taken that slot for a new frame.
        var redrawing = _handoff.BeginDraw(_ring);
        Assert.Same(first, redrawing);
        Assert.False(_handoff.Offer(first));

        _handoff.EndDraw(first);
        Assert.True(_handoff.Offer(first));
        Assert.Same(first, _handoff.Show());
        Assert.False(_handoff.Offer(second));
    }

    [Fact]
    public void ACancelledDrawFreesTheSlot()
    {
        var slot = _handoff.BeginDraw(_ring)!;
        _handoff.CancelDraw();

        Assert.False(_handoff.Offer(slot));
        Assert.Same(slot, _handoff.BeginDraw(_ring));
    }

    [Fact]
    public void AReplacedRingKeepsItsShownFrameUntilTheNewRingDelivers()
    {
        var old = Produce();
        _handoff.Offer(old);
        _handoff.Show();
        var queuedOld = Produce();
        _handoff.Offer(queuedOld);

        _handoff.Forget(_ring);
        Assert.Same(old, _handoff.Show());
        Assert.False(_handoff.Offer(queuedOld));

        Slot[] ring = [new("d"), new("e"), new("f")];
        var fresh = _handoff.BeginDraw(ring)!;
        _handoff.EndDraw(fresh);
        Assert.True(_handoff.Offer(fresh));
        Assert.Same(fresh, _handoff.Show());
        Assert.False(_handoff.IsShown(old));
    }
}

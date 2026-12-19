// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Toasts;
using Xunit;

namespace Tript.Desktop.Tests.Toasts;

// toastModel.test.ts.
public sealed class ToastModelTests
{
    private int _nextId = 1;

    private List<ToastItem> Push(IReadOnlyList<ToastItem> items, string message = "a message", string? key = null) =>
        ToastModel.Push(items, new ToastSpec { Kind = ToastKind.Info, Message = message, Duration = 0, Key = key }, _nextId++);

    private List<ToastItem> StackOf(int count)
    {
        List<ToastItem> items = [];
        for (var i = 0; i < count; i++)
            items = Push(items, $"toast {i + 1}");
        return items;
    }

    private List<ToastItem> Timed() =>
        ToastModel.Push([], new ToastSpec { Kind = ToastKind.Info, Message = new string('x', 100) }, _nextId++);

    private static int CountIn(IEnumerable<ToastItem> items, ToastState state) => items.Count(toast => toast.State == state);

    // ---- readingDuration ----

    [Fact]
    public void ReadsAt60MsPerCharacterOfVisibleText() =>
        Assert.Equal(6000, ToastModel.ReadingDuration(null, new string('x', 100), null));

    [Fact]
    public void CountsTheTitleAndTheNoteAsWellSpacesBetweenThePartsIncluded() =>
        Assert.Equal((50 + 1 + 50 + 1 + 50) * 60, ToastModel.ReadingDuration(new string('t', 50), new string('m', 50), new string('n', 50)));

    [Fact]
    public void NeverReadsShorterThanTheMinimum() =>
        Assert.Equal(ToastModel.MinReadingMs, ToastModel.ReadingDuration(null, "hi", null));

    [Fact]
    public void NeverReadsLongerThanTheMaximum() =>
        Assert.Equal(ToastModel.MaxReadingMs, ToastModel.ReadingDuration(null, new string('x', 1000), null));

    // ---- pushToast ----

    [Fact]
    public void AppendsANewToast()
    {
        var items = Push([], "first");
        Assert.Equal(ToastState.Visible, Assert.Single(items).State);
    }

    [Fact]
    public void DerivesTheClockFromReadingTimeWhenNoDurationIsGiven() => Assert.Equal(6000, Timed()[0].Duration);

    [Fact]
    public void KeepsAnExplicitDurationAndTreatsZeroAsPermanent()
    {
        var message = new string('x', 100);
        Assert.Equal(2500, ToastModel.Push([], new ToastSpec { Kind = ToastKind.Info, Message = message, Duration = 2500 }, _nextId++)[0].Duration);
        Assert.Equal(0, ToastModel.Push([], new ToastSpec { Kind = ToastKind.Info, Message = message, Duration = 0 }, _nextId++)[0].Duration);
    }

    [Fact]
    public void CapsTheStackAndQueuesWhatDoesNotFit()
    {
        var items = StackOf(ToastModel.MaxVisible + 2);
        Assert.Equal(ToastModel.MaxVisible, CountIn(items, ToastState.Visible));
        Assert.Equal(2, CountIn(items, ToastState.Waiting));
        Assert.Equal($"toast {ToastModel.MaxVisible + 1}", items[ToastModel.MaxVisible].Message);
    }

    [Fact]
    public void ReplacesAKeyedToastInPlace()
    {
        var items = Push(Push([], "first", "a"), "second", "b");
        var replaced = Push(items, "replaced", "a");
        Assert.Equal(2, replaced.Count);
        Assert.Equal("replaced", replaced[0].Message);
        Assert.NotEqual(items[0].Id, replaced[0].Id);
        Assert.Equal("second", replaced[1].Message);
        Assert.False(replaced[0].Held);
    }

    [Fact]
    public void RevivesAKeyedToastThatIsFinishingItsExitRatherThanStackingASecondCopy()
    {
        var leaving = ToastModel.DismissKey(Push([], "first", "a"), "a");
        Assert.Equal(ToastState.Leaving, leaving[0].State);
        var revived = Push(leaving, "back", "a");
        var toast = Assert.Single(revived);
        Assert.Equal(ToastState.Visible, toast.State);
        Assert.Equal("back", toast.Message);
    }

    [Fact]
    public void KeepsAReplacedQueuedToastWaitingWhenTheStackIsFull()
    {
        var items = Push(StackOf(ToastModel.MaxVisible), "waiting", "queued");
        var replaced = Push(items, "still waiting", "queued");
        Assert.Equal(ToastModel.MaxVisible, CountIn(replaced, ToastState.Visible));
        Assert.Equal(ToastState.Waiting, replaced.Single(toast => toast.Key == "queued").State);
    }

    // ---- Dismissal ----

    [Fact]
    public void TakesAVisibleToastIntoItsExit()
    {
        var items = Push([], "bye");
        Assert.Equal(ToastState.Leaving, ToastModel.DismissItem(items, items[0].Id)[0].State);
    }

    [Fact]
    public void DropsAQueuedToastWithoutItEverRendering()
    {
        var items = StackOf(ToastModel.MaxVisible);
        var id = _nextId++;
        items = ToastModel.Push(items, new ToastSpec { Kind = ToastKind.Info, Message = "overflow", Duration = 0 }, id);
        Assert.Equal(1, CountIn(items, ToastState.Waiting));
        Assert.Equal(ToastModel.MaxVisible, ToastModel.DismissItem(items, id).Count);
    }

    [Fact]
    public void DismissesByKey()
    {
        var items = Push([], "bye", "k");
        Assert.Equal(ToastState.Leaving, ToastModel.DismissKey(items, "k")[0].State);
        Assert.Equal(items, ToastModel.DismissKey(items, "other"));
    }

    // ---- The timer and the pointer ----

    [Fact]
    public void ExpiresAVisibleToastWhenItsTimeIsUp()
    {
        var items = Timed();
        Assert.Equal(ToastState.Leaving, ToastModel.Expire(items, items[0].Id, false)[0].State);
    }

    [Fact]
    public void HoldsAnExpiringToastWhileThePointerIsOverIt()
    {
        var items = Timed();
        var held = ToastModel.Expire(items, items[0].Id, true);
        Assert.Equal(ToastState.Visible, held[0].State);
        Assert.True(held[0].Held);
    }

    [Fact]
    public void ReleasesAHeldToastIntoItsExitOnceThePointerIsGone()
    {
        var items = Timed();
        var held = ToastModel.Expire(items, items[0].Id, true);
        Assert.Equal(ToastState.Leaving, ToastModel.Release(held, held[0].Id)[0].State);
    }

    [Fact]
    public void IgnoresAReleaseForAToastWhoseTimeNeverRanOut()
    {
        var items = Timed();
        Assert.Equal(items, ToastModel.Release(items, items[0].Id));
    }

    // ---- Removal ----

    [Fact]
    public void RemovesTheFinishedToastAndPromotesTheQueueIntoItsSlot()
    {
        var before = StackOf(ToastModel.MaxVisible + 1);
        var items = ToastModel.Remove(before, before[0].Id);
        Assert.Equal(ToastModel.MaxVisible, items.Count);
        Assert.Equal(ToastModel.MaxVisible, CountIn(items, ToastState.Visible));
        Assert.Equal(0, CountIn(items, ToastState.Waiting));
        Assert.Equal("toast 2", items[0].Message);
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Toasts;
using Xunit;

namespace Tript.Desktop.Tests.Toasts;

// ToastProvider.test.tsx against the host view model and a manual clock. Rendered is what the web
// test finds by role. The focus-hold case is view behaviour and is not ported.
public sealed class ToastHostViewModelTests
{
    private readonly ManualTimers _timers = new();
    private readonly ToastHostViewModel _host;

    public ToastHostViewModelTests() => _host = new ToastHostViewModel(_timers);

    private static ToastSpec Info(string message, int? duration = 0, string? key = null) =>
        new() { Kind = ToastKind.Info, Message = message, Duration = duration, Key = key };

    private string[] Messages() => _host.Rendered.Select(toast => toast.Message).ToArray();

    [Fact]
    public void RendersNoStackUntilSomethingIsPushed() => Assert.Empty(_host.Rendered);

    [Fact]
    public void ShowsAPushedToast()
    {
        _host.Push(Info("Saved."));
        Assert.Equal(["Saved."], Messages());
    }

    [Fact]
    public void ReadsATimedToastAt60MsPerCharacterThenTakesItDownOnItsOwn()
    {
        _host.Push(Info(new string('x', 100), duration: null));
        var toast = Assert.Single(_host.Rendered);

        _timers.Advance(5999);
        Assert.Same(toast, Assert.Single(_host.Rendered));
        Assert.False(toast.Leaving);

        _timers.Advance(1);
        Assert.Same(toast, Assert.Single(_host.Rendered));
        Assert.True(toast.Leaving);

        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void KeepsAPermanentToastUntilItIsDismissed()
    {
        _host.Push(Info("Still here."));
        _timers.Advance(120_000);
        Assert.Equal(["Still here."], Messages());

        _host.Rendered[0].DismissCommand.Execute(null);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void FiresTheToastOnDismissWhenTheUserClosesItAndNotWhenItTimesOut()
    {
        var dismissed = 0;
        _host.Push(Info("Mine.") with { OnDismiss = () => dismissed++ });
        _host.Rendered[0].DismissCommand.Execute(null);
        _timers.Advance(200);
        Assert.Equal(1, dismissed);

        _host.Push(Info("Timed.", duration: null) with { OnDismiss = () => dismissed++ });
        _timers.Advance(20_000);
        Assert.Equal(1, dismissed);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void HoldsATimedToastWhileThePointerIsOverItAndLetsItGoOnceThePointerLeaves()
    {
        _host.Push(Info("Hover me.", 2000));
        var toast = _host.Rendered[0];

        toast.Hover(true);
        _timers.Advance(2000);
        Assert.False(toast.Leaving);

        toast.Hover(false);
        _timers.Advance(399);
        Assert.False(toast.Leaving);

        _timers.Advance(1);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void LetsThePointerMoveBackWithinTheGrace()
    {
        _host.Push(Info("Come back.", 2000));
        var toast = _host.Rendered[0];

        toast.Hover(true);
        _timers.Advance(2000);
        toast.Hover(false);
        _timers.Advance(100);
        toast.Hover(true);

        _timers.Advance(4000);
        Assert.Same(toast, Assert.Single(_host.Rendered));
        Assert.False(toast.Leaving);

        toast.Hover(false);
        _timers.Advance(400);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void KeepsFourToastsUpAndQueuesTheFifthUntilASlotOpens()
    {
        var first = _host.Push(Info("one"));
        _host.Push(Info("two"));
        _host.Push(Info("three"));
        _host.Push(Info("four"));
        _host.Push(Info("five"));

        Assert.DoesNotContain("five", Messages());
        Assert.Contains("one", Messages());

        _host.DismissSelf(first);
        _timers.Advance(200);
        Assert.Contains("five", Messages());
    }

    [Fact]
    public void ReplacesAKeyedToastInPlaceInsteadOfStackingASecondCopy()
    {
        _host.Push(Info("first", key: "a"));
        _host.Push(Info("second", key: "a"));
        Assert.Equal(["second"], Messages());
    }

    [Fact]
    public void RestartsTheClockWhenAReplacementChangesTheMessage()
    {
        _host.Push(Info(new string('x', 100), duration: null, key: "a"));
        _timers.Advance(5000);
        _host.Push(Info("short", duration: null, key: "a"));

        _timers.Advance(1001 + 200);
        Assert.Equal(["short"], Messages());

        _timers.Advance(9000 - 6201);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void RestartsTheClockWhenAReplacementHasTheSameDuration()
    {
        _host.Push(Info("first", 4000, "a"));
        _timers.Advance(3500);
        _host.Push(Info("second", 4000, "a"));

        _timers.Advance(700);
        Assert.Equal(["second"], Messages());
        _timers.Advance(3300);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void RevivesAKeyedToastThatIsMidExitWhenTheBackendPushesItAgain()
    {
        _host.Push(Info("bye", key: "a"));
        _host.Dismiss("a");
        Assert.Equal(["bye"], Messages());

        _host.Push(Info("back", key: "a"));
        _timers.Advance(200);
        Assert.Equal(["back"], Messages());
        Assert.False(_host.Rendered[0].Leaving);
    }

    [Fact]
    public void DrawsTheCountdownRingOnTimedToastsOnly()
    {
        _host.Push(Info("permanent"));
        _host.Push(Info("timed", duration: null));
        Assert.Equal([false, true], _host.Rendered.Select(toast => toast.HasTimer));
    }

    [Fact]
    public void RendersActionsAndRunsTheirCallbacks()
    {
        var clicks = 0;
        _host.Push(Info("Do something?") with { Actions = [new ToastAction("Do it", () => clicks++)] });
        var action = Assert.Single(_host.Rendered[0].Actions);
        Assert.Equal("Do it", action.Label);
        action.Command.Execute(null);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void MarksErrorsAsAlertsAndEverythingElseAsStatuses()
    {
        _host.Push(new ToastSpec { Kind = ToastKind.Error, Message = "It failed.", Duration = 0 });
        _host.Push(new ToastSpec { Kind = ToastKind.Warning, Message = "Careful.", Duration = 0 });
        Assert.Equal([true, false], _host.Rendered.Select(toast => toast.IsError));
        Assert.True(_host.Rendered[1].IsWarning);
    }

    [Fact]
    public void ShowsANoteUnderTheMessage()
    {
        _host.Push(Info("The action failed.") with { Note = "Could not persist it." });
        Assert.True(_host.Rendered[0].HasNote);
        Assert.Equal("Could not persist it.", _host.Rendered[0].Note);
    }

    [Fact]
    public void LeavesNoTimerRunningOnceEverythingHasGone()
    {
        _host.Push(Info("timed", duration: null));
        _timers.Advance(20_000);
        Assert.Empty(_host.Rendered);
        Assert.Equal(0, _timers.Count);
    }
}

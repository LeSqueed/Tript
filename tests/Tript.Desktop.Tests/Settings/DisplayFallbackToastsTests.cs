// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Toasts;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.Settings;

// toasts/DisplayFallbackToasts.test.tsx: AppToasts' pinned warning while the chosen monitor is missing.
public sealed class DisplayFallbackToastsTests
{
    private static readonly object Warning = new
    {
        requestedId = "monitor-gone",
        requestedLabel = "DP-3",
        usingId = "monitor-1",
        usingLabel = "DP-1",
    };

    private readonly ManualTimers _timers = new();
    private readonly ToastHostViewModel _host;
    private readonly AppToasts _toasts;

    public DisplayFallbackToastsTests()
    {
        _host = new ToastHostViewModel(_timers);
        _toasts = new AppToasts(_host, (_, _) => { }, _ => { }, () => { }, () => "request");
    }

    private void EmitSettings(object content) => _toasts.OnReceived("settings", Json(content));

    private ToastViewModel? Toast() => _host.Rendered.SingleOrDefault(toast => toast.TestId == "display-fallback-banner" && !toast.Leaving);

    [Fact]
    public void RendersNothingUntilAPushCarriesAWarning()
    {
        Assert.Null(Toast());
        EmitSettings(new { settings = new { } });
        Assert.Null(Toast());
    }

    [Fact]
    public void NamesTheMissingMonitorAndTheOneBeingUsedInstead()
    {
        EmitSettings(new { settings = new { }, displayFallbackWarning = Warning });

        var toast = Assert.IsType<ToastViewModel>(Toast());
        Assert.True(toast.IsWarning);
        Assert.Contains("DP-3", toast.Message);
        Assert.Contains("DP-1", toast.Message);
    }

    [Fact]
    public void StaysPinnedUntilDismissed()
    {
        EmitSettings(new { settings = new { }, displayFallbackWarning = Warning });
        _timers.Advance(60_000);
        Assert.NotNull(Toast());
    }

    [Fact]
    public void StaysDismissedWhileTheSameMonitorIsStillMissing()
    {
        EmitSettings(new { settings = new { }, displayFallbackWarning = Warning });
        Toast()!.DismissCommand.Execute(null);
        _timers.Advance(200);
        Assert.Null(Toast());

        EmitSettings(new { settings = new { }, displayFallbackWarning = Warning });
        Assert.Null(Toast());
    }

    [Fact]
    public void ComesBackForADifferentMonitorAfterADismissal()
    {
        EmitSettings(new { settings = new { }, displayFallbackWarning = Warning });
        Toast()!.DismissCommand.Execute(null);
        _timers.Advance(200);

        EmitSettings(new
        {
            settings = new { },
            displayFallbackWarning = new { requestedId = "monitor-other", requestedLabel = "HDMI-2", usingId = "monitor-1", usingLabel = "DP-1" },
        });

        Assert.Contains("HDMI-2", Toast()?.Message);
    }

    [Fact]
    public void ClearsItselfWhenALaterPushCarriesNoWarning()
    {
        EmitSettings(new { settings = new { }, displayFallbackWarning = Warning });
        EmitSettings(new { settings = new { }, displayFallbackWarning = (object?)null });
        _timers.Advance(200);

        Assert.Empty(_host.Rendered);
    }
}

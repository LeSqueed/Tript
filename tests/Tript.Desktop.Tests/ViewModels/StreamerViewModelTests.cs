// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.Tests.Settings;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.ViewModels;

// StreamerView.test.tsx, plus App.test.tsx's Streamer tab rules.
public sealed class StreamerViewModelTests
{
    private readonly List<(string Method, object? Parameters)> _sent = [];
    private int _ids;

    private StreamerViewModel Render(bool shareEnabled = false, string shareWhen = "WhileObsRuns", string senderName = "Tript")
    {
        var view = new StreamerViewModel((method, parameters) => _sent.Add((method, parameters)), () => $"id-{++_ids}");
        view.Connect();
        view.OnReceived("settings", Json(new
        {
            settings = new { streaming = new { shareEnabled, shareWhen, senderName } },
        }));
        return view;
    }

    private static void PushStatus(StreamerViewModel view, object status) => view.OnReceived("streamerStatus", Json(status));

    private static object Status(string state = "off", bool shareEnabled = false, bool obsRunning = false,
        string? obsVersion = null, string senderName = "Tript", int width = 0, int height = 0, string? adapterName = null,
        bool hookConflictSuspected = false) =>
        new { state, shareEnabled, obsRunning, obsVersion, senderName, width, height, adapterName, hookConflictSuspected };

    private List<JsonObject> Updates => _sent.Where(frame => frame.Method == "UpdateSettings")
        .Select(frame => Assert.IsType<JsonObject>(Assert.IsType<JsonObject>(frame.Parameters)["settings"]))
        .ToList();

    [Fact]
    public void AsksForTheSharingStatusWhenItConnects()
    {
        Render();
        Assert.Contains("GetStreamerStatus", _sent.Select(frame => frame.Method));
        Assert.Contains("ListSettings", _sent.Select(frame => frame.Method));
    }

    [Fact]
    public void TurnsSharingOnThroughTheStreamingSettings()
    {
        var view = Render();
        view.ShareEnabled = true;
        JsonAssert.Equal("""{ "streaming": { "shareEnabled": true } }""", Updates[^1]);
    }

    [Fact]
    public void KeepsTheToggleDisabledUntilTheSettingsArrive()
    {
        var view = new StreamerViewModel((method, parameters) => _sent.Add((method, parameters)));
        Assert.False(view.HasSettings);
        Assert.True(Render().HasSettings);
    }

    [Fact]
    public void OffersTheShareTimingOnlyOnceSharingIsOn()
    {
        Assert.False(Render().ShowShareWhen);

        var view = Render(shareEnabled: true);
        Assert.True(view.ShowShareWhen);
        Assert.True(view.ShareWhileObsRuns);
        view.ChooseShareWhenCommand.Execute("Always");
        JsonAssert.Equal("""{ "streaming": { "shareWhen": "Always" } }""", Updates[^1]);
    }

    [Fact]
    public void ShowsTheLivePictureSizeAndTheObsVersion()
    {
        var view = Render(shareEnabled: true);
        PushStatus(view, Status("live", shareEnabled: true, obsRunning: true, obsVersion: "32.0.1", width: 2560, height: 1440,
            adapterName: "Test GPU"));

        Assert.Equal("Sharing with OBS", view.StatusTitle);
        Assert.Contains("2560 x 1440", view.StatusDetail);
        Assert.Equal("Open, version 32.0.1", view.ObsText);
        Assert.Equal("Test GPU", view.AdapterName);
        Assert.True(view.ShowAdapter);
        Assert.True(view.ToneSuccess);
    }

    [Fact]
    public void FallsBackToTheSettingsUntilTheFirstStatusArrives()
    {
        var off = Render();
        Assert.Equal("Sharing is off", off.StatusTitle);
        Assert.Equal("Not open", off.ObsText);
        Assert.Equal("Tript", off.ShownName);
        Assert.False(off.ShowAdapter);

        var on = Render(shareEnabled: true, senderName: "Mine");
        Assert.Equal("Waiting for OBS", on.StatusTitle);
        Assert.Equal("Mine", on.ShownName);
    }

    [Fact]
    public void OpensTheSpout2PluginPageInABrowserRatherThanInsideTript()
    {
        var view = Render();
        view.OpenSpoutPluginCommand.Execute(null);
        var opened = Assert.Single(_sent, frame => frame.Method == "OpenInBrowser");
        Assert.Equal("https://github.com/Off-World-Live/obs-spout2-plugin",
            Assert.IsType<JsonObject>(opened.Parameters)["url"]!.GetValue<string>());
    }

    [Fact]
    public void WarnsAboutALikelyCaptureConflictUntilSharingIsLive()
    {
        var view = Render();
        PushStatus(view, Status("off", obsRunning: true, hookConflictSuspected: true));
        Assert.True(view.ShowConflict);

        PushStatus(view, Status("live", obsRunning: true, hookConflictSuspected: true, width: 1, height: 1));
        Assert.False(view.ShowConflict);
    }

    [Fact]
    public void KeepsASenderNameObsCannotListFromBeingSaved()
    {
        var view = Render();
        view.SenderName = "Tript é";
        Assert.False(view.SenderNameValid);
        view.CommitSenderName();
        Assert.Equal("Tript", view.SenderName);

        view.SenderName = "Tript Game";
        view.CommitSenderName();
        JsonAssert.Equal("""{ "streaming": { "senderName": "Tript Game" } }""", Assert.Single(Updates));
    }

    [Fact]
    public void KeepsTheTypedSenderNameAcrossItsOwnEchoButTakesAnOutsideChange()
    {
        var view = Render();
        view.SenderName = "Tript Game";
        view.CommitSenderName();
        view.SenderName = "Draft";
        view.OnReceived("settings", Json(new
        {
            cause = "tript:streaming:id-1",
            settings = new { streaming = new { shareEnabled = false, shareWhen = "WhileObsRuns", senderName = "Tript Game" } },
        }));
        Assert.Equal("Draft", view.SenderName);

        view.OnReceived("settings", Json(new
        {
            settings = new { streaming = new { shareEnabled = false, shareWhen = "WhileObsRuns", senderName = "Elsewhere" } },
        }));
        Assert.Equal("Elsewhere", view.SenderName);
    }

    [Fact]
    public void RejectsAnUnknownState()
    {
        Assert.Null(StreamerStatus.Read(Json(new { state = "streaming" })));
        Assert.Null(StreamerStatus.Read(Json(null)));
    }

    [Fact]
    public void FillsFieldsTheBackendLeftOut()
    {
        Assert.Equal(
            new StreamerStatus("waitingForObs", false, false, null, string.Empty, 0, 0, null, false, false, null),
            StreamerStatus.Read(Json(new { state = "waitingForObs" })));
    }
}

// App.tsx: the Streamer tab follows the host's obsSharing capability.
public sealed class StreamerNavigationTests
{
    private readonly FakeBackend _backend = new();
    private readonly MainViewModel _main;

    public StreamerNavigationTests() => _main = new MainViewModel(_backend, new ManualTimers(), () => 0, startClock: false);

    private NavItemViewModel StreamerTab => _main.Navigation.Single(item => item.Title == "Streamer");

    private void PushCapabilities(bool obsSharing) => _backend.Push("settings", new
    {
        settings = new { },
        platformCapabilities = SettingsHarness.Caps(SettingsHarness.WindowsCaps, caps => caps["obsSharing"] = obsSharing),
    });

    [Fact]
    public void OpensAFreshStreamerPageThatAsksForItsStatus()
    {
        StreamerTab.SelectCommand.Execute(null);
        var page = Assert.IsType<StreamerViewModel>(_main.CurrentPage);
        Assert.True(StreamerTab.IsActive);
        Assert.Contains("GetStreamerStatus", _backend.Sent.Select(frame => frame.Method));

        _backend.Push("streamerStatus", new { state = "live", width = 1920, height = 1080 });
        Assert.Equal("Sharing with OBS", page.StatusTitle);

        _main.ShowLibrary();
        StreamerTab.SelectCommand.Execute(null);
        Assert.NotSame(page, _main.CurrentPage);
    }

    [Fact]
    public void HidesTheStreamerTabAndLeavesThePageWhereSharingIsUnavailable()
    {
        Assert.True(StreamerTab.IsVisible);
        _main.ShowStreamer();
        Assert.Equal(AppRoute.Streamer, _main.Route);

        PushCapabilities(obsSharing: false);
        Assert.False(StreamerTab.IsVisible);
        Assert.Equal(AppRoute.Library, _main.Route);

        _main.ShowStreamer();
        Assert.Equal(AppRoute.Library, _main.Route);

        PushCapabilities(obsSharing: true);
        Assert.True(StreamerTab.IsVisible);
    }
}

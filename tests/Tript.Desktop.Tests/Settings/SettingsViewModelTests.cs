// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// SettingsView.test.tsx: the tabs, the handshake, loading, focusing a game, and how pushes reach the
// page. The per-page scenarios of that file live beside each page's own tests.
public sealed class SettingsViewModelTests
{
    [Fact]
    public void AsksForSettingsStorageAndGamesWhenTheConnectionOpens()
    {
        var harness = new SettingsHarness();
        harness.View.Connect();

        Assert.Equal(["ListSettings", "GetStorageStatus", "GetStorageReport", "ListGames"], harness.Methods);
        Assert.All(harness.Sent, frame => Assert.Null(frame.Parameters));
    }

    [Fact]
    public void RendersTheEightTabsWithGeneralFirst()
    {
        var harness = SettingsHarness.Open("general");

        Assert.Equal(["General", "Recording", "Highlights", "Storage", "Audio", "Capture", "Games", "Hotkeys"],
            harness.View.Tabs.Select(tab => tab.Label));
        Assert.Equal("general", Assert.Single(harness.View.Tabs, tab => tab.IsActive).Id);
        Assert.IsType<GeneralPageViewModel>(harness.View.CurrentPage);

        harness.View.Tabs.Single(tab => tab.Label == "Recording").SelectCommand.Execute(null);
        Assert.Equal("recording", Assert.Single(harness.View.Tabs, tab => tab.IsActive).Id);
        Assert.IsType<RecordingPageViewModel>(harness.View.CurrentPage);
    }

    [Theory]
    [InlineData("general", typeof(GeneralPageViewModel))]
    [InlineData("recording", typeof(RecordingPageViewModel))]
    [InlineData("buffer", typeof(HighlightsPageViewModel))]
    [InlineData("storage", typeof(StoragePageViewModel))]
    [InlineData("audio", typeof(AudioPageViewModel))]
    [InlineData("capture", typeof(CapturePageViewModel))]
    [InlineData("game", typeof(GamePageViewModel))]
    [InlineData("hotkeys", typeof(HotkeysPageViewModel))]
    public void OpensEachTabsOwnPage(string page, Type expected)
    {
        var harness = SettingsHarness.Open(page);
        Assert.IsType(expected, harness.View.CurrentPage);
        Assert.Equal(page, harness.View.CurrentPage!.PageName);
    }

    [Fact]
    public void ArrowKeysMoveBetweenTabsAndWrapRound()
    {
        var harness = SettingsHarness.Open("general");

        harness.View.MoveTab(-1);
        Assert.Equal("hotkeys", harness.View.Page);
        harness.View.MoveTab(1);
        Assert.Equal("general", harness.View.Page);
        harness.View.MoveTab(1);
        Assert.Equal("recording", harness.View.Page);
    }

    [Fact]
    public void OpensDirectlyToTheGamesTabWhenAGameFocusIsRequested()
    {
        var harness = new SettingsHarness();
        harness.View.FocusGame("custom-existing");
        harness.View.Connect();
        harness.PushSettings(SettingsHarness.Settings(settings => settings["game"]!["gameList"] = JsonNode.Parse(
            """[{ "id": "custom-existing", "name": "Existing game", "executablePath": "D:\\Games\\Existing\\game.exe" }]""")));

        Assert.Equal("game", Assert.Single(harness.View.Tabs, tab => tab.IsActive).Id);
        var games = harness.Page<GamePageViewModel>();
        Assert.True(Assert.Single(games.Rows).Highlighted);
    }

    [Fact]
    public void FocusingAGameOnTheOpenGamesTabRingsItsRow()
    {
        var harness = SettingsHarness.Open("game", SettingsHarness.Settings(settings => settings["game"]!["gameList"] = JsonNode.Parse(
            """[{ "id": "first", "name": "First" }, { "id": "custom-existing", "name": "Existing game" }]""")));
        var games = harness.Page<GamePageViewModel>();
        var scrolled = new List<string>();
        games.FocusRequested += row => scrolled.Add(row.Id);

        harness.View.FocusGame("custom-existing");

        Assert.Same(games, harness.View.CurrentPage);
        Assert.Equal(["custom-existing"], scrolled);
        Assert.Equal([false, true], games.Rows.Select(row => row.Highlighted));
        harness.Timers.Advance(2000);
        Assert.All(games.Rows, row => Assert.False(row.Highlighted));
    }

    [Fact]
    public void ShowsALoadingStateInsteadOfTheFormBeforeTheBackendPushesSettings()
    {
        var harness = new SettingsHarness();
        harness.View.ShowPage("recording");

        Assert.True(harness.View.ShowLoading);
        Assert.Null(harness.View.CurrentPage);

        harness.View.Connect();
        harness.PushSettings();

        Assert.False(harness.View.ShowLoading);
        harness.Page<RecordingPageViewModel>().Fps.Pick("144");
        JsonAssert.Equal("""{ "recording": { "fps": 144 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void SendsAPartialSettingsObjectCorrelatedByARequestId()
    {
        var harness = SettingsHarness.Open();
        harness.Page<RecordingPageViewModel>().Fps.Pick("144");

        var frame = Assert.Single(harness.Sent);
        Assert.Equal("UpdateSettings", frame.Method);
        JsonAssert.Equal("""{ "requestId": "tript:recording:id-1", "settings": { "recording": { "fps": 144 } } }""",
            Assert.IsType<JsonObject>(frame.Parameters));
    }

    [Fact]
    public void EveryPushIsAppliedToTheModelWhetherItEchoesOurOwnCauseOrNot()
    {
        var harness = SettingsHarness.Open();
        var page = harness.Page<RecordingPageViewModel>();
        page.Fps.Pick("144");
        Assert.Single(harness.Updates);

        harness.PushSettings(SettingsHarness.Settings(settings => settings["recording"]!["fps"] = 144), harness.LastRequestId);
        Assert.Equal("144", page.Fps.Value);

        harness.PushSettings(SettingsHarness.Settings(settings => settings["recording"]!["fps"] = 30), "otherProcess:init");
        Assert.Equal("30", page.Fps.Value);
    }

    [Fact]
    public void CountsOnlyPushesThatAreNotOurOwnEcho()
    {
        var harness = SettingsHarness.Open();
        var before = harness.View.Controller.ExternalPushCount;
        harness.Page<RecordingPageViewModel>().Fps.Pick("144");

        harness.PushSettings(cause: harness.LastRequestId);
        Assert.Equal(before, harness.View.Controller.ExternalPushCount);

        // The echo is spent: the same cause again is somebody else's push.
        harness.PushSettings(cause: "tript:recording:id-1");
        Assert.Equal(before + 1, harness.View.Controller.ExternalPushCount);
    }

    [Fact]
    public void ReadsFromTheSettingsMessageNotAStaleShadowCopy()
    {
        var harness = SettingsHarness.Open("general");
        harness.PushSettings(SettingsHarness.Settings(settings => settings["recording"]!["mode"] = "Session"), "server:changed");
        harness.View.ShowPage("recording");

        Assert.Equal("Session", harness.Page<RecordingPageViewModel>().Mode.Value);
    }

    [Fact]
    public void FillsGeneralDefaultsWhenAnOlderBackendOmitsThePage()
    {
        var harness = SettingsHarness.Open();
        harness.PushSettings(SettingsHarness.Settings(settings => settings.Remove("general")), "older-backend");
        harness.View.ShowPage("general");
        var general = harness.Page<GeneralPageViewModel>();

        Assert.Equal("Window", general.StartupVisibility.Value);
        Assert.False(general.StartWithWindows);
    }

    [Fact]
    public void KeepsTheRecordingModeDefaultWhenAnOlderSettingsPushOmitsIt()
    {
        var harness = SettingsHarness.Open("general");
        harness.PushSettings(SettingsHarness.Settings(settings => settings["recording"]!.AsObject().Remove("mode")), "older-backend");
        harness.View.ShowPage("recording");

        Assert.Equal("SessionWithReplayBuffer", harness.Page<RecordingPageViewModel>().Mode.Value);
    }

    [Fact]
    public void IgnoresAPushWithoutASettingsObject()
    {
        var harness = new SettingsHarness();
        harness.Push("settings", """{ "cause": "nothing" }""");
        harness.Push("settings", "null");

        Assert.True(harness.View.ShowLoading);
    }

    [Fact]
    public void AStartedPageIsReplacedWhenItsTabOpensAgain()
    {
        var harness = SettingsHarness.Open("recording");
        var first = harness.View.CurrentPage;
        harness.View.ShowPage("recording");
        Assert.Same(first, harness.View.CurrentPage);

        harness.View.ShowPage("general");
        harness.View.ShowPage("recording");
        Assert.NotSame(first, harness.View.CurrentPage);
    }
}

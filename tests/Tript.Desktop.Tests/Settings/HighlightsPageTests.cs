// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// HighlightsPage.test.tsx: the "buffer" tab.
public sealed class HighlightsPageTests
{
    private static SettingsHarness Open(string mode = "SessionWithReplayBuffer", bool automaticClips = false) =>
        SettingsHarness.Open("buffer", SettingsHarness.Settings(settings =>
        {
            var recording = settings["recording"]!.AsObject();
            recording["mode"] = mode;
            recording["automaticClipsEnabled"] = automaticClips;
            recording["automaticClipBeforeSeconds"] = 5;
            recording["automaticClipAfterSeconds"] = 8;
        }));

    private static HighlightsPageViewModel Page(SettingsHarness harness) => harness.Page<HighlightsPageViewModel>();

    [Fact]
    public void CommitsBufferFieldsUnderTheBufferPageAndClipFieldsUnderTheRecordingPage()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.True(page.AutomaticClipsToggleEnabled);
        Assert.True(page.ClipFieldsEnabled);

        page.DurationSeconds = "45";
        page.CommitDuration();
        JsonAssert.Equal("""{ "buffer": { "duration": 45 } }""", harness.LastUpdate());

        page.AutomaticClipsEnabled = true;
        JsonAssert.Equal("""{ "recording": { "automaticClipsEnabled": true } }""", harness.LastUpdate());
    }

    [Fact]
    public void ShowsTheStoredNumbersInTheirFields()
    {
        var page = Page(Open());
        Assert.Equal("30", page.DurationSeconds);
        Assert.Equal("5", page.BeforeSeconds);
        Assert.Equal("8", page.AfterSeconds);
    }

    [Fact]
    public void RaisesAfterAlongWithBeforeInOnePatchWhenBeforeGoesAboveAfter()
    {
        var harness = Open();
        var page = Page(harness);
        page.BeforeSeconds = "12";
        page.CommitBefore();

        JsonAssert.Equal("""{ "recording": { "automaticClipBeforeSeconds": 12, "automaticClipAfterSeconds": 12 } }""",
            harness.OnlyUpdate());
        Assert.Equal("12", page.AfterSeconds);
    }

    [Fact]
    public void KeepsAfterAtLeastBefore()
    {
        var harness = Open();
        var page = Page(harness);
        page.AfterSeconds = "2";
        page.CommitAfter();

        JsonAssert.Equal("""{ "recording": { "automaticClipAfterSeconds": 5 } }""", harness.OnlyUpdate());
        Assert.Equal("5", page.AfterSeconds);
    }

    [Fact]
    public void RevertsAnInvalidDurationRatherThanSendingIt()
    {
        var harness = Open();
        var page = Page(harness);
        page.DurationSeconds = "0";
        page.CommitDuration();

        harness.AssertNoUpdates();
        Assert.Equal("30", page.DurationSeconds);
    }

    [Fact]
    public void EnablesReplayAndAutomaticHighlightControlsInReplayBufferOnlyMode()
    {
        var page = Page(Open("ReplayBufferOnly"));
        Assert.True(page.AutomaticClipsToggleEnabled);
        Assert.True(page.ClipFieldsEnabled);
    }

    [Fact]
    public void DisablesTheClipControlsAndPointsAtTheRecordingTabOutsideBufferMode()
    {
        var page = Page(Open("Session"));

        Assert.False(page.AutomaticClipsToggleEnabled);
        Assert.False(page.ClipFieldsEnabled);
        Assert.Contains("Needs a replay buffer recording mode", page.AutomaticClipsHint, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LetsTheUserClearAStaleEnabledSettingWhileExplainingThatItIsInactive()
    {
        var harness = Open("Session", automaticClips: true);
        var page = Page(harness);

        Assert.True(page.AutomaticClipsEnabled);
        Assert.True(page.AutomaticClipsToggleEnabled);
        Assert.Contains("Inactive without a replay buffer recording mode", page.AutomaticClipsHint, StringComparison.OrdinalIgnoreCase);

        page.AutomaticClipsEnabled = false;
        JsonAssert.Equal("""{ "recording": { "automaticClipsEnabled": false } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ResetsTheBufferDefaultsInOnePatch()
    {
        var harness = Open();
        Page(harness).ResetDefaultsCommand.Execute(null);

        JsonAssert.Equal("""{ "buffer": { "duration": 30, "maxSizeBytes": 4294967296 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void FollowsTheRecordingModeWhenItChanges()
    {
        var harness = Open();
        var page = Page(harness);
        harness.PushSettings(SettingsHarness.Settings(settings => settings["recording"]!["mode"] = "Session"));

        Assert.True(page.BufferModeOff);
        Assert.False(page.ClipFieldsEnabled);
    }

    [Fact]
    public void FallsBackToTheDefaultWindowWhenNothingIsStored()
    {
        var harness = SettingsHarness.Open("buffer");
        var page = Page(harness);
        Assert.Equal("5", page.BeforeSeconds);
        Assert.Equal("8", page.AfterSeconds);
    }
}

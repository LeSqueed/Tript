// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// CapturePage.test.tsx and SettingsView.test.tsx's monitor selection and capture capabilities.
public sealed class CapturePageTests
{
    private const string Monitors = """
        [
          { "id": "monitor-1", "name": "DP-1", "width": 2560, "height": 1440, "primary": true },
          { "id": "monitor-2", "name": "HDMI-A-1", "width": 1920, "height": 1080, "primary": false }
        ]
        """;

    private const string PageDisplays = """
        [
          { "id": "DP-1", "name": "DP-1", "width": 1920, "height": 1080, "primary": true },
          { "id": "HDMI-1", "name": "HDMI-1", "width": 2560, "height": 1440, "primary": false }
        ]
        """;

    // renderCapture(capture, availableDisplays): a missing list is null, "the host could not enumerate".
    private static SettingsHarness Open(string capture, string? displays = Monitors, int timeout = 10)
    {
        var harness = new SettingsHarness();
        harness.View.Connect();
        harness.PushSettings(SettingsHarness.Settings(settings =>
        {
            settings["capture"] = JsonNode.Parse(capture);
            settings["game"]!["gameCaptureTimeout"] = timeout;
        }), extras: content => content["availableDisplays"] = displays is null ? null : JsonNode.Parse(displays));
        harness.View.ShowPage("capture");
        harness.Sent.Clear();
        return harness;
    }

    private static CapturePageViewModel Page(SettingsHarness harness) => harness.Page<CapturePageViewModel>();

    private static void PushCapabilities(SettingsHarness harness, Action<JsonObject> edit) =>
        harness.PushSettings(extras: content => content["platformCapabilities"] = SettingsHarness.Caps(SettingsHarness.Linux, edit));

    // ---- capture method ----

    [Fact]
    public void SendsJustTheMethodWhenSwitchingToTheGameWindow()
    {
        var harness = Open("""{ "method": "Auto", "display": null }""", PageDisplays);
        Page(harness).Method.Pick("Game");

        JsonAssert.Equal("""{ "capture": { "method": "Game" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ShowsThePickerForAutomaticAndForASpecificMonitorButNotForTheGameWindow()
    {
        Assert.True(Page(Open("""{ "method": "Auto", "display": null }""", PageDisplays)).ShowDisplayPicker);
        Assert.True(Page(Open("""{ "method": "Display", "display": "DP-1" }""", PageDisplays)).ShowDisplayPicker);

        var game = Page(Open("""{ "method": "Game", "display": null }""", PageDisplays));
        Assert.False(game.ShowDisplayPicker);
        Assert.False(game.ShowDisplayText);
        Assert.False(game.ShowNoDisplays);
    }

    // ---- game-capture timeout ----

    [Fact]
    public void TheTimeoutSitsInTheAdvancedDisclosureAndCommitsToTheGamePage()
    {
        var harness = Open("""{ "method": "Auto", "display": null }""", PageDisplays, timeout: 8);
        var page = Page(harness);
        Assert.False(page.AdvancedOpen);
        Assert.Equal("8", page.TimeoutSeconds);

        page.TimeoutSeconds = "12";
        page.CommitTimeoutCommand.Execute(null);

        JsonAssert.Equal("""{ "game": { "gameCaptureTimeout": 12 } }""", harness.OnlyUpdate());
        Assert.StartsWith("tript:game:", harness.LastRequestId, StringComparison.Ordinal);
    }

    [Fact]
    public void RevertsAnInvalidTimeoutRatherThanSendingIt()
    {
        var harness = Open("""{ "method": "Auto", "display": null }""", PageDisplays, timeout: 8);
        var page = Page(harness);
        page.TimeoutSeconds = "0";
        page.CommitTimeout();

        harness.AssertNoUpdates();
        Assert.Equal("8", page.TimeoutSeconds);
    }

    [Fact]
    public void PreservesNewerTypingAcrossASelfEchoAndResyncsOnAnExternalPush()
    {
        var harness = Open("""{ "method": "Auto", "display": null }""", PageDisplays, timeout: 8);
        var page = Page(harness);
        page.Method.Pick("Auto");
        var cause = harness.LastRequestId;
        page.TimeoutSeconds = "14";

        harness.PushSettings(SettingsHarness.Settings(settings => settings["game"]!["gameCaptureTimeout"] = 12), cause);
        Assert.Equal("14", page.TimeoutSeconds);

        harness.PushSettings(SettingsHarness.Settings(settings => settings["game"]!["gameCaptureTimeout"] = 20), "server:other");
        Assert.Equal("20", page.TimeoutSeconds);
    }

    // ---- monitor selection ----

    [Fact]
    public void OffersTheAttachedMonitorsLabelledWithTheirSizeAndThePrimaryMarked()
    {
        var page = Page(Open("""{ "method": "Display", "display": null, "displayLabel": null }"""));

        Assert.Equal(["Primary monitor (automatic)", "DP-1: 2560x1440 (primary)", "HDMI-A-1: 1920x1080"],
            page.Display.Options.Select(option => option.Label));
        Assert.Equal("__primary_display__", page.Display.Value);
    }

    [Fact]
    public void SendsTheIdAndTheNameInOnePatchWhenAMonitorIsPicked()
    {
        var harness = Open("""{ "method": "Display", "display": null, "displayLabel": null }""");
        Page(harness).Display.Pick("monitor-2");

        JsonAssert.Equal("""{ "capture": { "display": "monitor-2", "displayLabel": "HDMI-A-1" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ClearsBothFieldsWhenThePrimarySentinelIsPicked()
    {
        var harness = Open("""{ "method": "Display", "display": "monitor-2", "displayLabel": "HDMI-A-1" }""");
        Page(harness).Display.Pick("__primary_display__");

        JsonAssert.Equal("""{ "capture": { "display": null, "displayLabel": null } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void KeepsAMonitorThatIsNoLongerAttachedSelectedMarkedNotConnected()
    {
        var page = Page(Open("""{ "method": "Display", "display": "monitor-gone", "displayLabel": "DP-3" }"""));

        Assert.Equal("monitor-gone", page.Display.Value);
        Assert.Equal("DP-3 (not connected)", page.Display.Selected?.Label);
    }

    [Fact]
    public void DegradesToATypedIdentifierWhenTheHostCouldNotEnumerate()
    {
        var harness = Open("""{ "method": "Display", "display": "DP-1", "displayLabel": null }""", null);
        var page = Page(harness);

        Assert.True(page.ShowDisplayText);
        Assert.False(page.ShowDisplayPicker);
        Assert.Equal("DP-1", page.DisplayText);

        page.DisplayText = "DP-2";
        JsonAssert.Equal("""{ "capture": { "display": "DP-2", "displayLabel": null } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void SaysSoInsteadOfShowingAnEmptyDropdownWhenNothingWasFound()
    {
        var page = Page(Open("""{ "method": "Display", "display": "monitor-gone", "displayLabel": "DP-3" }""", "[]"));

        Assert.False(page.ShowDisplayPicker);
        Assert.False(page.ShowDisplayText);
        Assert.True(page.ShowNoDisplays);
        Assert.Contains("No monitors were detected", page.NoDisplaysText);
        Assert.Contains("DP-3 (not connected)", page.NoDisplaysText);
    }

    // ---- platform capabilities ----

    [Fact]
    public void ExplainsThatTheDesktopPicksTheScreenInsteadOfReportingNoMonitors()
    {
        var harness = SettingsHarness.Open("capture");
        PushCapabilities(harness, caps => caps["screenChosenByDesktop"] = true);
        var page = Page(harness);

        Assert.True(page.ShowDesktopScreen);
        Assert.Contains("asks which screen to share the first time you record", page.DesktopScreenText);
        Assert.False(page.ShowNoDisplays);
        Assert.False(page.ShowDisplayPicker);
        Assert.False(page.ShowForgetScreen);
    }

    [Fact]
    public void LetsARememberedScreenChoiceBeForgottenSoTheNextRecordingAsksAgain()
    {
        var harness = SettingsHarness.Open("capture");
        PushCapabilities(harness, caps =>
        {
            caps["screenChosenByDesktop"] = true;
            caps["screenChoiceRemembered"] = true;
        });
        var page = Page(harness);

        Assert.Contains("remembers your choice", page.DesktopScreenText);
        Assert.True(page.ShowForgetScreen);
        page.ForgetScreenChoiceCommand.Execute(null);
        Assert.Contains("ForgetScreenShareChoice", harness.Methods);
    }

    [Fact]
    public void DescribesVkcaptureAsTheLinuxGameCapture()
    {
        var harness = SettingsHarness.Open("capture");
        Assert.DoesNotContain("obs-vkcapture", Page(harness).MethodHintText);

        PushCapabilities(harness, _ => { });
        Assert.Contains("obs-vkcapture", Page(harness).MethodHintText);
    }
}

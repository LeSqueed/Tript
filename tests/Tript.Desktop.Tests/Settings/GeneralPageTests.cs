// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// GeneralPage.test.tsx and the General scenarios of SettingsView.test.tsx, platform capabilities included.
public sealed class GeneralPageTests
{
    private static SettingsHarness Open(Action<JsonObject>? settings = null) =>
        SettingsHarness.Open("general", SettingsHarness.Settings(settings));

    private static GeneralPageViewModel Page(SettingsHarness harness) => harness.Page<GeneralPageViewModel>();

    private static NotificationRowViewModel Row(GeneralPageViewModel page, string label) =>
        page.NotificationRows.Single(row => row.Label == label);

    private static void PushCapabilities(SettingsHarness harness, string caps, Action<JsonObject>? edit = null,
        JsonObject? settings = null) =>
        harness.PushSettings(settings, extras: content => content["platformCapabilities"] = SettingsHarness.Caps(caps, edit));

    [Fact]
    public void SendsPageScopedUpdates()
    {
        var harness = Open();
        var page = Page(harness);

        page.StartWithWindows = true;
        JsonAssert.Equal("""{ "general": { "startWithWindows": true } }""", harness.LastUpdate());

        page.StartupVisibility.Pick("Tray");
        JsonAssert.Equal("""{ "general": { "startupVisibility": "Tray" } }""", harness.LastUpdate());
    }

    [Fact]
    public void SendsNotificationUpdatesAsANestedGeneralPatch()
    {
        var harness = Open();
        Row(Page(harness), "Errors").ShowNotification = false;

        JsonAssert.Equal("""{ "general": { "notifications": { "errors": false } } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void UpdatesOnlyTheSoundToggleForAnEventIndependentOfShowingIt()
    {
        var harness = Open();
        Row(Page(harness), "Recording started").PlaySound = false;

        JsonAssert.Equal("""{ "general": { "notifications": { "recordingStartedSound": false } } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void UpdatesOnlyTheShowToggleForAnEventIndependentOfItsSound()
    {
        var harness = Open();
        Row(Page(harness), "Recording started").ShowNotification = false;

        JsonAssert.Equal("""{ "general": { "notifications": { "recordingStarted": false } } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void DisablesNotificationSpecificOptionsWhenNotificationsAreDisabled()
    {
        var harness = Open();
        var page = Page(harness);
        page.NotificationsEnabled = false;
        JsonAssert.Equal("""{ "general": { "notifications": { "enabled": false } } }""", harness.OnlyUpdate());

        harness.PushSettings(SettingsHarness.Settings(settings => settings["general"]!["notifications"]!["enabled"] = false));

        Assert.Equal(["Recording started", "Recording stopped", "Errors"], page.NotificationRows.Select(row => row.Label));
        Assert.All(page.NotificationRows, row => Assert.False(row.Enabled));
    }

    [Fact]
    public void RendersAnAbsentLinkedHighlightDeletionDefaultUnchecked() => Assert.False(Page(Open()).DeleteLinkedHighlightsByDefault);

    [Fact]
    public void UpdatesOnlyDeleteLinkedHighlightsByDefaultOnTheRecordingPage()
    {
        var harness = Open();
        Page(harness).DeleteLinkedHighlightsByDefault = true;

        JsonAssert.Equal("""{ "recording": { "deleteLinkedHighlightsByDefault": true } }""", harness.OnlyUpdate());
        Assert.StartsWith("tript:recording:", harness.LastRequestId, StringComparison.Ordinal);
    }

    [Fact]
    public void SendsAGeneralPagePatchWhenHdrClipConversionIsTurnedOn()
    {
        var harness = Open();
        Page(harness).ConvertHdrClipsToSdr = true;
        JsonAssert.Equal("""{ "general": { "convertHdrClipsToSdr": true } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void SendsAGeneralPagePatchBackToFalse()
    {
        var harness = Open(settings => settings["general"]!["convertHdrClipsToSdr"] = true);
        var page = Page(harness);
        Assert.True(page.ConvertHdrClipsToSdr);

        page.ConvertHdrClipsToSdr = false;
        JsonAssert.Equal("""{ "general": { "convertHdrClipsToSdr": false } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void DebugLoggingIsOffUnlessTheSettingIsOnAndSavesTheFlippedValue()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.False(page.DebugLogging);

        page.DebugLogging = true;
        JsonAssert.Equal("""{ "general": { "debugLogging": true } }""", harness.OnlyUpdate());
    }

    // ---- updates and the version (GeneralPage's update section) ----

    [Fact]
    public void ChecksForUpdatesAndDescribesEachStage()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Null(page.UpdateStatusText);
        Assert.Equal("Check for Updates", page.CheckButtonText);

        page.CheckForUpdatesCommand.Execute(null);
        Assert.Equal(["CheckForUpdates"], harness.Methods);

        harness.Push("updateProgress", """{ "stage": "checking" }""");
        Assert.True(page.IsChecking);
        Assert.Equal("Checking…", page.CheckButtonText);
        Assert.Equal("Checking for updates…", page.UpdateStatusText);

        harness.Push("updateProgress", """{ "stage": "downloading", "completedBytes": 50, "totalBytes": 200 }""");
        Assert.Equal("Downloading update… 25%.", page.UpdateStatusText);

        harness.Push("updateProgress", """{ "stage": "upToDate" }""");
        Assert.False(page.IsChecking);
        Assert.Equal("You're up to date.", page.UpdateStatusText);
    }

    [Fact]
    public void OffersARestartAndTheReleaseOnceAnUpdateIsReady()
    {
        var harness = Open();
        var page = Page(harness);
        harness.Push("updateProgress", """{ "stage": "ready", "version": "1.2.0", "releaseUrl": "https://example.test/1.2.0" }""");

        Assert.True(page.ShowRestart);
        Assert.Equal("Tript 1.2.0 is ready. Restart to finish updating.", page.UpdateStatusText);
        page.ViewReleaseCommand.Execute(null);
        JsonAssert.Equal("""{ "url": "https://example.test/1.2.0" }""", harness.Parameters("OpenInBrowser"));

        page.ApplyUpdateCommand.Execute(null);
        Assert.Contains("ApplyUpdate", harness.Methods);
    }

    [Fact]
    public void ShowsTheUpdateErrorTheHostSent()
    {
        var harness = Open();
        harness.Push("updateProgress", """{ "stage": "error", "error": "The feed could not be reached." }""");
        Assert.Equal("The feed could not be reached.", Page(harness).UpdateStatusText);

        harness.Push("updateProgress", """{ "stage": "error" }""");
        Assert.Equal("Could not check for updates.", Page(harness).UpdateStatusText);
    }

    [Fact]
    public void NamesTheVersionTheHostReported()
    {
        var harness = Open();
        Assert.Equal("Tript unknown version", Page(harness).VersionText);

        harness.PushSettings(extras: content => content["appVersion"] = "1.4.2");
        Assert.Equal("Tript 1.4.2", Page(harness).VersionText);
    }

    // ---- platform capabilities ----

    [Fact]
    public void OffersEveryWindowsDesktopOptionWhenTheHostIsWindows()
    {
        var harness = Open();
        PushCapabilities(harness, SettingsHarness.WindowsCaps);
        var page = Page(harness);

        Assert.True(page.ShowStartWithWindows);
        Assert.True(page.ShowWindowSection);
        Assert.Equal(["Window", "Minimized", "Tray"], page.StartupVisibility.Options.Select(option => option.Value));
    }

    [Fact]
    public void HidesAutostartAndEveryTrayOptionOnAPlatformWithoutATray()
    {
        var harness = Open();
        PushCapabilities(harness, SettingsHarness.Linux);
        var page = Page(harness);

        Assert.False(page.ShowStartWithWindows);
        Assert.False(page.ShowWindowSection);
        Assert.Equal(["Window", "Minimized"], page.StartupVisibility.Options.Select(option => option.Value));
    }

    [Fact]
    public void ShowsASavedTrayStartupAsMinimizedWhereThereIsNoTray()
    {
        var harness = Open();
        PushCapabilities(harness, SettingsHarness.Linux,
            settings: SettingsHarness.Settings(settings => settings["general"]!["startupVisibility"] = "Tray"));

        Assert.Equal("Minimized", Page(harness).StartupVisibility.Value);
    }

    [Fact]
    public void HidesTheTogglesForNotificationsTheDesktopCannotShow()
    {
        var harness = Open();
        PushCapabilities(harness, SettingsHarness.Linux, caps => caps["notifications"] = false);
        var errors = Row(Page(harness), "Errors");

        Assert.False(errors.ShowNotificationToggle);
        Assert.True(errors.ShowSoundToggle);
    }

    [Fact]
    public void HidesTheSoundTogglesWhenNoSoundPlayerIsAvailable()
    {
        var harness = Open();
        PushCapabilities(harness, SettingsHarness.Linux, caps => caps["notificationSounds"] = false);
        var started = Row(Page(harness), "Recording started");

        Assert.True(started.ShowNotificationToggle);
        Assert.False(started.ShowSoundToggle);
    }

    [Fact]
    public void HidesTheNotificationSectionWhenTheDesktopCanNeitherShowNorSoundThem()
    {
        var harness = Open();
        Assert.True(Page(harness).ShowNotificationSection);
        PushCapabilities(harness, SettingsHarness.Linux, caps =>
        {
            caps["notifications"] = false;
            caps["notificationSounds"] = false;
        });

        Assert.False(Page(harness).ShowNotificationSection);
    }

    [Fact]
    public void KeepsTheLastCapabilitiesWhenAPushCarriesNone()
    {
        var harness = Open();
        PushCapabilities(harness, SettingsHarness.Linux);
        harness.PushSettings();

        Assert.False(Page(harness).ShowStartWithWindows);
    }
}

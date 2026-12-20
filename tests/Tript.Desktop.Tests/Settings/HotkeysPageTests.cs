// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// HotkeysPage.test.tsx and SettingsView.test.tsx's hotkey capabilities.
public sealed class HotkeysPageTests
{
    private const string Portal = """
        { "globalHotkeysManagedByDesktop": true, "globalHotkeysConfigurable": true,
          "desktopHotkeyTriggers": { "toggleRecording": "Meta+F9", "manualBookmark": "Ctrl+Alt+B", "quickClip": null } }
        """;

    private static SettingsHarness Open(Action<JsonObject>? hotkeys = null) =>
        SettingsHarness.Open("hotkeys", SettingsHarness.Settings(settings => hotkeys?.Invoke(settings["hotkeys"]!.AsObject())));

    private static HotkeysPageViewModel Page(SettingsHarness harness) => harness.Page<HotkeysPageViewModel>();

    private static HotkeyBindingViewModel Binding(SettingsHarness harness, string ariaLabel) =>
        Page(harness).Bindings.Single(binding => binding.AriaLabel == ariaLabel);

    private static void PushCapabilities(SettingsHarness harness, Action<JsonObject> edit) =>
        harness.PushSettings(extras: content => content["platformCapabilities"] = SettingsHarness.Caps(SettingsHarness.Linux, edit));

    private static void Portalise(JsonObject caps)
    {
        foreach (var (key, value) in JsonNode.Parse(Portal)!.AsObject())
            caps[key] = value?.DeepClone();
    }

    [Fact]
    public void RendersTheStoredBindings()
    {
        var harness = Open();

        Assert.Equal("Control + Alt + R", Binding(harness, "Toggle recording hotkey").Text);
        Assert.Equal("Control + Alt + B", Binding(harness, "Manual bookmark hotkey").Text);
        Assert.Equal("Control + Alt + C", Binding(harness, "Quick clip hotkey").Text);
    }

    [Fact]
    public void ShowsUnboundForAClearedBinding()
    {
        var harness = Open(hotkeys => hotkeys["quickClip"] = JsonNode.Parse("""{ "modifiers": [], "key": null }"""));
        Assert.Equal("Unbound", Binding(harness, "Quick clip hotkey").Text);
    }

    [Fact]
    public void NamesDigitAndNumberPadKeysByWhatIsPrinted()
    {
        var harness = Open(hotkeys =>
        {
            hotkeys["toggleRecording"] = JsonNode.Parse("""{ "modifiers": ["Shift"], "key": "Digit5" }""");
            hotkeys["manualBookmark"] = JsonNode.Parse("""{ "modifiers": [], "key": "Numpad7" }""");
        });

        Assert.Equal("Shift + 5", Binding(harness, "Toggle recording hotkey").Text);
        Assert.Equal("Num 7", Binding(harness, "Manual bookmark hotkey").Text);
    }

    [Fact]
    public void SendsAHotkeysPagePatchWhenTheMasterToggleChanges()
    {
        var harness = Open();
        Page(harness).Enabled = false;
        JsonAssert.Equal("""{ "hotkeys": { "enabled": false } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void SendsAHotkeysPagePatchWithTheChosenQuickClipLength()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Equal("30", page.QuickClipSeconds);

        page.QuickClipSeconds = "15";
        JsonAssert.Equal("""{ "hotkeys": { "quickClipSeconds": 15 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void CapsTheQuickClipHintAtTheBufferLength() =>
        Assert.Contains("(30s)", Page(Open()).QuickClipHint);

    [Fact]
    public void CapturesANewBindingFromTheNextKeydownAfterClicking()
    {
        var harness = Open();
        var binding = Binding(harness, "Manual bookmark hotkey");
        binding.StartCaptureCommand.Execute(null);
        Assert.Equal("Press a key…", binding.Text);

        Assert.True(binding.Capture("KeyK", control: true, shift: true, alt: false, meta: false));

        JsonAssert.Equal("""{ "hotkeys": { "manualBookmark": { "modifiers": ["Control", "Shift"], "key": "KeyK" } } }""",
            harness.OnlyUpdate());
        Assert.False(binding.Recording);
    }

    [Fact]
    public void CancelsCaptureOnEscapeWithoutChangingTheBinding()
    {
        var harness = Open();
        var binding = Binding(harness, "Quick clip hotkey");
        binding.StartCaptureCommand.Execute(null);

        binding.Capture("Escape", false, false, false, false);

        harness.AssertNoUpdates();
        Assert.Equal("Control + Alt + C", binding.Text);
    }

    [Fact]
    public void ClearsTheBindingOnBackspace()
    {
        var harness = Open();
        var binding = Binding(harness, "Quick clip hotkey");
        binding.StartCaptureCommand.Execute(null);

        binding.Capture("Backspace", false, false, false, false);

        JsonAssert.Equal("""{ "hotkeys": { "quickClip": { "modifiers": [], "key": null } } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void IgnoresABareModifierKeydownAndKeepsWaitingForTheRealKey()
    {
        var harness = Open();
        var binding = Binding(harness, "Toggle recording hotkey");
        binding.StartCaptureCommand.Execute(null);

        binding.Capture("ControlLeft", true, false, false, false);
        Assert.Equal("Press a key…", binding.Text);
        harness.AssertNoUpdates();

        binding.Capture("KeyX", true, false, false, false);
        JsonAssert.Equal("""{ "hotkeys": { "toggleRecording": { "modifiers": ["Control"], "key": "KeyX" } } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void LeavesKeysAloneWhenNotCapturing()
    {
        var harness = Open();
        Assert.False(Binding(harness, "Quick clip hotkey").Capture("KeyQ", true, false, false, false));
        harness.AssertNoUpdates();
    }

    // ---- platform capabilities ----

    [Fact]
    public void ExplainsThatHotkeysAreUnavailableInsteadOfOfferingThem()
    {
        var harness = Open();
        PushCapabilities(harness, caps => caps["globalHotkeys"] = false);
        var page = Page(harness);

        Assert.True(page.Unavailable);
        Assert.False(page.Available);
        Assert.StartsWith("Global hotkeys are not available on this desktop", page.UnavailableNote, StringComparison.Ordinal);
    }

    [Fact]
    public void ShowsTheHostNoteAboutHowHotkeysWorkOnThisDesktop()
    {
        var harness = Open();
        PushCapabilities(harness, caps => caps["globalHotkeysNote"] = "Only while an X11 window has focus.");
        var page = Page(harness);

        Assert.True(page.ShowHotkeysNote);
        Assert.Equal("Only while an X11 window has focus.", page.HotkeysNote);
        Assert.True(page.Available);
        Assert.True(Binding(harness, "Toggle recording hotkey").Capturable);
    }

    [Fact]
    public void ShowsTheShortcutsTheDesktopAssignedInsteadOfCaptureFieldsItWouldIgnore()
    {
        var harness = Open();
        PushCapabilities(harness, Portalise);

        Assert.Equal("Meta+F9", Binding(harness, "Toggle recording hotkey").DesktopTrigger);
        Assert.Equal("Ctrl+Alt+B", Binding(harness, "Manual bookmark hotkey").DesktopTrigger);
        Assert.Equal("Not assigned by the desktop yet", Binding(harness, "Quick clip hotkey").DesktopTrigger);
        Assert.All(Page(harness).Bindings, binding =>
        {
            Assert.True(binding.DesktopManaged);
            Assert.False(binding.Capturable);
        });
    }

    [Fact]
    public void SaysOffForAnUnassignedDesktopShortcutWhileHotkeysAreOff()
    {
        var harness = Open(hotkeys => hotkeys["enabled"] = false);
        PushCapabilities(harness, Portalise);
        harness.PushSettings(SettingsHarness.Settings(settings => settings["hotkeys"]!["enabled"] = false));

        Assert.Equal("Off", Binding(harness, "Quick clip hotkey").DesktopTrigger);
        Assert.False(Page(harness).ShowChangeShortcuts);
    }

    [Fact]
    public void OpensTheDesktopsShortcutSettingsFromTheHotkeysPage()
    {
        var harness = Open();
        PushCapabilities(harness, Portalise);
        var page = Page(harness);

        Assert.True(page.ShowChangeShortcuts);
        page.ChangeShortcutsCommand.Execute(null);
        Assert.Contains("ConfigureGlobalHotkeys", harness.Methods);
    }

    [Fact]
    public void PointsToTheDesktopsSettingsWhenThePortalCannotOpenThemItself()
    {
        var harness = Open();
        PushCapabilities(harness, caps =>
        {
            Portalise(caps);
            caps["globalHotkeysConfigurable"] = false;
        });
        var page = Page(harness);

        Assert.False(page.ShowChangeShortcuts);
        Assert.True(page.ShowDesktopSettingsNote);
        Assert.Contains("keyboard shortcut settings", page.DesktopSettingsNote);
    }

    [Fact]
    public void KeepsTheCaptureFieldsWhereTriptItselfGrabsTheKeys()
    {
        var harness = Open();
        PushCapabilities(harness, _ => { });

        Assert.False(Page(harness).ShowChangeShortcuts);
        Assert.True(Binding(harness, "Toggle recording hotkey").Capturable);
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Library;
using Tript.Desktop.ViewModels.Settings;
using Tript.Desktop.Views.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// controls.tsx's SelectField is a controlled <select>: it shows the stored value, never the pick.
public sealed class SelectFieldTests
{
    private static readonly SelectOption[] Options = [new("a", "A"), new("b", "B")];

    [Fact]
    public void APickAsksForTheChangeButKeepsShowingTheStoredValue()
    {
        var picked = new List<string>();
        var field = new SelectField(picked.Add);
        field.Set(Options, "a");
        var notified = new List<string?>();
        field.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        field.Selected = Options[1];

        Assert.Equal(["b"], picked);
        Assert.Equal("a", field.Value);
        Assert.Equal("a", field.Selected!.Value);
        Assert.Contains(nameof(SelectField.Selected), notified);
    }

    [Fact]
    public void PickingTheStoredValueAgainSendsNothing()
    {
        var picked = new List<string>();
        var field = new SelectField(picked.Add);
        field.Set(Options, "a");
        field.Selected = Options[0];
        field.Selected = null;
        Assert.Empty(picked);
    }

    [Fact]
    public void ShowsTheNewValueOnlyOnceTheHostConfirmsIt()
    {
        var harness = SettingsHarness.Open("general");
        var page = harness.Page<GeneralPageViewModel>();

        page.StartupVisibility.Selected = page.StartupVisibility.Options.Single(option => option.Value == "Tray");
        Assert.Equal("Window", page.StartupVisibility.Value);
        var requestId = harness.LastRequestId;
        JsonAssert.Equal("""{ "general": { "startupVisibility": "Tray" } }""", harness.LastUpdate());

        harness.PushSettings(SettingsHarness.Settings(settings => settings["general"]!["startupVisibility"] = "Tray"), requestId);
        harness.Push("settingsUpdateResult", $$"""{ "requestId": "{{requestId}}", "success": true }""");
        Assert.Equal("Tray", page.StartupVisibility.Value);
    }

    [Fact]
    public void KeepsTheStoredValueWhenTheHostRejectsThePick()
    {
        var harness = SettingsHarness.Open("general");
        var page = harness.Page<GeneralPageViewModel>();

        page.StartupVisibility.Selected = page.StartupVisibility.Options.Single(option => option.Value == "Minimized");
        var requestId = harness.LastRequestId;

        // AppHost.UpdateSettings on a refusal: an error, the unchanged settings, then the failed result.
        harness.Push("error", """{ "message": "Those settings were not saved: no." }""");
        harness.PushSettings();
        harness.Push("settingsUpdateResult", $$"""{ "requestId": "{{requestId}}", "success": false, "error": "no" }""");

        Assert.Equal("Window", page.StartupVisibility.Value);
        Assert.Equal("Window", page.StartupVisibility.Selected!.Value);
    }
}

// storage/StorageBar.tsx: each segment's share of the track, at least the 2 px min-width.
public sealed class StorageBarTests
{
    [Fact]
    public void SizesEachSegmentByItsShareWithAMinimumWidth()
    {
        Assert.Equal([300d, 2d, 50d], StorageBar.Widths([50, 0.1, 8.333333333333334], 600).Select(width => Math.Round(width, 6)));
    }
}

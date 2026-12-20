// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// displayModel.test.ts.
public sealed class DisplayModelTests
{
    private static readonly DisplayInfo[] Displays =
    [
        new("monitor-1", "DP-1", 2560, 1440, true),
        new("monitor-2", "HDMI-A-1", 1920, 1080, false),
    ];

    [Fact]
    public void LabelsAnOptionWithItsSizeAndMarksThePrimary()
    {
        Assert.Equal("HDMI-A-1: 1920x1080", DisplayModel.OptionLabel(Displays[1]));
        Assert.Equal("DP-1: 2560x1440 (primary)", DisplayModel.OptionLabel(Displays[0]));
    }

    [Fact]
    public void LeavesTheSizeOffWhenTheHostReportedNone() =>
        Assert.Equal("DP-9", DisplayModel.OptionLabel(new DisplayInfo("x", "DP-9", 0, 0, false)));

    [Fact]
    public void OffersThePrimarySentinelFirstThenEveryAttachedMonitor()
    {
        var options = DisplayModel.BuildOptions(Displays, null);
        Assert.Equal([DisplayModel.PrimaryDisplayValue, "monitor-1", "monitor-2"], options.Select(option => option.Value));
        Assert.Equal(DisplayModel.PrimaryDisplayLabel, options[0].Label);
    }

    [Fact]
    public void KeepsASavedMonitorThatIsNoLongerAttachedSelectableLabelledFromDisplayLabel()
    {
        var options = DisplayModel.BuildOptions(Displays, "monitor-gone", "DP-3");
        Assert.Contains("monitor-gone", options.Select(option => option.Value));
        Assert.Equal($"DP-3{DisplayModel.NotConnectedSuffix}", options[^1].Label);
    }

    [Fact]
    public void FallsBackToTheRawIdWhenNoLabelWasEverSavedForIt() =>
        Assert.Equal($"monitor-gone{DisplayModel.NotConnectedSuffix}", DisplayModel.BuildOptions(Displays, "monitor-gone", null)[^1].Label);

    [Fact]
    public void DoesNotDuplicateASavedMonitorThatIsAttached() =>
        Assert.Single(DisplayModel.BuildOptions(Displays, "monitor-2", "HDMI-A-1"), option => option.Value == "monitor-2");

    [Fact]
    public void EveryStoredValueHasAMatchingOptionSoTheSelectIsNeverBlank()
    {
        foreach (var stored in new[] { null, "monitor-1", "monitor-gone" })
        {
            var options = DisplayModel.BuildOptions(Displays, stored, "DP-3");
            Assert.Contains(options, option => option.Value == DisplayModel.SelectValue(stored));
        }
    }

    [Fact]
    public void WritesTheIdAndTheNameTogetherForAnAttachedMonitor() =>
        Assert.Equal(("monitor-2", "HDMI-A-1"), DisplayModel.SelectionPatch("monitor-2", Displays));

    [Fact]
    public void ClearsBothWhenThePrimarySentinelIsPicked() =>
        Assert.Equal((null, null), DisplayModel.SelectionPatch(DisplayModel.PrimaryDisplayValue, Displays, "DP-1"));

    [Fact]
    public void KeepsTheSavedLabelWhenTheNotConnectedOptionIsRepicked() =>
        Assert.Equal(("monitor-gone", "DP-3"), DisplayModel.SelectionPatch("monitor-gone", Displays, "DP-3"));

    [Fact]
    public void SeparatesCouldNotEnumerateFromEnumeratedNoneFound()
    {
        Assert.Equal(DisplayFieldMode.Text, DisplayModel.FieldMode(null));
        Assert.Equal(DisplayFieldMode.None, DisplayModel.FieldMode([]));
        Assert.Equal(DisplayFieldMode.Picker, DisplayModel.FieldMode(Displays));
    }

    [Fact]
    public void ReadsAListDefaultingTheFieldsTheHostLeftOut() =>
        Assert.Equal([new DisplayInfo("a", "a", 0, 0, false), new DisplayInfo("b", "DP-2", 800, 600, true)],
            DisplayModel.ReadAvailable(JsonNode.Parse("""[{ "id": "a" }, { "id": "b", "name": "DP-2", "width": 800, "height": 600, "primary": true }]""")));

    [Fact]
    public void KeepsAnEmptyArrayAsAnEmptyArray() => Assert.Empty(DisplayModel.ReadAvailable(new JsonArray())!);

    [Fact]
    public void IsNullForAnythingThatIsNotAList()
    {
        Assert.Null(DisplayModel.ReadAvailable(null));
        Assert.Null(DisplayModel.ReadAvailable(JsonValue.Create("DP-1")));
        Assert.Null(DisplayModel.ReadAvailable(new JsonObject { ["id"] = "a" }));
    }

    [Fact]
    public void DropsEntriesWithNoUsableId() =>
        Assert.Empty(DisplayModel.ReadAvailable(JsonNode.Parse("""[{ "name": "DP-1" }, { "id": "" }, null, 3]"""))!);

    [Fact]
    public void ReadsAWarningAndNormalisesTheOptionalNamesToNull() =>
        Assert.Equal(new DisplayFallbackWarning("gone", null, "monitor-1", null),
            DisplayModel.ReadFallbackWarning(JsonNode.Parse("""{ "requestedId": "gone", "usingId": "monitor-1" }""")));

    [Fact]
    public void HasNoWarningWithoutARequestedId()
    {
        Assert.Null(DisplayModel.ReadFallbackWarning(null));
        Assert.Null(DisplayModel.ReadFallbackWarning(new JsonObject()));
        Assert.Null(DisplayModel.ReadFallbackWarning(new JsonObject { ["requestedId"] = string.Empty }));
    }

    [Fact]
    public void NamesTheMissingMonitorAndTheOneBeingUsedInstead()
    {
        var text = DisplayModel.FormatFallbackWarning(new DisplayFallbackWarning("monitor-gone", "DP-3", "monitor-1", "DP-1"));
        Assert.Contains("DP-3", text);
        Assert.Contains("DP-1", text);
    }

    [Fact]
    public void FallsBackToTheIdsAndSaysThePrimaryMonitorWhenTheHostCannotNameOne()
    {
        var text = DisplayModel.FormatFallbackWarning(new DisplayFallbackWarning("monitor-gone", null, null, null));
        Assert.Contains("monitor-gone", text);
        Assert.Contains("the primary monitor", text);
    }

    [Fact]
    public void ShowsAWarningUntilItsOwnMonitorIsDismissed()
    {
        var warning = new DisplayFallbackWarning("gone-1", null, null, null);
        Assert.True(DisplayModel.ShouldShowFallbackWarning(warning, null));
        Assert.False(DisplayModel.ShouldShowFallbackWarning(warning, "gone-1"));
    }

    [Fact]
    public void ShowsAWarningAboutADifferentMonitorEvenAfterOneWasDismissed() =>
        Assert.True(DisplayModel.ShouldShowFallbackWarning(new DisplayFallbackWarning("gone-2", null, null, null), "gone-1"));

    [Fact]
    public void ShowsNothingWhenThereIsNoWarning() => Assert.False(DisplayModel.ShouldShowFallbackWarning(null, null));

    [Theory]
    [InlineData("""{ "width": 2560, "height": 1440 }""", true)]
    [InlineData("""{ "width": 2560.5, "height": 1440 }""", false)]
    [InlineData("""{ "width": 0, "height": 1440 }""", false)]
    [InlineData("""{ "width": 2560 }""", false)]
    [InlineData("null", false)]
    public void ReadsOnlyAWholePositiveDisplayResolution(string json, bool valid) =>
        Assert.Equal(valid ? new DisplayResolution(2560, 1440) : null, DisplayModel.ReadResolution(JsonNode.Parse(json)));
}

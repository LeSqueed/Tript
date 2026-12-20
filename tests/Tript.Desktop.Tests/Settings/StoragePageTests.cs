// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// StoragePage.test.tsx and the recording-folder scenarios of SettingsView.test.tsx.
public sealed class StoragePageTests
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    private static JsonObject Status(Action<JsonObject>? patch = null)
    {
        var status = new JsonObject
        {
            ["pressure"] = "ok",
            ["freeBytes"] = 40 * Gigabyte,
            ["totalBytes"] = 100 * Gigabyte,
            ["minimumFreeBytes"] = 20 * Gigabyte,
            ["warnFreeBytes"] = 60 * Gigabyte,
            ["recordingBlocked"] = false,
            ["policyConfirmed"] = false,
            ["whenFull"] = "PauseRecording",
            ["keepSharingWhenFull"] = true,
            ["volumeRoot"] = "T:\\",
            ["root"] = "T:\\Tript",
            ["scratchFreeBytes"] = 0,
            ["scratchLow"] = false,
        };
        patch?.Invoke(status);
        return status;
    }

    private static JsonObject Report(Action<JsonObject>? patch = null)
    {
        var report = new JsonObject
        {
            ["root"] = "T:\\Tript",
            ["volumeRoot"] = "T:\\",
            ["volumeTotalBytes"] = 100 * Gigabyte,
            ["volumeFreeBytes"] = 40 * Gigabyte,
            ["libraryBytes"] = 50 * Gigabyte,
            ["sessionBytes"] = 40 * Gigabyte,
            ["highlightBytes"] = 6 * Gigabyte,
            ["clipBytes"] = 2 * Gigabyte,
            ["trashBytes"] = 1 * Gigabyte,
            ["sidecarBytes"] = 1 * Gigabyte,
            ["favoriteBytes"] = 3 * Gigabyte,
            ["sessionCount"] = 4,
            ["highlightCount"] = 9,
            ["clipCount"] = 2,
            ["trashCount"] = 1,
            ["games"] = new JsonArray(
                Game("ow", "Overwatch", 30, 25, 4, 1),
                Game("val", "Valorant", 18, 15, 2, 1)),
        };
        patch?.Invoke(report);
        return report;
    }

    private static JsonObject Game(string id, string name, long total, long sessions, long highlights, long clips) => new()
    {
        ["gameId"] = id,
        ["name"] = name,
        ["totalBytes"] = total * Gigabyte,
        ["sessionBytes"] = sessions * Gigabyte,
        ["highlightBytes"] = highlights * Gigabyte,
        ["clipBytes"] = clips * Gigabyte,
    };

    private static SettingsHarness Open(Action<JsonObject>? recording = null, JsonObject? status = null, JsonObject? report = null,
        bool withStatus = true, bool withReport = true)
    {
        var harness = SettingsHarness.Open("general", SettingsHarness.Settings(settings =>
        {
            settings["recording"]!["trashRetentionHours"] = 24;
            recording?.Invoke(settings["recording"]!.AsObject());
        }));
        if (withStatus)
            harness.Push("storageStatus", status ?? Status());
        if (withReport)
            harness.Push("storageReport", report ?? Report());
        harness.View.ShowPage("storage");
        return harness;
    }

    private static StoragePageViewModel Page(SettingsHarness harness) => harness.Page<StoragePageViewModel>();

    [Fact]
    public void AsksForAFreshCountAsSoonAsItOpens()
    {
        var harness = Open();
        Assert.Equal(["GetStorageReport", "GetStorageStatus"], harness.Methods);

        Page(harness).RecountCommand.Execute(null);
        Assert.Equal(["GetStorageReport", "GetStorageStatus", "GetStorageReport", "GetStorageStatus"], harness.Methods);
    }

    [Fact]
    public void ShowsTheSplitBetweenSessionsHighlightsAndClips()
    {
        var labels = Page(Open()).Segments.Select(segment => segment.Label).ToList();

        Assert.Contains("Sessions", labels);
        Assert.Contains("Highlights", labels);
        Assert.Contains("Clips", labels);
        Assert.Contains("Trash", labels);
        Assert.Contains("Free", labels);
    }

    [Fact]
    public void LabelsTheBarWithWhatIsUsedAndWhatIsFree() =>
        Assert.Equal("60 GB used, 40 GB free", Page(Open()).BarLabel);

    [Fact]
    public void ListsEachGameWithItsOwnSplit()
    {
        var games = Page(Open()).Games;
        Assert.Equal(["Overwatch", "Valorant"], games.Select(game => game.Name));
        Assert.Equal(new StorageGameRow("Overwatch", "25 GB", "4 GB", "1 GB", "30 GB"), games[0]);
    }

    [Fact]
    public void SaysThereIsRoomWhenTheDriveIsHealthy()
    {
        var page = Page(Open());
        Assert.Equal("There is room to record", page.Headline);
        Assert.True(page.ToneSuccess);
    }

    [Fact]
    public void NamesTheRecordingDriveNotATighterDriveTheReplaysGoTo()
    {
        var page = Page(Open(status: Status(status =>
        {
            status["scratchRoot"] = "C:";
            status["scratchFreeBytes"] = 2 * Gigabyte;
            status["scratchLow"] = true;
        })));

        Assert.Contains("free on T:", page.FreeText);
    }

    [Fact]
    public void WarnsAboutTheReplayDriveSeparatelyWhenItIsTheOneThatIsShort()
    {
        var page = Page(Open(status: Status(status =>
        {
            status["scratchRoot"] = "C:";
            status["scratchFreeBytes"] = 2 * Gigabyte;
            status["scratchLow"] = true;
        })));

        Assert.True(page.ShowScratchWarning);
        Assert.Contains("C:", page.ScratchWarning);
        Assert.Contains("2 GB", page.ScratchWarning);
    }

    [Fact]
    public void SaysNothingAboutAReplayDriveThatIsFine() => Assert.False(Page(Open()).ShowScratchWarning);

    [Fact]
    public void SaysRecordingIsOnHoldWhenItIsBlocked()
    {
        var page = Page(Open(status: Status(status =>
        {
            status["pressure"] = "critical";
            status["recordingBlocked"] = true;
            status["freeBytes"] = 2 * Gigabyte;
        })));

        Assert.StartsWith("Recording is on hold", page.Headline, StringComparison.Ordinal);
        Assert.True(page.ToneError);
    }

    [Fact]
    public void FollowsALaterStatusPushWhileOpen()
    {
        var harness = Open();
        harness.Push("storageStatus", Status(status => status["pressure"] = "warning"));

        Assert.Equal("Space is running low", Page(harness).Headline);
        Assert.True(Page(harness).ToneWarning);
    }

    [Fact]
    public void SavesTheReservedSpaceInBytesAndMarksThePolicyAsChosen()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Equal("20", page.ReservedGigabytes);

        page.ReservedGigabytes = "50";
        page.CommitReserved();

        JsonAssert.Equal("""{ "storage": { "minimumFreeBytes": 53687091200, "policyConfirmed": true } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void RefusesAReservedSpaceOutsideTheAllowedRange()
    {
        var harness = Open();
        var page = Page(harness);
        page.ReservedGigabytes = "0";
        page.CommitReserved();

        harness.AssertNoUpdates();
        Assert.Equal("20", page.ReservedGigabytes);
    }

    [Fact]
    public void RecordsTheChoiceOfPolicy()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.True(page.WhenFullPause);

        page.ChooseWhenFullCommand.Execute("ReclaimOldest");

        JsonAssert.Equal("""{ "storage": { "whenFull": "ReclaimOldest", "policyConfirmed": true } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void KeepsTheSharingChoiceOnItsOwn()
    {
        var harness = Open();
        Page(harness).KeepSharingWhenFull = false;

        JsonAssert.Equal("""{ "storage": { "keepSharingWhenFull": false } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ConfirmsBeforeItFreesAnything()
    {
        var harness = Open();
        var page = Page(harness);
        page.FreeUpSpaceCommand.Execute(null);

        Assert.DoesNotContain("ReclaimStorage", harness.Methods);
        var dialog = Assert.IsType<ConfirmDialogViewModel>(page.Confirmation);
        Assert.Contains("Favourites are kept", dialog.Notice);
        Assert.Contains("20 GB free", dialog.Notice);
        Assert.True(dialog.Danger);

        dialog.ConfirmCommand.Execute(null);
        JsonAssert.Equal("""{ "dryRun": false }""", harness.Parameters("ReclaimStorage"));
        Assert.Null(page.Confirmation);
    }

    [Fact]
    public void FreesNothingWhenTheConfirmationIsCancelled()
    {
        var harness = Open();
        var page = Page(harness);
        page.FreeUpSpaceCommand.Execute(null);
        page.Confirmation!.CancelCommand.Execute(null);

        Assert.Null(page.Confirmation);
        Assert.DoesNotContain("ReclaimStorage", harness.Methods);
    }

    [Fact]
    public void NamesWhatClearingTheTrashWillDestroyAndOnlyDoesItAfterConfirming()
    {
        var harness = Open();
        var page = Page(harness);
        page.ClearTrashCommand.Execute(null);

        Assert.DoesNotContain("PurgeTrash", harness.Methods);
        var dialog = Assert.IsType<ConfirmDialogViewModel>(page.Confirmation);
        Assert.Contains("permanently deletes", dialog.Notice);
        Assert.Contains("1 item(s)", dialog.Notice);
        Assert.Contains("1 GB", dialog.Notice);
        Assert.Contains("cannot be undone", dialog.Notice);
        Assert.Equal("Clear trash", dialog.ConfirmLabel);

        dialog.ConfirmCommand.Execute(null);
        Assert.Equal("PurgeTrash", harness.Sent[^1].Method);
        Assert.Null(harness.Sent[^1].Parameters);
    }

    [Fact]
    public void WillNotOfferToClearAnAlreadyEmptyTrash()
    {
        var harness = Open(report: Report(report =>
        {
            report["trashCount"] = 0;
            report["trashBytes"] = 0;
        }));
        var page = Page(harness);

        Assert.False(page.CanClearTrash);
        page.ClearTrashCommand.Execute(null);
        Assert.Null(page.Confirmation);
    }

    [Fact]
    public void KeepsTheRecordingFolderHereAndWritesItToTheRecordingSettings()
    {
        var harness = Open();
        Page(harness).OutputDirectory = "/home/tester/Videos/Tript";

        JsonAssert.Equal("""{ "recording": { "outputDirectory": "/home/tester/Videos/Tript" } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ClearsTheRecordingFolderBackToTheDefault()
    {
        var harness = Open(recording => recording["outputDirectory"] = "/somewhere");
        var page = Page(harness);
        Assert.Equal("/somewhere", page.OutputDirectory);

        page.OutputDirectory = string.Empty;
        JsonAssert.Equal("""{ "recording": { "outputDirectory": null } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void BrowseSendsSetVideoLocationWithNoParametersAndAPushFillsTheField()
    {
        var harness = Open();
        var page = Page(harness);
        harness.Sent.Clear();
        page.BrowseCommand.Execute(null);

        var frame = Assert.Single(harness.Sent);
        Assert.Equal("SetVideoLocation", frame.Method);
        Assert.Null(frame.Parameters);

        harness.PushSettings(SettingsHarness.Settings(settings => settings["recording"]!["outputDirectory"] = "/home/tester/Videos/Picked"),
            "server:picked");
        Assert.Equal("/home/tester/Videos/Picked", page.OutputDirectory);
    }

    [Fact]
    public void KeepsTheTrashRetentionSettingHere()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Equal(["24", "168", "720", "0"], page.TrashRetentionField.Options.Select(option => option.Value));

        page.TrashRetentionField.Pick("168");
        JsonAssert.Equal("""{ "recording": { "trashRetentionHours": 168 } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ShowsAnUnusualStoredRetentionAsItsOwnOption()
    {
        var page = Page(Open(recording => recording["trashRetentionHours"] = 5));

        Assert.Equal("5", page.TrashRetentionField.Value);
        Assert.Equal("5 hours (current)", page.TrashRetentionField.Selected?.Label);
    }

    [Fact]
    public void ReadsALegacyZeroOrNegativeRetentionAsNever()
    {
        var field = Page(Open(recording => recording["trashRetentionHours"] = -5)).TrashRetentionField;

        Assert.Equal("0", field.Value);
        Assert.Equal("Never", field.Selected?.Label);
        Assert.DoesNotContain(field.Options, option => option.Label == "-5 hours (current)");
    }

    [Fact]
    public void ShowsOnlyTheBiggestGamesUntilAskedForTheRest()
    {
        var many = new JsonArray([.. Enumerable.Range(0, 9).Select(index => (JsonNode)Game($"g{index}", $"Game {index}", 9 - index, 9 - index, 0, 0))]);
        var page = Page(Open(report: Report(report => report["games"] = many)));

        Assert.True(page.CanExpandGames);
        Assert.DoesNotContain(page.Games, game => game.Name == "Game 7");
        Assert.Equal("Show all 9 games", page.ShowAllGamesText);

        page.ToggleGamesCommand.Execute(null);
        Assert.Contains(page.Games, game => game.Name == "Game 7");
        Assert.Equal("Show fewer", page.ShowAllGamesText);

        page.ToggleGamesCommand.Execute(null);
        Assert.DoesNotContain(page.Games, game => game.Name == "Game 7");
    }

    [Fact]
    public void LeavesTheGameListAloneWhenItIsShort() => Assert.False(Page(Open()).CanExpandGames);

    [Fact]
    public void WaitsForTheCountRatherThanDrawingAnEmptyBar()
    {
        var page = Page(Open(withReport: false));

        Assert.True(page.WaitingForReport);
        Assert.False(page.HasReport);
        Assert.Empty(page.Segments);
    }

    [Fact]
    public void DrawsTheBarOnceTheReportArrives()
    {
        var harness = Open(withReport: false);
        var page = Page(harness);
        var changed = new List<string?>();
        page.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        harness.Push("storageReport", Report());

        Assert.True(page.HasReport);
        Assert.NotEmpty(page.Segments);
        Assert.Contains(nameof(StoragePageViewModel.Segments), changed);
    }

    [Fact]
    public void SuggestsAHomeDirectoryRecordingFolderOnLinuxAndADriveOnWindows()
    {
        var harness = Open();
        harness.PushSettings(extras: content => content["platformCapabilities"] = SettingsHarness.Caps(SettingsHarness.Linux));
        Assert.Equal("e.g. /home/you/Videos/Tript", Page(harness).OutputDirectoryPlaceholder);

        harness.PushSettings(extras: content => content["platformCapabilities"] = SettingsHarness.Caps(SettingsHarness.WindowsCaps));
        Assert.Equal(@"e.g. D:\Recordings", Page(harness).OutputDirectoryPlaceholder);
    }
}

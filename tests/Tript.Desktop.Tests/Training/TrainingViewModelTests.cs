// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Text.Json;
using Tript.Desktop.ViewModels.Training;
using Xunit;
using static Tript.Desktop.Tests.Training.TrainingHarness;

namespace Tript.Desktop.Tests.Training;

// Ports TrainingView.test.tsx.
public sealed class TrainingViewModelTests
{
    private static readonly object[] OneEvent = [Event(1, 0, "Event")];

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // ---- sample gallery ----

    [Fact]
    public void PublishesAnInstalledModelWithEphemeralAdminCredentials()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new { gameId = "game-1", events = Array.Empty<object>(), samples = Array.Empty<object>(), model = new { inputWidth = 640, inputHeight = 640 } });

        var publish = harness.View.Publish;
        publish.Password = "password-123";
        publish.PublishCommand.Execute(null);

        var call = harness.Sends.Last("PublishTrainingModel");
        Assert.Equal("publish-1", Text(call, "requestId"));
        Assert.Equal("game-1", Text(call, "gameId"));
        Assert.Equal("admin", Text(call, "username"));
        Assert.Equal("password-123", Text(call, "password"));
        Assert.False(call.TryGetProperty("minimumAppVersion", out _));

        harness.Push("trainingPublishResult", new { requestId = "publish-1", success = true, revision = 1 });
        Assert.Equal(string.Empty, publish.Password);
        Assert.Equal("Published revision 1.", publish.Result);
    }

    [Fact]
    public void CorrelatesLaterPagePreviewsAndPreservesTheFullImageRatioWhenOpeningASample()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", revision = "1", events = OneEvent,
            samples = Enumerable.Range(1, 9).Select(index => Sample(index)).ToArray(),
        });

        var firstPage = harness.Sends.All("GetTrainingSample").Single(call => Text(call, "sampleId") == "sample-1");
        Assert.False(string.IsNullOrEmpty(Text(firstPage, "requestId")));

        harness.View.NextPageCommand.Execute(null);
        var secondPage = harness.Sends.All("GetTrainingSample").Single(call => Text(call, "sampleId") == "sample-9");

        harness.Push("trainingSamplePreview", new
        {
            gameId = "game-1", sample = Sample(1), imageData = "data:image/png;base64,stale", requestId = Text(firstPage, "requestId"),
        });
        Assert.All(harness.View.PageCards, card => Assert.Null(card.ImageData));

        harness.Push("trainingSamplePreview", new
        {
            gameId = "game-1", sample = Sample(9), imageData = "data:image/png;base64,current", requestId = Text(secondPage, "requestId"),
        });
        var card = Assert.Single(harness.View.PageCards);
        Assert.Equal("data:image/png;base64,current", card.ImageData);
        Assert.Equal(2000.0 / 1125, card.AspectRatio, 6);

        card.OpenCommand.Execute(null);
        var (method, editorRequest) = harness.Sends.LastSent;
        Assert.Equal("GetTrainingSample", method);
        Assert.Equal("sample-9", Text(editorRequest, "sampleId"));
        Assert.StartsWith("editor-", Text(editorRequest, "requestId"));
        Assert.False(editorRequest.TryGetProperty("previewOnly", out _));

        harness.Push("trainingSample", new
        {
            gameId = "game-1", sample = Sample(9), imageData = "data:image/png;base64,current", requestId = Text(editorRequest, "requestId"),
        });
        var editor = Assert.IsType<TrainingSampleEditorViewModel>(harness.View.SelectedSample);
        Assert.True(editor.CanNavigatePrevious);
        Assert.False(editor.CanNavigateNext);
        editor.PreviousCommand.Execute(null);
        (method, editorRequest) = harness.Sends.LastSent;
        Assert.Equal("GetTrainingSample", method);
        Assert.Equal("sample-8", Text(editorRequest, "sampleId"));
        Assert.StartsWith("editor-", Text(editorRequest, "requestId"));
    }

    [Fact]
    public void ShowsAnActiveTrainingStatusAndDisablesStartingAnotherRun()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = new[] { Sample(1, [Label(0)]) }, model = new { inputWidth = 640, inputHeight = 640 },
        });
        harness.Push("trainingProgress", new { gameId = "game-1", status = "progress", message = "Training is running in a console window." });

        Assert.True(harness.View.TrainingIsActive);
        Assert.Contains("actual device is shown in the console", harness.View.RequestedDevice, StringComparison.Ordinal);
        Assert.False(harness.View.CanStartTraining);
    }

    [Fact]
    public void ShowsExportedImageTotalsPerEventCoverageAndCoverageWarnings()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = new[] { Sample(1, [Label(0)]) },
            dataset = new
            {
                trainingImages = 3, validationImages = 0,
                eventCoverage = new[] { new { classId = 0, name = "Event", sampleCount = 1, trainingSamples = 1, validationSamples = 0 } },
                warnings = new[] { "'Event' has one labeled frame; it is train-only and cannot be validated." },
            },
        });

        Assert.Equal("3", harness.View.TrainImages);
        Assert.Equal("0", harness.View.ValidationImages);
        Assert.Contains("1 train / 0 validation frames", harness.Row("Event").Meta, StringComparison.Ordinal);
        Assert.Contains("train-only", Assert.Single(harness.View.DatasetWarnings), StringComparison.Ordinal);
    }

    [Fact]
    public void CombinesInvalidFilteringWithSearchAndAllowsTrainingFromValidLabeledSamples()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent,
            samples = new[] { Sample(1, [Label(0)]), Sample(2, [Label(0, 0.9, 0.9)]) },
            invalidSamples = new[] { new { id = "sample-2", reason = "Event label is outside its region" } },
        });

        Assert.Contains("1 invalid sample will be skipped", harness.View.InvalidWarning, StringComparison.Ordinal);
        Assert.True(harness.View.CanStartTraining);
        harness.View.SampleKind.Pick("invalid");
        var card = Assert.Single(harness.View.PageCards);
        Assert.Equal("sample-2", card.Id);
        Assert.Contains("outside its region", card.InvalidText, StringComparison.Ordinal);
        harness.View.SampleFilter = "sample-1";
        Assert.True(harness.View.NoMatches);
    }

    [Fact]
    public void PersistsGroupCreationAndEventMembershipThroughTheirRespectiveCommands()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new { gameId = "game-1", events = OneEvent, samples = Array.Empty<object>() });

        harness.View.NewGroupName = "HUD";
        harness.View.CreateRegionGroupCommand.Execute(null);
        var group = Assert.Single(harness.Sends.Last("UpdateTrainingRegionGroups").GetProperty("regionGroups").EnumerateArray());
        Assert.Equal(1, group.GetProperty("id").GetInt32());
        Assert.Equal("HUD", Text(group, "name"));

        harness.Drag("Event", "HUD");
        var moved = Assert.Single(harness.Sends.Last("UpdateTrainingEvents").GetProperty("events").EnumerateArray());
        Assert.Equal(1, moved.GetProperty("regionGroupId").GetInt32());
    }

    [Fact]
    public void WarnsThatChangedRegionsNeedANewInstallWhenAModelExists()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), model = new { inputWidth = 640, inputHeight = 640 },
            regionGroups = new[] { new { id = 7, name = "HUD", screenRegionX = 0.1, screenRegionY = 0.1, screenRegionW = 0.3, screenRegionH = 0.3 } },
        });

        harness.Folder("HUD").RegionCommand.Execute(null);
        var region = Assert.IsType<TrainingRegionEditorViewModel>(harness.View.RegionEditor);
        region.ClearCommand.Execute(null);
        region.SaveCommand.Execute(null);

        Assert.True(harness.View.InstalledRegionsStale);
    }

    [Fact]
    public void DeletesAnEventOptimisticallyAndClearsTheBusyStateOnceSaved()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = new[] { Event(1, 0, "Delete Me"), Event(2, 1, "Keep") }, samples = Array.Empty<object>(),
        });

        harness.Row("Delete Me").DeleteCommand.Execute(null);
        Assert.NotNull(harness.View.Confirmation);
        harness.View.Confirmation!.Confirm();
        var saved = harness.Sends.Last("UpdateTrainingEvents");
        var kept = Assert.Single(saved.GetProperty("events").EnumerateArray());
        Assert.Equal(2, kept.GetProperty("id").GetInt32());
        Assert.Equal("Keep", Text(kept, "name"));
        var requestId = Text(saved, "requestId");
        Assert.Equal("Deleting Delete Me event", harness.View.DeleteOverlay?.Title);

        harness.Push("trainingProgress", new { gameId = "game-1", requestId, status = "eventDeleteProgress", message = "x 50%", percent = 50 });
        Assert.Equal(50, harness.View.DeleteOverlay?.ProgressValue);
        harness.Push("trainingProgress", new { gameId = "game-1", requestId, status = "eventsUpdated", message = "Training events updated." });
        harness.Training(new { gameId = "game-1", events = new[] { Event(2, 0, "Keep") }, samples = Array.Empty<object>() });
        Assert.Null(harness.View.DeleteOverlay);
    }

    [Fact]
    public void KeepsTheNewestEventAndGroupEditsThroughOutOfOrderResultsAndSnapshots()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        object Groups(params (int Id, string Name)[] groups) =>
            groups.Select(group => new { id = group.Id, name = group.Name, screenRegionX = (double?)null, screenRegionY = (double?)null, screenRegionW = (double?)null, screenRegionH = (double?)null }).ToArray();
        var baseGroups = Groups((1, "HUD"), (2, "Feed"));
        object Base(object? events = null, object? regionGroups = null) =>
            new { gameId = "game-1", events = events ?? OneEvent, samples = Array.Empty<object>(), regionGroups = regionGroups ?? baseGroups };
        harness.Training(Base());

        harness.Drag("Event", "HUD");
        harness.Drag("Event", "Feed");
        var eventRequests = harness.Sends.All("UpdateTrainingEvents").ToList();
        var first = eventRequests[^2];
        var latest = eventRequests[^1];

        harness.Push("trainingEventsUpdateResult", new { requestId = Text(first, "requestId"), success = true });
        harness.Push("training", new { requestId = Text(first, "requestId"), updateKind = "events", training = Base(first.GetProperty("events")) });
        Assert.Equal("Feed events", harness.FolderOf("Event"));

        harness.Training(Base());
        Assert.Equal("Feed events", harness.FolderOf("Event"));
        harness.Push("trainingEventsUpdateResult", new { requestId = Text(latest, "requestId"), success = true });
        harness.Push("training", new { requestId = Text(latest, "requestId"), updateKind = "events", training = Base(latest.GetProperty("events")) });
        harness.Push("training", new { requestId = Text(first, "requestId"), updateKind = "events", training = Base(first.GetProperty("events")) });
        Assert.Equal("Feed events", harness.FolderOf("Event"));

        harness.View.NewGroupName = "Minimap";
        harness.View.CreateRegionGroupCommand.Execute(null);
        harness.View.NewGroupName = "Score";
        harness.View.CreateRegionGroupCommand.Execute(null);
        var groupRequests = harness.Sends.All("UpdateTrainingRegionGroups").ToList();
        var firstGroups = groupRequests[^2];
        var latestGroups = groupRequests[^1];

        harness.Push("training", new
        {
            requestId = Text(firstGroups, "requestId"), updateKind = "regionGroups",
            training = Base(latest.GetProperty("events"), firstGroups.GetProperty("regionGroups")),
        });
        Assert.Contains(harness.View.Tree.Folders, folder => folder.ListName == "Score events");
        harness.Push("trainingRegionGroupsUpdateResult", new { requestId = Text(latestGroups, "requestId"), success = true });
        harness.Push("training", new
        {
            requestId = Text(latestGroups, "requestId"), updateKind = "regionGroups",
            training = Base(latest.GetProperty("events"), latestGroups.GetProperty("regionGroups")),
        });
        Assert.Contains(harness.View.Tree.Folders, folder => folder.ListName == "Score events");
    }

    [Fact]
    public void LoadsALabeledSampleForTheEventWhoseRegionIsBeingEdited()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        var samples = Enumerable.Range(1, 9).Select(index => Sample(index, [Label(index == 9 ? 1 : 0)])).ToArray();
        harness.Training(new { gameId = "game-1", events = new[] { Event(1, 0, "First"), Event(2, 1, "Second") }, samples });

        harness.Row("Second").RegionCommand.Execute(null);
        var request = harness.Sends.All("GetTrainingSample")
            .Single(call => Text(call, "sampleId") == "sample-9" && call.TryGetProperty("previewOnly", out var preview) && preview.GetBoolean());
        harness.Push("trainingSamplePreview", new
        {
            gameId = "game-1", sample = samples[8], imageData = "data:image/png;base64,second-event", requestId = Text(request, "requestId"),
        });

        Assert.Equal("data:image/png;base64,second-event", harness.View.RegionEditor?.BackgroundImage);
    }

    // ---- training preferences ----

    [Fact]
    public void RestoresTheSavedPreferencesForAGameAndKeepsThemOnLaterRePushes()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        object Push() => new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), preferences = new { epochs = 42, device = "rocm", augmentCopies = 2 },
        };
        harness.Training(Push());

        Assert.Equal("42", harness.View.EpochsText);
        Assert.Equal("rocm", harness.View.DeviceField.Value);
        Assert.Equal("2", harness.View.AugmentField.Value);

        harness.View.EpochsText = "7";
        Assert.Equal("7", harness.View.EpochsText);
        harness.Training(Push());
        Assert.Equal("7", harness.View.EpochsText);
    }

    [Fact]
    public void FallsBackToTheDefaultsWhenSwitchingToAGameWithoutSavedPreferences()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "One"), ("game-2", "Two"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), preferences = new { epochs = 42, device = "rocm", augmentCopies = 2 },
        });
        Assert.Equal("42", harness.View.EpochsText);

        harness.View.Game.Pick("game-2");
        harness.Training(new { gameId = "game-2", events = OneEvent, samples = Array.Empty<object>() });

        Assert.Equal("100", harness.View.EpochsText);
        Assert.Equal("auto", harness.View.DeviceField.Value);
        Assert.Equal("0", harness.View.AugmentField.Value);
    }

    // ---- training run feedback ----

    [Fact]
    public void ShowsTheDatasetPrepModalWhileExportingAndCancelsTheRunFromIt()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new { gameId = "game-1", events = OneEvent, samples = Array.Empty<object>() });
        Assert.Null(harness.View.PrepOverlay);

        harness.Push("trainingProgress", new { gameId = "game-1", status = "exporting", message = "Preparing the training dataset." });
        var overlay = Assert.IsType<LoadingOverlayViewModel>(harness.View.PrepOverlay);
        Assert.Equal("Preparing training data", overlay.Title);

        overlay.CancelCommand.Execute(null);
        Assert.Equal("CancelTraining", harness.Sends.LastSent.Method);
    }

    [Fact]
    public void ShowsTheDatasetPrepModalForAClientThatConnectsMidRunViaTheTrainingPhase()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), trainingActive = true, trainingPhase = "exporting",
        });

        Assert.Equal("Preparing training data", harness.View.PrepOverlay?.Title);
    }

    [Fact]
    public void ShowsEpochProgressAndMetricsWhileTheModelTrainsWithoutBlockingTheView()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), trainingActive = true, trainingPhase = "training",
        });
        harness.Push("trainingProgress", new
        {
            gameId = "game-1", status = "progress", message = "Epoch 12/100 · loss 0.8321 · mAP50 0.4231", percent = 12,
            details = new { epoch = 12, epochs = 100, loss = 0.8321, map50 = 0.4231 },
        });

        Assert.True(harness.View.TrainingIsActive);
        Assert.Equal("Epoch 12/100", harness.View.EpochBadge);
        Assert.Equal(12, harness.View.EpochPercent);
        Assert.Contains("loss 0.8321", harness.View.MetricNumbers);
        Assert.Contains("mAP50 0.4231", harness.View.MetricNumbers);
        Assert.NotEqual("Epoch 12/100 · loss 0.8321 · mAP50 0.4231", harness.View.StatusNote);
        Assert.Null(harness.View.PrepOverlay);
        Assert.False(harness.View.CanStartTraining);
    }

    [Fact]
    public void PlotsEachEpochInTheSparklineAndPacesTheEstimateFromHeartbeatTimes()
    {
        var now = 1_000_000.0;
        var harness = new TrainingHarness(() => now += 10_000);
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), trainingActive = true, trainingPhase = "training",
        });
        foreach (var (epoch, loss, map50) in new (int, double, double?)[] { (1, 1.0, null), (2, 0.8, 0.5), (3, 0.6, 0.7) })
        {
            harness.Push("trainingProgress", new
            {
                gameId = "game-1", status = "progress", message = $"Epoch {epoch}/4", details = new { epoch, epochs = 4, loss, map50 },
            });
        }

        var chart = Assert.IsType<Tript.Desktop.Training.SparkChart>(harness.View.Sparkline);
        Assert.NotNull(chart.Loss);
        Assert.NotNull(chart.Map50);
        Assert.Equal(3, chart.Grid.Count);
        Assert.Equal("Epoch 3/4", harness.View.EpochBadge);
        Assert.Equal("mAP50", harness.View.AccuracyLabel);
        Assert.True(harness.View.ShowLossLegend);
        Assert.True(harness.View.ShowMapLegend);
        Assert.Contains("30s elapsed", harness.View.MetricNumbers);
        Assert.Contains("~10s remaining", harness.View.MetricNumbers);
    }

    [Fact]
    public void LeavesSparklineGapsForSkippedEpochsAndUsesTheRecentMedianPace()
    {
        var times = new Queue<double>([1_000_000, 1_100_000, 1_110_000, 1_120_000]);
        var harness = new TrainingHarness(() => times.Count > 0 ? times.Dequeue() : 1_120_000);
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), trainingActive = true, trainingPhase = "training",
        });
        foreach (var epoch in new[] { 1, 3, 4, 5 })
        {
            harness.Push("trainingProgress", new
            {
                gameId = "game-1", status = "progress", message = $"Epoch {epoch}/7",
                details = new { epoch, epochs = 7, loss = 1.0 / epoch, map50 = (double?)null },
            });
        }

        Assert.Matches("^0\\.00,.* 33\\.33,", harness.View.Sparkline?.Loss?.Points);
        Assert.Contains("50s elapsed", harness.View.MetricNumbers);
        Assert.Contains("~20s remaining", harness.View.MetricNumbers);
    }

    [Fact]
    public void ShowsRunnerNotesInThePanelWhileActiveAndOnlyTerminalMessagesAtTheBottom()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), trainingActive = true, trainingPhase = "training",
        });
        harness.Push("trainingProgress", new { gameId = "game-1", status = "progress", message = "Dataset exported: 84 train and 21 validation frames." });

        Assert.Equal("Dataset exported: 84 train and 21 validation frames.", harness.View.StatusNote);
        Assert.False(harness.View.ShowTerminalProgress);

        harness.Push("trainingProgress", new { gameId = "game-1", status = "completed", message = "Installed models/overwatch.onnx." });
        harness.Training(new { gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), trainingActive = false });

        Assert.False(harness.View.TrainingIsActive);
        Assert.True(harness.View.ShowTerminalProgress);
        Assert.Equal("Installed models/overwatch.onnx.", harness.View.Progress?.Message);
    }

    [Fact]
    public void RendersNoGraphOrLegendWhileTheHeartbeatsCarryNoMetricValues()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new
        {
            gameId = "game-1", events = OneEvent, samples = Array.Empty<object>(), trainingActive = true, trainingPhase = "training",
        });
        foreach (var epoch in new[] { 1, 2 })
        {
            harness.Push("trainingProgress", new
            {
                gameId = "game-1", status = "progress", message = $"Epoch {epoch}/4",
                details = new { epoch, epochs = 4, loss = (double?)null, map50 = (double?)null },
            });
        }

        Assert.Null(harness.View.Sparkline);
        Assert.False(harness.View.ShowLossLegend);
        Assert.Contains(harness.View.MetricNumbers, number => number.Contains("remaining", StringComparison.Ordinal));
    }

    [Fact]
    public void ClearsStaleProgressStateWhenSwitchingGames()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "One"), ("game-2", "Two"));
        harness.Training(new { gameId = "game-1", events = OneEvent, samples = Array.Empty<object>() });
        harness.Push("trainingProgress", new { gameId = "game-1", status = "progress", message = "Epoch 1/10" });
        Assert.Equal("Epoch 1/10", harness.View.StatusNote);

        harness.View.Game.Pick("game-2");
        harness.Training(new { gameId = "game-2", events = OneEvent, samples = Array.Empty<object>() });
        Assert.Null(harness.View.StatusNote);
        Assert.Null(harness.View.Progress);
    }

    // ---- folder picker and import (TrainingImportPanel) ----

    [Fact]
    public void BrowsesForATrainingFolderAndImportsItAfterConfirming()
    {
        var harness = new TrainingHarness();
        harness.Games(("game-1", "Game"));
        harness.Training(new { gameId = "game-1", events = OneEvent, samples = Array.Empty<object>() });

        harness.View.Import.BrowseCommand.Execute(null);
        Assert.Equal("BrowseTrainingFolder", harness.Sends.LastSent.Method);
        harness.Push("trainingFolderSelected", new { path = "D:/Workspace" });
        Assert.Equal("D:/Workspace", harness.View.Import.SourcePath);

        harness.View.Import.ImportCommand.Execute(null);
        harness.View.Confirmation?.Confirm();
        var import = harness.Sends.Last("ImportTrainingAssets");
        Assert.Equal("game-1", Text(import, "gameId"));
        Assert.Equal("D:/Workspace", Text(import, "sourcePath"));
        Assert.True(harness.View.Import.Importing);

        harness.Push("trainingProgress", new { gameId = "game-1", status = "imported", message = "Imported." });
        Assert.False(harness.View.Import.Importing);
    }
}
#endif

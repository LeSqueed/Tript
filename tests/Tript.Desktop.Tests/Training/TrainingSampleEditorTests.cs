// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Text.Json;
using Tript.Desktop.Tests.Settings;
using Tript.Desktop.Training;
using Tript.Desktop.ViewModels.Training;
using Xunit;

namespace Tript.Desktop.Tests.Training;

// TrainingSampleEditor.test.tsx. The canvas gestures are driven in normalised coordinates, the
// same points the web test's 100x100 canvas produces.
public sealed class TrainingSampleEditorTests
{
    private static readonly TrainingEvent[] Events = [new() { Id = 1, ClassId = 0, Name = "Event", Type = "Trigger" }];

    private readonly TrainingSends _sends = new();
    private readonly ManualTimers _timers = new();
    private int _closed;
    private readonly List<int> _navigated = [];

    private static TrainingSample Sample(List<TrainingLabel>? labels = null, List<TrainingOcrRegion>? ocrRegions = null) => new()
    {
        Id = "sample-1",
        ImageFile = "sample-1.png",
        SourcePath = "C:/capture.mp4",
        TimestampSeconds = 1,
        ImageWidth = 2000,
        ImageHeight = 1125,
        Labels = labels ?? [new TrainingLabel(0, 0.3, 0.3, 0.1, 0.1)],
        OcrRegions = ocrRegions,
    };

    private TrainingSampleEditorViewModel Editor(TrainingSample? sample = null, TrainingEvent[]? events = null,
        TrainingRegionGroup[]? groups = null, TrainingSampleEditorOptions? options = null) =>
        new(_sends.Send, _timers, "game-1", new TrainingSampleMessage("game-1", sample ?? Sample(), "data:image/png;base64,image", null),
            events ?? Events, groups ?? [], options ?? new TrainingSampleEditorOptions(Navigate: _navigated.Add), () => _closed++);

    private static void MakeDirty(TrainingSampleEditorViewModel editor)
    {
        editor.BeginMove(0, new(0.3, 0.3));
        editor.UpdateGesture(new(0.5, 0.5));
    }

    private static void DrawOcrRegion(TrainingSampleEditorViewModel editor)
    {
        editor.BeginDraw(new(0.2, 0.4));
        editor.UpdateGesture(new(0.6, 0.7));
        editor.FinishGesture();
    }

    private static void Push(TrainingSampleEditorViewModel editor, string method, object content) =>
        editor.OnReceived(method, Fixtures.Json(content));

    private string SaveRequestId => _sends.Last("UpdateTrainingSample").GetProperty("requestId").GetString()!;

    [Fact]
    public void KeepsLabelsDirtyUntilTheMatchingServerConfirmationArrives()
    {
        var editor = Editor();
        MakeDirty(editor);

        editor.SaveCommand.Execute(null);

        Assert.False(editor.ShowSaveNotice);
        Assert.Equal("Saving...", editor.SaveLabel);
        Assert.True(editor.IsSaving);
        Assert.Equal("sample-1", _sends.Last("UpdateTrainingSample").GetProperty("sampleId").GetString());
        var requestId = SaveRequestId;

        editor.RequestClose();
        Assert.Contains("unsaved changes", editor.Confirmation!.Notice);
        editor.Confirmation.Cancel();
        Assert.Equal(0, _closed);

        Push(editor, "trainingSampleUpdateResult", new { requestId = "another-window-request", success = true });
        Push(editor, "error", new { message = "An unrelated action failed." });
        Assert.False(editor.ShowSaveNotice);
        Assert.Equal("Saving...", editor.SaveLabel);

        Push(editor, "trainingSampleUpdateResult", new { requestId, success = true });
        Assert.True(editor.ShowSaveNotice);
        editor.RequestClose();
        Assert.Equal(1, _closed);
    }

    [Fact]
    public void PutsALabelBackWhereItWasWhenAMoveOrResizeIsCancelled()
    {
        var editor = Editor();
        var original = editor.Labels[0];

        MakeDirty(editor);
        Assert.NotEqual(original, editor.Labels[0]);
        editor.CancelGesture();
        Assert.Equal(original, editor.Labels[0]);

        editor.BeginResize(0);
        editor.UpdateGesture(new(0.8, 0.8));
        Assert.NotEqual(original.Width, editor.Labels[0].Width);
        editor.CancelGesture();
        Assert.Equal(original, editor.Labels[0]);
    }

    [Fact]
    public void DrawsAFreeOcrRegionAndSavesItsTextWithoutCreatingAnObjectLabel()
    {
        var editor = Editor(Sample([], []));

        editor.ToggleOcrDrawModeCommand.Execute(null);
        DrawOcrRegion(editor);
        editor.OcrTextDraft!.Text = "ELIMINATED AMON";
        editor.OcrTextDraft.SaveCommand.Execute(null);
        editor.SaveCommand.Execute(null);

        var call = _sends.Last("UpdateTrainingSample");
        Assert.Equal(0, call.GetProperty("labels").GetArrayLength());
        var region = Assert.Single(call.GetProperty("ocrRegions").EnumerateArray());
        Assert.Equal("ELIMINATED AMON", region.GetProperty("text").GetString());
        Assert.Equal(0.2, region.GetProperty("x").GetDouble(), 5);
        Assert.Equal(0.4, region.GetProperty("y").GetDouble(), 5);
        Assert.Equal(0.4, region.GetProperty("width").GetDouble(), 5);
        Assert.Equal(0.3, region.GetProperty("height").GetDouble(), 5);
    }

    [Fact]
    public void SavesOcrRegionTextOnEnter()
    {
        var editor = Editor(Sample([], []));

        editor.ToggleOcrDrawModeCommand.Execute(null);
        DrawOcrRegion(editor);
        editor.OcrTextDraft!.Text = "ELIMINATED AMON";
        editor.OcrTextDraft.SaveOnEnterCommand.Execute(null);

        Assert.Null(editor.OcrTextDraft);
        editor.SaveCommand.Execute(null);
        Assert.Equal("ELIMINATED AMON",
            _sends.Last("UpdateTrainingSample").GetProperty("ocrRegions")[0].GetProperty("text").GetString());
    }

    [Fact]
    public void CreatesARegionGroupFromTheLabelFramePalette()
    {
        var editor = Editor(groups: [new() { Id = 3, Name = "Kill feed" }]);

        editor.NewGroupName = "  Medals  ";
        editor.CreateRegionGroupCommand.Execute(null);

        var call = _sends.Last("UpdateTrainingRegionGroups");
        Assert.Equal("game-1", call.GetProperty("gameId").GetString());
        var groups = call.GetProperty("regionGroups").EnumerateArray().ToList();
        Assert.Equal([(3, "Kill feed"), (4, "Medals")], groups.Select(group => (group.GetProperty("id").GetInt32(), group.GetProperty("name").GetString())));
        Assert.Equal(JsonValueKind.Null, groups[1].GetProperty("screenRegionX").ValueKind);
        Assert.Equal(string.Empty, editor.NewGroupName);
        Assert.Contains(editor.Tree.Folders, folder => folder.Name == "Medals");
    }

    [Fact]
    public void EditsAndRemovesAnOcrRegionFromItsCaption()
    {
        var editor = Editor(Sample([],
        [
            new TrainingOcrRegion(0.1, 0.1, 0.3, 0.08, "UPPER TEXT"),
            new TrainingOcrRegion(0.1, 0.5, 0.3, 0.08, "LOWER TEXT"),
        ]));

        editor.OpenOcrRegionText(1);
        Assert.Equal("LOWER TEXT", editor.OcrTextDraft!.Text);
        editor.OcrTextDraft.Text = "UPDATED LOWER";
        editor.OcrTextDraft.SaveCommand.Execute(null);
        Assert.Equal("UPDATED LOWER", editor.OcrRegions[1].Text);
        editor.OpenOcrRegionText(1);
        editor.OcrTextDraft!.RemoveCommand.Execute(null);
        editor.SaveCommand.Execute(null);

        var regions = _sends.Last("UpdateTrainingSample").GetProperty("ocrRegions");
        JsonAssert.Equal("""[{ "x": 0.1, "y": 0.1, "width": 0.3, "height": 0.08, "text": "UPPER TEXT" }]""",
            System.Text.Json.Nodes.JsonNode.Parse(regions.GetRawText()));
    }

    [Fact]
    public void ReportsAFailedSaveAndKeepsTheUnsavedChangeGuardActive()
    {
        var editor = Editor();
        MakeDirty(editor);
        editor.SaveCommand.Execute(null);

        Push(editor, "trainingSampleUpdateResult", new { requestId = SaveRequestId, success = false, error = "The sample could not be written." });

        Assert.Contains("could not be written", editor.SaveError);
        Assert.Equal("Save labels", editor.SaveLabel);
        Assert.False(editor.ShowSaveNotice);
        editor.RequestClose();
        Assert.Contains("unsaved changes", editor.Confirmation!.Notice);
        editor.Confirmation.Cancel();
        Assert.Equal(0, _closed);
    }

    [Fact]
    public void WarnsBeforeClosingDirtyLabelsAndDiscardsOnlyAfterConfirmation()
    {
        var editor = Editor();
        MakeDirty(editor);

        editor.RequestClose();
        editor.Confirmation!.Cancel();
        Assert.Equal(0, _closed);

        editor.RequestClose();
        editor.Confirmation!.Confirm();
        Assert.Equal(1, _closed);
    }

    [Fact]
    public void WarnsBeforeNavigatingDirtyLabelsAndDoesNotSaveDiscardedEdits()
    {
        var editor = Editor();
        editor.SetNavigation(false, true);
        MakeDirty(editor);

        editor.NextCommand.Execute(null);
        editor.Confirmation!.Cancel();
        Assert.Empty(_navigated);

        editor.NextCommand.Execute(null);
        editor.Confirmation!.Confirm();
        Assert.Equal([1], _navigated);
        Assert.False(_sends.Has("UpdateTrainingSample"));
    }

    [Fact]
    public void AddsNonOverlappingModelSuggestionsAsEditableLabels()
    {
        var editor = Editor(options: new TrainingSampleEditorOptions(HasModel: true));

        editor.SuggestCommand.Execute(null);
        var requestId = _sends.Last("SuggestTrainingLabels").GetProperty("requestId").GetString();
        Push(editor, "trainingLabelSuggestions", new
        {
            gameId = "game-1",
            sampleId = "sample-1",
            requestId,
            suggestions = new[] { new { label = new { classId = 0, centerX = 0.7, centerY = 0.7, width = 0.1, height = 0.1 }, confidence = 0.85 } },
        });

        Assert.Equal(0.85, editor.SuggestionConfidence[1]);
        Assert.Equal("2 labels on this frame", editor.LabelCountText);
    }

    [Fact]
    public void MarksOutOfRegionLabelsButStillAllowsSavingThem()
    {
        var editor = Editor(events: [Events[0] with { RegionGroupId = 7 }],
            groups: [new() { Id = 7, Name = "Corner", ScreenRegionX = 0.6, ScreenRegionY = 0.6, ScreenRegionW = 0.3, ScreenRegionH = 0.3 }]);

        Assert.Contains("will be skipped when training", editor.InvalidWarning);
        Assert.Contains(0, editor.InvalidLabelIndexes);
        editor.SaveCommand.Execute(null);

        var call = _sends.Last("UpdateTrainingSample");
        Assert.Equal("sample-1", call.GetProperty("sampleId").GetString());
        Assert.Equal(0, call.GetProperty("labels")[0].GetProperty("classId").GetInt32());
    }

    [Fact]
    public void ShowsTheEffectiveRegionForTheFirstExistingLabelWhenOpened()
    {
        var editor = Editor(Sample([new TrainingLabel(4, 0.16, 0.05, 0.1, 0.03)]),
        [
            new() { Id = 1, ClassId = 0, Name = "Death", Type = "Trigger" },
            new()
            {
                Id = 2, ClassId = 4, Name = "Death Spectating", Type = "Exclusion",
                ScreenRegionX = 0.095, ScreenRegionY = 0.022, ScreenRegionW = 0.133, ScreenRegionH = 0.052,
            },
        ]);

        Assert.Equal("Death Spectating", editor.ActiveEvent!.Name);
        Assert.Equal(0.095, editor.ActiveRegion!.X, 6);
        Assert.Equal(0.022, editor.ActiveRegion.Y, 6);
    }

    [Fact]
    public void AddsAFixedPositionLabelFromItsCanonicalEventGeometry()
    {
        var editor = Editor(Sample([]),
        [
            new()
            {
                Id = 1, ClassId = 4, Name = "Death Spectating", Type = "Exclusion", FixedPosition = true,
                FixedLabelCenterX = 0.16, FixedLabelCenterY = 0.05, FixedLabelWidth = 0.11, FixedLabelHeight = 0.03,
            },
        ]);
        var row = editor.Tree.Folders.SelectMany(folder => folder.Members).Single();

        Assert.Equal("Add fixed label for Death Spectating", row.AddFixedLabelName);
        row.AddFixedLabelCommand.Execute(null);
        editor.SaveCommand.Execute(null);

        JsonAssert.Equal("""
            {
              "gameId": "game-1", "sampleId": "sample-1", "requestId": "sample-sample-1-1",
              "labels": [{ "classId": 4, "centerX": 0.16, "centerY": 0.05, "width": 0.11, "height": 0.03 }],
              "ocrRegions": []
            }
            """, System.Text.Json.Nodes.JsonNode.Parse(_sends.Last("UpdateTrainingSample").GetRawText()));
    }

    [Fact]
    public void UpdatesMembershipAndEditsTheSelectedGroupRegion()
    {
        var eventsChanged = new List<IReadOnlyList<TrainingEvent>>();
        var groupsChanged = new List<IReadOnlyList<TrainingRegionGroup>>();
        TrainingRegionGroup[] groups = [new() { Id = 7, Name = "HUD" }];
        var editor = Editor(groups: groups, options: new TrainingSampleEditorOptions(
            EventsChanged: (events, _) => eventsChanged.Add(events),
            RegionGroupsChanged: (changed, _) => groupsChanged.Add(changed)));

        editor.Tree.BeginDrag(1);
        editor.Tree.Drop(editor.Tree.Folders.Single(folder => folder.ListName == "HUD events"));
        Assert.Equal(7, Assert.Single(Assert.Single(eventsChanged)).RegionGroupId);

        editor.Tree.Folders.SelectMany(folder => folder.Members).First().RegionCommand.Execute(null);
        Assert.Contains("All group members share this region", editor.RegionDraft!.Explanation);
        editor.RegionDraft.SaveCommand.Execute(null);
        Assert.Equal(groups, Assert.Single(groupsChanged));
    }
}
#endif

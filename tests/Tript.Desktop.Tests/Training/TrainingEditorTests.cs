// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using Tript.Desktop.Training;
using Tript.Desktop.ViewModels.Training;
using Xunit;

namespace Tript.Desktop.Tests.Training;

// TrainingEventEditor.test.tsx, TrainingEventTree.test.tsx, TrainingRegionEditor.test.tsx,
// TrainingPublishForm.test.tsx and the view-model half of LoadingOverlay.test.tsx.
public sealed class TrainingEditorTests
{
    private TrainingEvent? _saved;

    private TrainingEventEditorViewModel EventEditor(TrainingEvent trainingEvent, bool isNew, params TrainingEvent[] events) =>
        new(trainingEvent, events, isNew, saved => _saved = saved, () => { });

    [Fact]
    public void PreservesANullBookmarkAndRegionFieldsWhenEditingAnEvent()
    {
        var trainingEvent = new TrainingEvent
        {
            Id = 2, ClassId = 4, Name = "Round end", Type = "Exclusion", BookmarkType = null,
            ScreenRegionX = 0.1, ScreenRegionY = 0.2, ScreenRegionW = 0.3, ScreenRegionH = 0.4,
        };
        var editor = EventEditor(trainingEvent, isNew: false);

        editor.Name = "Round complete";
        editor.Save();

        Assert.Equal(trainingEvent with { Name = "Round complete", IncludeInAutoClips = false }, _saved);
    }

    [Fact]
    public void RequiresATriggerTargetForSubtractorEvents()
    {
        TrainingEvent[] events =
        [
            new() { Id = 1, ClassId = 0, Name = "Elimination", Type = "Trigger" },
            new() { Id = 2, ClassId = 1, Name = "Turret", Type = "Subtractor" },
        ];
        var editor = EventEditor(events[1], false, events);

        editor.Type.Pick("Subtractor");
        editor.SubtractsEvent.Pick("1");
        editor.Save();

        Assert.Equal("Subtractor", _saved!.Type);
        Assert.Null(_saved.BookmarkType);
        Assert.Equal(1, _saved.SubtractsEventId);
    }

    [Fact]
    public void SavesMultipleLanguageTaggedOcrPatterns()
    {
        var editor = EventEditor(new TrainingEvent { Id = 3, ClassId = 2, Name = "Turret elimination", Type = "Trigger" }, isNew: true);

        editor.DetectionKind.Pick("Ocr");
        editor.Patterns[0].LanguageTag = "en-US";
        editor.Patterns[0].Template = "ELIMINATED {player:1..4} SENTRY TURRET";
        editor.AddPatternCommand.Execute(null);
        Assert.Equal("Language 2", editor.Patterns[1].LanguageLabel);
        editor.Patterns[1].LanguageTag = "de-DE";
        editor.Patterns[1].Template = "ELIMINIERT {player:1..4} GESCHUETZ";
        editor.Save();

        Assert.Equal("Ocr", _saved!.DetectionKind);
        Assert.Equal(-1, _saved.ClassId);
        Assert.Equal(["en-US", "de-DE"], _saved.Ocr!.Patterns.Select(pattern => pattern.LanguageTag));
    }

    [Fact]
    public void RequiresBothLanguageAndTemplateForEveryOcrPattern()
    {
        var editor = EventEditor(new TrainingEvent { Id = 3, ClassId = 2, Name = "OCR event", Type = "Trigger" }, isNew: true);

        editor.DetectionKind.Pick("Ocr");
        editor.Save();

        Assert.Contains("requires a language and template", editor.ValidationError);
        Assert.Null(_saved);
    }

    [Fact]
    public void OffersPlayButNotManualForAutomaticEvents()
    {
        var editor = EventEditor(new TrainingEvent { Id = 5, ClassId = 3, Name = "Vehicle destroyed", Type = "Trigger" }, isNew: true);

        Assert.Equal(["", "Kill", "Goal", "Assist", "Death", "Play"], editor.Bookmark.Options.Select(option => option.Value));
        editor.Bookmark.Pick("Play");
        editor.Save();

        Assert.Equal("Play", _saved!.BookmarkType);
    }

    [Fact]
    public void KeepsALegacyManualBookmarkOnATriggerUntilItIsChanged()
    {
        var editor = EventEditor(new TrainingEvent
        {
            Id = 6, ClassId = 4, Name = "Old event", Type = "Trigger", BookmarkType = "Manual",
        }, isNew: false);

        Assert.Contains(editor.Bookmark.Options, option => option.Value == "Manual" && option.Label == "Manual (legacy)");
        editor.Save();

        Assert.Equal("Manual", _saved!.BookmarkType);
    }

    [Fact]
    public void DropsTheBookmarkFromAnExclusionEventWhenItIsSaved()
    {
        var editor = EventEditor(new TrainingEvent
        {
            Id = -1, ClassId = -1, Name = "Respawning", Type = "Exclusion", DetectionKind = "Ocr", BookmarkType = "Manual",
            Ocr = new TrainingOcr { Patterns = [new TrainingOcrPattern { LanguageTag = "en-US", Template = "RESPAWNING" }] },
        }, isNew: false);

        Assert.False(editor.IsTrigger);
        Assert.Equal(string.Empty, editor.Bookmark.Value);
        editor.Save();

        Assert.Equal("Exclusion", _saved!.Type);
        Assert.Null(_saved.BookmarkType);
    }

    // ---- Event tree ----

    private readonly List<(int EventId, int? GroupId)> _moves = [];

    private TrainingEventTreeViewModel Tree(TrainingEvent[] events, TrainingRegionGroup[] groups,
        Action<TrainingEvent>? edit = null, Action<TrainingEvent>? region = null)
    {
        var tree = new TrainingEventTreeViewModel(new TrainingTreeActions(edit ?? (_ => { }), region ?? (_ => { }),
            (eventId, groupId) => _moves.Add((eventId, groupId))));
        tree.Update(events, groups);
        return tree;
    }

    [Fact]
    public void MovesAGroupedEventIntoTheUngroupedFolderByDragAndDrop()
    {
        var tree = Tree([new() { Id = 1, ClassId = 0, Name = "Elimination", Type = "Trigger", RegionGroupId = 7 }],
            [new() { Id = 7, Name = "Event Feed", ScreenRegionX = 0.2, ScreenRegionY = 0.2, ScreenRegionW = 0.5, ScreenRegionH = 0.3 }]);

        tree.BeginDrag(1);
        tree.Drop(tree.Folders.Single(folder => folder.ListName == "Ungrouped events"));

        Assert.Equal([(1, (int?)null)], _moves);
    }

    [Fact]
    public void IgnoresADropThatDidNotStartAsAnEventDrag()
    {
        var tree = Tree([new() { Id = 0, ClassId = 0, Name = "Elimination", Type = "Trigger" }], []);

        tree.Drop(tree.Folders.Single(folder => folder.ListName == "Ungrouped events"));

        Assert.Empty(_moves);
    }

    [Fact]
    public void AcceptsEventIdZeroWhenItIsBeingDragged()
    {
        var tree = Tree([new() { Id = 0, ClassId = 0, Name = "Elimination", Type = "Trigger" }], []);

        tree.BeginDrag(0);
        tree.Drop(tree.Folders.Single(folder => folder.ListName == "Ungrouped events"));

        Assert.Equal([(0, (int?)null)], _moves);
    }

    [Fact]
    public void TheEventRowsEditAndRegionActionsPassTheEvent()
    {
        TrainingEvent? edited = null;
        TrainingEvent? regioned = null;
        var tree = Tree([new() { Id = 0, ClassId = 0, Name = "Elimination", Type = "Trigger" }],
            [new() { Id = 7, Name = "Event Feed" }], item => edited = item, item => regioned = item);
        var row = tree.Folders.SelectMany(folder => folder.Members).Single();

        row.EditCommand.Execute(null);
        row.RegionCommand.Execute(null);

        Assert.Equal("Elimination", edited!.Name);
        Assert.Equal(0, regioned!.Id);
    }

    // ---- Region editor ----

    [Fact]
    public void EditsASharedGroupAndExplainsThatMembersShareItsRegion()
    {
        var target = new TrainingRegionGroup { Id = 2, Name = "HUD", ScreenRegionX = 0.1, ScreenRegionY = 0.2, ScreenRegionW = 0.3, ScreenRegionH = 0.4 };
        TrainingRegionGroup? saved = null;
        var editor = new TrainingRegionEditorViewModel(target.Name, true, TrainingRegions.FromTarget(target), null, null, null,
            region => saved = TrainingRegionEditorViewModel.WithRegion(target, region), () => { });

        Assert.Contains("All group members share this region", editor.Explanation);
        editor.SaveCommand.Execute(null);

        Assert.Equal(target, Rounded(saved!));
    }

    [Fact]
    public void ClearsASavedRegionAsNullCoordinates()
    {
        var source = new TrainingEvent
        {
            Id = 1, ClassId = 1, Name = "Scoreboard", Type = "Trigger",
            ScreenRegionX = 0.1, ScreenRegionY = 0.2, ScreenRegionW = 0.3, ScreenRegionH = 0.4,
        };
        TrainingEvent? saved = null;
        var editor = new TrainingRegionEditorViewModel(source.Name, false, TrainingRegions.FromTarget(source), null, null, null,
            region => saved = TrainingRegionEditorViewModel.WithRegion(source, region), () => { });

        editor.ClearCommand.Execute(null);
        editor.SaveCommand.Execute(null);

        Assert.Equal(source with { ScreenRegionX = null, ScreenRegionY = null, ScreenRegionW = null, ScreenRegionH = null }, saved);
    }

    // ---- Publish form ----

    private readonly TrainingSends _sends = new();

    private TrainingPublishViewModel Publish(string minimumVersion = "")
    {
        var publish = new TrainingPublishViewModel(_sends.Send, () => "publish-1") { GameId = "game-1", HasModel = true };
        publish.Password = "secret";
        publish.MinimumVersion = minimumVersion;
        return publish;
    }

    [Fact]
    public void PublishesWithoutAMinimumVersionWhenTheFieldIsLeftEmpty()
    {
        Publish().PublishCommand.Execute(null);

        Assert.False(_sends.Last("PublishTrainingModel").TryGetProperty("minimumAppVersion", out _));
    }

    [Fact]
    public void SendsTheMinimumVersionItWasGiven()
    {
        Publish(" 1.2.1 ").PublishCommand.Execute(null);

        Assert.Equal("1.2.1", _sends.Last("PublishTrainingModel").GetProperty("minimumAppVersion").GetString());
    }

    [Fact]
    public void BlocksPublishingWhileTheMinimumVersionIsMalformed()
    {
        var publish = Publish("1.2");

        Assert.False(publish.PublishCommand.CanExecute(null));
        Assert.Equal("Use the form 1.2.1.", publish.VersionHint);
        publish.PublishOnEnter();
        Assert.Empty(_sends.Sent);
    }

    // ---- Loading overlay ----

    [Fact]
    public void TheOverlayShowsItsProgressAsAWholePercentage()
    {
        var overlay = new LoadingOverlayViewModel("Working", "") { Progress = 42 };

        Assert.True(overlay.HasProgress);
        Assert.Equal(42, overlay.ProgressValue);
    }

    [Fact]
    public void TheOverlayOffersCancelOnlyWithAHandler()
    {
        var cancelled = 0;
        var cancellable = new LoadingOverlayViewModel("Working", "", () => cancelled++);
        var plain = new LoadingOverlayViewModel("Working", "");

        Assert.Equal("Cancel", cancellable.CancelLabel);
        cancellable.CancelCommand.Execute(null);
        Assert.Equal(1, cancelled);
        Assert.False(plain.CanCancel);
        Assert.Null(plain.CancelLabel);
    }

    private static TrainingRegionGroup Rounded(TrainingRegionGroup group) => group with
    {
        ScreenRegionX = Math.Round(group.ScreenRegionX!.Value, 9),
        ScreenRegionY = Math.Round(group.ScreenRegionY!.Value, 9),
        ScreenRegionW = Math.Round(group.ScreenRegionW!.Value, 9),
        ScreenRegionH = Math.Round(group.ScreenRegionH!.Value, 9),
    };
}
#endif

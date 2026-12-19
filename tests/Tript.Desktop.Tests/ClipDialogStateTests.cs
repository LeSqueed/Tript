// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Player.Model;
using Xunit;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests;

// clipDialog.test.tsx (useClipDialog). The rendering assertions stay with the view; the typed and
// snapped bounds go through ClipModel's resize helpers first, as PlayerView does.
public sealed class ClipDialogStateTests
{
    private const double MeasuredSeconds = 100;

    private readonly ContentItem _session = Session();
    private readonly List<CreateClipParameters> _sent = [];

    // ---- Default region ----

    [Fact]
    public void OpeningProposesARegionCentredOnTheCursorAndSelectsIt()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        var region = Assert.Single(dialog.Regions);
        Assert.Equal((37d, 47d), (region.Start, region.End));
        Assert.Equal(region.Id, dialog.SelectedRegionId);
        Assert.True(dialog.IsOpen);
        Assert.Equal("Session 1", dialog.Title);
    }

    // ---- Region list ----

    [Fact]
    public void AddingARegionExtendsTheList()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.AddRegion(60, 70);
        Assert.Equal([(37, 47), (60, 70)], Spans(dialog.Regions));
    }

    [Fact]
    public void ResizingARegionThroughAddRegionKeepsOneRegion()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.AddRegion(22, 62, dialog.Regions[0].Id);
        Assert.Equal([(22, 62)], Spans(dialog.Regions));
    }

    [Fact]
    public void RemovingARegionClearsTheSelection()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.RemoveRegion(dialog.Regions[0].Id);
        Assert.Empty(dialog.Regions);
        Assert.Null(dialog.SelectedRegionId);
    }

    // ---- Marking segments ----

    [Fact]
    public void MarksMadeBeforeOpeningAreKept()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(10, 20);
        dialog.OpenDialog(_session, 42);
        Assert.Equal([(10, 20)], Spans(dialog.Regions));
    }

    [Fact]
    public void TheFirstMarkReplacesTheUntouchedProposal()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.MarkRegion(60, 70);
        Assert.Equal([(60, 70)], Spans(dialog.Regions));
        Assert.Equal(dialog.Regions[0].Id, dialog.SelectedRegionId);
    }

    [Fact]
    public void FurtherMarksAreAdded()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.MarkRegion(60, 70);
        dialog.MarkRegion(10, 20);
        Assert.Equal([(60, 70), (10, 20)], Spans(dialog.Regions));
    }

    [Fact]
    public void AnAdjustedProposalIsKeptWhenALaterMarkArrives()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        var proposalId = dialog.Regions[0].Id;
        dialog.UpdateRegion(proposalId, 30, 40);
        dialog.MarkRegion(60, 70);
        Assert.Equal(2, dialog.Regions.Count);
        Assert.Equal(Region(proposalId, 30, 40), dialog.Regions[0]);
    }

    [Fact]
    public void MarkingOrdersAndClampsAndRefusesAnEmptySpan()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(70, 60);
        dialog.MarkRegion(95, 500);
        Assert.Equal([(60, 70), (95, 100)], Spans(dialog.Regions));
        dialog.MarkRegion(30, 30);
        Assert.Equal(2, dialog.Regions.Count);
    }

    [Fact]
    public void ClosingKeepsTheMarksAndClearingIsExplicit()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.MarkRegion(60, 70);
        dialog.CloseDialog();
        Assert.False(dialog.IsOpen);
        Assert.Single(dialog.Regions);
        dialog.OpenDialog(_session, 10);
        Assert.Single(dialog.Regions);
        dialog.ClearRegions();
        Assert.Empty(dialog.Regions);
        Assert.Null(dialog.SelectedRegionId);
    }

    [Fact]
    public void AttachingAnotherSessionDropsTheMarks()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(60, 70);
        dialog.AttachSession(Session(1, "sessions/other.mp4"));
        Assert.Empty(dialog.Regions);
    }

    // ---- Adjusting a region ----

    [Fact]
    public void TypedBoundsChangeTheSeededRegion()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        Type(dialog, start: 30);
        Type(dialog, end: 52.5);
        Assert.Equal([(30, 52.5)], Spans(dialog.Regions));
    }

    [Fact]
    public void AnEndTypedBeforeTheStartParksAgainstIt()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        Type(dialog, end: 10);
        Assert.Equal([(37, 37 + ClipModel.MinRegionSeconds)], Spans(dialog.Regions));
    }

    [Fact]
    public void BoundsBeyondTheSessionAreClamped()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        Type(dialog, end: 500);
        Type(dialog, start: -20);
        Assert.Equal([(0, 100)], Spans(dialog.Regions));
    }

    [Fact]
    public void SnappingAnEdgeToThePlayheadMovesOnlyThatEdge()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        var region = dialog.Regions[0];
        var start = ClipModel.ResizeRegionStart(region, 40, dialog.Duration);
        dialog.UpdateRegion(region.Id, start.Start, start.End);
        Assert.Equal([(40, 47)], Spans(dialog.Regions));

        dialog.OpenDialog(Session(2, "sessions/b.mp4"), 42);
        region = dialog.Regions[0];
        var end = ClipModel.ResizeRegionEnd(region, 40, dialog.Duration);
        dialog.UpdateRegion(region.Id, end.Start, end.End);
        Assert.Equal([(37, 40)], Spans(dialog.Regions));
    }

    [Fact]
    public void AnAdjustedRegionReachesCreateClipWithTheCorrectedBounds()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        Type(dialog, start: 20);
        Type(dialog, end: 30);
        dialog.Create();
        var payload = Assert.Single(_sent);
        Assert.Equal([(20, 30)], Spans(payload.Segments));
        Assert.Equal((20d, 30d), (payload.StartTime, payload.EndTime));
    }

    [Fact]
    public void AdjustingOneRegionNeverDisturbsTheOthers()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(10, 20);
        dialog.MarkRegion(60, 70);
        var first = dialog.Regions[0].Id;
        dialog.UpdateRegion(first, 55, 80);
        Assert.Equal(2, dialog.Regions.Count);
        Assert.Equal(Region(first, 55, 80), dialog.Regions[0]);
        Assert.Equal((60d, 70d), (dialog.Regions[1].Start, dialog.Regions[1].End));
    }

    // ---- Create payloads ----

    [Fact]
    public void CombineSendsOneClipWithEveryRegion()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.AddRegion(60, 70);
        dialog.SetTitle("My clip");
        dialog.Create();
        var payload = Assert.Single(_sent);
        Assert.Equal("combine", payload.OutputMode);
        Assert.Equal([(37, 47), (60, 70)], Spans(payload.Segments));
        Assert.Equal("My clip", payload.Title);
        Assert.Equal("sessions/2026-08-01/session-1.mp4", payload.FilePath);
        Assert.Null(payload.AudioTrackVolumes);
        Assert.Null(payload.MutedAudioTracks);
    }

    [Fact]
    public void SeparateSendsOneClipPerRegionWithNumberedTitles()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.AddRegion(60, 70);
        dialog.SetMode(ClipMode.Separate);
        dialog.Create();
        Assert.Equal(2, _sent.Count);
        Assert.All(_sent, payload =>
        {
            Assert.Equal("separate", payload.OutputMode);
            Assert.Single(payload.Segments);
        });
        Assert.Equal(["Session 1 - 01", "Session 1 - 02"], _sent.Select(payload => payload.Title));
        Assert.Equal([37d, 60d], _sent.Select(payload => payload.Segments[0].StartTime).Order());
        Assert.Equal(2, _sent.Select(payload => payload.Id).Distinct().Count());
    }

    [Fact]
    public void TwoMarkedSegmentsBecomeOneClipInCombineMode()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(60, 70);
        dialog.MarkRegion(10, 20);
        dialog.OpenDialog(_session, 42);
        dialog.Create();
        var payload = Assert.Single(_sent);
        Assert.Equal("combine", payload.OutputMode);
        Assert.Equal([(60, 70), (10, 20)], Spans(payload.Segments));
    }

    [Fact]
    public void TwoMarkedSegmentsBecomeTwoClipsInSeparateMode()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(60, 70);
        dialog.MarkRegion(10, 20);
        dialog.OpenDialog(_session, 42);
        dialog.SetMode(ClipMode.Separate);
        dialog.Create();
        Assert.Equal([10d, 60d], _sent.Select(payload => payload.StartTime).Order());
    }

    [Fact]
    public void ABlankTitleFallsBackToTheSessionTitle()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.SetTitle("   ");
        dialog.Create();
        Assert.Equal("Session 1", Assert.Single(_sent).Title);
    }

    [Fact]
    public void AudioTrackSettingsTravelWithTheClip()
    {
        var dialog = Dialog();
        dialog.SetAudioTracks([new ClipAudioTrack("t1", "Game audio", false, 0.8), new ClipAudioTrack("t2", "Mic", true, 1)]);
        dialog.OpenDialog(_session, 42);
        // Opening clears the per-track overrides, as useClipDialog does; the defaults return with
        // the next track list.
        Assert.Empty(dialog.MutedAudioTracks);
        dialog.SetAudioTracks(dialog.AudioTracks);
        Assert.Equal(0.8, dialog.VolumeOf("t1"));
        Assert.Equal(["t2"], dialog.MutedAudioTracks);
        dialog.SetAudioVolume("t1", 1.7);
        dialog.ToggleAudioMuted("t2");
        dialog.ToggleAudioMuted("t1");
        dialog.Create();
        var payload = Assert.Single(_sent);
        Assert.Equal(1, payload.AudioTrackVolumes!["t1"]);
        Assert.Equal(["t1"], payload.MutedAudioTracks!);
    }

    // ---- Import progress ----

    [Fact]
    public void ASentClipIsImporting()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.Create();
        var state = Assert.Single(dialog.Progress.Values);
        Assert.Equal(ClipProgressStatus.Importing, state.Status);
        Assert.True(dialog.InFlight);
    }

    [Fact]
    public void DoneMarksTheClipDone()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.Create();
        var id = dialog.Progress.Keys.Single();
        dialog.ApplyImportProgress(id, "done", null);
        Assert.Equal(ClipProgressStatus.Done, dialog.Progress[id].Status);
        Assert.False(dialog.InFlight);
    }

    [Fact]
    public void ErrorMarksTheClipFailedWithTheMessage()
    {
        var dialog = Dialog();
        dialog.OpenDialog(_session, 42);
        dialog.Create();
        var id = dialog.Progress.Keys.Single();
        dialog.ApplyImportProgress(id, "error", "encoder failed");
        Assert.Equal(new ClipProgress(ClipProgressStatus.Error, id, "Session 1", "encoder failed"), dialog.Progress[id]);
    }

    [Fact]
    public void ProgressForNothingInFlightIsDropped()
    {
        var dialog = Dialog();
        dialog.ApplyImportProgress("missing", "done", null);
        Assert.Empty(dialog.Progress);
    }

    // ---- The clippable duration ----

    [Fact]
    public void MarksAreClampedToTheMediaLength()
    {
        var dialog = Dialog(8);
        dialog.AttachSession(_session);
        dialog.MarkRegion(2, 50);
        Assert.Equal([(2, 8)], Spans(dialog.Regions));
        Assert.Equal(8, dialog.Duration);
    }

    [Fact]
    public void RegionsAreReconciledWhenTheRealDurationArrives()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(1, 3);
        dialog.MarkRegion(5, 15);
        dialog.MarkRegion(37, 47);
        Assert.Equal(3, dialog.Regions.Count);
        dialog.Duration = 8;
        Assert.Equal([(1, 3), (5, 8)], Spans(dialog.Regions));
    }

    [Fact]
    public void TheLoopSelectionGoesWithItsRegion()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(37, 47);
        Assert.Equal(dialog.Regions[0].Id, dialog.SelectedRegionId);
        dialog.Duration = 8;
        Assert.Empty(dialog.Regions);
        Assert.Null(dialog.SelectedRegionId);
    }

    [Fact]
    public void NothingIsSentWhenNoSegmentSurvives()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(37, 47);
        dialog.OpenDialog(_session, 42);
        dialog.Duration = 8;
        dialog.Create();
        Assert.Empty(_sent);
    }

    [Fact]
    public void EveryEditIsRefusedWhileNoLengthIsKnown()
    {
        var dialog = Dialog(0);
        dialog.AttachSession(_session);
        dialog.MarkRegion(10, 20);
        dialog.AddRegion(10, 20);
        Assert.Empty(dialog.Regions);
        dialog.OpenDialog(_session, 42);
        Assert.Empty(dialog.Regions);
        dialog.Create();
        Assert.Empty(_sent);
    }

    [Fact]
    public void TheProposalFitsMediaShorterThanTheDefault()
    {
        var dialog = Dialog(3);
        dialog.OpenDialog(_session, 42);
        Assert.Equal([(0, 3)], Spans(dialog.Regions));
    }

    [Fact]
    public void ATypedBoundIsClampedToTheMediaLength()
    {
        var dialog = Dialog(8);
        dialog.OpenDialog(_session, 4);
        Type(dialog, end: 95);
        Assert.Equal(8, dialog.Regions[0].End);
        Assert.True(dialog.Regions[0].Start >= 0);
    }

    [Fact]
    public void OnlyThePartOfASegmentThatExistsIsSent()
    {
        var dialog = Dialog();
        dialog.AttachSession(_session);
        dialog.MarkRegion(5, 60);
        dialog.OpenDialog(_session, 10);
        dialog.Duration = 8;
        dialog.Create();
        var payload = Assert.Single(_sent);
        Assert.Equal([(5, 8)], Spans(payload.Segments));
        Assert.Equal((5d, 8d), (payload.StartTime, payload.EndTime));
    }

    // ---- Remembered output mode ----

    [Fact]
    public void ShowsTheStoredModeBeforeOpening()
    {
        var dialog = Dialog();
        dialog.SetPreferredMode(ClipMode.Separate);
        Assert.Equal(ClipMode.Separate, dialog.Mode);
        dialog.OpenDialog(_session, 42);
        Assert.Equal(ClipMode.Separate, dialog.Mode);
    }

    [Fact]
    public void FollowsAStoredModeThatArrivesLater()
    {
        var dialog = Dialog();
        dialog.SetPreferredMode(ClipMode.Combine);
        dialog.SetPreferredMode(ClipMode.Separate);
        Assert.Equal(ClipMode.Separate, dialog.Mode);
    }

    [Fact]
    public void KeepsAFreshSelectionBeforeTheStoreCatchesUp()
    {
        var changes = new List<ClipMode>();
        var dialog = Dialog();
        dialog.SetPreferredMode(ClipMode.Combine);
        dialog.PreferenceChanged = changes.Add;
        dialog.SetMode(ClipMode.Separate);
        Assert.Equal(ClipMode.Separate, dialog.Mode);
        Assert.Equal([ClipMode.Separate], changes);
    }

    [Fact]
    public void StoresANewSelectionAndReopensWithIt()
    {
        var changes = new List<ClipMode>();
        var dialog = Dialog();
        dialog.SetPreferredMode(ClipMode.Combine);
        dialog.PreferenceChanged = mode =>
        {
            changes.Add(mode);
            dialog.SetPreferredMode(mode);
        };
        dialog.OpenDialog(_session, 42);
        dialog.SetMode(ClipMode.Separate);
        Assert.Equal([ClipMode.Separate], changes);
        dialog.CloseDialog();
        dialog.OpenDialog(_session, 42);
        Assert.Equal(ClipMode.Separate, dialog.Mode);
    }

    [Fact]
    public void DoesNotStoreASelectionMatchingTheStoredMode()
    {
        var changes = new List<ClipMode>();
        var dialog = Dialog();
        dialog.SetPreferredMode(ClipMode.Combine);
        dialog.PreferenceChanged = changes.Add;
        dialog.OpenDialog(_session, 42);
        dialog.SetMode(ClipMode.Combine);
        Assert.Empty(changes);
    }

    private ClipDialogState Dialog(double duration = MeasuredSeconds)
    {
        var dialog = new ClipDialogState { Duration = duration };
        dialog.Import += _sent.Add;
        return dialog;
    }

    // A bound typed into the dialog's first row, applied the way PlayerView applies it.
    private static void Type(ClipDialogState dialog, double? start = null, double? end = null)
    {
        var region = dialog.Regions[0];
        var withStart = ClipModel.ResizeRegionStart(region, start ?? region.Start, dialog.Duration);
        var withEnd = ClipModel.ResizeRegionEnd(withStart, end ?? withStart.End, dialog.Duration);
        dialog.UpdateRegion(region.Id, withEnd.Start, withEnd.End);
    }
}

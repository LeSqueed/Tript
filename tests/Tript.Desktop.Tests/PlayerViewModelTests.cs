// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Media.Imaging;
using Tript.App;
using Tript.Desktop.Player;
using Tript.Desktop.Player.Model;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests;

// PlayerView.test.tsx and PlayerView.clip.test.tsx, against the view model with a fake host and a
// fake engine. Nothing here needs an Avalonia dispatcher: the view model only raises
// PropertyChanged and fills ObservableCollections.
public sealed class PlayerViewModelTests
{
    private readonly FakeHost _host = new();
    private readonly FakeEngine _engine = new();

    // ---- Bookmarks ----

    [Fact]
    public void BSendsAManualBookmarkAtTheCurrentTime()
    {
        var vm = Player(Recording(2, "sessions/b.mp4"));
        vm.OnDuration(100);
        vm.Seek(42);
        vm.Handle(PlayerShortcut.Bookmark);
        AssertWire(new { contentType = "recording", filePath = "sessions/b.mp4", id = "", time = 42d, type = "manual" },
            _host.Single("AddBookmark"));
    }

    [Fact]
    public void AClipCannotBeBookmarked()
    {
        var clip = Recording(1, "clips/a.mp4");
        clip.ContentType = "clip";
        var vm = Player(clip);
        Assert.False(vm.CanBookmark);
        vm.Handle(PlayerShortcut.Bookmark);
        Assert.DoesNotContain(_host.Sent, entry => entry.Method == "AddBookmark");
    }

    [Fact]
    public void DeletesAManualBookmarkById()
    {
        var item = Recording(3, "sessions/manual.mp4");
        item.Bookmarks = [Bookmark("m1", "manual", 30)];
        var vm = Player(item);
        var row = Assert.Single(vm.BookmarkRows);
        Assert.True(row.CanDelete);
        vm.DeleteBookmark(row.Bookmark);
        AssertWire(new { contentType = "recording", filePath = "sessions/manual.mp4", id = "m1" }, _host.Single("DeleteBookmark"));
    }

    [Fact]
    public void OffersABookmarksTabOnlyWhenTheRecordingHasBookmarks()
    {
        var with = Recording(1, "sessions/a.mp4");
        with.Bookmarks = [Bookmark("k1", "kill", 20, "Clutch"), Bookmark("k2", "goal", 80)];
        Assert.True(Player(with).HasBookmarksTab);
        Assert.False(Player(Recording(2, "sessions/b.mp4")).HasBookmarksTab);
    }

    [Fact]
    public void HidingAKindDropsItsBookmarks()
    {
        var item = Recording(1, "sessions/a.mp4");
        item.Bookmarks = [Bookmark("k1", "kill", 20, "Clutch"), Bookmark("k2", "goal", 80)];
        var vm = Player(item);
        Assert.Equal(2, vm.VisibleBookmarks.Count);
        vm.BookmarkKinds.Single(kind => kind.Type == "kill").Shown = false;
        Assert.Equal(["k2"], vm.VisibleBookmarks.Select(bookmark => bookmark.Id));
        Assert.Equal(["k2"], vm.BookmarkRows.Select(row => row.Bookmark.Id));
        Assert.Equal("Nothing matches the types you picked.", vm.BookmarkEmptyText);
    }

    [Fact]
    public void TheActiveBookmarkRowFollowsThePlayhead()
    {
        var item = Recording(1, "sessions/a.mp4");
        item.Bookmarks = [Bookmark("k1", "kill", 20), Bookmark("k2", "goal", 80)];
        var vm = Player(item);
        vm.OnDuration(100);
        vm.Seek(50);
        Assert.Equal(["k1"], vm.BookmarkRows.Where(row => row.IsActive).Select(row => row.Bookmark.Id));
    }

    // ---- Escape and the shortcuts ----

    [Fact]
    public void EscapeClearsAPendingClipStartBeforeLeaving()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(100);
        vm.Handle(PlayerShortcut.MarkIn);
        Assert.Equal(0, vm.MarkInTime);

        vm.Handle(PlayerShortcut.Escape);
        Assert.Null(vm.MarkInTime);
        Assert.Equal(0, _host.Left);

        vm.Handle(PlayerShortcut.Escape);
        Assert.Equal(1, _host.Left);
    }

    [Fact]
    public void EscapeLeavesFullscreenFirst()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.ToggleFullscreen();
        vm.Handle(PlayerShortcut.Escape);
        Assert.False(vm.IsFullscreen);
        Assert.Equal([true, false], _host.Fullscreen);
        Assert.Equal(0, _host.Left);
    }

    [Fact]
    public void ArrowKeysSeekExactly()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.Handle(PlayerShortcut.SeekForward);
        Assert.Equal(5, vm.CurrentTime);
        Assert.Equal((5d, true), _engine.Seeks[^1]);
        vm.Handle(PlayerShortcut.SeekBack);
        vm.Handle(PlayerShortcut.SeekBack);
        Assert.Equal(0, vm.CurrentTime);
    }

    [Fact]
    public void SpaceTogglesPlayAndPause()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        Assert.True(vm.Playing);
        vm.Handle(PlayerShortcut.TogglePlay);
        Assert.True(_engine.Paused[^1]);
        vm.OnPaused(true);
        vm.Handle(PlayerShortcut.TogglePlay);
        Assert.False(_engine.Paused[^1]);
    }

    [Fact]
    public void FTogglesTheFavourite()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Handle(PlayerShortcut.Favorite);
        AssertWire(new { contentType = "recording", filePath = "sessions/a.mp4", favorite = true }, _host.Single("ToggleFavorite"));
    }

    [Fact]
    public void AHighlightsOnlyPlaceholderCannotBeFavourited()
    {
        var item = Recording(1, "sessions/a.mp4");
        item.HighlightsOnly = true;
        Player(item).ToggleFavorite();
        Assert.Empty(_host.Sent);
    }

    // ---- Navigation ----

    [Fact]
    public void StartsPlayingWhenTheEngineAttaches()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        Assert.Equal(("rec:sessions/a.mp4", true), _engine.Loads.Single());
        Assert.True(vm.Playing);
    }

    [Fact]
    public void NextAndPreviousStopAtTheEnds()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        Assert.False(vm.CanNavigatePrevious);
        Assert.True(vm.CanNavigateNext);
        vm.Handle(PlayerShortcut.Next);
        Assert.Equal("Session 2", vm.Title);
        Assert.True(vm.CanNavigatePrevious);
        vm.Handle(PlayerShortcut.Next);
        Assert.Equal("Session 3", vm.Title);
        Assert.False(vm.CanNavigateNext);
        vm.Handle(PlayerShortcut.Next);
        Assert.Equal("Session 3", vm.Title);
        vm.Handle(PlayerShortcut.Previous);
        vm.Handle(PlayerShortcut.Previous);
        vm.Handle(PlayerShortcut.Previous);
        Assert.Equal("Session 1", vm.Title);
        Assert.Equal(["sessions/b.mp4", "sessions/c.mp4", "sessions/b.mp4", "sessions/a.mp4"],
            _host.Shown.Select(item => item.FilePath));
    }

    [Fact]
    public void NavigatingResetsThePlayheadAndThePositionLabel()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.OnDuration(100);
        vm.Seek(80);
        Assert.Equal("1 of 3", vm.ItemPosition);
        vm.Navigate(1);
        Assert.Equal(0, vm.CurrentTime);
        Assert.Equal("2 of 3", vm.ItemPosition);
    }

    [Fact]
    public void NavigatingKeepsPlaying()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.Navigate(1);
        Assert.Equal(("rec:sessions/b.mp4", true), _engine.Loads[^1]);
        Assert.True(vm.Playing);
    }

    [Fact]
    public void NavigatingKeepsPaused()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.OnPaused(true);
        vm.Navigate(1);
        Assert.Equal(("rec:sessions/b.mp4", false), _engine.Loads[^1]);
        Assert.False(vm.Playing);
    }

    [Fact]
    public void SelectingFromThePlaylistKeepsThePlayState()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.OnPaused(true);
        vm.SelectNavigationItem(2);
        Assert.Equal(("rec:sessions/c.mp4", false), _engine.Loads[^1]);
        Assert.True(vm.Playlist[2].IsCurrent);
        Assert.False(vm.Playlist[0].IsCurrent);
    }

    [Fact]
    public void KeepsTheChosenSpeedAcrossItems()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.SetPlaybackRate(2);
        vm.Navigate(1);
        Assert.Equal(2, vm.PlaybackRate);
        Assert.Equal(2, _engine.Speeds[^1]);
    }

    [Fact]
    public void AnItemThatLeavesTheLibraryClosesThePlayer()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.ApplyContent([Recording(2, "sessions/b.mp4")]);
        Assert.Equal(1, _host.Left);
    }

    [Fact]
    public void ANewListingRefreshesThePlayingItem()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        var renamed = Recording(1, "sessions/a.mp4");
        renamed.Title = "Renamed";
        vm.ApplyContent([renamed, Recording(3, "sessions/c.mp4")]);
        Assert.Equal("Renamed", vm.Title);
        Assert.Equal(["sessions/a.mp4", "sessions/c.mp4"], vm.Navigation.Select(item => item.FilePath));
        Assert.Equal(0, _host.Left);
    }

    // ---- Volume ----

    [Fact]
    public void AppliesTheVolumeToTheEngine()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.ChangeVolume(0.25);
        Assert.Equal(0.25, _engine.Volumes[^1]);
        Assert.False(_engine.Muted[^1]);
    }

    [Fact]
    public void RecoversSoundAfterTheSliderReachesZeroAndIsUnmuted()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.ChangeVolume(0.7);
        vm.ChangeVolume(0);
        Assert.True(vm.Muted);
        vm.ToggleMute();
        Assert.False(vm.Muted);
        Assert.Equal(0.7, vm.Volume);
        Assert.Equal(0.7, _engine.Volumes[^1]);
        Assert.False(_engine.Muted[^1]);
    }

    [Fact]
    public void MuteAndUnmuteRestoreTheChosenLevel()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.ChangeVolume(0.6);
        vm.ToggleMute();
        Assert.True(_engine.Muted[^1]);
        vm.ToggleMute();
        Assert.False(_engine.Muted[^1]);
        Assert.Equal(0.6, _engine.Volumes[^1]);
    }

    [Fact]
    public void VolumeIsClampedAndKeptAcrossItems()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.ChangeVolume(1.5);
        Assert.Equal(1, vm.Volume);
        vm.ChangeVolume(0.4);
        vm.Navigate(1);
        Assert.Equal(0.4, _engine.Volumes[^1]);
    }

    // ---- Delete ----

    [Fact]
    public void DeleteSendsTheItemAndAdvancesToTheNext()
    {
        var vm = Player(Recording(2, "sessions/b.mp4"), Three());
        vm.Handle(PlayerShortcut.Delete);
        Assert.NotNull(vm.DeleteConfirmation);
        Assert.Empty(_host.Sent);
        vm.ConfirmDelete();
        AssertWire(new { contentType = "recording", fileName = "sessions/b.mp4", permanent = false, deleteLinkedHighlights = false },
            _host.Single("DeleteContent"));
        Assert.Equal("sessions/c.mp4", vm.Item.FilePath);
        Assert.Equal(["sessions/a.mp4", "sessions/c.mp4"], vm.Navigation.Select(item => item.FilePath));
        Assert.Null(vm.DeleteConfirmation);
    }

    [Fact]
    public void DeletingTheLastItemFallsBackToThePreviousOne()
    {
        var vm = Player(Recording(3, "sessions/c.mp4"), Three());
        vm.RequestDelete();
        vm.ConfirmDelete();
        Assert.Equal("sessions/b.mp4", vm.Item.FilePath);
        Assert.Equal(0, _host.Left);
    }

    [Fact]
    public void DeletingTheOnlyItemLeavesThePlayer()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.RequestDelete();
        vm.ConfirmDelete();
        Assert.Equal(1, _host.Left);
    }

    [Fact]
    public void ADeleteCanSkipTheTrashAndTakeLinkedHighlights()
    {
        _host.Preferences.DeleteLinkedHighlightsByDefault = true;
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.RequestDelete();
        Assert.True(vm.DeleteConfirmation!.DeleteLinked);
        vm.DeleteConfirmation.SkipTrash = true;
        vm.ConfirmDelete();
        AssertWire(new { contentType = "recording", fileName = "sessions/a.mp4", permanent = true, deleteLinkedHighlights = true },
            _host.Single("DeleteContent"));
    }

    [Fact]
    public void CancellingADeleteSendsNothing()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.RequestDelete();
        vm.CancelDelete();
        vm.ConfirmDelete();
        Assert.Empty(_host.Sent);
    }

    [Fact]
    public void TheDeleteNoticeCountsLinkedHighlights()
    {
        _host.Preferences.RetentionHours = 72;
        var source = Recording(1, "sessions/a.mp4");
        var highlight = new ContentItem { ContentType = "highlight", FilePath = "highlights/h.mp4", Automated = true, SourceSessionPath = "sessions/a.mp4" };
        var kept = new ContentItem { ContentType = "highlight", FilePath = "highlights/k.mp4", Automated = true, SourceSessionPath = "sessions/a.mp4", Favorite = true };
        var vm = Player(source, [source], [source, highlight, kept]);
        vm.RequestDelete();
        var confirmation = vm.DeleteConfirmation!;
        Assert.Equal("1 item will be moved to the trash, where it can be restored for the next 3 days.", confirmation.Notice);
        confirmation.DeleteLinked = true;
        Assert.Equal("2 items will be moved to the trash, where they can be restored for the next 3 days.", confirmation.Notice);
        Assert.Equal("Move to trash", confirmation.ConfirmLabel);
    }

    // ---- Header actions ----

    [Fact]
    public void RenameSendsTheTrimmedTitle()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.BeginRename();
        vm.TitleDraft = "  Ranked win  ";
        vm.CommitRename();
        AssertWire(new { contentType = "recording", fileName = "sessions/a.mp4", title = "Ranked win" }, _host.Single("RenameContent"));
        Assert.False(vm.EditingTitle);
    }

    [Fact]
    public void AnUnchangedOrCancelledRenameSendsNothing()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.BeginRename();
        vm.CommitRename();
        vm.BeginRename();
        vm.TitleDraft = "Other";
        vm.CancelRename();
        vm.CommitRename();
        Assert.Empty(_host.Sent);
        Assert.Equal("Session 1", vm.TitleDraft);
    }

    [Fact]
    public void OpensTheFileLocation()
    {
        Player(Recording(1, "sessions/a.mp4")).OpenFileLocation();
        AssertWire(new { filePath = "sessions/a.mp4" }, _host.Single("OpenFileLocation"));
    }

    // ---- Clip marks ----

    [Fact]
    public void MarkingWaitsForTheMeasuredLength()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        Assert.False(vm.CanMark);
        Assert.StartsWith("Waiting for the video length.", vm.ClipHint);
        vm.Handle(PlayerShortcut.MarkIn);
        vm.Handle(PlayerShortcut.QuickClip);
        Assert.Null(vm.MarkInTime);
        Assert.Empty(vm.Dialog.Regions);
    }

    [Fact]
    public void InAndOutMarkASegmentBetweenTheTwoPlayheadPositions()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(100);
        Assert.Contains("press I to set a start, then O", vm.ClipHint, StringComparison.Ordinal);
        vm.Seek(20);
        vm.Handle(PlayerShortcut.MarkIn);
        vm.Seek(40);
        vm.Handle(PlayerShortcut.MarkOut);
        Assert.Equal([(20, 40)], Spans(vm.Dialog.Regions));
        Assert.Null(vm.MarkInTime);
        Assert.StartsWith("1 clip ready.", vm.ClipHint);
    }

    [Fact]
    public void ClosingOnTheSameFrameMarksNothingAndKeepsTheStart()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(100);
        vm.Seek(20);
        vm.MarkIn();
        vm.MarkOut();
        Assert.Empty(vm.Dialog.Regions);
        Assert.Equal(20, vm.MarkInTime);
    }

    [Fact]
    public void QuickClipMarksADefaultSegmentAroundThePlayhead()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(100);
        vm.Seek(42);
        vm.Handle(PlayerShortcut.QuickClip);
        Assert.Equal([(37, 47)], Spans(vm.Dialog.Regions));
    }

    [Fact]
    public void QuickClipFitsAVideoShorterThanTheDefault()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(6);
        vm.Seek(3);
        vm.QuickClip();
        Assert.Equal([(0, 6)], Spans(vm.Dialog.Regions));
    }

    [Fact]
    public void TheClipDialogOpensOnlyOnceSomethingIsMarked()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(100);
        vm.OpenClipDialog();
        Assert.False(vm.Dialog.IsOpen);
        vm.QuickClip();
        vm.OpenClipDialog();
        Assert.True(vm.Dialog.IsOpen);
    }

    [Fact]
    public void CreatedClipsAreHandedToTheHostQueue()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(100);
        vm.Seek(42);
        vm.QuickClip();
        vm.OpenClipDialog();
        vm.CreateClips();
        var payload = Assert.Single(_host.Clips);
        Assert.Equal([(37, 47)], Spans(payload.Segments));
        Assert.DoesNotContain(_host.Sent, entry => entry.Method == "CreateClip");
        Assert.True(vm.ClipInFlight);
        vm.ApplyImportProgress(payload.Id, "done", null);
        Assert.False(vm.ClipInFlight);
    }

    [Fact]
    public void MarksAreReconciledWhenTheMediaIsShorter()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.OnDuration(100);
        vm.Seek(5);
        vm.MarkIn();
        vm.Seek(15);
        vm.MarkOut();
        vm.Seek(42);
        vm.QuickClip();
        vm.OnDuration(8);
        Assert.Equal([(5, 8)], Spans(vm.Dialog.Regions));
    }

    [Fact]
    public void ChoosingAModeStoresItAsTheSetting()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.SetClipMode(ClipMode.Separate);
        var settings = Wire(_host.Single("UpdateSettings"))!;
        Assert.Equal("Separate", settings["settings"]!["general"]!["clipOutputMode"]!.GetValue<string>());
        Assert.StartsWith("tript:general:", settings["requestId"]!.GetValue<string>());
    }

    [Fact]
    public void TheStoredModeReachesTheDialog()
    {
        _host.Preferences.ClipOutputMode = ClipMode.Separate;
        var vm = Player(Recording(1, "sessions/a.mp4"));
        Assert.Equal(ClipMode.Separate, vm.Dialog.Mode);
        _host.Preferences.ClipOutputMode = ClipMode.Combine;
        Assert.Equal(ClipMode.Combine, vm.Dialog.Mode);
    }

    [Fact]
    public void StateAudioTracksReachTheDialog()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        _host.Preferences.StateAudioTracks = [new ClipAudioTrack("t1", "Game audio", false, 0.8)];
        Assert.Equal("Game audio", Assert.Single(vm.Dialog.AudioTracks).Device);
    }

    [Fact]
    public void ItemAudioTracksWinOverTheRecorderState()
    {
        _host.Preferences.StateAudioTracks = [new ClipAudioTrack("t1", "Game audio", false, 0.8)];
        var item = Recording(1, "sessions/a.mp4");
        item.AudioTracks = [new AudioTrackInfo { Index = 0, Name = "Desktop" }, new AudioTrackInfo { Index = 1, Name = " " }];
        var vm = Player(item);
        Assert.Equal([("0", "Desktop"), ("1", "Track 2")], vm.Dialog.AudioTracks.Select(track => (track.Id, track.Device)));
    }

    // ---- Segment looping ----

    [Fact]
    public void SelectingASegmentSeeksToItsStartAndSelectingAgainDeselects()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.OnDuration(100);
        vm.Seek(42);
        vm.QuickClip();
        vm.Dialog.SelectRegion(null);
        vm.Seek(80);
        var region = vm.Dialog.Regions[0];

        vm.SelectRegion(region);
        Assert.Equal(region.Id, vm.Dialog.SelectedRegionId);
        Assert.Equal(37, vm.CurrentTime);
        Assert.Equal(region.Id, _engine.Loops[^1].Selected);

        vm.Seek(40);
        vm.SelectRegion(region);
        Assert.Null(vm.Dialog.SelectedRegionId);
        Assert.Equal(40, vm.CurrentTime);
        Assert.Null(_engine.Loops[^1].Selected);
    }

    [Fact]
    public void DraggingTheLoopEndBeforeThePlayheadClosesTheLoop()
    {
        var vm = LoopingAt(46);
        var region = vm.Dialog.Regions[0];
        vm.UpdateRegion(region.Id, 37, 44);
        Assert.Equal(37, vm.CurrentTime);
    }

    [Fact]
    public void DraggingTheLoopStartPastThePlayheadBringsIt()
    {
        var vm = LoopingAt(42);
        var region = vm.Dialog.Regions[0];
        vm.UpdateRegion(region.Id, 44, 47);
        Assert.Equal(44, vm.CurrentTime);
    }

    [Fact]
    public void DraggingTheLoopStartEarlierLeavesThePlayhead()
    {
        var vm = LoopingAt(42);
        var region = vm.Dialog.Regions[0];
        vm.UpdateRegion(region.Id, 30, 47);
        Assert.Equal(42, vm.CurrentTime);
    }

    [Fact]
    public void EditingASegmentThatIsNotLoopingNeverMovesThePlayhead()
    {
        var vm = LoopingAt(46);
        vm.Seek(65);
        vm.MarkIn();
        vm.Seek(75);
        vm.MarkOut();
        vm.SelectRegion(vm.Dialog.Regions[0]);
        vm.Seek(46);
        var other = vm.Dialog.Regions[1];
        vm.UpdateRegion(other.Id, 60, 70);
        Assert.Equal(46, vm.CurrentTime);
    }

    // ---- Audio tracks ----

    [Fact]
    public void ShowsTheAudioPickerOnlyForSeveralTracks()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        Assert.False(vm.ShowAudioPicker);
        vm.OnAudioTracks("rec:sessions/a.mp4", [AudioTrackModelTests.Track(1, isDefault: true, selected: true)]);
        Assert.False(vm.ShowAudioPicker);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3));
        Assert.True(vm.ShowAudioPicker);
        Assert.Equal(["Track 1 · stereo", "Track 2 · stereo", "Track 3 · stereo", "All tracks (mixed)"],
            vm.AudioChoices.Select(choice => choice.Label));
        Assert.Equal("aid1", vm.SelectedAudioKey);
        Assert.Empty(_engine.Audio);
    }

    [Fact]
    public void ParsesMpvsTrackListIntoTheChoices()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4",
            AudioTrackModel.Parse(System.Text.Json.Nodes.JsonNode.Parse(AudioTrackModelTests.TriptRecording)));
        Assert.Equal(["aid1", "aid2", "aid3", "mixed"], vm.AudioChoices.Select(choice => choice.Key));
        Assert.Equal("aid1", vm.SelectedAudioKey);
    }

    [Fact]
    public void NeverNamesUntitledTracksFromAnythingButTheFile()
    {
        var item = Recording(1, "sessions/a.mp4");
        item.AudioTracks = [new AudioTrackInfo { Index = 0, Name = "Game" }, new AudioTrackInfo { Index = 1, Name = "Discord + Mic" }];
        _host.Preferences.ApplySettings(System.Text.Json.JsonDocument.Parse(
            """{"settings":{"audio":{"tracks":[{"name":"Game"},{"name":"Mic"}]}}}""").RootElement);
        var vm = Player(item);
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(2));
        Assert.Equal(["Track 1 · stereo", "Track 2 · stereo", "All tracks (mixed)"], vm.AudioChoices.Select(choice => choice.Label));
    }

    [Fact]
    public void TheRecordedLayoutDecidesWhetherToOfferTheMix()
    {
        var item = Recording(1, "sessions/a.mp4");
        item.AudioTracks =
        [
            new AudioTrackInfo { Index = 0, Name = "All audio", Sources = ["Desktop Audio", "Microphone"] },
            new AudioTrackInfo { Index = 1, Name = "Microphone", Sources = ["Microphone"] },
        ];
        var vm = Player(item);
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(2));
        Assert.Equal(["aid1", "aid2"], vm.AudioChoices.Select(choice => choice.Key));
    }

    [Fact]
    public void IgnoresATrackListForAnotherFile()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.Navigate(1);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(2));
        vm.OnAudioTracks(null, Tracks(2));
        Assert.False(vm.ShowAudioPicker);
    }

    [Fact]
    public void PickingATrackOrTheMixDrivesTheEngine()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3));
        vm.SelectAudio("aid2");
        Assert.Equal("aid2", vm.SelectedAudioKey);
        vm.SelectAudio("mixed");
        vm.SelectAudio("mixed");
        vm.SelectAudio("nope");
        Assert.Equal([(2, null), (null, "[aid1][aid2][aid3]amix=inputs=3:normalize=0[ao]")], _engine.Audio);
        // The track list mpv sends after the switch does not undo it.
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3, selected: 2));
        Assert.Equal("mixed", vm.SelectedAudioKey);
    }

    [Fact]
    public void GoingBackFromTheMixToTheSameTrackSelectsItAgain()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3));
        var mix = (default(int?), (string?)"[aid1][aid2][aid3]amix=inputs=3:normalize=0[ao]");
        vm.SelectAudio("aid2");
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3, selected: 2));
        vm.SelectAudio("mixed");
        // While mixing, mpv lists the first track as selected; that must not pull the pick back.
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3, selected: 1));
        Assert.Equal("mixed", vm.SelectedAudioKey);
        vm.SelectAudio("aid2");
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3, selected: 2));
        vm.SelectAudio("aid1");
        vm.SelectAudio("mixed");
        vm.SelectAudio("aid1");
        Assert.Equal("aid1", vm.SelectedAudioKey);
        Assert.Equal([(2, null), mix, (2, null), (1, null), mix, (1, null)], _engine.Audio);
    }

    [Fact]
    public void TheAShortcutCyclesThroughTheChoices()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.Handle(PlayerShortcut.CycleAudio);
        Assert.Empty(_engine.Audio);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(2));
        vm.Handle(PlayerShortcut.CycleAudio);
        vm.Handle(PlayerShortcut.CycleAudio);
        vm.Handle(PlayerShortcut.CycleAudio);
        Assert.Equal([(2, null), (null, "[aid1][aid2]amix=inputs=2:normalize=0[ao]"), (1, null)], _engine.Audio);
    }

    [Fact]
    public void ThePickCarriesToTheNextItemWithAMatchingTrack()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3));
        vm.SelectAudio("aid3");
        vm.Navigate(1);
        Assert.Null(vm.SelectedAudioKey);
        Assert.False(vm.ShowAudioPicker);
        vm.OnAudioTracks("rec:sessions/b.mp4", Tracks(3));
        Assert.Equal("aid3", vm.SelectedAudioKey);
        Assert.Equal([(3, null), (3, null)], _engine.Audio);
        // A later list for the same file is not a new item.
        vm.OnAudioTracks("rec:sessions/b.mp4", Tracks(3, selected: 3));
        Assert.Equal(2, _engine.Audio.Count);
    }

    [Fact]
    public void WithoutAMatchingTrackTheNextItemPlaysItsDefault()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3));
        vm.SelectAudio("aid3");
        vm.Navigate(1);
        vm.OnAudioTracks("rec:sessions/b.mp4", Tracks(2));
        Assert.Equal("aid1", vm.SelectedAudioKey);
        Assert.Single(_engine.Audio);
        // The pick is kept for an item further on that has the track again.
        vm.Navigate(1);
        vm.OnAudioTracks("rec:sessions/c.mp4", Tracks(3));
        Assert.Equal("aid3", vm.SelectedAudioKey);
    }

    [Fact]
    public void TheMixCarriesOverAndIsRebuiltForTheNextItem()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"), Three());
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", Tracks(3));
        vm.SelectAudio("mixed");
        vm.Navigate(1);
        vm.OnAudioTracks("rec:sessions/b.mp4", []);
        Assert.Single(_engine.Audio);
        vm.OnAudioTracks("rec:sessions/b.mp4", Tracks(2));
        Assert.Equal("mixed", vm.SelectedAudioKey);
        Assert.Equal((null, "[aid1][aid2]amix=inputs=2:normalize=0[ao]"), _engine.Audio[^1]);
    }

    [Fact]
    public void ATitledPickFollowsTheTitleToTheNextItem()
    {
        var first = Recording(1, "sessions/a.mp4");
        var second = Recording(2, "sessions/b.mp4");
        var vm = Player(first, [first, second]);
        vm.Attach(_engine);
        vm.OnAudioTracks("rec:sessions/a.mp4", [AudioTrackModelTests.Track(1, title: "Game"), AudioTrackModelTests.Track(2, title: "Mic")]);
        vm.SelectAudio("aid2");
        vm.Navigate(1);
        vm.OnAudioTracks("rec:sessions/b.mp4", [AudioTrackModelTests.Track(1, title: "Mic"), AudioTrackModelTests.Track(2, title: "Game")]);
        Assert.Equal("aid1", vm.SelectedAudioKey);
        Assert.Equal([(2, null), (1, null)], _engine.Audio);
    }

    [Fact]
    public void DisposeLeavesFullscreen()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.ToggleFullscreen();
        vm.Dispose();
        Assert.Equal([true, false], _host.Fullscreen);
    }

    private PlayerViewModel LoopingAt(double time)
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.OnDuration(100);
        vm.Seek(42);
        vm.QuickClip();
        Assert.Equal(vm.Dialog.Regions[0].Id, vm.Dialog.SelectedRegionId);
        vm.Seek(time);
        return vm;
    }

    private PlayerViewModel Player(ContentItem item, IReadOnlyList<ContentItem>? navigation = null,
        IReadOnlyList<ContentItem>? all = null) =>
        new(_host, item, navigation ?? [item], all);

    private static ContentItem Recording(int n, string filePath) => Session(n, filePath);

    private static IReadOnlyList<AudioTrack> Tracks(int count, int selected = 1) =>
        [.. Enumerable.Range(1, count).Select(id => AudioTrackModelTests.Track(id, language: "und", channels: 2,
            isDefault: id == 1, selected: id == selected))];

    private static ContentItem[] Three() =>
        [Recording(1, "sessions/a.mp4"), Recording(2, "sessions/b.mp4"), Recording(3, "sessions/c.mp4")];

    // ---- Clicking the video ----

    [Fact]
    public void AClickOnTheVideoPausesAndPlays()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.OnVideoClick(leftButton: true, 0, 0, overlayOpen: false);
        Assert.True(_engine.Paused[^1]);
        vm.OnPaused(true);
        vm.OnVideoClick(leftButton: true, 1, -2, overlayOpen: false);
        Assert.False(_engine.Paused[^1]);
    }

    [Theory]
    [InlineData(false, 0, 0, false)]
    [InlineData(true, 5, 0, false)]
    [InlineData(true, 3, 3, false)]
    [InlineData(true, 0, 0, true)]
    public void DragsOtherButtonsAndOverlaysDoNotToggle(bool left, double dx, double dy, bool overlay)
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        var before = _engine.Paused.Count;
        Assert.False(vm.VideoClickToggles(left, dx, dy, overlay));
        vm.OnVideoClick(left, dx, dy, overlay);
        Assert.Equal(before, _engine.Paused.Count);
    }

    [Fact]
    public void NoToggleBeforeTheVideoIsReady()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        Assert.False(vm.VideoClickToggles(true, 0, 0, false));
    }

    [Fact]
    public void NoToggleWhileADialogOrTheTitleEditorIsOpen()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.OnDuration(100);
        Assert.True(vm.VideoClickToggles(true, 0, 0, false));

        vm.RequestDelete();
        Assert.False(vm.VideoClickToggles(true, 0, 0, false));
        vm.CancelDelete();
        Assert.True(vm.VideoClickToggles(true, 0, 0, false));

        vm.BeginRename();
        Assert.False(vm.VideoClickToggles(true, 0, 0, false));
        vm.CancelRename();

        vm.Handle(PlayerShortcut.MarkIn);
        vm.Seek(10);
        vm.Handle(PlayerShortcut.MarkOut);
        vm.OpenClipDialog();
        Assert.True(vm.Dialog.IsOpen);
        Assert.False(vm.VideoClickToggles(true, 0, 0, false));
    }

#if TRIPT_TRAINING
    [Fact]
    public void NoToggleWhileTheLabelEditorIsOpen()
    {
        var vm = Player(Recording(1, "sessions/a.mp4"));
        vm.Attach(_engine);
        vm.Training.Editor = new Tript.Desktop.ViewModels.Training.TrainingSampleEditorViewModel((_, _) => { }, new ManualTimers(), "game-1",
            new Tript.Desktop.Training.TrainingSampleMessage("game-1",
                new Tript.Desktop.Training.TrainingSample { Id = "s", ImageFile = "s.png", ImageWidth = 10, ImageHeight = 10, Labels = [] },
                "data:image/png;base64,image", null),
            [], [], new Tript.Desktop.ViewModels.Training.TrainingSampleEditorOptions(), () => { });
        Assert.False(vm.VideoClickToggles(true, 0, 0, false));
        vm.Training.Editor = null;
        Assert.True(vm.VideoClickToggles(true, 0, 0, false));
    }

#endif
    private sealed class FakeHost : IPlayerHost
    {
        public HostPreferences Preferences { get; } = new();

        public ThumbnailLoader Thumbnails { get; } = (_, _, _) => Task.FromResult<Bitmap?>(null);

        public List<(string Method, object? Parameters)> Sent { get; } = [];

        public List<CreateClipParameters> Clips { get; } = [];

        public List<ContentItem> Shown { get; } = [];

        public List<bool> Fullscreen { get; } = [];

        public int Left { get; private set; }

        public void Send(string method, object? parameters = null) => Sent.Add((method, parameters));

        public string? ResolveRecording(string wirePath) => $"rec:{wirePath}";

        public void EnqueueClip(CreateClipParameters parameters) => Clips.Add(parameters);

        public void LeavePlayer() => Left++;

        public void ItemShown(ContentItem item) => Shown.Add(item);

        public void SetFullscreen(bool fullscreen) => Fullscreen.Add(fullscreen);

        public object? Single(string method) => Assert.Single(Sent, entry => entry.Method == method).Parameters;
    }

    private sealed class FakeEngine : IPlaybackEngine
    {
        public List<(string Path, bool Play)> Loads { get; } = [];

        public List<(double Seconds, bool Exact)> Seeks { get; } = [];

        public List<bool> Paused { get; } = [];

        public List<double> Volumes { get; } = [];

        public List<bool> Muted { get; } = [];

        public List<double> Speeds { get; } = [];

        public List<(IReadOnlyList<TimelineRegion> Regions, string? Selected)> Loops { get; } = [];

        public void Load(string path, bool play) => Loads.Add((path, play));

        public void Seek(double seconds, bool exact) => Seeks.Add((seconds, exact));

        public void SetPaused(bool paused) => Paused.Add(paused);

        public void SetVolume(double volume) => Volumes.Add(volume);

        public void SetMuted(bool muted) => Muted.Add(muted);

        public void SetSpeed(double speed) => Speeds.Add(speed);

        public void SetLoop(IReadOnlyList<TimelineRegion> regions, string? selectedRegionId) => Loops.Add((regions, selectedRegionId));

        public List<(int? TrackId, string? MixGraph)> Audio { get; } = [];

        public void SelectAudio(int? trackId, string? mixGraph) => Audio.Add((trackId, mixGraph));
    }
}

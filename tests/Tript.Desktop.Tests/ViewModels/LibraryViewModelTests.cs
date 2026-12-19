// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Library;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests.ViewModels;

// LibraryView.test.tsx and StorageFreeChip.test.tsx against the view model. The image loading-priority
// and thumbnail failure cases are view behaviour and are not ported.
public sealed class LibraryViewModelTests
{
    private readonly FakeLibraryHost _host = new();

    private static readonly ContentItem Session = Item("cs2.mp4").With(item =>
    {
        item.Title = "Ranked win";
        item.Game = "Counter-Strike 2";
        item.StartTime = Now - 2 * Hour;
        item.DurationSeconds = 1830;
        item.FileSizeBytes = 1_500_000_000;
    });

    private static readonly ContentItem Clip = Item("clip-1.mp4", "clip", "clips/clip-1.mp4").With(item =>
    {
        item.Title = "Nice shot";
        item.Game = "Rocket League";
        item.StartTime = Now - 3 * Day;
        item.DurationSeconds = 3.083333;
        item.FileSizeBytes = 33338;
    });

    private static readonly ContentItem Highlight = Item("highlight-1.mp4", "highlight", "clips/highlight-1.mp4").With(item =>
    {
        item.Title = "Best moment";
        item.Favorite = true;
    });

    private static readonly ContentItem Bare = Item("session-bare.mp4");

    private LibraryViewModel Library(params ContentItem[] items)
    {
        var library = new LibraryViewModel(NoThumbnails, _host);
        library.SetContent(items);
        return library;
    }

    private static List<ContentCardViewModel> Cards(LibraryViewModel library) =>
        [.. library.Recent, .. library.Latest, .. library.Grid];

    private static string[] Titles(LibraryViewModel library) => Cards(library).Select(card => card.Title).ToArray();

    private static ContentCardViewModel Card(LibraryViewModel library, string title) =>
        Cards(library).Single(card => card.Title == title);

    private static string[] Chips(ContentCardViewModel card) => card.Chips.Select(chip => chip.Text).ToArray();

    private static SelectOption Option(IEnumerable<SelectOption> options, string value) => options.Single(option => option.Value == value);

    private DeleteContentParameters SingleDelete()
    {
        var (method, parameters) = Assert.Single(_host.Sent);
        Assert.Equal("DeleteContent", method);
        return Assert.IsType<DeleteContentParameters>(parameters);
    }

    private DeleteMultipleContentParameters SingleBulkDelete()
    {
        var (method, parameters) = Assert.Single(_host.Sent);
        Assert.Equal("DeleteMultipleContent", method);
        return Assert.IsType<DeleteMultipleContentParameters>(parameters);
    }

    private static (string, string, bool) Target(DeleteContentParameters target) =>
        (target.ContentType, target.FileName, target.DeleteLinkedHighlights);

    // ---- The grid ----

    [Fact]
    public void ExposesFavoriteStateAndSendsTheFavoriteCommandFromACard()
    {
        var card = Card(Library(Session), "Ranked win");
        Assert.False(card.Favorite);
        Assert.Equal("Add Ranked win to favorites", card.FavoriteLabel);
        card.ToggleFavoriteCommand.Execute(null);
        var (method, parameters) = Assert.Single(_host.Sent);
        Assert.Equal("ToggleFavorite", method);
        AssertWire(new { contentType = "recording", filePath = "sessions/cs2.mp4", favorite = true }, parameters);
    }

    [Fact]
    public void RendersOneCardPerItemWithTheChipsItCanFillIn()
    {
        var library = Library(Session, Clip);
        Assert.Equal(2, Cards(library).Count);
        var card = Card(library, "Ranked win");
        Assert.Equal("Open Ranked win", card.OpenLabel);
        Assert.Contains("Recording", Chips(card));
        Assert.Contains("Counter-Strike 2", Chips(card));
        Assert.Equal("30:30", card.Duration);
        Assert.Contains("1.4 GB", Chips(card));
        Assert.Contains("Clip", Chips(Card(library, "Nice shot")));
    }

    [Fact]
    public void RendersAnItemWithNoMetadataAtAllWithHonestFallbacks()
    {
        var chips = Chips(Card(Library(Bare), "session-bare.mp4"));
        Assert.Contains("Unknown game", chips);
        Assert.Contains("No date", chips);
    }

    [Fact]
    public void RendersAPlaceholderRatherThanRequestingAThumbnailForAPathlessItem()
    {
        var card = Card(Library(Item("ghost.mp4", filePath: string.Empty)), "ghost.mp4");
        Assert.False(card.ShowThumbnail);
        Assert.True(card.ShowPlaceholder);
    }

    [Fact]
    public void SuppliesOnlyExactPathAutomaticHighlightsInTimelineOrderForMissingVideo()
    {
        var missing = Item("missing.mp4").With(item =>
        {
            item.Title = "Missing session";
            item.VideoMissing = true;
            item.Favorite = true;
        });
        ContentItem Linked(string name, double start, Action<ContentItem>? edit = null) =>
            Item($"{name}.mp4", "clip", $"clips/{name}.mp4").With(item =>
            {
                item.Automated = true;
                item.SourceSessionPath = missing.FilePath;
                item.ClipStartTime = start;
                edit?.Invoke(item);
            });

        var library = Library(
            missing,
            Linked("first", 10),
            Linked("second", 20),
            Linked("manual", 5, item => item.Automated = false),
            Linked("other-source", 1, item => item.SourceSessionPath = "sessions/other.mp4"));

        var card = Card(library, "Missing session");
        Assert.Equal(["clips/first.mp4", "clips/second.mp4"], card.Previews.Select(preview => preview.FilePath));
        Assert.Contains("Highlights only", Chips(card));
    }

    [Fact]
    public void ShowsTheMissingVideoFallbackWithoutRequestingTheRecordingThumbnail()
    {
        var card = Card(Library(Item("gone.mp4").With(item =>
        {
            item.Title = "Gone recording";
            item.VideoMissing = true;
        })), "Gone recording");
        Assert.True(card.ShowMissingPreview);
        Assert.Equal("Source video unavailable", card.MissingMessage);
        Assert.False(card.ShowThumbnail);
    }

    [Fact]
    public void RendersAHighlightsOnlyParentWithExactLinkedPreviewsAndNoFavoriteAction()
    {
        var parent = Item("highlights-only.mp4").With(item =>
        {
            item.Title = "Highlights session";
            item.HighlightsOnly = true;
            item.Favorite = true;
        });
        var linked = Item("linked.mp4", "clip", "clips/linked.mp4").With(item =>
        {
            item.Automated = true;
            item.SourceSessionPath = parent.FilePath;
        });

        var card = Card(Library(parent, linked), "Highlights session");
        Assert.Contains("Highlights-only session", Chips(card));
        Assert.Equal("Highlights-only session", card.MissingMessage);
        Assert.Equal(["clips/linked.mp4"], card.Previews.Select(preview => preview.FilePath));
        Assert.False(card.ShowFavorite);
    }

    [Fact]
    public void OpensTheItemThroughTheShellSeamWhenACardIsActivated()
    {
        var library = Library(Session, Clip);
        Card(library, "Nice shot").OpenCommand.Execute(null);
        var opened = Assert.Single(_host.Opened);
        Assert.Same(Clip, opened.Item);
        Assert.Equal([Session, Clip], opened.Results);
        Assert.False(opened.SessionOrigin);
        var added = Clip.Copy(item =>
        {
            item.FileName = "added.mp4";
            item.FilePath = "clips/added.mp4";
            item.Title = "Added later";
        });
        Assert.Contains("clips/added.mp4", opened.Rebuild!([Session, Clip, added]).Select(item => item.FilePath));
    }

    // ---- Filters and sorting ----

    [Fact]
    public void FiltersByType()
    {
        var library = Library(Session, Clip, Highlight);
        library.FilterClips = true;
        Assert.Equal(["Nice shot"], Titles(library));
        Assert.True(library.FilterClips);
        library.FilterHighlights = true;
        Assert.Equal(["Best moment"], Titles(library));
        library.FavoriteOnly = true;
        Assert.Equal(["Best moment"], Titles(library));
        library.FavoriteOnly = false;
        library.FilterSessions = true;
        Assert.Equal(["Ranked win"], Titles(library));
        library.FilterAll = true;
        Assert.Equal(3, Titles(library).Length);
    }

    [Fact]
    public void OffersOnlyTheGamesThatArePresentPlusAnUnknownOptionWhenSomethingLacksOne()
    {
        var library = Library(Session, Clip, Bare);
        Assert.Equal(["All games", "Counter-Strike 2", "Rocket League", "Unknown game"], library.GameOptions.Select(option => option.Label));
        library.SelectedGame = Option(library.GameOptions, "Rocket League");
        Assert.Equal(["Nice shot"], Titles(library));
    }

    [Fact]
    public void DoesNotOfferTheUnknownGameOptionWhenEveryItemHasAGame() =>
        Assert.Equal(["All games", "Counter-Strike 2", "Rocket League"], Library(Session, Clip).GameOptions.Select(option => option.Label));

    [Fact]
    public void KeepsASelectedGameAsAnOptionAfterAContentPushRemovesItsLastItem()
    {
        var library = Library(Session, Clip);
        library.SelectedGame = Option(library.GameOptions, "Rocket League");
        Assert.Equal(["Nice shot"], Titles(library));
        library.SetContent([Session]);
        Assert.Equal("Rocket League", library.SelectedGame?.Value);
        Assert.Contains("Rocket League", library.GameOptions.Select(option => option.Label));
        Assert.True(library.ShowEmptyFiltered);
    }

    [Fact]
    public void FiltersByDateWindow()
    {
        var library = Library(Session, Clip);
        library.SelectedDate = Option(library.DateOptions, "day");
        Assert.Equal(["Ranked win"], Titles(library));
        library.SelectedDate = Option(library.DateOptions, "week");
        Assert.Equal(2, Titles(library).Length);
    }

    [Fact]
    public void FiltersByFreeTextOverTheTitle()
    {
        var library = Library(Session, Clip);
        library.Search = "nice";
        Assert.Equal(["Nice shot"], Titles(library));
    }

    [Fact]
    public void SortsByDateAndByGame()
    {
        var library = Library(Session, Clip);
        Assert.Equal(["Ranked win", "Nice shot"], Titles(library));
        library.SelectedSort = Option(library.SortOptions, "oldest");
        Assert.Equal(["Ranked win", "Nice shot"], Titles(library));
        library.SelectedSort = Option(library.SortOptions, "game");
        Assert.Equal(["Ranked win", "Nice shot"], Titles(library));
    }

    [Fact]
    public void ClearsEveryFilterButKeepsTheSort()
    {
        var library = Library(Session, Clip);
        library.SelectedSort = Option(library.SortOptions, "oldest");
        library.FilterClips = true;
        library.Search = "nice";
        Assert.True(library.Filtered);
        library.ClearFiltersCommand.Execute(null);
        Assert.Equal(["Ranked win", "Nice shot"], Titles(library));
        Assert.Equal("oldest", library.SelectedSort?.Value);
        Assert.Equal(string.Empty, library.Search);
        Assert.True(library.FilterAll);
        Assert.False(library.Filtered);
    }

    // ---- Pagination ----

    private static ContentItem[] Many() => Enumerable.Range(0, 25).Select(index => Item($"s-{index}.mp4").With(item =>
    {
        item.Title = $"Session {index}";
        item.Game = index < 3 ? "Counter-Strike 2" : "Rocket League";
        item.StartTime = Now - index * Hour;
    })).ToArray();

    [Fact]
    public void PagesTheGridAndReportsThePosition()
    {
        var library = Library(Many());
        Assert.Equal(15, Cards(library).Count);
        Assert.Equal("Page 1 of 2", library.PageText);
        Assert.Equal("25 sessions · 25 items", library.RangeText);
        Assert.False(library.CanPreviousPage);
        library.NextPageCommand.Execute(null);
        Assert.Equal("Page 2 of 2", library.PageText);
        Assert.Equal("25 sessions · 25 items", library.RangeText);
        Assert.Equal(10, Cards(library).Count);
        Assert.False(library.CanNextPage);
        library.PreviousPageCommand.Execute(null);
        Assert.Equal("Page 1 of 2", library.PageText);
    }

    [Fact]
    public void HidesThePaginationControlsWhenEverythingFitsOnOnePage() =>
        Assert.False(Library(Session, Clip).ShowPagination);

    [Fact]
    public void ResetsToPage1OnAFilterChange()
    {
        var library = Library(Many());
        library.NextPageCommand.Execute(null);
        Assert.Equal("Page 2 of 2", library.PageText);
        library.SelectedGame = Option(library.GameOptions, "Counter-Strike 2");
        Assert.Equal(3, Cards(library).Count);
        Assert.False(library.ShowPagination);
        Assert.Contains("3 sessions · 3 items", library.RangeText, StringComparison.Ordinal);
    }

    [Fact]
    public void ResetsToPage1OnASortChange()
    {
        var library = Library(Many());
        library.NextPageCommand.Execute(null);
        library.SelectedSort = Option(library.SortOptions, "oldest");
        Assert.Equal("Page 1 of 2", library.PageText);
        Assert.Equal("Session 24", Titles(library)[0]);
    }

    // ---- Empty states ----

    [Fact]
    public void SaysTheLibraryIsEmptyWhenThereIsNoContentAtAll()
    {
        var library = Library();
        Assert.True(library.ShowEmpty);
        Assert.False(library.ShowEmptyFiltered);
        Assert.False(library.ShowGroups);
        Assert.False(library.ShowGrid);
        library.StartRecordingCommand.Execute(null);
        Assert.Equal("StartRecording", Assert.Single(_host.Sent).Method);
    }

    [Fact]
    public void DistinguishesAFilteredOutGridAndOffersToClearTheFilters()
    {
        var library = Library(Session, Clip);
        library.Search = "nothing matches this";
        Assert.True(library.ShowEmptyFiltered);
        Assert.Contains("None of your 2 items matches these filters", library.EmptyFilteredText, StringComparison.Ordinal);
        library.ClearFiltersCommand.Execute(null);
        Assert.Equal(2, Cards(library).Count);
        Assert.False(library.ShowEmptyFiltered);
    }

    [Fact]
    public void ShowsLoadingUntilTheFirstContentPush()
    {
        var library = new LibraryViewModel(NoThumbnails, _host);
        Assert.True(library.ShowLoading);
        library.SetContent([]);
        Assert.False(library.ShowLoading);
        Assert.True(library.ShowEmpty);
    }

    // ---- Delete and selection ----

    [Fact]
    public void ListsTrashedItemsWhenTheTypeFilterIsTrashAndOnlyThose()
    {
        var library = Library(Session, Clip);
        library.ApplyTrash(Json(new
        {
            entries = new[]
            {
                new TrashEntry
                {
                    Id = "t1",
                    ContentType = "recording",
                    FileName = "deleted.mp4",
                    Title = "Deleted run",
                    DeletedAt = (long)(Now - 60),
                    PurgeAt = (long)(Now + 3600),
                },
            },
            retentionHours = 24,
        }));
        Assert.Equal("Trash (1)", library.TrashLabel);
        library.FilterTrash = true;
        Assert.True(library.ShowingTrash);
        Assert.Equal(["Deleted run"], library.Trash.Rows.Select(row => row.Label));
        Assert.False(library.ShowGroups);
        Assert.False(library.ShowGrid);
    }

    [Fact]
    public void ConfirmsAPerItemDeleteBeforeSendingAnythingAndCancelsCleanly()
    {
        var library = Library(Session, Clip);
        Card(library, "Ranked win").DeleteCommand.Execute(null);
        var dialog = library.Confirmation!;
        Assert.Equal("Delete \"Ranked win\"?", dialog.Title);
        Assert.Contains("moved to the trash", dialog.Notice, StringComparison.Ordinal);
        dialog.CancelCommand.Execute(null);
        Assert.Null(library.Confirmation);
        Assert.Empty(_host.Sent);
    }

    [Fact]
    public void SendsDeleteContentWithNoPermanentFlagForTheTrashPath()
    {
        var library = Library(Session, Clip);
        Card(library, "Nice shot").DeleteCommand.Execute(null);
        library.Confirmation!.ConfirmCommand.Execute(null);
        var delete = SingleDelete();
        Assert.Equal(("clip", "clips/clip-1.mp4", false), Target(delete));
        Assert.False(delete.Permanent);
    }

    [Fact]
    public void SendsPermanentWhenTheSkipTrashCheckboxIsTicked()
    {
        var library = Library(Session);
        Card(library, "Ranked win").DeleteCommand.Execute(null);
        library.Confirmation!.SkipTrash = true;
        library.Confirmation.ConfirmCommand.Execute(null);
        var delete = SingleDelete();
        Assert.Equal(("recording", "sessions/cs2.mp4", false), Target(delete));
        Assert.True(delete.Permanent);
    }

    [Fact]
    public void CombinesPermanentAndLinkedHighlightChoicesForARecording()
    {
        var library = Library(Session);
        Card(library, "Ranked win").DeleteCommand.Execute(null);
        library.Confirmation!.DeleteLinked = true;
        library.Confirmation.SkipTrash = true;
        library.Confirmation.ConfirmCommand.Execute(null);
        var delete = SingleDelete();
        Assert.Equal(("recording", "sessions/cs2.mp4", true), Target(delete));
        Assert.True(delete.Permanent);
    }

    [Fact]
    public void DefaultsAFalseLinkedHighlightSettingUncheckedAndLeavesTheFlagOff()
    {
        var library = Library(Session);
        Card(library, "Ranked win").DeleteCommand.Execute(null);
        Assert.False(library.Confirmation!.DeleteLinked);
        library.Confirmation.ConfirmCommand.Execute(null);
        Assert.Equal(("recording", "sessions/cs2.mp4", false), Target(SingleDelete()));
    }

    [Fact]
    public void AllowsAnUncheckedMissingVideoPlaceholderDeletionWithoutACascadeFlag()
    {
        _host.Preferences.DeleteLinkedHighlightsByDefault = true;
        var placeholder = Session.Copy(item =>
        {
            item.FileName = "missing.mp4";
            item.FilePath = "sessions/missing.mp4";
            item.Title = "Missing session";
            item.VideoMissing = true;
        });
        var library = Library(placeholder);
        Card(library, "Missing session").DeleteCommand.Execute(null);
        Assert.True(library.Confirmation!.DeleteLinked);
        library.Confirmation.DeleteLinked = false;
        library.Confirmation.ConfirmCommand.Execute(null);
        Assert.Equal(("recording", "sessions/missing.mp4", false), Target(SingleDelete()));
    }

    [Fact]
    public void ExcludesFavouritedHighlightsFromTheTrashCountMatchingTheCascade()
    {
        var favourite = Item("highlight-fav.mp4", "clip", "clips/highlight-fav.mp4").With(item =>
        {
            item.Title = "Favourite highlight";
            item.Automated = true;
            item.Favorite = true;
            item.SourceSessionPath = "sessions/cs2.mp4";
        });
        var normal = Item("highlight-1.mp4", "clip", "clips/highlight-1.mp4").With(item =>
        {
            item.Title = "Normal highlight";
            item.Automated = true;
            item.SourceSessionPath = "sessions/cs2.mp4";
        });
        var library = Library(Session, favourite, normal);
        Card(library, "Ranked win").DeleteCommand.Execute(null);
        library.Confirmation!.DeleteLinked = true;
        Assert.Contains("2 items", library.Confirmation.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void CountsAHighlightsOnlyParentAsZeroFilesWhileRetainingItsHighlightCascade()
    {
        var parent = Session.Copy(item =>
        {
            item.FileName = "highlights-only.mp4";
            item.FilePath = "sessions/highlights-only.mp4";
            item.Title = "Highlights session";
            item.HighlightsOnly = true;
        });
        var highlight = Clip.Copy(item =>
        {
            item.Automated = true;
            item.SourceSessionPath = parent.FilePath;
        });
        var library = Library(parent, highlight);
        Card(library, "Highlights session").DeleteCommand.Execute(null);
        Assert.Contains("0 items", library.Confirmation!.Notice, StringComparison.Ordinal);
        library.Confirmation.DeleteLinked = true;
        Assert.Contains("1 item", library.Confirmation.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void DoesNotOfferOrSendTheLinkedHighlightChoiceForClipOnlyDeletion()
    {
        _host.Preferences.DeleteLinkedHighlightsByDefault = true;
        var library = Library(Clip);
        Card(library, "Nice shot").DeleteCommand.Execute(null);
        Assert.False(library.Confirmation!.HasCascade);
        library.Confirmation.ConfirmCommand.Execute(null);
        Assert.Equal(("clip", "clips/clip-1.mp4", false), Target(SingleDelete()));
    }

    [Fact]
    public void QuotesTheRetentionTheShellWasPushedNotAHardcoded24Hours()
    {
        _host.Preferences.RetentionHours = 72;
        var library = Library(Session);
        Card(library, "Ranked win").DeleteCommand.Execute(null);
        Assert.Contains("for the next 3 days", library.Confirmation!.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void OffersNoCardCheckboxesUntilSelectionModeIsEnteredAndDropsThemAgainOnDone()
    {
        var library = Library(Session, Clip);
        Assert.All(Cards(library), card => Assert.False(card.ShowSelect));
        Assert.True(library.ShowSelectBar);
        library.ToggleSelectionModeCommand.Execute(null);
        Assert.All(Cards(library), card => Assert.True(card.ShowSelect));
        Assert.True(library.ShowActionBar);
        Assert.Equal("0 selected", library.SelectedCountText);
        library.ToggleSelectionModeCommand.Execute(null);
        Assert.All(Cards(library), card => Assert.False(card.ShowSelect));
        Assert.True(library.ShowSelectBar);
    }

    [Fact]
    public void SelectsTheWholePageAndClearsItAgain()
    {
        var library = Library(Session, Clip);
        library.ToggleSelectionModeCommand.Execute(null);
        Assert.Equal("Select page", library.SelectPageLabel);
        library.ToggleAllOnPageCommand.Execute(null);
        Assert.Equal("2 selected", library.SelectedCountText);
        Assert.Equal("Deselect page", library.SelectPageLabel);
        library.ToggleAllOnPageCommand.Execute(null);
        Assert.Equal("0 selected", library.SelectedCountText);
    }

    [Fact]
    public void BulkDeletesTheSelectionThroughDeleteMultipleContent()
    {
        var library = Library(Session, Clip);
        library.ToggleSelectionModeCommand.Execute(null);
        Card(library, "Ranked win").Selected = true;
        Card(library, "Nice shot").Selected = true;
        Assert.Equal("Delete 2", library.DeleteSelectedLabel);
        library.RequestBulkDeleteCommand.Execute(null);
        Assert.Equal("Delete 2 items?", library.Confirmation?.Title);
        library.Confirmation!.ConfirmCommand.Execute(null);
        var bulk = SingleBulkDelete();
        Assert.Equal([("recording", "sessions/cs2.mp4", false), ("clip", "clips/clip-1.mp4", false)], bulk.Items.Select(Target));
        Assert.False(bulk.Permanent);
        Assert.Equal("0 selected", library.SelectedCountText);
    }

    [Fact]
    public void AppliesOneBulkLinkedHighlightChoiceOnlyToRecordingTargets()
    {
        _host.Preferences.DeleteLinkedHighlightsByDefault = true;
        var library = Library(Session, Clip);
        library.ToggleSelectionModeCommand.Execute(null);
        Card(library, "Ranked win").Selected = true;
        Card(library, "Nice shot").Selected = true;
        library.RequestBulkDeleteCommand.Execute(null);
        Assert.True(library.Confirmation!.DeleteLinked);
        library.Confirmation.ConfirmCommand.Execute(null);
        Assert.Equal([("recording", "sessions/cs2.mp4", true), ("clip", "clips/clip-1.mp4", false)], SingleBulkDelete().Items.Select(Target));
    }

    [Fact]
    public void RemovesTheCascadeFlagFromEveryBulkTargetWhenTheTrueDefaultIsUnchecked()
    {
        _host.Preferences.DeleteLinkedHighlightsByDefault = true;
        var library = Library(Session, Clip);
        library.ToggleSelectionModeCommand.Execute(null);
        library.ToggleAllOnPageCommand.Execute(null);
        library.RequestBulkDeleteCommand.Execute(null);
        library.Confirmation!.DeleteLinked = false;
        library.Confirmation.ConfirmCommand.Execute(null);
        Assert.Equal([("recording", "sessions/cs2.mp4", false), ("clip", "clips/clip-1.mp4", false)], SingleBulkDelete().Items.Select(Target));
    }

    [Fact]
    public void CannotBulkDeleteNothing()
    {
        var library = Library(Session);
        library.ToggleSelectionModeCommand.Execute(null);
        Assert.False(library.HasSelection);
        Assert.Equal("Delete", library.DeleteSelectedLabel);
        library.RequestBulkDeleteCommand.Execute(null);
        Assert.Null(library.Confirmation);
    }

    [Fact]
    public void KeepsASelectionAcrossAContentPushButNotTheItemsThatPushRemoved()
    {
        var library = Library(Session, Clip);
        library.ToggleSelectionModeCommand.Execute(null);
        library.ToggleAllOnPageCommand.Execute(null);
        Assert.Equal("2 selected", library.SelectedCountText);
        library.SetContent([Session]);
        Assert.Equal("1 selected", library.SelectedCountText);
        Assert.True(Card(library, "Ranked win").Selected);
    }

    [Fact]
    public void OnlySelectsWhatTheFiltersStillShow()
    {
        var library = Library(Session, Clip);
        library.FilterClips = true;
        library.ToggleSelectionModeCommand.Execute(null);
        library.ToggleAllOnPageCommand.Execute(null);
        Assert.Equal("1 selected", library.SelectedCountText);
        Assert.Equal("Delete 1", library.DeleteSelectedLabel);
        library.RequestBulkDeleteCommand.Execute(null);
        library.Confirmation!.ConfirmCommand.Execute(null);
        Assert.Equal(("clip", "clips/clip-1.mp4", false), Target(SingleDelete()));
    }

    // ---- Recent sessions and groups ----

    private static readonly ContentItem Newest = Item("ow-2.mp4").With(item =>
    {
        item.Title = "Recording 2";
        item.Game = "Overwatch";
        item.StartTime = Now;
    });

    private static readonly ContentItem Older = Item("ow-1.mp4").With(item =>
    {
        item.Title = "Recording 1";
        item.Game = "Overwatch";
        item.StartTime = Now - Day;
    });

    private static readonly ContentItem CutOfNewest = Item("ow-2-01.mp4", "clip", "clips/ow-2-01.mp4").With(item =>
    {
        item.Title = "Recording 2 - 01";
        item.StartTime = Now;
    });

    [Fact]
    public void MakesTheNewestSessionsARecentShelf()
    {
        var library = Library(Older, Newest, CutOfNewest);
        Assert.True(library.HasRecent);
        Assert.Equal(["Recording 2", "Recording 1"], library.Recent.Select(card => card.Title));
        Assert.Contains("Clips: 1", Chips(library.Recent[0]));
    }

    [Fact]
    public void RendersARecentSessionWithoutAClipsChipWhenItHasNone() =>
        Assert.DoesNotContain(Chips(Assert.Single(Library(Newest).Recent)), chip => chip.StartsWith("Clips:", StringComparison.Ordinal));

    [Fact]
    public void KeepsEveryCardAffordanceOnRecentSessions()
    {
        var card = Assert.Single(Library(Newest).Recent);
        Assert.True(card.ShowDelete);
        Assert.Equal("Delete Recording 2", card.DeleteLabel);
        Assert.True(card.ShowFavorite);
        Assert.Equal("Add Recording 2 to favorites", card.FavoriteLabel);
        Assert.Equal("Open Recording 2", card.OpenLabel);
    }

    [Fact]
    public void OpensARecentSessionAsASession()
    {
        var library = Library(Newest);
        library.Recent[0].OpenCommand.Execute(null);
        var opened = Assert.Single(_host.Opened);
        Assert.Equal("ow-2.mp4", opened.Item.FileName);
        Assert.True(opened.SessionOrigin);
        Assert.NotNull(opened.Rebuild);
    }

    [Fact]
    public void WithdrawsTheRecentShelfOnceTheUserIsFiltering()
    {
        var library = Library(Older, Newest, CutOfNewest);
        Assert.True(library.HasRecent);
        library.Search = "Recording";
        Assert.False(library.HasRecent);
        Assert.True(library.HasLatest);
    }

    [Fact]
    public void FallsBackToTheFlatGridWhenOneKindIsAskedForByName()
    {
        var library = Library(Older, Newest, CutOfNewest);
        library.FilterClips = true;
        Assert.True(library.ShowGrid);
        Assert.False(library.ShowGroups);
    }

    [Fact]
    public void KeepsPlaceholderSessionsOffTheItemGrids()
    {
        var library = Library(
            Item("a.mp4").With(item => (item.Title, item.StartTime) = ("Session A", Now - 1 * Hour)),
            Item("b.mp4").With(item => (item.Title, item.StartTime) = ("Session B", Now - 2 * Hour)),
            Item("c.mp4").With(item => (item.Title, item.StartTime) = ("Session C", Now - 3 * Hour)),
            Item("d.mp4").With(item => (item.Title, item.StartTime, item.VideoMissing) = ("Session D", Now - 4 * Hour, true)));
        Assert.Equal(["Session A", "Session B", "Session C"], library.Recent.Select(card => card.Title));
        Assert.False(library.HasLatest);
    }

    [Fact]
    public void KeepsPlaceholdersOutOfTheSessionsList()
    {
        var library = Library(Item("gone.mp4").With(item => (item.Title, item.VideoMissing) = ("Gone session", true)), Session);
        library.FilterSessions = true;
        Assert.Equal(["Ranked win"], Titles(library));
    }

    // ---- The free space chip ----

    private static object Free(string pressure = "ok") => new
    {
        pressure,
        freeBytes = 128 * Gigabyte,
        totalBytes = 1024 * Gigabyte,
        recordingBlocked = false,
        policyConfirmed = true,
        whenFull = "PauseRecording",
        volumeRoot = "T:",
        root = "T:/Tript",
    };

    [Fact]
    public void StaysOutOfTheWayUntilAStatusHasArrived() => Assert.False(Library(Session).ShowStorageChip);

    [Fact]
    public void SaysNothingWhenTheDriveCouldNotBeRead()
    {
        var library = Library(Session);
        library.ApplyStorageStatus(Json(Free("unknown")));
        Assert.False(library.ShowStorageChip);
    }

    [Fact]
    public void ReportsHowMuchRoomIsLeftButNotTheDriveSize()
    {
        var library = Library(Session);
        library.ApplyStorageStatus(Json(Free()));
        Assert.True(library.ShowStorageChip);
        Assert.Equal("128 GB free", library.StorageText);
        Assert.DoesNotContain("1 TB", library.StorageText, StringComparison.Ordinal);
    }

    [Fact]
    public void TurnsTheDotGreenAmberAndRedAsTheDriveFills()
    {
        var library = Library(Session);
        library.ApplyStorageStatus(Json(Free()));
        Assert.True(library.StorageSuccess);
        library.ApplyStorageStatus(Json(Free("warning")));
        Assert.True(library.StorageWarning);
        library.ApplyStorageStatus(Json(Free("critical")));
        Assert.True(library.StorageError);
    }

    [Fact]
    public void OpensTheStorageSettingsWhenClicked()
    {
        var library = Library(Session);
        library.OpenStorageSettingsCommand.Execute(null);
        Assert.Equal(1, _host.StorageSettingsOpened);
    }

    [Fact]
    public void GetsOutOfTheWayWhilePickingItems()
    {
        var library = Library(Session);
        library.ApplyStorageStatus(Json(Free()));
        Assert.True(library.ShowSelectBar);
        library.ToggleSelectionModeCommand.Execute(null);
        Assert.False(library.ShowSelectBar);
    }
}

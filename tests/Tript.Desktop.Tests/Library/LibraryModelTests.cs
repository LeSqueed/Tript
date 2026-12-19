// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Tript.App;
using Tript.Desktop.Library;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.Library;

// libraryModel.test.ts. The NaN page and page-size cases are not ported: pages are ints here.
public sealed class LibraryModelTests
{
    private static readonly ContentItem RecentSession = Item("cs2-today.mp4").With(item =>
    {
        item.Title = "Ranked win";
        item.Game = "Counter-Strike 2";
        item.StartTime = Now - 2 * Hour;
        item.DurationSeconds = 1830;
        item.FileSizeBytes = 1_500_000_000;
    });

    private static readonly ContentItem OldSession = Item("rl-old.mp4").With(item =>
    {
        item.Title = "Old ranked";
        item.Game = "Rocket League";
        item.StartTime = Now - 60 * Day;
        item.DurationSeconds = 600;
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
        item.SourceSessionPath = RecentSession.FilePath;
        item.ClipStartTime = 20;
    });

    private static readonly ContentItem BareSession = Item("session-bare.mp4");

    private static readonly ContentItem[] All = [RecentSession, Clip, OldSession, BareSession];

    private static LibraryQuery Query() => new();

    private static string[] Labels(IEnumerable<ContentItem> items) => items.Select(LibraryModel.ItemLabel).ToArray();

    private static CatalogueRecord Record(ContentItem item) => LibraryModel.ToRecord(item);

    // ---- Reading the optional wire fields ----

    [Fact]
    public void TreatsAnAbsentNullOrBlankGameAsUnknown()
    {
        Assert.Equal("Counter-Strike 2", LibraryModel.ItemGame(RecentSession));
        Assert.Null(LibraryModel.ItemGame(BareSession));
        Assert.Null(LibraryModel.ItemGame(Item("a.mp4").With(item => item.Game = null)));
        Assert.Null(LibraryModel.ItemGame(Item("a.mp4").With(item => item.Game = "   ")));
    }

    [Fact]
    public void TreatsEpochZeroAndANonFiniteStartTimeAsNoDateAtAll()
    {
        Assert.Null(LibraryModel.ItemDate(Item("a.mp4").With(item => item.StartTime = 0)));
        Assert.Null(LibraryModel.ItemDate(Item("a.mp4").With(item => item.StartTime = double.NaN)));
        Assert.Equal(Now - 2 * Hour, LibraryModel.ItemDate(RecentSession));
    }

    [Fact]
    public void TakesTheDurationFromDurationSecondsFallingBackToEndTime()
    {
        Assert.Equal("0:03", ContentPresentation.Duration(Clip));
        Assert.Equal("2:00", ContentPresentation.Duration(Item("a.mp4").With(item => item.EndTime = 120)));
        Assert.Equal("0:10", ContentPresentation.Duration(Item("a.mp4").With(item =>
        {
            item.DurationSeconds = 10;
            item.EndTime = 120;
        })));
        Assert.Null(ContentPresentation.Duration(BareSession));
        Assert.Null(ContentPresentation.Duration(Item("a.mp4").With(item => item.DurationSeconds = 0)));
    }

    [Fact]
    public void LabelsAnItemByItsTitleFallingBackToTheFileName()
    {
        Assert.Equal("Ranked win", LibraryModel.ItemLabel(RecentSession));
        Assert.Equal("session-bare.mp4", LibraryModel.ItemLabel(BareSession));
        Assert.Equal("a.mp4", LibraryModel.ItemLabel(Item("a.mp4").With(item => item.Title = "  ")));
    }

    [Fact]
    public void NamesEveryContentTypeIncludingTheTwoTheFiltersDoNotMention()
    {
        Assert.Equal("Recording", ContentPresentation.TypeLabel(RecentSession.ContentType));
        Assert.Equal("Clip", ContentPresentation.TypeLabel(Clip.ContentType));
        Assert.Equal("Highlight", ContentPresentation.TypeLabel("highlight"));
        Assert.Equal("Buffer", ContentPresentation.TypeLabel("buffer"));
    }

    // ---- Chip formatting ----

    [Fact]
    public void FormatsADurationAndOmitsTheChipWhenNoneIsDeclared()
    {
        Assert.Equal("30:30", ContentPresentation.Duration(RecentSession));
        Assert.Equal("0:03", ContentPresentation.Duration(Clip));
        Assert.Null(ContentPresentation.Duration(BareSession));
    }

    [Fact]
    public void SaysSoRatherThanRenderingABlankChipWhenThereIsNoDate()
    {
        Assert.Equal(LibraryModel.UnknownDateLabel, LibraryModel.FormatDateChip(BareSession, CultureInfo.InvariantCulture));
        Assert.Equal("No date", LibraryModel.UnknownDateLabel);
        Assert.Contains("2026", LibraryModel.FormatDateChip(RecentSession, CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public void FormatsASizeInBinaryUnitsAndOmitsTheChipWhenTheSizeIsUnknown()
    {
        Assert.Equal("33 KB", ContentPresentation.Size(Clip.FileSizeBytes));
        Assert.Equal("1.4 GB", ContentPresentation.Size(RecentSession.FileSizeBytes));
        Assert.Equal("900 B", ContentPresentation.Size(900));
        Assert.Null(ContentPresentation.Size(BareSession.FileSizeBytes));
        Assert.Null(ContentPresentation.Size(0));
    }

    // ---- The type filter ----

    [Fact]
    public void KeepsClipsAndHighlightsDisjoint()
    {
        Assert.True(Catalogue.TypeMatches(Record(Clip), ContentTypeFilter.Clips));
        Assert.False(Catalogue.TypeMatches(Record(Highlight), ContentTypeFilter.Clips));
        Assert.True(Catalogue.TypeMatches(Record(Highlight), ContentTypeFilter.Highlights));
        Assert.False(Catalogue.TypeMatches(Record(Clip), ContentTypeFilter.Highlights));
        Assert.False(Catalogue.TypeMatches(Record(RecentSession), ContentTypeFilter.Clips));
        Assert.True(Catalogue.TypeMatches(Record(RecentSession), ContentTypeFilter.Sessions));
        Assert.False(Catalogue.TypeMatches(Record(Clip), ContentTypeFilter.Sessions));
    }

    [Theory]
    [InlineData("recording")]
    [InlineData("clip")]
    [InlineData("highlight")]
    [InlineData("buffer")]
    public void LeavesNoContentTypeInvisibleAcrossSessionsClipsAndHighlights(string contentType)
    {
        var record = Record(Item($"{contentType}.mp4", contentType));
        Assert.True(Catalogue.TypeMatches(record, ContentTypeFilter.All));
        Assert.Single(new[] { ContentTypeFilter.Sessions, ContentTypeFilter.Clips, ContentTypeFilter.Highlights },
            filter => Catalogue.TypeMatches(record, filter));
    }

    // ---- Session playlists ----

    [Fact]
    public void PutsThePlayableSessionFirstAndItsChildrenInTimelineOrder()
    {
        var earlyClip = Clip.Copy(item =>
        {
            item.SourceSessionPath = RecentSession.FilePath;
            item.ClipStartTime = 5;
        });
        Assert.Equal([RecentSession, earlyClip, Highlight],
            LibraryModel.SessionPlaylist(RecentSession, [Highlight, OldSession, earlyClip, RecentSession]));
        Assert.Same(RecentSession, LibraryModel.SourceSession(Highlight, [RecentSession, Highlight]));
    }

    [Fact]
    public void OmitsAnUnavailableMainVideoAndFallsThroughToItsFirstChild()
    {
        var missing = RecentSession.Copy(item => item.VideoMissing = true);
        Assert.Equal([Highlight], LibraryModel.SessionPlaylist(missing, [Highlight, missing]));
    }

    // ---- The game filter ----

    [Fact]
    public void MatchesAGameCaseInsensitivelyAndSelectsUnknownGameItemsWithNoGame()
    {
        Assert.True(Catalogue.GameMatches(Record(RecentSession), Catalogue.AnyGame));
        Assert.True(Catalogue.GameMatches(Record(RecentSession), "counter-strike 2"));
        Assert.False(Catalogue.GameMatches(Record(RecentSession), "Rocket League"));
        Assert.True(Catalogue.GameMatches(Record(BareSession), Catalogue.NoGame));
        Assert.False(Catalogue.GameMatches(Record(RecentSession), Catalogue.NoGame));
    }

    [Fact]
    public void DerivesTheGameOptionsFromTheItemsPresentFlaggingTheUnknowns()
    {
        var all = LibraryModel.AvailableGames(All);
        Assert.Equal(["Counter-Strike 2", "Rocket League"], all.Names);
        Assert.True(all.HasUnknown);

        var one = LibraryModel.AvailableGames([RecentSession]);
        Assert.Equal(["Counter-Strike 2"], one.Names);
        Assert.False(one.HasUnknown);

        Assert.Equal(["DOTA 2"], LibraryModel.AvailableGames(
            [Item("a.mp4").With(item => item.Game = "DOTA 2"), Item("b.mp4").With(item => item.Game = "dota 2")]).Names);

        var none = LibraryModel.AvailableGames(Array.Empty<ContentItem>());
        Assert.Empty(none.Names);
        Assert.False(none.HasUnknown);
    }

    // ---- The date filter ----

    [Fact]
    public void KeepsWhatFallsInsideTheTrailingWindow()
    {
        Assert.True(Catalogue.DateMatches(Record(RecentSession), DateRangeFilter.Day, Now));
        Assert.False(Catalogue.DateMatches(Record(Clip), DateRangeFilter.Day, Now));
        Assert.True(Catalogue.DateMatches(Record(Clip), DateRangeFilter.Week, Now));
        Assert.False(Catalogue.DateMatches(Record(OldSession), DateRangeFilter.Month, Now));
        Assert.True(Catalogue.DateMatches(Record(OldSession), DateRangeFilter.Year, Now));
    }

    [Fact]
    public void KeepsEverythingUnderAnyTimeIncludingUndatedItems() =>
        Assert.True(Catalogue.DateMatches(Record(BareSession), DateRangeFilter.Any, Now));

    [Fact]
    public void ExcludesAnUndatedItemFromEveryWindow()
    {
        Assert.False(Catalogue.DateMatches(Record(BareSession), DateRangeFilter.Day, Now));
        Assert.False(Catalogue.DateMatches(Record(BareSession), DateRangeFilter.Year, Now));
    }

    [Fact]
    public void KeepsAnItemTimestampedInTheFutureRatherThanHidingIt()
    {
        var future = Item("future.mp4").With(item => item.StartTime = Now + Day);
        Assert.True(Catalogue.DateMatches(Record(future), DateRangeFilter.Day, Now));
    }

    // ---- The search filter ----

    [Fact]
    public void MatchesTheTitleTheFileNameOrTheGameCaseInsensitively()
    {
        Assert.True(Catalogue.SearchMatches(Record(RecentSession), "ranked"));
        Assert.True(Catalogue.SearchMatches(Record(RecentSession), "COUNTER"));
        Assert.True(Catalogue.SearchMatches(Record(BareSession), "session-bare"));
        Assert.False(Catalogue.SearchMatches(Record(RecentSession), "rocket"));
    }

    [Fact]
    public void MatchesEverythingOnEmptyOrWhitespaceOnlyInput()
    {
        Assert.True(Catalogue.SearchMatches(Record(BareSession), string.Empty));
        Assert.True(Catalogue.SearchMatches(Record(BareSession), "   "));
    }

    // ---- filterItems ----

    [Fact]
    public void AppliesEveryDimensionAtOnce()
    {
        Assert.Equal([Clip], LibraryModel.FilterItems(All, Query() with { Type = ContentTypeFilter.Clips }, Now));
        Assert.Equal([Clip, OldSession], LibraryModel.FilterItems(All, Query() with { Game = "Rocket League" }, Now));
        Assert.Equal([BareSession], LibraryModel.FilterItems(All, Query() with { Game = Catalogue.NoGame }, Now));
        Assert.Equal([RecentSession, Clip], LibraryModel.FilterItems(All, Query() with { Range = DateRangeFilter.Week }, Now));
        Assert.Equal([OldSession], LibraryModel.FilterItems(All,
            Query() with { Type = ContentTypeFilter.Sessions, Game = "Rocket League" }, Now));
        Assert.Equal([Clip], LibraryModel.FilterItems(All, Query() with { Search = "nice" }, Now));
    }

    [Fact]
    public void ReportsWhetherTheQueryIsNarrowingAnything()
    {
        Assert.False(LibraryModel.IsFiltered(Query()));
        Assert.False(LibraryModel.IsFiltered(Query() with { Sort = LibrarySort.Oldest }));
        Assert.True(LibraryModel.IsFiltered(Query() with { Type = ContentTypeFilter.Clips }));
        Assert.True(LibraryModel.IsFiltered(Query() with { Game = Catalogue.NoGame }));
        Assert.True(LibraryModel.IsFiltered(Query() with { Range = DateRangeFilter.Day }));
        Assert.True(LibraryModel.IsFiltered(Query() with { Search = " x " }));
        Assert.False(LibraryModel.IsFiltered(Query() with { Search = "   " }));
    }

    // ---- sortItems ----

    [Fact]
    public void OrdersNewestFirstByDefaultAndOldestFirstOnRequest()
    {
        Assert.Equal(["Ranked win", "Nice shot", "Old ranked", "session-bare.mp4"],
            Labels(LibraryModel.SortItems(All, LibrarySort.Newest)));
        Assert.Equal(["Old ranked", "Nice shot", "Ranked win", "session-bare.mp4"],
            Labels(LibraryModel.SortItems(All, LibrarySort.Oldest)));
    }

    [Fact]
    public void PutsUndatedItemsLastUnderBothDateOrders()
    {
        Assert.Equal("session-bare.mp4", LibraryModel.ItemLabel(LibraryModel.SortItems(All, LibrarySort.Oldest)[^1]));
        Assert.Equal("session-bare.mp4", LibraryModel.ItemLabel(LibraryModel.SortItems(All, LibrarySort.Newest)[^1]));
    }

    [Fact]
    public void GroupsByGameAToZNewestFirstWithinAGameUnknownGamesLast() =>
        Assert.Equal(["Ranked win", "Nice shot", "Old ranked", "session-bare.mp4"],
            Labels(LibraryModel.SortItems(All, LibrarySort.Game)));

    [Fact]
    public void NeverMutatesTheInputArray()
    {
        ContentItem[] input = [.. All];
        LibraryModel.SortItems(input, LibrarySort.Oldest);
        Assert.Equal(All, input);
    }

    [Fact]
    public void BreaksTiesOnTheLabelSoTheOrderIsTotal()
    {
        var b = Item("b.mp4").With(item =>
        {
            item.Title = "Bravo";
            item.StartTime = Now;
        });
        var a = Item("a.mp4").With(item =>
        {
            item.Title = "Alpha";
            item.StartTime = Now;
        });
        Assert.Equal(["Alpha", "Bravo"], Labels(LibraryModel.SortItems([b, a], LibrarySort.Newest)));
        Assert.Equal(["Alpha", "Bravo"], Labels(LibraryModel.SortItems([a, b], LibrarySort.Newest)));
    }

    // ---- Pagination arithmetic ----

    [Fact]
    public void CountsPagesWithAnEmptyListStillBeingPage1Of1()
    {
        Assert.Equal(1, LibraryModel.PageCountFor(0, 12));
        Assert.Equal(1, LibraryModel.PageCountFor(12, 12));
        Assert.Equal(2, LibraryModel.PageCountFor(13, 12));
        Assert.Equal(2, LibraryModel.PageCountFor(24, 12));
    }

    [Fact]
    public void ClampsAPageIntoTheRangeThatExists()
    {
        Assert.Equal(1, LibraryModel.ClampPage(1, 3));
        Assert.Equal(3, LibraryModel.ClampPage(3, 3));
        Assert.Equal(3, LibraryModel.ClampPage(9, 3));
        Assert.Equal(1, LibraryModel.ClampPage(0, 3));
        Assert.Equal(1, LibraryModel.ClampPage(-2, 3));
    }

    // ---- deriveLibrary ----

    private static ContentItem[] Many() => Enumerable.Range(0, 25).Select(index => Item($"s-{index}.mp4").With(item =>
    {
        item.Title = $"Session {index}";
        item.Game = index < 5 ? "Counter-Strike 2" : "Rocket League";
        item.StartTime = Now - index * Hour;
    })).ToArray();

    [Fact]
    public void PagesTheSortedMatchSetAndReportsThePosition()
    {
        var many = Many();
        var page1 = LibraryModel.DeriveLibrary(many, Query() with { PageSize = 12 }, Now);
        Assert.Equal(Enumerable.Range(0, 12).Select(index => $"Session {index}"), Labels(page1.Items));
        Assert.Equal((1, 3, 25, 25, 1, 12, false),
            (page1.Page, page1.PageCount, page1.MatchCount, page1.TotalCount, page1.FirstIndex, page1.LastIndex, page1.Filtered));

        var page3 = LibraryModel.DeriveLibrary(many, Query() with { PageSize = 12, Page = 3 }, Now);
        Assert.Equal(["Session 24"], Labels(page3.Items));
        Assert.Equal((3, 25, 25), (page3.Page, page3.FirstIndex, page3.LastIndex));
    }

    [Fact]
    public void ClampsAPageThatANarrowingFilterHasLeftBehind()
    {
        var narrowed = LibraryModel.DeriveLibrary(Many(), Query() with { PageSize = 12, Page = 3, Game = "Counter-Strike 2" }, Now);
        Assert.Equal(1, narrowed.Page);
        Assert.Equal(1, narrowed.PageCount);
        Assert.Equal(5, narrowed.Items.Count);
        Assert.True(narrowed.Filtered);
    }

    [Fact]
    public void ClampsAPageTheListShrankOutFromUnder()
    {
        var shrunk = LibraryModel.DeriveLibrary(Many()[..13], Query() with { PageSize = 12, Page = 3 }, Now);
        Assert.Equal(2, shrunk.Page);
        Assert.Equal(["Session 12"], Labels(shrunk.Items));
    }

    [Fact]
    public void DistinguishesNoContentAtAllFromNothingMatchingTheFilters()
    {
        var nothing = LibraryModel.DeriveLibrary([], Query(), Now);
        Assert.Equal((0, 0, false, 1), (nothing.TotalCount, nothing.MatchCount, nothing.Filtered, nothing.PageCount));
        Assert.Equal(0, nothing.FirstIndex);
        Assert.Equal(0, nothing.LastIndex);

        var noMatch = LibraryModel.DeriveLibrary(All, Query() with { Search = "nothing matches this" }, Now);
        Assert.Equal((4, 0, true), (noMatch.TotalCount, noMatch.MatchCount, noMatch.Filtered));
    }

    [Fact]
    public void FiltersToPersistedFavoritesWithoutChangingTheSortOrder()
    {
        var favorites = LibraryModel.DeriveLibrary(
        [
            Item("unmarked.mp4").With(item =>
            {
                item.Title = "Unmarked";
                item.StartTime = Now - Hour;
            }),
            Item("favorite.mp4").With(item =>
            {
                item.Title = "Favorite";
                item.Favorite = true;
                item.StartTime = Now;
            }),
        ], Query() with { FavoriteOnly = true }, Now);
        Assert.Equal(["Favorite"], Labels(favorites.Items));
        Assert.True(favorites.Filtered);
    }

    [Fact]
    public void FallsBackToTheDefaultPageSizeWhenHandedANonsensicalOne() =>
        Assert.Equal(3, LibraryModel.DeriveLibrary(Many(), Query() with { PageSize = 0 }, Now).PageCount);

    [Fact]
    public void RendersEveryItemWhenNothingIsFiltered()
    {
        var all = LibraryModel.DeriveLibrary(All, Query(), Now);
        Assert.Equal(4, all.Items.Count);
        Assert.Contains("session-bare.mp4", Labels(all.Items));
        Assert.Equal("Unknown game", LibraryModel.UnknownGameLabel);
    }

    // ---- Grouping clips under their recording ----

    private static ContentItem Link(string fileName, string contentType) => Item(fileName, contentType, $"{contentType}s/{fileName}");

    [Fact]
    public void GroupsAClipUnderTheRecordingItWasCutFrom()
    {
        var groups = LibraryModel.GroupByRecording(
            [Link("session-1.mp4", "recording"), Link("session-1-01.mp4", "clip"), Link("session-2-01.mp4", "clip")]);

        Assert.Equal(2, groups.Count);
        Assert.Equal("session-1.mp4", groups[0].Recording?.FileName);
        Assert.Equal(["session-1-01.mp4"], groups[0].Clips.Select(clip => clip.FileName));
        Assert.Null(groups[1].Recording);
        Assert.Equal(["session-2-01.mp4"], groups[1].Clips.Select(clip => clip.FileName));
    }

    [Fact]
    public void GivesAClipToTheLongestMatchingRecordingNotTheFirst()
    {
        var groups = LibraryModel.GroupByRecording(
            [Link("ow.mp4", "recording"), Link("ow-ranked.mp4", "recording"), Link("ow-ranked-01.mp4", "clip")]);

        Assert.Equal(["ow-ranked-01.mp4"],
            groups.Single(group => group.Recording?.FileName == "ow-ranked.mp4").Clips.Select(clip => clip.FileName));
        Assert.Empty(groups.Single(group => group.Recording?.FileName == "ow.mp4").Clips);
    }

    [Fact]
    public void UsesAnAutomatedClipSourceLinkInsteadOfItsGeneratedFilename()
    {
        var groups = LibraryModel.GroupByRecording(
        [
            Item("session-1.mp4"),
            Item("highlight-random.mp4", "highlight", "clips/highlight-random.mp4").With(item =>
            {
                item.Automated = true;
                item.SourceSessionPath = "sessions/session-1.mp4";
            }),
        ]);

        var group = Assert.Single(groups);
        Assert.Equal(["highlight-random.mp4"], group.Clips.Select(clip => clip.FileName));
    }

    [Fact]
    public void DoesNotLetARecordingClaimAClipThatMerelyStartsWithItsName()
    {
        var groups = LibraryModel.GroupByRecording([Link("ow.mp4", "recording"), Link("owl-01.mp4", "clip")]);

        Assert.Empty(groups.Single(group => group.Recording?.FileName == "ow.mp4").Clips);
        Assert.Equal(["owl-01.mp4"], groups.Single(group => group.Recording is null).Clips.Select(clip => clip.FileName));
    }

    [Fact]
    public void KeepsARecordingWithNoClipsAndPreservesTheOrderItWasGiven()
    {
        var groups = LibraryModel.GroupByRecording(
            [Item("old.mp4").With(item => item.StartTime = Now - Day), Item("new.mp4").With(item => item.StartTime = Now)]);

        Assert.Equal(["old.mp4", "new.mp4"], groups.Select(group => group.Recording?.FileName));
        Assert.Empty(groups[0].Clips);
    }

    [Fact]
    public void NeverAbsorbsANonClipIntoAnotherGroup()
    {
        var groups = LibraryModel.GroupByRecording([Link("session-1.mp4", "recording"), Link("session-1-01.mp4", "buffer")]);

        Assert.Equal(2, groups.Count);
        Assert.All(groups, group => Assert.Empty(group.Clips));
    }

    // ---- deriveGroupedLibrary ----

    private static ContentItem Recording(string name, double startTime) => Item($"{name}.mp4").With(item =>
    {
        item.StartTime = startTime;
        item.Game = "Overwatch";
    });

    private static ContentItem Cut(string name, double startTime) =>
        Item($"{name}.mp4", "clip", $"clips/{name}.mp4").With(item => item.StartTime = startTime);

    [Fact]
    public void PagesOverGroupsSoARecordingIsNeverSplitFromItsClips()
    {
        ContentItem[] items = [Recording("a", Now), Cut("a-01", Now), Cut("a-02", Now), Recording("b", Now - Day), Cut("b-01", Now - Day)];

        var page = LibraryModel.DeriveGroupedLibrary(items, Query() with { PageSize = 1 }, Now);
        var group = Assert.Single(page.Groups);
        Assert.Equal("a.mp4", group.Recording?.FileName);
        Assert.Equal(2, group.Clips.Count);
        Assert.Equal(2, page.PageCount);
        Assert.Equal(2, page.GroupCount);
        Assert.Equal(5, page.MatchCount);
    }

    [Fact]
    public void FollowsTheSortRatherThanImposingItsOwnOrder()
    {
        var oldest = LibraryModel.DeriveGroupedLibrary([Recording("new", Now), Recording("old", Now - Day)],
            Query() with { Sort = LibrarySort.Oldest }, Now);
        Assert.Equal(["old.mp4", "new.mp4"], oldest.Groups.Select(group => group.Recording?.FileName));
    }

    [Fact]
    public void KeepsAClipWhoseRecordingIsGoneInSortOrder()
    {
        var page = LibraryModel.DeriveGroupedLibrary(
            [Recording("a", Now), Cut("gone-01", Now - Hour), Recording("b", Now - Day)], Query(), Now);
        Assert.Equal(["a.mp4", "gone-01.mp4", "b.mp4"],
            page.Groups.Select(group => group.Recording?.FileName ?? group.Clips[0].FileName));
    }

    [Fact]
    public void ClampsAGroupPageThatNoLongerExists()
    {
        var page = LibraryModel.DeriveGroupedLibrary([Recording("a", Now)], Query() with { Page = 9 }, Now);
        Assert.Equal(1, page.Page);
        Assert.Single(page.Groups);
    }

    // ---- lacksMainVideo ----

    [Fact]
    public void FlagsOnlySessionsWithNoPlayableMainVideo()
    {
        Assert.True(LibraryModel.LacksMainVideo(Item("gone.mp4").With(item => item.VideoMissing = true)));
        Assert.True(LibraryModel.LacksMainVideo(Item("poor-signal.mp4").With(item => item.HighlightsOnly = true)));
        Assert.False(LibraryModel.LacksMainVideo(Item("fine.mp4")));
        Assert.False(LibraryModel.LacksMainVideo(Item("live.mp4").With(item => item.Recording = true)));
        Assert.False(LibraryModel.LacksMainVideo(Item("clip.mp4", "clip", "clips/clip.mp4").With(item => item.VideoMissing = true)));
    }

    [Fact]
    public void KeepsTheLibrarysSessionsListPlayableWithoutTouchingOtherTypes()
    {
        var gone = Item("gone.mp4").With(item => item.VideoMissing = true);
        Assert.Equal([RecentSession], LibraryModel.FilterItems([gone, RecentSession], Query() with { Type = ContentTypeFilter.Sessions }, Now));
        Assert.Equal([gone, RecentSession], LibraryModel.FilterItems([gone, RecentSession], Query(), Now));
    }

    // ---- deriveSessions ----

    private static readonly ContentItem Gone = Item("gone.mp4").With(item =>
    {
        item.Title = "Gone session";
        item.VideoMissing = true;
        item.StartTime = Now - Hour;
    });

    private static readonly ContentItem Live = Item("live.mp4").With(item =>
    {
        item.Title = "Live session";
        item.Recording = true;
        item.StartTime = Now;
    });

    [Fact]
    public void ListsEverySessionPlaceholdersAndTheLiveOneIncludedNeverAClip()
    {
        var page = LibraryModel.DeriveSessions([RecentSession, Clip, Gone, Live, BareSession], Query(), Now);
        Assert.Equal(["live.mp4", "gone.mp4", "cs2-today.mp4", "session-bare.mp4"], page.ResultItems.Select(item => item.FileName));
        Assert.Equal(4, page.TotalCount);
    }

    [Fact]
    public void AppliesTheGameDateFavouriteAndSearchDimensions()
    {
        ContentItem[] items = [RecentSession, Clip, Gone, OldSession];
        Assert.Equal([RecentSession], LibraryModel.DeriveSessions(items, Query() with { Game = "Counter-Strike 2" }, Now).ResultItems);
        Assert.Equal([Gone, RecentSession], LibraryModel.DeriveSessions(items, Query() with { Range = DateRangeFilter.Day }, Now).ResultItems);
        Assert.Equal([RecentSession], LibraryModel.DeriveSessions(items, Query() with { Search = "ranked win" }, Now).ResultItems);
        Assert.Empty(LibraryModel.DeriveSessions(items, Query() with { FavoriteOnly = true }, Now).ResultItems);
    }

    [Fact]
    public void DoesNotCountThePageItselfAsAFilter()
    {
        Assert.False(LibraryModel.DeriveSessions(All, Query(), Now).Filtered);
        Assert.True(LibraryModel.DeriveSessions(All, Query() with { Game = "Overwatch" }, Now).Filtered);
    }

    // ---- The size a session costs ----

    private static readonly ContentItem SizedSession = Item("ow.mp4").With(item => item.FileSizeBytes = 1000);

    private static ContentItem Child(string fileName, long size, string? source = null, bool automated = false) =>
        Item(fileName, "highlight", $"highlights/{fileName}").With(item =>
        {
            item.FileSizeBytes = size;
            item.SourceSessionPath = source;
            item.Automated = automated;
        });

    [Fact]
    public void AddsTheClipsAndHighlightsCutFromItToTheSessionItself()
    {
        var totals = LibraryModel.SessionSizeTotals(
        [
            SizedSession,
            Child("ow-h1.mp4", 30, "sessions/ow.mp4", automated: true),
            Child("ow-h2.mp4", 70, "sessions/ow.mp4", automated: true),
            Item("ow-c1.mp4", "clip", "clips/ow-c1.mp4").With(item =>
            {
                item.SourceSessionPath = "sessions/ow.mp4";
                item.FileSizeBytes = 400;
            }),
        ]);

        Assert.Equal(1500, totals["sessions/ow.mp4"]);
    }

    [Fact]
    public void LinksAClipThatCarriesNoSourcePathByItsFileName() =>
        Assert.Equal(1250, LibraryModel.SessionSizeTotals([SizedSession, Child("ow-highlight-1.mp4", 250)])["sessions/ow.mp4"]);

    [Fact]
    public void CountsASessionWithNoClipsAsJustItself() =>
        Assert.Equal(1000, LibraryModel.SessionSizeTotals([SizedSession])["sessions/ow.mp4"]);

    [Fact]
    public void ReportsAHighlightsOnlySessionAsTheSumOfItsHighlights()
    {
        var shell = Item("gone.mp4").With(item => item.HighlightsOnly = true);
        var totals = LibraryModel.SessionSizeTotals([shell, Child("gone-h1.mp4", 640, "sessions/gone.mp4", automated: true)]);

        Assert.Equal(640, totals["sessions/gone.mp4"]);
    }

    [Fact]
    public void LeavesAnOrphanedClipOffEverySession()
    {
        var totals = LibraryModel.SessionSizeTotals([SizedSession, Child("other-h1.mp4", 999, "sessions/missing.mp4", automated: true)]);

        Assert.Equal(1000, totals["sessions/ow.mp4"]);
        Assert.False(totals.ContainsKey("sessions/missing.mp4"));
    }

    [Fact]
    public void DoesNotKeyClipsSoAMixedGridFallsBackToTheirOwnSize() =>
        Assert.False(LibraryModel.SessionSizeTotals([SizedSession, Clip]).ContainsKey(Clip.FilePath));
}

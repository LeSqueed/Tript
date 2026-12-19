// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Player.Model;
using Xunit;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests;

// bookmarks.test.ts and BookmarkPanel.test.tsx's activeBookmarkId.
public sealed class BookmarkModelTests
{
    [Fact]
    public void KnownKindsHaveStableColours()
    {
        Assert.Equal("#f87171", BookmarkModel.Color("kill"));
        Assert.Equal("#4aa8ff", BookmarkModel.Color("goal"));
        Assert.Equal("#a78bfa", BookmarkModel.Color("manual"));
        Assert.Equal("#f472b6", BookmarkModel.Color("play"));
        Assert.NotEqual(BookmarkModel.Color("something-new"), BookmarkModel.Color("manual"));
        Assert.NotEqual(BookmarkModel.Color("something-new"), BookmarkModel.Color("play"));
    }

    [Fact]
    public void UnknownKindsFallBackToTheAccent() =>
        Assert.Equal("#22d3ee", BookmarkModel.Color("something-new"));

    [Fact]
    public void RowLabelAppendsTheSubtype()
    {
        Assert.Equal("Play · Vehicle destroyed", BookmarkModel.RowLabel(Bookmark("p", "play", 1, subtype: "Vehicle destroyed")));
        Assert.Equal("Kill", BookmarkModel.RowLabel(Bookmark("k", "kill", 1)));
    }

    [Theory]
    [InlineData("kill", "Kill")]
    [InlineData("manual", "Manual")]
    [InlineData("something-new", "Something-new")]
    [InlineData("", "Bookmark")]
    public void KindLabelCapitalisesTheWireType(string type, string label) =>
        Assert.Equal(label, BookmarkModel.KindLabel(type));

    [Fact]
    public void BubbleTextNamesTypeTimeAndLabel()
    {
        Assert.Equal("kill · 0:20 · Clutch", BookmarkModel.BubbleText(Bookmark("k1", "kill", 20, "Clutch")));
        Assert.Equal("goal · 1:20", BookmarkModel.BubbleText(Bookmark("k2", "goal", 80)));
    }

    [Fact]
    public void SummaryCountsAndOrdersByTheKnownVocabulary()
    {
        var summary = BookmarkModel.Summarize(
            [Bookmark("a", "manual", 5), Bookmark("b", "kill", 10), Bookmark("c", "death", 20), Bookmark("d", "kill", 30)]);
        Assert.Equal(["kill", "death", "manual"], summary.Select(kind => kind.Type));
        Assert.Equal([2, 1, 1], summary.Select(kind => kind.Count));
        Assert.Equal("Kill", summary[0].Label);
        Assert.Equal(BookmarkModel.Color("kill"), summary[0].Color);
    }

    [Fact]
    public void SummaryPutsUnknownKindsLastSorted()
    {
        var summary = BookmarkModel.Summarize([Bookmark("a", "zebra", 1), Bookmark("b", "goal", 2), Bookmark("c", "aardvark", 3)]);
        Assert.Equal(["goal", "aardvark", "zebra"], summary.Select(kind => kind.Type));
    }

    [Fact]
    public void SummaryIsEmptyWithNoBookmarks() => Assert.Empty(BookmarkModel.Summarize([]));

    [Fact]
    public void FilterDropsHiddenKinds()
    {
        IReadOnlyList<BookmarkItem> bookmarks = [Bookmark("a", "kill", 1), Bookmark("b", "death", 2), Bookmark("c", "manual", 3)];
        Assert.Equal(["a", "c"], BookmarkModel.Filter(bookmarks, new HashSet<string> { "death" }).Select(bookmark => bookmark.Id));
        Assert.Same(bookmarks, BookmarkModel.Filter(bookmarks, new HashSet<string>()));
        Assert.Empty(BookmarkModel.Filter(bookmarks, new HashSet<string> { "kill", "death", "manual" }));
    }

    [Fact]
    public void ActiveBookmarkIsTheLastAtOrBeforeTheTime()
    {
        BookmarkItem[] bookmarks = [Bookmark("k1", "kill", 20), Bookmark("d1", "death", 45), Bookmark("m1", "manual", 80), Bookmark("k2", "kill", 95)];
        Assert.Equal("d1", BookmarkModel.ActiveBookmarkId(bookmarks, 50));
        Assert.Equal("k2", BookmarkModel.ActiveBookmarkId(bookmarks, 95));
        Assert.Null(BookmarkModel.ActiveBookmarkId(bookmarks, 5));
    }
}

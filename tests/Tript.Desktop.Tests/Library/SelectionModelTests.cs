// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Library;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.Library;

// selectionModel.test.ts.
public sealed class SelectionModelTests
{
    private static readonly ContentItem A = Item("a.mp4").With(item => item.Title = "Ranked win");
    private static readonly ContentItem B = Item("b.mp4").With(item => item.Title = "Overtime");
    private static readonly ContentItem Clip = Item("a.mp4", "clip", "clips/a.mp4").With(item => item.Title = "Nice shot");

    private static string Key(ContentItem item) => LibraryModel.SelectionKey(item);

    [Fact]
    public void QualifiesThePathByContentTypeSoAClipAndASessionCannotCollide()
    {
        Assert.Equal("recording:sessions/a.mp4", Key(A));
        Assert.Equal("clip:clips/a.mp4", Key(Clip));
        Assert.NotEqual(Key(A), Key(Clip));
    }

    [Fact]
    public void TogglesAKeyInAndOutKeepingTheOrderItWasFirstSelectedIn()
    {
        var selected = SelectionModel.Toggle([], Key(A));
        selected = SelectionModel.Toggle(selected, Key(B));
        Assert.Equal([Key(A), Key(B)], selected);
        Assert.Contains(Key(A), selected);

        selected = SelectionModel.Toggle(selected, Key(A));
        Assert.Equal([Key(B)], selected);
        Assert.DoesNotContain(Key(A), selected);
    }

    [Fact]
    public void AddsWithoutDuplicatingAndRemovesWithoutDisturbingTheRest()
    {
        var selected = SelectionModel.Add([Key(A)], [Key(A), Key(B)]);
        Assert.Equal([Key(A), Key(B)], selected);

        Assert.Equal([Key(B)], SelectionModel.Remove(selected, [Key(A)]));
        Assert.Equal(selected, SelectionModel.Remove(selected, ["nothing:here"]));
    }

    [Fact]
    public void NeverMutatesTheListItWasGiven()
    {
        List<string> original = [Key(A)];
        SelectionModel.Toggle(original, Key(B));
        SelectionModel.Add(original, [Key(B)]);
        SelectionModel.Remove(original, [Key(A)]);
        Assert.Equal([Key(A)], original);
    }

    [Fact]
    public void ReportsAllSelectedOnlyWhenThePageIsNonEmptyAndFullyCovered()
    {
        string[] keys = [Key(A), Key(B)];
        Assert.True(SelectionModel.AllSelected(keys, keys));
        Assert.False(SelectionModel.AllSelected(keys, [Key(A)]));
        Assert.False(SelectionModel.AllSelected([], []));
    }

    [Fact]
    public void PruneDropsKeysWhoseItemsHaveLeftTheList() =>
        Assert.Equal([Key(A)], SelectionModel.Prune([Key(A), Key(B)], new HashSet<string> { Key(A) }));

    [Fact]
    public void PruneKeepsEverythingThatIsStillThereInOrderAndAcceptsAnySequence()
    {
        string[] selected = [Key(B), Key(A)];
        Assert.Equal(selected, SelectionModel.Prune(selected, new[] { A, B }.Select(Key)));
    }

    [Fact]
    public void ResolvesKeysBackToTheLiveItemsInListOrder() =>
        Assert.Equal([A, Clip], SelectionModel.SelectedItems([A, B, Clip], [Key(Clip), Key(A)]));

    [Fact]
    public void CannotResolveAnItemThatHasGoneSoAStaleKeySendsNothingToTheBackend() =>
        Assert.Empty(SelectionModel.SelectedItems([A], [Key(B)]));

    [Fact]
    public void ListsShortSetsInFull()
    {
        Assert.Equal(string.Empty, SelectionModel.SummarizeNames([]));
        Assert.Equal("Ranked win", SelectionModel.SummarizeNames(["Ranked win"]));
        Assert.Equal("Ranked win and Overtime", SelectionModel.SummarizeNames(["Ranked win", "Overtime"]));
        Assert.Equal("a, b and c", SelectionModel.SummarizeNames(["a", "b", "c"]));
    }

    [Fact]
    public void CountsTheRestOnceNamingThemStopsHelping()
    {
        Assert.Equal("a, b, c and 1 more", SelectionModel.SummarizeNames(["a", "b", "c", "d"]));
        Assert.Equal("a, b and 3 more", SelectionModel.SummarizeNames(["a", "b", "c", "d", "e"], 2));
    }

    [Fact]
    public void IgnoresBlankNamesRatherThanRenderingAGapInTheSentence() =>
        Assert.Equal("a and b", SelectionModel.SummarizeNames(["a", "   ", "b"]));
}

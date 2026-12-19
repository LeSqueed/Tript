// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.RegularExpressions;
using Tript.App;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.ViewModels;

// ContentCard.test.tsx. The thumbnail retry cases are not ported: the native card loads its bitmap
// through the host's loader, with no image URL to retry.
public sealed class ContentCardViewModelTests
{
    private static readonly ContentItem Normal = Item("normal.mp4", "clip", "clips/normal.mp4").With(item => item.Title = "Normal clip");

    private static readonly ContentItem Missing = Item("missing.mp4").With(item =>
    {
        item.Title = "Missing session";
        item.Favorite = true;
        item.VideoMissing = true;
    });

    private static readonly ContentItem Live = Item("live.mp4").With(item =>
    {
        item.Title = "Live session";
        item.Game = "Counter-Strike 2";
        item.Recording = true;
    });

    private static readonly ContentItem HighlightsOnly = Item("highlights-only.mp4").With(item =>
    {
        item.Title = "Highlights session";
        item.Favorite = true;
        item.HighlightsOnly = true;
    });

    private readonly List<ContentItem> _opened = [];
    private readonly List<ContentItem> _deleted = [];
    private readonly List<ContentItem> _favorited = [];
    private readonly List<ContentItem> _toggled = [];

    private static ContentItem Highlight(int index) => Item($"highlight-{index}.mp4", "clip", $"clips/highlight-{index}.mp4").With(item =>
    {
        item.Automated = true;
        item.SourceSessionPath = Missing.FilePath;
        item.ClipStartTime = index;
    });

    private CardActions Actions(bool selectable = false) =>
        new(_opened.Add, _deleted.Add, _favorited.Add, selectable, _ => false, _toggled.Add);

    private static string[] Previews(ContentCardViewModel card) => card.Previews.Select(preview => preview.FilePath).ToArray();

    private static string[] Chips(ContentCardViewModel card) => card.Chips.Select(chip => chip.Text).ToArray();

    // ---- Missing video ----

    [Fact]
    public void CreatesNoPreviewTilesWhileThumbnailLoadingIsInactive()
    {
        var missing = new ContentCardViewModel(Missing, Actions(), previewHighlights: [Highlight(1)], thumbnailsActive: false);
        var live = new ContentCardViewModel(Live, Actions(), highlightsCount: 1, previewHighlights: [Highlight(2)], thumbnailsActive: false);
        Assert.True(missing.ShowMissingPreview);
        Assert.True(live.ShowRecordingPreview);
        Assert.Empty(missing.Previews);
        Assert.Empty(live.Previews);
    }

    [Fact]
    public void UsesAtMostThreeSuppliedHighlightThumbnailsAndKeepsItsFallback()
    {
        var card = new ContentCardViewModel(Missing, Actions(), previewHighlights: [.. new[] { 1, 2, 3, 4 }.Select(Highlight)]);
        Assert.Equal(["clips/highlight-1.mp4", "clips/highlight-2.mp4", "clips/highlight-3.mp4"], Previews(card));
        Assert.False(card.ShowThumbnail);
        Assert.Equal("Source video unavailable", card.MissingMessage);
        Assert.Equal("Open Missing session", card.OpenLabel);
    }

    [Fact]
    public void OmitsFavouriteButRetainsOpenAndDelete()
    {
        var card = new ContentCardViewModel(Missing, Actions());
        Assert.False(card.ShowFavorite);
        Assert.True(card.ShowDelete);
        card.OpenCommand.Execute(null);
        card.DeleteCommand.Execute(null);
        Assert.Equal([Missing], _opened);
        Assert.Equal([Missing], _deleted);
        Assert.Empty(_favorited);
    }

    [Fact]
    public void OffersOnlyTheSelectCheckboxInSelectionMode()
    {
        var card = new ContentCardViewModel(Missing, Actions(selectable: true));
        Assert.False(card.ShowDelete);
        Assert.True(card.ShowSelect);
        Assert.Equal("Select Missing session", card.SelectLabel);
        card.Selected = true;
        Assert.Equal([Missing], _toggled);
        Assert.Empty(_deleted);
    }

    // ---- Highlights-only session ----

    [Fact]
    public void UsesIntentionalWordingAndLinkedPreviewsWithoutOfferingFavorite()
    {
        var card = new ContentCardViewModel(HighlightsOnly, Actions(), previewHighlights: [Highlight(1)]);
        Assert.True(card.ShowMissingPreview);
        Assert.Equal("Highlights-only session", card.MissingMessage);
        Assert.Equal(["clips/highlight-1.mp4"], Previews(card));
        Assert.False(card.ShowFavorite);
        card.OpenCommand.Execute(null);
        Assert.Equal([HighlightsOnly], _opened);
        Assert.Empty(_favorited);
    }

    // ---- Live recording ----

    [Fact]
    public void PresentsTheSessionAsRecordingInProgressWithoutInteractivityUntilItHasHighlights()
    {
        var card = new ContentCardViewModel(Live, Actions(selectable: true));
        Assert.True(card.ShowRecordingPreview);
        Assert.Contains(Live.Game!, Chips(card));
        Assert.False(card.ShowFavorite);
        Assert.False(card.ShowDelete);
        Assert.False(card.ShowSelect);
        Assert.False(card.CanOpen);
        Assert.Equal("Recording in progress: Live session", card.OpenLabel);
        card.OpenCommand.Execute(null);
        Assert.Empty(_opened);
        Assert.Empty(_deleted);
        Assert.Empty(_toggled);
    }

    [Fact]
    public void OpensDirectlyToReviewOnceItHasHighlightsAndShowsThemBehindTheRecordingMarker()
    {
        var card = new ContentCardViewModel(Live, Actions(), highlightsCount: 1, previewHighlights: [Highlight(1)]);
        Assert.Equal(["clips/highlight-1.mp4"], Previews(card));
        Assert.Equal("Open Live session", card.OpenLabel);
        card.OpenCommand.Execute(null);
        Assert.Equal([Live], _opened);
    }

    // ---- The size chip ----

    private static readonly ContentItem Sized = Item("sized.mp4").With(item =>
    {
        item.Title = "Sized session";
        item.FileSizeBytes = Gigabyte;
    });

    [Fact]
    public void ReportsTheFileOnItsOwnWhenNothingElseIsGiven() =>
        Assert.Contains("1 GB", Chips(new ContentCardViewModel(Sized, Actions())));

    [Fact]
    public void ReportsWhatTheWholeSessionCostsWhenThatIsGiven()
    {
        var chips = Chips(new ContentCardViewModel(Sized, Actions(), sizeBytes: 3 * Gigabyte));
        Assert.Contains("3 GB", chips);
        Assert.DoesNotContain("1 GB", chips);
    }

    [Fact]
    public void ShowsNoSizeChipAtAllWhenTheSizeIsUnknown() =>
        Assert.DoesNotContain(Chips(new ContentCardViewModel(Normal, Actions())),
            chip => Regex.IsMatch(chip, @"\d (B|KB|MB|GB)$"));
}

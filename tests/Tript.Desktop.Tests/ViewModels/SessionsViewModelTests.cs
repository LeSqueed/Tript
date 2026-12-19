// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Library;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.ViewModels;

// SessionsView.test.tsx and SessionClipsView.test.tsx.
public sealed class SessionsViewModelTests
{
    private readonly FakeLibraryHost _host = new();
    private StorageStatus? _storage;

    private static readonly ContentItem Session = Item("cs2.mp4").With(item =>
    {
        item.Title = "Ranked win";
        item.Game = "Counter-Strike 2";
        item.StartTime = Now - 2 * Hour;
        item.DurationSeconds = 1830;
        item.FileSizeBytes = 1_500_000_000;
    });

    private static readonly ContentItem Placeholder = Item("gone.mp4").With(item =>
    {
        item.Title = "Gone session";
        item.VideoMissing = true;
        item.StartTime = Now - Hour;
    });

    private static readonly ContentItem Clip = Item("clip-1.mp4", "clip", "clips/clip-1.mp4").With(item =>
    {
        item.Title = "Nice shot";
        item.StartTime = Now - 3 * Hour;
    });

    private SessionsViewModel Sessions(params ContentItem[] items)
    {
        var sessions = new SessionsViewModel(NoThumbnails, _host, () => _storage);
        sessions.SetContent(items);
        return sessions;
    }

    private static ContentCardViewModel Card(SessionsViewModel sessions, string title) =>
        sessions.Cards.Single(card => card.Title == title);

    [Fact]
    public void ListsEverySessionPlaceholdersIncludedAndNeverAClip()
    {
        var sessions = Sessions(Placeholder, Session, Clip);
        Assert.Equal(["Open Gone session", "Open Ranked win"], sessions.Cards.Select(card => card.OpenLabel));
    }

    [Fact]
    public void OpensASessionThroughTheShellSeamWithThePageResultSet()
    {
        var sessions = Sessions(Placeholder, Session);
        Card(sessions, "Ranked win").OpenCommand.Execute(null);
        var opened = Assert.Single(_host.Opened);
        Assert.Same(Session, opened.Item);
        Assert.Equal([Placeholder, Session], opened.Results);
        Assert.True(opened.SessionOrigin);
        Assert.True(opened.FromSessions);
    }

    [Fact]
    public void SendsTheFavoriteCommandFromACard()
    {
        var card = Card(Sessions(Session), "Ranked win");
        Assert.Equal("Add Ranked win to favorites", card.FavoriteLabel);
        card.ToggleFavoriteCommand.Execute(null);
        var (method, parameters) = Assert.Single(_host.Sent);
        Assert.Equal("ToggleFavorite", method);
        TestData.AssertWire(new { contentType = "recording", filePath = "sessions/cs2.mp4", favorite = true }, parameters);
    }

    [Fact]
    public void DeletesThroughTheConfirmationHonouringTheCascadeChoice()
    {
        var linked = Item("linked.mp4", "highlight", "clips/linked.mp4").With(item =>
        {
            item.Automated = true;
            item.SourceSessionPath = Session.FilePath;
        });
        var sessions = Sessions(Session, linked);
        Card(sessions, "Ranked win").DeleteCommand.Execute(null);
        var dialog = sessions.Confirmation!;
        Assert.Equal("Delete linked highlights (favourited highlights are kept)", dialog.CascadeLabel);
        dialog.DeleteLinked = true;
        dialog.ConfirmCommand.Execute(null);

        var (method, parameters) = Assert.Single(_host.Sent);
        Assert.Equal("DeleteContent", method);
        var delete = Assert.IsType<DeleteContentParameters>(parameters);
        Assert.Equal(("recording", "sessions/cs2.mp4", true, false),
            (delete.ContentType, delete.FileName, delete.DeleteLinkedHighlights, delete.Permanent));
        Assert.Null(sessions.Confirmation);
    }

    [Fact]
    public void ExplainsAnEmptyCatalogue()
    {
        var sessions = Sessions();
        Assert.True(sessions.ShowEmpty);
        Assert.False(sessions.ShowEmptyFiltered);
    }

    [Fact]
    public void ExplainsAFilteredOutCatalogueSeparately()
    {
        var sessions = Sessions(Session);
        sessions.Search = "no such title";
        Assert.True(sessions.ShowEmptyFiltered);
        Assert.False(sessions.ShowEmpty);
        Assert.Equal("None of your 1 session matches these filters.", sessions.EmptyFilteredText);
    }

    [Fact]
    public void ShowsTheFreeSpaceChipWithItsPressure()
    {
        _storage = new StorageStatus("warning", 40 * Gigabyte, false, true, "PauseRecording", "T:", "T:/Tript");
        var sessions = Sessions(Session);
        Assert.True(sessions.ShowStorageChip);
        Assert.Equal("40 GB free", sessions.StorageText);
        Assert.Equal("warning", sessions.StorageTone);
    }

    [Fact]
    public void ShowsNoChipBeforeAStatusHasArrived() => Assert.False(Sessions(Session).ShowStorageChip);

    // ---- SessionClipsView ----

    private static readonly ContentItem Recording = Item("session.mp4").With(item => item.Title = "Ranked session");

    private static readonly ContentItem TeamKill = Item("highlight.mp4", "clip", "clips/highlight.mp4").With(item =>
    {
        item.Title = "Team kill";
        item.Favorite = true;
        item.Automated = true;
        item.SourceSessionPath = Recording.FilePath;
    });

    private static SessionClipsViewModel Review(List<ContentItem> favorited, List<ContentItem> deleted) =>
        new(Recording, [TeamKill], "Back to library", new HostPreferences(), NoThumbnails, () => { }, (_, _) => { },
            favorited.Add, deleted.Add);

    [Fact]
    public void OffersFavoriteOnEachHighlightCard()
    {
        List<ContentItem> favorited = [];
        using var review = Review(favorited, []);
        var card = Assert.Single(review.Cards);
        Assert.Equal("Remove Team kill from favorites", card.FavoriteLabel);
        card.ToggleFavoriteCommand.Execute(null);
        Assert.Equal([TeamKill], favorited);
    }

    [Fact]
    public void RoutesCardDeletionThroughItsConfirmationOwner()
    {
        List<ContentItem> deleted = [];
        using var review = Review([], deleted);
        Assert.Equal("Delete Team kill", review.Cards[0].DeleteLabel);
        review.Cards[0].DeleteCommand.Execute(null);
        Assert.Equal([TeamKill], deleted);
    }
}

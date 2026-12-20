// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using Tript.App;
using Tript.Desktop.Player.Model;

namespace Tript.Desktop.ViewModels;

internal enum PlayerPanelTab
{
    Playlist,
    Bookmarks,
}

// One row of the playlist panel (PlaylistPanel.tsx).
internal sealed partial class PlaylistEntryViewModel(ContentItem item, int index, ThumbnailLoader thumbnails) : ObservableObject
{
    private bool _requested;
    private int _generation;

    [ObservableProperty]
    private bool _isCurrent;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    public ContentItem Item { get; } = item;

    public int Index { get; } = index;

    public string Label { get; } = ContentPresentation.Label(item);

    public string TypeLabel { get; } = ContentPresentation.TypeLabel(item.ContentType);

    public string? Duration { get; } = ContentPresentation.Duration(item);

    public string AccessibleName => $"{(IsCurrent ? "Playing" : "Play")} {Label}";

    // Called when the row is realised, so a long playlist only decodes what is on screen.
    public async void EnsureThumbnail()
    {
        if (_requested)
            return;
        _requested = true;
        var generation = _generation;
        Bitmap? bitmap;
        try
        {
            bitmap = await thumbnails(Item.FilePath, ThumbnailWidths.Tile, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (generation != _generation)
            bitmap?.Dispose();
        else
            Thumbnail = bitmap;
    }

    // Called when the row is virtualised away: scrolling a long playlist would otherwise keep every
    // thumbnail it ever showed.
    public void ReleaseThumbnail()
    {
        _generation++;
        _requested = false;
        var bitmap = Thumbnail;
        Thumbnail = null;
        bitmap?.Dispose();
    }
}

internal sealed partial class BookmarkKindViewModel(BookmarkKindSummary summary, bool shown, Action<string> toggle) : ObservableObject
{
    public string Type { get; } = summary.Type;

    public string Label { get; } = summary.Label;

    public string Color { get; } = summary.Color;

    public int Count { get; } = summary.Count;

    public bool Shown
    {
        get => shown;
        set
        {
            if (value == shown)
                return;
            shown = value;
            OnPropertyChanged();
            toggle(Type);
        }
    }
}

internal sealed partial class BookmarkRowViewModel(BookmarkItem bookmark, bool canDelete) : ObservableObject
{
    [ObservableProperty]
    private bool _isActive;

    public BookmarkItem Bookmark { get; } = bookmark;

    public string Label { get; } = BookmarkModel.RowLabel(bookmark);

    public string Time { get; } = TimelineModel.FormatTime(bookmark.Time);

    public string Color { get; } = BookmarkModel.Color(bookmark.Type);

    public bool CanDelete { get; } = canDelete && bookmark.Type == "manual";
}

internal sealed record AudioTrackRow(string Id, string Device, double Volume, bool Muted)
{
    public string Percent => $"{(Muted ? 0 : (int)Math.Round(Volume * 100))}%";
}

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
    private bool _loading;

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
        if (_loading || Thumbnail is not null)
            return;
        _loading = true;
        try
        {
            Thumbnail = await thumbnails(Item.FilePath, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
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

// The delete confirmation for the playing item (ConfirmDeleteDialog.tsx with useDeleteFlow's
// player description).
internal sealed partial class DeleteConfirmationViewModel : ObservableObject
{
    private readonly int _affectedCount;
    private readonly int _cascadeCount;
    private readonly double _retentionHours;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notice), nameof(ConfirmLabel))]
    private bool _skipTrash;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notice))]
    private bool _deleteLinked;

    public DeleteConfirmationViewModel(ContentItem item, IReadOnlyList<ContentItem> items, double retentionHours,
        bool deleteLinkedByDefault)
    {
        Item = item;
        var isRecording = item.ContentType == "recording";
        var placeholder = isRecording && (item.VideoMissing == true || item.HighlightsOnly == true);
        Name = ContentPresentation.Label(item);
        Title = $"Delete {Name}?";
        _affectedCount = placeholder ? 0 : 1;
        HasCascade = isRecording;
        _cascadeCount = isRecording
            ? items.Count(candidate => candidate.Automated && candidate.SourceSessionPath == item.FilePath && !candidate.Favorite)
            : 0;
        _deleteLinked = deleteLinkedByDefault;
        _retentionHours = retentionHours;
    }

    public ContentItem Item { get; }

    public string Name { get; }

    public string Title { get; }

    public bool HasCascade { get; }

    public string CascadeLabel => DeleteText.CascadeLabel;

    public string Notice => DeleteText.Notice(
        _affectedCount + (HasCascade && DeleteLinked ? _cascadeCount : 0), SkipTrash, _retentionHours);

    public string ConfirmLabel => SkipTrash ? "Delete permanently" : "Move to trash";
}

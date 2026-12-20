// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;

namespace Tript.Desktop.ViewModels;

internal enum ChipKind
{
    Type,
    Muted,
    Missing,
    Recording,
}

internal sealed record Chip(string Text, ChipKind Kind = ChipKind.Muted)
{
    public bool IsType => Kind == ChipKind.Type;

    public bool IsMissing => Kind == ChipKind.Missing;

    public bool IsRecording => Kind == ChipKind.Recording;
}

// What a card can do (RecordingGroup.tsx's GroupActions); null actions hide their button.
internal sealed record CardActions(
    Action<ContentItem>? Open = null,
    Action<ContentItem>? Delete = null,
    Action<ContentItem>? ToggleFavorite = null,
    bool Selectable = false,
    Func<ContentItem, bool>? IsSelected = null,
    Action<ContentItem>? ToggleSelected = null);

internal sealed partial class PreviewTileViewModel(string filePath) : ObservableObject
{
    [ObservableProperty]
    private Bitmap? _thumbnail;

    public string FilePath { get; } = filePath;
}

// library/ContentCard.tsx.
internal sealed partial class ContentCardViewModel : ViewModelBase
{
    private readonly CardActions _actions;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    private Bitmap? _thumbnail;

    [ObservableProperty]
    private bool _selected;

    public ContentCardViewModel(ContentItem item, CardActions actions, int clipsCount = 0, int highlightsCount = 0,
        IReadOnlyList<ContentItem>? previewHighlights = null, long? sizeBytes = null, bool thumbnailsActive = true)
    {
        Item = item;
        _actions = actions;
        Title = LibraryModel.ItemLabel(item);
        Duration = ContentPresentation.Duration(item);
        MissingVideo = item.VideoMissing == true;
        HighlightsOnly = item.HighlightsOnly == true;
        LiveRecording = item.Recording == true;
        HighlightsCount = highlightsCount;
        CanOpen = !LiveRecording || highlightsCount > 0;
        ShowThumbnail = thumbnailsActive && !MissingVideo && !HighlightsOnly && !LiveRecording && item.FilePath.Length > 0;
        _selected = actions.IsSelected?.Invoke(item) ?? false;

        var chips = new List<Chip> { new(ContentPresentation.TypeLabel(item.ContentType), ChipKind.Type) };
        if (LiveRecording)
            chips.Add(new Chip(HighlightsOnly ? "Buffering" : "Recording", ChipKind.Recording));
        if (HighlightsOnly && !LiveRecording)
            chips.Add(new Chip("Highlights-only session", ChipKind.Missing));
        if (MissingVideo)
            chips.Add(new Chip("Highlights only", ChipKind.Missing));
        chips.Add(new Chip(LibraryModel.ItemGame(item) ?? LibraryModel.UnknownGameLabel));
        chips.Add(new Chip(LibraryModel.FormatDateChip(item, CultureInfo.CurrentCulture)));
        if (clipsCount > 0)
            chips.Add(new Chip(string.Create(CultureInfo.InvariantCulture, $"Clips: {clipsCount}")));
        if (item.AutomaticClipsProcessing)
            chips.Add(new Chip(item.AutomaticClipsPaused ? "Highlights paused" : "Creating highlights"));
        if (ContentPresentation.Size(sizeBytes ?? item.FileSizeBytes) is { } size)
            chips.Add(new Chip(size));
        Chips = chips;

        if (thumbnailsActive && (LiveRecording || HighlightsOnly || MissingVideo))
        {
            foreach (var highlight in (previewHighlights ?? []).Take(3))
                Previews.Add(new PreviewTileViewModel(highlight.FilePath));
        }
    }

    public ContentItem Item { get; }

    public string Title { get; }

    public string? Duration { get; }

    public bool HasDuration => Duration is not null;

    // .content-card-chips--timed: only the chip row makes room for the duration badge; the title spans the card.
    public Avalonia.Thickness ChipsMargin => HasDuration ? new Avalonia.Thickness(0, 0, 56, 0) : default;

    public bool MissingVideo { get; }

    public bool HighlightsOnly { get; }

    public bool LiveRecording { get; }

    public bool Missing => MissingVideo || HighlightsOnly;

    public int HighlightsCount { get; }

    public bool CanOpen { get; }

    public bool ShowThumbnail { get; }

    public IReadOnlyList<Chip> Chips { get; }

    public ObservableCollection<PreviewTileViewModel> Previews { get; } = [];

    public int PreviewCount => Math.Max(1, Previews.Count);

    public bool ShowRecordingPreview => LiveRecording;

    public bool ShowMissingPreview => !LiveRecording && Missing;

    public string MissingMessage => HighlightsOnly ? "Highlights-only session" : "Source video unavailable";

    public bool ShowPlaceholder => !LiveRecording && !Missing && Thumbnail is null;

    public bool ShowHighlightsBadge => HighlightsCount > 0 || Item.AutomaticClipsProcessing;

    public bool HighlightsBadgeActive => Item.AutomaticClipsProcessing;

    public string HighlightsBadgeLabel => Item.AutomaticClipsProcessing
        ? "Highlights are being created"
        : string.Create(CultureInfo.InvariantCulture, $"{HighlightsCount} highlight{(HighlightsCount == 1 ? string.Empty : "s")}");

    public string OpenLabel => CanOpen
        ? $"Open {Title}"
        : $"{(HighlightsOnly ? "Buffering" : "Recording")} in progress: {Title}";

    public bool ShowSelect => _actions.Selectable && !LiveRecording;

    public bool ShowDelete => _actions.Delete is not null && !LiveRecording && !_actions.Selectable;

    public bool ShowFavorite => _actions.ToggleFavorite is not null && !Missing && !LiveRecording;

    public bool Favorite => Item.Favorite;

    public string FavoriteLabel => Item.Favorite ? $"Remove {Title} from favorites" : $"Add {Title} to favorites";

    public string DeleteLabel => $"Delete {Title}";

    public string SelectLabel => $"Select {Title}";

    [RelayCommand]
    private void Open()
    {
        if (CanOpen)
            _actions.Open?.Invoke(Item);
    }

    [RelayCommand]
    private void Delete() => _actions.Delete?.Invoke(Item);

    [RelayCommand]
    private void ToggleFavorite() => _actions.ToggleFavorite?.Invoke(Item);

    // The checkbox flips Selected itself; the owner's selection follows.
    partial void OnSelectedChanged(bool value)
    {
        if ((_actions.IsSelected?.Invoke(Item) ?? false) != value)
            _actions.ToggleSelected?.Invoke(Item);
    }
}

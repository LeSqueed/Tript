// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;

namespace Tript.Desktop.ViewModels;

internal sealed record Chip(string Text, bool Accent = false);

internal sealed partial class ContentCardViewModel : ViewModelBase
{
    private readonly Action<ContentCardViewModel> _open;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    public ContentCardViewModel(ContentItem item, Action<ContentCardViewModel> open, int clipCount = 0,
        long? sizeBytes = null)
    {
        Item = item;
        _open = open;
        Title = ContentPresentation.Label(item);
        Duration = ContentPresentation.Duration(item);
        HighlightsOnly = item.HighlightsOnly == true || item.VideoMissing == true;
        LiveRecording = item.Recording == true;

        var chips = new List<Chip> { new(ContentPresentation.TypeLabel(item.ContentType)) };
        if (LiveRecording)
            chips.Add(new Chip(item.HighlightsOnly == true ? "Buffering" : "Recording", Accent: true));
        if (item.HighlightsOnly == true && !LiveRecording)
            chips.Add(new Chip("Highlights only", Accent: true));
        if (item.VideoMissing == true)
            chips.Add(new Chip("Highlights only", Accent: true));
        chips.Add(new Chip(ContentPresentation.Game(item) ?? ContentPresentation.UnknownGame));
        chips.Add(new Chip(ContentPresentation.DateChip(item, CultureInfo.CurrentCulture)));
        if (clipCount > 0)
            chips.Add(new Chip(string.Create(CultureInfo.InvariantCulture, $"Clips: {clipCount}")));
        if (ContentPresentation.Size(sizeBytes ?? item.FileSizeBytes) is { } size)
            chips.Add(new Chip(size));
        Chips = chips;
    }

    public ContentItem Item { get; }

    public string Title { get; }

    public string? Duration { get; }

    public bool HasDuration => Duration is not null;

    public bool HighlightsOnly { get; }

    public bool LiveRecording { get; }

    public IReadOnlyList<Chip> Chips { get; }

    public bool CanPlay => !HighlightsOnly && !LiveRecording && Item.FilePath.Length > 0;

    public bool ShowPlaceholder => Thumbnail is null;

    partial void OnThumbnailChanged(Bitmap? value) => OnPropertyChanged(nameof(ShowPlaceholder));

    [RelayCommand]
    private void Open()
    {
        if (CanPlay)
            _open(this);
    }
}

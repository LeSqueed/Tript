// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;

namespace Tript.Desktop.ViewModels;

internal enum LibraryFilter
{
    All,
    Sessions,
    Clips,
    Highlights,
}

// Loads a card's thumbnail; null when there is none (yet).
internal delegate Task<Bitmap?> ThumbnailLoader(string wirePath, CancellationToken cancellationToken);

internal sealed partial class LibraryViewModel : ViewModelBase
{
    private const int RecentCount = 3;
    private const int PageSize = 12;

    private readonly ThumbnailLoader _thumbnails;
    private readonly Action<ContentCardViewModel> _open;
    private readonly Dictionary<string, Bitmap> _thumbnailCache = new(StringComparer.Ordinal);
    private CancellationTokenSource _loads = new();
    private List<ContentItem> _items = [];

    [ObservableProperty]
    private bool _loaded;

    [ObservableProperty]
    private LibraryFilter _filter = LibraryFilter.All;

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    public LibraryViewModel(ThumbnailLoader thumbnails, Action<ContentCardViewModel> open)
    {
        _thumbnails = thumbnails;
        _open = open;
    }

    public ObservableCollection<ContentCardViewModel> Recent { get; } = [];

    // Every item the current filters match, newest first: what the player steps through.
    public IReadOnlyList<ContentItem> Results { get; private set; } = [];

    public IReadOnlyList<ContentItem> Items => _items;

    public ObservableCollection<ContentCardViewModel> Latest { get; } = [];

    public bool HasRecent => Recent.Count > 0;

    public bool HasLatest => Latest.Count > 0;

    public bool IsEmpty => Loaded && Recent.Count == 0 && Latest.Count == 0;

    public string RecentKicker => string.Create(CultureInfo.InvariantCulture, $"{Recent.Count} latest");

    public string LatestKicker => string.Create(CultureInfo.InvariantCulture,
        $"{Latest.Count} item{(Latest.Count == 1 ? string.Empty : "s")}");

    public bool FilterAll { get => Filter == LibraryFilter.All; set { if (value) Filter = LibraryFilter.All; } }

    public bool FilterSessions { get => Filter == LibraryFilter.Sessions; set { if (value) Filter = LibraryFilter.Sessions; } }

    public bool FilterClips { get => Filter == LibraryFilter.Clips; set { if (value) Filter = LibraryFilter.Clips; } }

    public bool FilterHighlights { get => Filter == LibraryFilter.Highlights; set { if (value) Filter = LibraryFilter.Highlights; } }

    public void SetContent(IReadOnlyList<ContentItem> items)
    {
        _items = [.. items];
        Loaded = true;
        Rebuild();
    }

    partial void OnFilterChanged(LibraryFilter value)
    {
        OnPropertyChanged(nameof(FilterAll));
        OnPropertyChanged(nameof(FilterSessions));
        OnPropertyChanged(nameof(FilterClips));
        OnPropertyChanged(nameof(FilterHighlights));
        Rebuild();
    }

    partial void OnSearchChanged(string value) => Rebuild();

    [RelayCommand]
    private void ClearSearch() => Search = string.Empty;

    private void Rebuild()
    {
        _loads.Cancel();
        _loads.Dispose();
        _loads = new CancellationTokenSource();

        var recordings = _items.Where(item => !ContentPresentation.IsClip(item)).ToList();
        var children = _items.Where(ContentPresentation.IsClip)
            .GroupBy(clip => SourceOf(clip, recordings)?.FilePath ?? string.Empty)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        var visible = Newest(_items.Where(Matches)).ToList();
        Results = visible;
        var unfiltered = Filter == LibraryFilter.All && Search.Trim().Length == 0;
        var recent = unfiltered
            ? Newest(recordings).Take(RecentCount).ToList()
            : [];
        var recentPaths = recent.Select(item => item.FilePath).ToHashSet(StringComparer.Ordinal);
        var latest = visible
            .Where(item => !recentPaths.Contains(item.FilePath) && !LacksMainVideo(item))
            .Take(PageSize)
            .ToList();

        Replace(Recent, recent.Select(item =>
        {
            var clips = children.GetValueOrDefault(item.FilePath) ?? [];
            return Card(item, clips.Count, item.FileSizeBytes + clips.Sum(clip => clip.FileSizeBytes));
        }));
        Replace(Latest, latest.Select(item => Card(item)));

        var shown = recent.Concat(latest).Select(item => item.FilePath).ToHashSet(StringComparer.Ordinal);
        foreach (var stale in _thumbnailCache.Keys.Where(path => !shown.Contains(path)).ToList())
            _thumbnailCache.Remove(stale);

        var sessions = recordings.Count;
        Summary = string.Create(CultureInfo.InvariantCulture,
            $"{sessions} session{(sessions == 1 ? string.Empty : "s")} · {_items.Count} item{(_items.Count == 1 ? string.Empty : "s")}");
        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(HasLatest));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(RecentKicker));
        OnPropertyChanged(nameof(LatestKicker));
    }

    private ContentCardViewModel Card(ContentItem item, int clipCount = 0, long? sizeBytes = null)
    {
        var card = new ContentCardViewModel(item, _open, clipCount, sizeBytes);
        if (card.CanPlay)
        {
            if (_thumbnailCache.TryGetValue(item.FilePath, out var cached))
                card.Thumbnail = cached;
            else
                _ = LoadThumbnailAsync(card, _loads.Token);
        }
        return card;
    }

    private async Task LoadThumbnailAsync(ContentCardViewModel card, CancellationToken cancellationToken)
    {
        try
        {
            var bitmap = await _thumbnails(card.Item.FilePath, cancellationToken);
            if (bitmap is null)
                return;
            _thumbnailCache[card.Item.FilePath] = bitmap;
            card.Thumbnail = bitmap;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool Matches(ContentItem item)
    {
        var typeMatches = Filter switch
        {
            LibraryFilter.Sessions => !ContentPresentation.IsClip(item),
            LibraryFilter.Clips => item.ContentType == "clip",
            LibraryFilter.Highlights => item.ContentType == "highlight",
            _ => true,
        };
        if (!typeMatches)
            return false;

        var search = Search.Trim();
        return search.Length == 0
            || ContentPresentation.Label(item).Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || (ContentPresentation.Game(item)?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false)
            || item.FileName.Contains(search, StringComparison.CurrentCultureIgnoreCase);
    }

    private static bool LacksMainVideo(ContentItem item) =>
        !ContentPresentation.IsClip(item) && (item.VideoMissing == true || item.HighlightsOnly == true);

    private static IEnumerable<ContentItem> Newest(IEnumerable<ContentItem> items) =>
        items.OrderByDescending(item => ContentPresentation.Date(item) ?? 0)
            .ThenBy(item => ContentPresentation.Label(item), StringComparer.CurrentCulture);

    // libraryModel.sessionPlaylist: the recording (when it has a playable video) and then its clips in
    // timeline order.
    public static List<ContentItem> SessionPlaylist(ContentItem recording, IReadOnlyList<ContentItem> candidates)
    {
        var children = candidates
            .Where(item => ContentPresentation.IsClip(item) && SourceOf(item, [recording]) is not null)
            .OrderBy(item => item.ClipStartTime ?? double.PositiveInfinity)
            .ThenBy(item => ContentPresentation.Label(item), StringComparer.CurrentCulture)
            .ToList();
        var playableMain = recording.VideoMissing != true && recording.HighlightsOnly != true && recording.Recording != true;
        return playableMain ? [recording, .. children] : children;
    }

    public static bool LacksMainVideoOf(ContentItem item) => LacksMainVideo(item);

    // Mirrors sourceOf in libraryModel.ts: the recorded link first, else the longest file-name prefix.
    private static ContentItem? SourceOf(ContentItem clip, IReadOnlyList<ContentItem> recordings)
    {
        if (!string.IsNullOrEmpty(clip.SourceSessionPath))
            return recordings.FirstOrDefault(recording => recording.FilePath == clip.SourceSessionPath);

        var clipBase = Path.GetFileNameWithoutExtension(clip.FileName);
        ContentItem? source = null;
        var matched = 0;
        foreach (var recording in recordings)
        {
            var recordingBase = Path.GetFileNameWithoutExtension(recording.FileName);
            if (recordingBase.Length <= matched || !clipBase.StartsWith(recordingBase, StringComparison.Ordinal))
                continue;
            if (clipBase.Length != recordingBase.Length && clipBase[recordingBase.Length] != '-')
                continue;
            source = recording;
            matched = recordingBase.Length;
        }
        return source;
    }

    private static void Replace(ObservableCollection<ContentCardViewModel> target, IEnumerable<ContentCardViewModel> cards)
    {
        target.Clear();
        foreach (var card in cards)
            target.Add(card);
    }
}

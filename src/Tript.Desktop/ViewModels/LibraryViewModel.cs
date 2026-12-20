// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;

namespace Tript.Desktop.ViewModels;

// Loads a thumbnail decoded to decodeWidth pixels; null when there is none (yet).
internal delegate Task<Bitmap?> ThumbnailLoader(string wirePath, int decodeWidth, CancellationToken cancellationToken);

internal enum LibraryContentState
{
    Loading,
    Empty,
    EmptyFiltered,
    Grouped,
    Grid,
}

// LibraryView.tsx: toolbar, selection bar, Recent sessions + Latest (All) or a flat grid, pagination,
// the trash, and the delete confirmation.
internal sealed partial class LibraryViewModel : CatalogueFiltersViewModel
{
    private const int RecentCount = 3;

    private readonly ILibraryHost _host;
    private readonly CardThumbnails _thumbnails;
    private List<ContentItem> _items = [];
    private List<string> _selected = [];
    private List<ContentItem>? _pendingDelete;
    private LibraryPage _view = LibraryModel.DeriveLibrary([], new LibraryQuery(), 0);
    private LibraryGroupPage? _groupView;
    private int _latestPage = 1;
    private int _latestPageCount = 1;

    [ObservableProperty]
    private bool _loaded;

    [ObservableProperty]
    private bool _selectionMode;

    [ObservableProperty]
    private DeleteConfirmationViewModel? _confirmation;

    [ObservableProperty]
    private StorageStatus? _storageStatus;

    public LibraryViewModel(ThumbnailLoader thumbnails, ILibraryHost host)
        : base(new LibraryQuery())
    {
        _host = host;
        _thumbnails = new CardThumbnails(thumbnails);
        Trash = new TrashViewModel(host.Send, () => host.NowSeconds);
        Trash.ClearFilters = () => ClearFiltersCommand.Execute(null);
        Trash.EntriesChanged += () =>
        {
            OnPropertyChanged(nameof(TrashLabel));
            if (ShowingTrash)
                Rebuild();
        };
    }

    public TrashViewModel Trash { get; }

    public ObservableCollection<ContentCardViewModel> Recent { get; } = [];

    public ObservableCollection<ContentCardViewModel> Latest { get; } = [];

    public ObservableCollection<ContentCardViewModel> Grid { get; } = [];

    // Every item the current filters match, in order: what the player steps through.
    public IReadOnlyList<ContentItem> Results => _groupView?.ResultItems ?? _view.ResultItems;

    public IReadOnlyList<ContentItem> Items => _items;

    public LibraryContentState ContentState { get; private set; } = LibraryContentState.Loading;

    public bool ShowingTrash => Query.Type == ContentTypeFilter.Trash;

    public bool ShowingLibrary => !ShowingTrash;

    public string TrashLabel => Trash.Entries.Count > 0
        ? string.Create(CultureInfo.InvariantCulture, $"Trash ({Trash.Entries.Count})")
        : "Trash";

    public override bool Filtered => ShowingTrash
        ? Query.Game != Catalogue.AnyGame || Query.Range != DateRangeFilter.Any || Query.Search.Trim().Length > 0
        : _view.Filtered;

    public bool FilterAll { get => Query.Type == ContentTypeFilter.All; set { if (value) SetType(ContentTypeFilter.All); } }

    public bool FilterSessions { get => Query.Type == ContentTypeFilter.Sessions; set { if (value) SetType(ContentTypeFilter.Sessions); } }

    public bool FilterClips { get => Query.Type == ContentTypeFilter.Clips; set { if (value) SetType(ContentTypeFilter.Clips); } }

    public bool FilterHighlights { get => Query.Type == ContentTypeFilter.Highlights; set { if (value) SetType(ContentTypeFilter.Highlights); } }

    public bool FilterTrash { get => Query.Type == ContentTypeFilter.Trash; set { if (value) SetType(ContentTypeFilter.Trash); } }

    public bool ShowSelectionBar => ShowingLibrary && _view.TotalCount > 0;

    public bool ShowSelectBar => ShowSelectionBar && !SelectionMode;

    public bool ShowActionBar => ShowSelectionBar && SelectionMode;

    public int SelectedCount => _selected.Count;

    public IReadOnlyList<string> Selection => _selected;

    public string SelectedCountText => string.Create(CultureInfo.InvariantCulture, $"{_selected.Count} selected");

    public bool HasSelection => _selected.Count > 0;

    public bool HasPageItems => PageKeys.Count > 0;

    public bool PageAllSelected => SelectionModel.AllSelected(PageKeys, _selected);

    public string SelectPageLabel => PageAllSelected ? "Deselect page" : "Select page";

    public string DeleteSelectedLabel => _selected.Count > 0
        ? string.Create(CultureInfo.InvariantCulture, $"Delete {_selected.Count}")
        : "Delete";

    public string? RangeText
    {
        get
        {
            if (_view.MatchCount == 0)
                return null;
            var text = _groupView is { } groups
                ? string.Create(CultureInfo.InvariantCulture,
                    $"{groups.GroupCount} session{(groups.GroupCount == 1 ? string.Empty : "s")} · {groups.MatchCount} item{(groups.MatchCount == 1 ? string.Empty : "s")}")
                : string.Create(CultureInfo.InvariantCulture, $"Showing {_view.FirstIndex}–{_view.LastIndex} of {_view.MatchCount}");
            if (_view.Filtered && _view.TotalCount != _view.MatchCount)
                text += string.Create(CultureInfo.InvariantCulture, $" · {_view.TotalCount} total");
            return text;
        }
    }

    public bool HasRangeText => RangeText is not null;

    public bool ShowStorageChip => StorageStatus is { Pressure: not "unknown" };

    public string StorageText => StorageStatus is { } status ? $"{StorageModel.FormatSize(status.FreeBytes)} free" : string.Empty;

    public string StorageTone => StorageModel.Tone(StorageStatus?.Pressure ?? "unknown");

    public bool StorageSuccess => StorageTone == "success";

    public bool StorageWarning => StorageTone == "warning";

    public bool StorageError => StorageTone == "error";

    public bool ShowLoading => ShowingLibrary && ContentState == LibraryContentState.Loading;

    public bool ShowEmpty => ShowingLibrary && ContentState == LibraryContentState.Empty;

    public bool ShowEmptyFiltered => ShowingLibrary && ContentState == LibraryContentState.EmptyFiltered;

    public string EmptyFilteredText => TrashViewModel.FilterMismatchText(_view.TotalCount, "item");

    public bool ShowGroups => ShowingLibrary && ContentState == LibraryContentState.Grouped;

    public bool ShowGrid => ShowingLibrary && ContentState == LibraryContentState.Grid;

    public bool HasRecent => ShowGroups && Recent.Count > 0;

    public bool HasLatest => ShowGroups && Latest.Count > 0;

    public string RecentKicker => string.Create(CultureInfo.InvariantCulture, $"{Recent.Count} latest");

    public string LatestKicker => string.Create(CultureInfo.InvariantCulture, $"{Latest.Count} items");

    public bool ShowPagination => ShowingLibrary && (_groupView is not null ? _latestPageCount > 1 : _view.PageCount > 1);

    public string PageText => string.Create(CultureInfo.InvariantCulture, $"Page {CurrentPage} of {_latestPageCount}");

    public bool CanPreviousPage => CurrentPage > 1;

    public bool CanNextPage => CurrentPage < _latestPageCount;

    protected override int CurrentPage => _latestPage;

    private List<string> PageKeys => _view.Items.Select(LibraryModel.SelectionKey).ToList();

    public void SetContent(IReadOnlyList<ContentItem> items)
    {
        _items = [.. items];
        Loaded = true;
        _selected = SelectionModel.Prune(_selected, _items.Select(LibraryModel.SelectionKey).ToHashSet(StringComparer.Ordinal));
        Rebuild();
    }

    public void ApplyTrash(JsonElement content) => Trash.Apply(content);

    public void ApplyStorageStatus(JsonElement content)
    {
        if (StorageModel.ParseStatus(content) is { } status)
            StorageStatus = status;
    }

    partial void OnStorageStatusChanged(StorageStatus? value)
    {
        OnPropertyChanged(nameof(ShowStorageChip));
        OnPropertyChanged(nameof(StorageText));
        OnPropertyChanged(nameof(StorageTone));
        OnPropertyChanged(nameof(StorageSuccess));
        OnPropertyChanged(nameof(StorageWarning));
        OnPropertyChanged(nameof(StorageError));
    }

    partial void OnSelectionModeChanged(bool value) => Rebuild();

    protected override void QueryChanged() => Rebuild();

    protected override LibraryQuery Cleared(LibraryQuery previous) => new()
    {
        Type = ShowingTrash ? ContentTypeFilter.Trash : ContentTypeFilter.All,
        Sort = previous.Sort,
        PageSize = previous.PageSize,
    };

    private void SetType(ContentTypeFilter type)
    {
        if (type != Query.Type)
            UpdateQuery(Query with { Type = type });
    }

    [RelayCommand]
    private void ToggleSelectionMode()
    {
        if (SelectionMode)
            _selected = [];
        SelectionMode = !SelectionMode;
    }

    [RelayCommand]
    private void ToggleAllOnPage()
    {
        _selected = PageAllSelected ? SelectionModel.Remove(_selected, PageKeys) : SelectionModel.Add(_selected, PageKeys);
        SyncSelection();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        _selected = [];
        SyncSelection();
    }

    [RelayCommand]
    private void RequestBulkDelete()
    {
        var targets = SelectionModel.SelectedItems(_items, _selected);
        if (targets.Count > 0)
            ShowConfirmation(targets);
    }

    [RelayCommand]
    private void StartRecording() => _host.Send("StartRecording");

    [RelayCommand]
    private void OpenStorageSettings() => _host.OpenStorageSettings();

    public void RequestDelete(ContentItem item) => ShowConfirmation([item]);

    public void ToggleFavorite(ContentItem item)
    {
        if (item.HighlightsOnly == true)
            return;
        _host.Send("ToggleFavorite", new ToggleFavoriteParameters
        {
            ContentType = item.ContentType,
            FilePath = item.FilePath,
            Favorite = !item.Favorite,
        });
    }

    public void ToggleItem(ContentItem item)
    {
        _selected = SelectionModel.Toggle(_selected, LibraryModel.SelectionKey(item));
        SyncSelection();
    }

    public void CancelDelete()
    {
        _pendingDelete = null;
        Confirmation = null;
    }

    public void ConfirmDelete(bool permanent, bool deleteLinkedHighlights)
    {
        var targets = _pendingDelete ?? [];
        var parameters = targets.Select(item => new DeleteContentParameters
        {
            ContentType = item.ContentType,
            FileName = item.FilePath,
            DeleteLinkedHighlights = item.ContentType == "recording" && deleteLinkedHighlights,
        }).ToList();
        if (parameters.Count == 1)
        {
            parameters[0].Permanent = permanent;
            _host.Send("DeleteContent", parameters[0]);
        }
        else if (parameters.Count > 1)
        {
            _host.Send("DeleteMultipleContent", new DeleteMultipleContentParameters { Items = parameters, Permanent = permanent });
        }
        _selected = SelectionModel.Remove(_selected, targets.Select(LibraryModel.SelectionKey));
        _pendingDelete = null;
        Confirmation = null;
        SyncSelection();
    }

    private void ShowConfirmation(List<ContentItem> targets)
    {
        _pendingDelete = targets;
        var names = targets.Select(LibraryModel.ItemLabel).ToList();
        var physical = targets.Count(item => !(item.ContentType == "recording" && (item.VideoMissing == true || item.HighlightsOnly == true)));
        var cascadable = targets.Sum(item => item.ContentType == "recording" ? LibraryModel.CascadableLinkedHighlights(item, _items).Count : 0);
        var spec = DeleteConfirmation.Make(names, _host.Preferences.RetentionHours,
            affectedCount: physical,
            hasCascade: targets.Any(item => item.ContentType == "recording"),
            cascadeCount: cascadable,
            deleteLinkedHighlightsDefault: _host.Preferences.DeleteLinkedHighlightsByDefault);
        Confirmation = new DeleteConfirmationViewModel(spec, ConfirmDelete, CancelDelete);
    }

    private CardActions Actions(Action<ContentItem> open) => new(
        open,
        RequestDelete,
        ToggleFavorite,
        SelectionMode,
        item => _selected.Contains(LibraryModel.SelectionKey(item)),
        ToggleItem);

    private void Rebuild()
    {
        _thumbnails.Reset();
        var now = _host.NowSeconds;
        var query = Query;
        _view = LibraryModel.DeriveLibrary(_items, query, now);
        _groupView = query.Type == ContentTypeFilter.All ? LibraryModel.DeriveGroupedLibrary(_items, query, now) : null;

        var counts = LibraryModel.RecordingChildCounts(_items);
        var totals = LibraryModel.SessionSizeTotals(_items);
        var recent = new List<ContentCardViewModel>();
        var latest = new List<ContentCardViewModel>();
        var grid = new List<ContentCardViewModel>();

        if (_groupView is { } groupView)
        {
            var rebuild = RebuildGrouped(query);
            var allGroups = groupView.Filtered ? [] : LibraryModel.GroupByRecording(groupView.ResultItems);
            var recentGroups = allGroups.Where(group => group.Recording is not null).Take(RecentCount).ToList();
            var recentPaths = recentGroups.Select(group => group.Recording!.FilePath).ToHashSet(StringComparer.Ordinal);
            var allLatest = groupView.ResultItems
                .Where(item => !recentPaths.Contains(item.FilePath) && !LibraryModel.LacksMainVideo(item)).ToList();
            if (!groupView.Filtered)
            {
                _latestPageCount = LibraryModel.PageCountFor(allLatest.Count, query.PageSize);
                _latestPage = LibraryModel.ClampPage(query.Page, _latestPageCount);
                allLatest = allLatest.Skip((_latestPage - 1) * query.PageSize).Take(query.PageSize).ToList();
            }
            else
            {
                _latestPageCount = groupView.PageCount;
                _latestPage = groupView.Page;
            }

            if (_latestPage == 1)
            {
                var actions = Actions(item => _host.OpenInPlayer(item, groupView.ResultItems, true, false, rebuild));
                foreach (var group in recentGroups)
                {
                    var recording = group.Recording!;
                    var automatic = LibraryModel.LinkedAutomaticHighlights(recording, group.Clips);
                    recent.Add(new ContentCardViewModel(recording, actions, group.Clips.Count, automatic.Count,
                        automatic, totals.TryGetValue(recording.FilePath, out var size) ? size : null));
                }
            }
            var latestActions = Actions(item => _host.OpenInPlayer(item, groupView.ResultItems, false, false, rebuild));
            latest.AddRange(allLatest.Select(item => Card(item, latestActions, counts, totals)));
        }
        else
        {
            _latestPageCount = _view.PageCount;
            _latestPage = _view.Page;
            var rebuild = RebuildFlat(query);
            var results = _view.ResultItems;
            var actions = Actions(item => _host.OpenInPlayer(item, results, false, false, rebuild));
            grid.AddRange(_view.Items.Select(item => Card(item, actions, counts, totals)));
        }

        Replace(Recent, recent);
        Replace(Latest, latest);
        Replace(Grid, grid);
        var cards = recent.Concat(latest).Concat(grid).ToList();
        _thumbnails.Keep(cards);
        foreach (var card in cards)
            _thumbnails.Load(card);

        ContentState = _view.TotalCount == 0
            ? (Loaded ? LibraryContentState.Empty : LibraryContentState.Loading)
            : _view.MatchCount == 0 ? LibraryContentState.EmptyFiltered
            : _groupView is not null ? LibraryContentState.Grouped
            : LibraryContentState.Grid;

        if (ShowingTrash)
        {
            Trash.SetVisible(TrashModel.Filter(Trash.Entries, query, now), Filtered);
            GameOptions = LibraryModel.GameOptions(LibraryModel.AvailableGames(Trash.Entries.Select(entry => entry.Game)), query.Game);
        }
        else
        {
            GameOptions = LibraryModel.GameOptions(LibraryModel.AvailableGames(_items), query.Game);
        }

        foreach (var name in new[]
                 {
                     nameof(Results), nameof(ContentState), nameof(ShowingTrash), nameof(ShowingLibrary), nameof(Filtered),
                     nameof(FilterAll), nameof(FilterSessions), nameof(FilterClips), nameof(FilterHighlights), nameof(FilterTrash),
                     nameof(ShowSelectionBar), nameof(ShowSelectBar), nameof(ShowActionBar), nameof(RangeText), nameof(HasRangeText),
                     nameof(ShowLoading), nameof(ShowEmpty), nameof(ShowEmptyFiltered), nameof(EmptyFilteredText), nameof(ShowGroups),
                     nameof(ShowGrid), nameof(HasRecent), nameof(HasLatest), nameof(RecentKicker), nameof(LatestKicker),
                     nameof(ShowPagination), nameof(PageText), nameof(CanPreviousPage), nameof(CanNextPage), nameof(HasPageItems),
                 })
            OnPropertyChanged(name);
        SyncSelection();
    }

    private ContentCardViewModel Card(ContentItem item, CardActions actions, Dictionary<string, ChildCounts> counts,
        Dictionary<string, long> totals)
    {
        var count = counts.GetValueOrDefault(item.FilePath);
        return new ContentCardViewModel(item, actions, count?.Clips ?? 0, count?.Highlights ?? 0,
            LibraryModel.SessionPreviewHighlights(item, _items),
            totals.TryGetValue(item.FilePath, out var total) ? total : null);
    }

    private Func<IReadOnlyList<ContentItem>, List<ContentItem>> RebuildFlat(LibraryQuery query) =>
        next => [.. LibraryModel.DeriveLibrary(next, query, _host.NowSeconds).ResultItems];

    private Func<IReadOnlyList<ContentItem>, List<ContentItem>> RebuildGrouped(LibraryQuery query) =>
        next => [.. LibraryModel.DeriveGroupedLibrary(next, query, _host.NowSeconds).ResultItems];

    private void SyncSelection()
    {
        foreach (var card in Recent.Concat(Latest).Concat(Grid))
            card.Selected = _selected.Contains(LibraryModel.SelectionKey(card.Item));
        OnPropertyChanged(nameof(Selection));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedCountText));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(PageAllSelected));
        OnPropertyChanged(nameof(SelectPageLabel));
        OnPropertyChanged(nameof(DeleteSelectedLabel));
    }

    private static void Replace(ObservableCollection<ContentCardViewModel> target, IEnumerable<ContentCardViewModel> cards)
    {
        target.Clear();
        foreach (var card in cards)
            target.Add(card);
    }
}

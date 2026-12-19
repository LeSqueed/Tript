// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;

namespace Tript.Desktop.ViewModels;

// SessionsView.tsx: the recordings only, with the library's select filters.
internal sealed partial class SessionsViewModel : CatalogueFiltersViewModel
{
    private static readonly LibraryQuery SessionsQuery = new() { Type = ContentTypeFilter.Sessions };

    private readonly ILibraryHost _host;
    private readonly CardThumbnails _thumbnails;
    private readonly Func<StorageStatus?> _storage;
    private List<ContentItem> _items = [];
    private ContentItem? _pendingDelete;
    private LibraryPage _view = LibraryModel.DeriveSessions([], SessionsQuery, 0);

    [ObservableProperty]
    private bool _loaded;

    [ObservableProperty]
    private DeleteConfirmationViewModel? _confirmation;

    public SessionsViewModel(ThumbnailLoader thumbnails, ILibraryHost host, Func<StorageStatus?> storage)
        : base(SessionsQuery)
    {
        _host = host;
        _storage = storage;
        _thumbnails = new CardThumbnails(thumbnails);
    }

    public ObservableCollection<ContentCardViewModel> Cards { get; } = [];

    public IReadOnlyList<ContentItem> Results => _view.ResultItems;

    public override bool Filtered => _view.Filtered;

    public bool ShowSelectionBar => _view.TotalCount > 0;

    public string? RangeText => _view.MatchCount == 0
        ? null
        : string.Create(CultureInfo.InvariantCulture,
            $"Showing {_view.FirstIndex}–{_view.LastIndex} of {_view.MatchCount} session{(_view.MatchCount == 1 ? string.Empty : "s")}")
          + (_view.Filtered && _view.TotalCount != _view.MatchCount
              ? string.Create(CultureInfo.InvariantCulture, $" · {_view.TotalCount} total")
              : string.Empty);

    public bool HasRangeText => RangeText is not null;

    public bool ShowStorageChip => _storage() is { Pressure: not "unknown" };

    public string StorageText => _storage() is { } status ? $"{StorageModel.FormatSize(status.FreeBytes)} free" : string.Empty;

    public string StorageTone => StorageModel.Tone(_storage()?.Pressure ?? "unknown");

    public bool StorageSuccess => StorageTone == "success";

    public bool StorageWarning => StorageTone == "warning";

    public bool StorageError => StorageTone == "error";

    public bool ShowLoading => _view.TotalCount == 0 && !Loaded;

    public bool ShowEmpty => _view.TotalCount == 0 && Loaded;

    public bool ShowEmptyFiltered => _view.TotalCount > 0 && _view.MatchCount == 0;

    public string EmptyFilteredText => TrashViewModel.FilterMismatchText(_view.TotalCount, "session");

    public bool ShowGrid => _view.MatchCount > 0;

    public bool ShowPagination => _view.PageCount > 1;

    public string PageText => string.Create(CultureInfo.InvariantCulture, $"Page {_view.Page} of {_view.PageCount}");

    public bool CanPreviousPage => _view.Page > 1;

    public bool CanNextPage => _view.Page < _view.PageCount;

    protected override int CurrentPage => _view.Page;

    public void SetContent(IReadOnlyList<ContentItem> items)
    {
        _items = [.. items];
        Loaded = true;
        Rebuild();
    }

    public void StorageChanged()
    {
        OnPropertyChanged(nameof(ShowStorageChip));
        OnPropertyChanged(nameof(StorageText));
        OnPropertyChanged(nameof(StorageTone));
        OnPropertyChanged(nameof(StorageSuccess));
        OnPropertyChanged(nameof(StorageWarning));
        OnPropertyChanged(nameof(StorageError));
    }

    protected override void QueryChanged() => Rebuild();

    protected override LibraryQuery Cleared(LibraryQuery previous) =>
        SessionsQuery with { Sort = previous.Sort, PageSize = previous.PageSize };

    [RelayCommand]
    private void StartRecording() => _host.Send("StartRecording");

    [RelayCommand]
    private void OpenStorageSettings() => _host.OpenStorageSettings();

    public void ToggleFavorite(ContentItem item) => _host.Send("ToggleFavorite", new ToggleFavoriteParameters
    {
        ContentType = item.ContentType,
        FilePath = item.FilePath,
        Favorite = !item.Favorite,
    });

    public void RequestDelete(ContentItem item)
    {
        _pendingDelete = item;
        var spec = DeleteConfirmation.Make([LibraryModel.ItemLabel(item)], _host.Preferences.RetentionHours,
            affectedCount: LibraryModel.LacksMainVideo(item) ? 0 : 1,
            hasCascade: true,
            cascadeCount: LibraryModel.CascadableLinkedHighlights(item, _items).Count,
            deleteLinkedHighlightsDefault: _host.Preferences.DeleteLinkedHighlightsByDefault);
        Confirmation = new DeleteConfirmationViewModel(spec, ConfirmDelete, CancelDelete);
    }

    public void CancelDelete()
    {
        _pendingDelete = null;
        Confirmation = null;
    }

    public void ConfirmDelete(bool permanent, bool deleteLinkedHighlights)
    {
        if (_pendingDelete is { } item)
        {
            _host.Send("DeleteContent", new DeleteContentParameters
            {
                ContentType = item.ContentType,
                FileName = item.FilePath,
                DeleteLinkedHighlights = deleteLinkedHighlights,
                Permanent = permanent,
            });
        }
        CancelDelete();
    }

    private void Rebuild()
    {
        _thumbnails.Reset();
        _view = LibraryModel.DeriveSessions(_items, Query, _host.NowSeconds);
        var counts = LibraryModel.RecordingChildCounts(_items);
        var totals = LibraryModel.SessionSizeTotals(_items);
        var results = _view.ResultItems;
        var actions = new CardActions(
            item => _host.OpenInPlayer(item, results, true, true, null),
            RequestDelete,
            ToggleFavorite);
        Cards.Clear();
        foreach (var item in _view.Items)
        {
            var count = counts.GetValueOrDefault(item.FilePath);
            var card = new ContentCardViewModel(item, actions, count?.Clips ?? 0, count?.Highlights ?? 0,
                LibraryModel.SessionPreviewHighlights(item, _items),
                totals.TryGetValue(item.FilePath, out var total) ? total : null);
            Cards.Add(card);
        }
        _thumbnails.Keep(CardThumbnails.Paths(Cards));
        foreach (var card in Cards)
            _thumbnails.Load(card);
        GameOptions = LibraryModel.GameOptions(LibraryModel.AvailableGames(_items), Query.Game);

        foreach (var name in new[]
                 {
                     nameof(Results), nameof(Filtered), nameof(ShowSelectionBar), nameof(RangeText), nameof(HasRangeText),
                     nameof(ShowLoading), nameof(ShowEmpty), nameof(ShowEmptyFiltered), nameof(EmptyFilteredText),
                     nameof(ShowGrid), nameof(ShowPagination), nameof(PageText), nameof(CanPreviousPage), nameof(CanNextPage),
                 })
            OnPropertyChanged(name);
    }
}

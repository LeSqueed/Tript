// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;

namespace Tript.Desktop.ViewModels;

// What the library pages need from the shell.
internal interface ILibraryHost
{
    HostPreferences Preferences { get; }

    double NowSeconds { get; }

    void Send(string method, object? parameters = null);

    // useAppNavigation.openInPlayer: origin "session" plays a recording as its session playlist.
    void OpenInPlayer(ContentItem item, IReadOnlyList<ContentItem> results, bool sessionOrigin, bool fromSessions,
        Func<IReadOnlyList<ContentItem>, List<ContentItem>>? rebuild);

    void OpenStorageSettings();
}

// LibrarySelectFilters (Game, Date, Sort, Search) plus Favourites only and Clear filters, over a
// LibraryQuery; every change but paging goes back to page 1.
internal abstract partial class CatalogueFiltersViewModel : ViewModelBase
{
    private LibraryQuery _query;
    private IReadOnlyList<SelectOption> _gameOptions = [];

    protected CatalogueFiltersViewModel(LibraryQuery initial)
    {
        _query = initial;
    }

    public LibraryQuery Query => _query;

    public IReadOnlyList<SelectOption> GameOptions
    {
        get => _gameOptions;
        protected set
        {
            if (_gameOptions.Select(option => option).SequenceEqual(value))
                return;
            _gameOptions = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedGame));
        }
    }

    public IReadOnlyList<SelectOption> DateOptions => Catalogue.DateOptions;

    public IReadOnlyList<SelectOption> SortOptions => Catalogue.SortOptions;

    public SelectOption? SelectedGame
    {
        get => _gameOptions.FirstOrDefault(option => option.Value == _query.Game);
        set
        {
            if (value is not null && value.Value != _query.Game)
                UpdateQuery(_query with { Game = value.Value });
        }
    }

    public SelectOption? SelectedDate
    {
        get => DateOptions.FirstOrDefault(option => option.Value == Catalogue.RangeValue(_query.Range));
        set
        {
            if (value is not null && Catalogue.ParseRange(value.Value) != _query.Range)
                UpdateQuery(_query with { Range = Catalogue.ParseRange(value.Value) });
        }
    }

    public SelectOption? SelectedSort
    {
        get => SortOptions.FirstOrDefault(option => option.Value == Catalogue.SortValue(_query.Sort));
        set
        {
            if (value is not null && Catalogue.ParseSort(value.Value) != _query.Sort)
                UpdateQuery(_query with { Sort = Catalogue.ParseSort(value.Value) });
        }
    }

    public string Search
    {
        get => _query.Search;
        set
        {
            if (value != _query.Search)
                UpdateQuery(_query with { Search = value ?? string.Empty });
        }
    }

    public bool FavoriteOnly
    {
        get => _query.FavoriteOnly;
        set
        {
            if (value != _query.FavoriteOnly)
                UpdateQuery(_query with { FavoriteOnly = value });
        }
    }

    public abstract bool Filtered { get; }

    protected void UpdateQuery(LibraryQuery next) => SetQuery(next with { Page = 1 });

    protected void SetQuery(LibraryQuery next)
    {
        if (next == _query)
            return;
        _query = next;
        OnPropertyChanged(nameof(Query));
        OnPropertyChanged(nameof(SelectedGame));
        OnPropertyChanged(nameof(SelectedDate));
        OnPropertyChanged(nameof(SelectedSort));
        OnPropertyChanged(nameof(Search));
        OnPropertyChanged(nameof(FavoriteOnly));
        QueryChanged();
    }

    protected abstract void QueryChanged();

    protected abstract LibraryQuery Cleared(LibraryQuery previous);

    [RelayCommand]
    private void ClearFilters() => SetQuery(Cleared(_query));

    [RelayCommand]
    private void PreviousPage() => GoToPage(CurrentPage - 1);

    [RelayCommand]
    private void NextPage() => GoToPage(CurrentPage + 1);

    protected abstract int CurrentPage { get; }

    public void GoToPage(int page) => SetQuery(_query with { Page = page });
}

// Thumbnails for cards, kept across rebuilds so filtering does not reload them.
internal sealed class CardThumbnails(ThumbnailLoader loader)
{
    private readonly Dictionary<string, Bitmap> _cache = new(StringComparer.Ordinal);
    private CancellationTokenSource _loads = new();

    public void Reset()
    {
        _loads.Cancel();
        _loads.Dispose();
        _loads = new CancellationTokenSource();
    }

    public void Load(ContentCardViewModel card)
    {
        if (card.ShowThumbnail)
            Load(card.Item.FilePath, bitmap => card.Thumbnail = bitmap);
        foreach (var preview in card.Previews)
            Load(preview.FilePath, bitmap => preview.Thumbnail = bitmap);
    }

    public void Load(string wirePath, Action<Bitmap> apply)
    {
        if (_cache.TryGetValue(wirePath, out var cached))
        {
            apply(cached);
            return;
        }
        _ = LoadAsync(wirePath, apply, _loads.Token);
    }

    // Drop bitmaps no card shows any more.
    public void Keep(IEnumerable<string> paths)
    {
        var keep = paths.ToHashSet(StringComparer.Ordinal);
        foreach (var stale in _cache.Keys.Where(path => !keep.Contains(path)).ToList())
            _cache.Remove(stale);
    }

    public static IEnumerable<string> Paths(IEnumerable<ContentCardViewModel> cards) =>
        cards.SelectMany(card => card.Previews.Select(preview => preview.FilePath).Prepend(card.Item.FilePath));

    private async Task LoadAsync(string wirePath, Action<Bitmap> apply, CancellationToken cancellationToken)
    {
        try
        {
            var bitmap = await loader(wirePath, cancellationToken);
            if (bitmap is null || cancellationToken.IsCancellationRequested)
                return;
            _cache[wirePath] = bitmap;
            apply(bitmap);
        }
        catch (OperationCanceledException)
        {
        }
    }
}

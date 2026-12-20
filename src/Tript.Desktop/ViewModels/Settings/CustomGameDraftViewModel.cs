// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// A GameSearchResult; compared by reference, as the web compares the selected object.
internal sealed class GameSearchResult
{
    public string? GameId { get; init; }
    public string Name { get; init; } = string.Empty;
    public double? Year { get; init; }
    public string? Platforms { get; init; }
    public string Source { get; init; } = string.Empty;
    public double? SteamAppId { get; init; }
    public double? IgdbId { get; init; }

    public static GameSearchResult? Read(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Object)
            return null;
        return new GameSearchResult
        {
            GameId = Text(result, "gameId"),
            Name = Text(result, "name") ?? string.Empty,
            Year = Number(result, "year"),
            Platforms = Text(result, "platforms"),
            Source = Text(result, "source") ?? string.Empty,
            SteamAppId = Number(result, "steamAppId"),
            IgdbId = Number(result, "igdbId"),
        };
    }

    internal static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}

internal sealed partial class GameSearchResultViewModel(CustomGameDraftViewModel draft, GameSearchResult result, bool duplicate)
    : ViewModelBase
{
    public GameSearchResult Result { get; } = result;

    public string Title => Result.Year is { } year ? $"{Result.Name} ({SettingsJson.Text(year)})" : Result.Name;

    private bool Resolvable => !string.IsNullOrWhiteSpace(Result.GameId) || Result.IgdbId is { } igdb && igdb != 0
        || Result.SteamAppId is { } steam && steam != 0;

    public string Detail => string.Join(" · ", new[]
    {
        Result.Platforms,
        Result.Source,
        duplicate ? "Already configured" : !Resolvable ? "Cannot resolve" : null,
    }.Where(part => !string.IsNullOrEmpty(part)));

    public bool Enabled => Resolvable && !duplicate && !draft.Resolving;

    public bool Selected => ReferenceEquals(draft.SelectedGame, Result);

    [RelayCommand]
    private void Select() => draft.SelectResult(Result);

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// settings/pages/game/useCustomGameDraft.ts and CustomGameDraftEditor.tsx: the add/edit form and its
// three correlated round trips (executable picker, search and resolve, the settings update).
internal sealed partial class CustomGameDraftViewModel : ViewModelBase
{
    private readonly Func<List<JsonObject>> _gameList;
    private readonly Func<List<JsonNode?>, string> _saveGameList;
    private readonly Action<string, object?> _send;
    private readonly Func<string> _newId;
    private readonly Action _closed;
    private string? _pendingBrowse;
    private string? _pendingSearch;
    private string? _pendingResolve;
    private string? _pendingSave;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameMissing), nameof(SelectionMissing))]
    private string _name = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExecutableInvalid))]
    private string _executablePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionMissing))]
    private GameSearchResult? _selectedGame;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameMissing), nameof(ExecutableInvalid), nameof(SelectionMissing))]
    private bool _validationAttempted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmissionError))]
    private string? _submissionError;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchError))]
    private string? _searchError;

    public CustomGameDraftViewModel(int? index, string name, string executablePath, Func<List<JsonObject>> gameList,
        Func<List<JsonNode?>, string> saveGameList, Action<string, object?> send, Func<string> newId, Action closed,
        string executablePlaceholder)
    {
        Index = index;
        _name = name;
        _executablePath = executablePath;
        _gameList = gameList;
        _saveGameList = saveGameList;
        _send = send;
        _newId = newId;
        _closed = closed;
        ExecutablePlaceholder = executablePlaceholder;
    }

    public int? Index { get; }

    public bool IsAdd => Index is null;

    public bool IsEdit => Index is not null;

    public string Title => IsAdd ? "Add custom game" : "Edit custom game";

    public string ExecutablePlaceholder { get; }

    public ObservableCollection<GameSearchResultViewModel> SearchResults { get; } = [];

    public bool HasSearchResults => SearchResults.Count > 0;

    public bool HasSearchError => SearchError is not null;

    public bool Searching => _pendingSearch is not null;

    public string SearchButtonText => Searching ? "Searching…" : "Search";

    public bool Resolving => _pendingResolve is not null;

    public bool Saving => _pendingSave is not null;

    public bool NameMissing => ValidationAttempted && Name.Trim().Length == 0;

    public bool SelectionMissing => ValidationAttempted && IsAdd && string.IsNullOrEmpty(SelectedGame?.GameId);

    public bool ExecutableInvalid => ValidationAttempted && !GameOverrides.IsAbsoluteExecutablePath(ExecutablePath.Trim());

    public bool HasSubmissionError => SubmissionError is not null;

    [RelayCommand]
    public void Save()
    {
        var name = Name.Trim();
        var executablePath = ExecutablePath.Trim();
        if (name.Length == 0 || !GameOverrides.IsAbsoluteExecutablePath(executablePath)
            || (Index is null && string.IsNullOrEmpty(SelectedGame?.GameId)))
        {
            ValidationAttempted = true;
            return;
        }
        var games = _gameList();
        JsonObject next;
        if (Index is { } index)
        {
            next = games[index].Clone();
            next["name"] = name;
            next["executablePath"] = executablePath;
        }
        else
        {
            next = new JsonObject { ["id"] = SelectedGame!.GameId, ["name"] = name, ["executablePath"] = executablePath };
        }
        var list = Index is { } at
            ? games.Select((game, i) => i == at ? next : (JsonNode)game.Clone()).ToList()
            : [.. games.Select(game => (JsonNode)game.Clone()), next];
        _pendingSave = _saveGameList(list!);
        SubmissionError = null;
        OnPropertyChanged(nameof(Saving));
    }

    [RelayCommand]
    public void Cancel()
    {
        _pendingBrowse = null;
        _pendingSave = null;
        _pendingSearch = null;
        _closed();
    }

    [RelayCommand]
    public void Browse()
    {
        var requestId = _newId();
        _pendingBrowse = requestId;
        _send("SelectGameExecutable", new JsonObject { ["requestId"] = requestId });
    }

    [RelayCommand]
    public void Search()
    {
        var query = SearchQuery.Trim();
        if (query.Length == 0)
        {
            SearchError = "Enter a game name to search.";
            return;
        }
        var requestId = _newId();
        _pendingSearch = requestId;
        SearchResults.Clear();
        SearchError = null;
        Name = string.Empty;
        SelectedGame = null;
        OnSearchStateChanged();
        _send("SearchGames", new JsonObject { ["requestId"] = requestId, ["query"] = query, ["limit"] = 20 });
    }

    public void SelectResult(GameSearchResult result)
    {
        if (!string.IsNullOrEmpty(result.GameId))
        {
            Name = result.Name;
            SelectedGame = result;
            RefreshResults();
            return;
        }
        var input = result.IgdbId is { } igdb && igdb != 0 ? $"igdb:{SettingsJson.Text(igdb)}"
            : result.SteamAppId is { } steam && steam != 0 ? $"steam:{SettingsJson.Text(steam)}"
            : null;
        if (input is null)
            return;
        var requestId = _newId();
        _pendingResolve = requestId;
        SearchError = null;
        RefreshResults();
        _send("ResolveGameSearch", new JsonObject { ["requestId"] = requestId, ["input"] = input });
    }

    public void OnMessage(string method, JsonElement content)
    {
        switch (method)
        {
            case "selectedGameExecutable":
                OnSelectedExecutable(content);
                break;
            case "gameSearchResults":
                OnSearchResults(content);
                break;
            case "gameSearchResolved":
                OnResolved(content);
                break;
        }
    }

    // useCustomGameDraft's settingsUpdateResult effect: a draft closes only once its own update is accepted.
    public void OnUpdateResult(SettingsUpdateResult result)
    {
        if (_pendingSave is null || result.RequestId != _pendingSave)
            return;
        _pendingSave = null;
        OnPropertyChanged(nameof(Saving));
        if (result.Success)
        {
            _pendingBrowse = null;
            ValidationAttempted = false;
            SubmissionError = null;
            _closed();
        }
        else
        {
            SubmissionError = string.IsNullOrEmpty(result.Error) ? "The game could not be saved." : result.Error;
        }
    }

    private void OnSelectedExecutable(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || GameSearchResult.Text(content, "requestId") is not { } requestId
            || !content.TryGetProperty("filePath", out var filePath) || filePath.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            return;
        if (requestId != _pendingBrowse)
            return;
        _pendingBrowse = null;
        if (filePath.ValueKind == JsonValueKind.String)
            ExecutablePath = filePath.GetString() ?? string.Empty;
    }

    private void OnSearchResults(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || GameSearchResult.Text(content, "requestId") is not { } requestId
            || !content.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return;
        if (requestId != _pendingSearch)
            return;
        _pendingSearch = null;
        var games = _gameList();
        SearchResults.Clear();
        foreach (var result in results.EnumerateArray().Select(GameSearchResult.Read).OfType<GameSearchResult>())
        {
            var id = result.GameId?.Trim();
            var duplicate = !string.IsNullOrEmpty(id)
                && games.Any(game => string.Equals(game.Str("id"), id, StringComparison.OrdinalIgnoreCase));
            SearchResults.Add(new GameSearchResultViewModel(this, result, duplicate));
        }
        var error = GameSearchResult.Text(content, "error");
        SearchError = !string.IsNullOrEmpty(error) ? error : SearchResults.Count == 0 ? "No games matched that search." : null;
        OnSearchStateChanged();
    }

    private void OnResolved(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || GameSearchResult.Text(content, "requestId") is not { } requestId)
            return;
        if (requestId != _pendingResolve)
            return;
        _pendingResolve = null;
        if (content.TryGetProperty("game", out var game) && game.ValueKind == JsonValueKind.Object)
        {
            var resolved = new GameSearchResult
            {
                GameId = GameSearchResult.Text(game, "gameId"),
                Name = GameSearchResult.Text(game, "name") ?? string.Empty,
                Source = "resolver",
            };
            Name = resolved.Name;
            SelectedGame = resolved;
            SearchError = null;
        }
        else
        {
            var error = GameSearchResult.Text(content, "error");
            SearchError = !string.IsNullOrEmpty(error) ? error : "The selected game could not be resolved.";
        }
        RefreshResults();
    }

    private void OnSearchStateChanged()
    {
        OnPropertyChanged(nameof(Searching));
        OnPropertyChanged(nameof(SearchButtonText));
        OnPropertyChanged(nameof(HasSearchResults));
    }

    private void RefreshResults()
    {
        OnPropertyChanged(nameof(Resolving));
        foreach (var result in SearchResults)
            result.Refresh();
    }
}

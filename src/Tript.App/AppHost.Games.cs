// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Serilog;
using Tript.App.Content;
using Tript.App.Ipc;
using Tript.App.Models;
using Tript.App.Resolver;
using Tript.Core;
using Tript.Detection;
using Tript.GameDiscovery;
using Tript.Media;
using Tript.Obs;
using Tript.Recorder;
using Tript.Settings;
#if TRIPT_TRAINING
using Tript.App.Training;
#endif
using RecorderStateMachine = Tript.Recorder.Recorder;
using SettingsModel = Tript.Settings.Settings;

namespace Tript.App;

internal sealed partial class AppHost
{
    internal async Task SearchGamesAsync(SearchGamesParameters? parameters, ClientHandle client)
    {
        var requestId = parameters?.RequestId?.Trim() ?? string.Empty;
        var query = parameters?.Query?.Trim() ?? string.Empty;
        if (requestId.Length == 0 || query.Length == 0)
        {
            PushGameSearchResult(client, requestId, [], "Enter a game name to search.");
            return;
        }

        if (_resolverClient is null)
        {
            PushGameSearchResult(client, requestId, [], "Game search is unavailable because no resolver URL is configured.");
            return;
        }

        try
        {
            var results = await _resolverClient.SearchAsync(query, parameters?.Limit ?? 20,
                _discoveryCancellation.Token).ConfigureAwait(false);
            PushGameSearchResult(client, requestId, results, null);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException
            or JsonException or TaskCanceledException)
        {
            LogResolverFailure("search", exception);
            PushGameSearchResult(client, requestId, [], "The game search service could not be reached.");
        }
    }

    // HttpRequestException carries no request headers, so logging it cannot leak the API key.
    private static void LogResolverFailure(string operation, Exception exception)
    {
        var status = exception is HttpRequestException { StatusCode: { } code } ? ((int)code).ToString() : "none";
        Log.Warning(exception, "Resolver: {Operation} failed ({Kind}, HTTP status {Status})",
            operation, exception.GetType().Name, status);
    }

    private static void PushGameSearchResult(ClientHandle client, string requestId,
        IReadOnlyList<ResolverSearchResult> results, string? error)
    {
        client.Push("gameSearchResults", JsonSerializer.SerializeToElement(new
        {
            requestId,
            results,
            error,
        }, Wire.Options));
    }

    internal async Task ResolveGameSearchAsync(ResolveGameSearchParameters? parameters, ClientHandle client)
    {
        var requestId = parameters?.RequestId?.Trim() ?? string.Empty;
        var input = parameters?.Input?.Trim() ?? string.Empty;
        if (requestId.Length == 0 || input.Length == 0 || _resolverClient is null)
        {
            PushResolvedGameSearch(client, requestId, null, "The selected game could not be resolved.");
            return;
        }

        try
        {
            var game = await _resolverClient.ResolveAsync(input, _discoveryCancellation.Token)
                .ConfigureAwait(false);
            PushResolvedGameSearch(client, requestId, game, null);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException
            or JsonException or TaskCanceledException)
        {
            LogResolverFailure("resolve", exception);
            PushResolvedGameSearch(client, requestId, null, "The selected game could not be resolved.");
        }
    }

    private static void PushResolvedGameSearch(ClientHandle client, string requestId,
        ResolvedGame? game, string? error)
    {
        client.Push("gameSearchResolved", JsonSerializer.SerializeToElement(new
        {
            requestId,
            game = game is null ? null : new { game.GameId, name = game.DisplayName },
            error,
        }, Wire.Options));
    }

    internal async Task RequestGameAddAsync(RequestGameAddParameters? parameters, ClientHandle client)
    {
        var requestId = parameters?.RequestId?.Trim() ?? string.Empty;
        var gameId = parameters?.GameId?.Trim() ?? string.Empty;
        if (requestId.Length == 0 || gameId.Length == 0 || _resolverClient is null)
        {
            PushGameAddRequested(client, requestId, gameId, "rejected", null,
                "The request could not be sent.");
            return;
        }

        try
        {
            var result = await _resolverClient.RequestGameAsync(gameId, InstallIdentity.Value,
                _discoveryCancellation.Token).ConfigureAwait(false);
            var status = result.Status switch
            {
                GameRequestStatus.Accepted => "accepted",
                GameRequestStatus.AlreadyRequested => "alreadyRequested",
                _ => "rateLimited",
            };
            PushGameAddRequested(client, requestId, gameId, status,
                (int?)result.RetryAfter?.TotalSeconds, null);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException
            or JsonException or TaskCanceledException)
        {
            PushGameAddRequested(client, requestId, gameId, "rejected", null,
                "The request could not be sent.");
        }
    }

    private static void PushGameAddRequested(ClientHandle client, string requestId, string gameId,
        string status, int? retryAfterSeconds, string? error)
    {
        client.Push("gameAddRequested", JsonSerializer.SerializeToElement(new
        {
            requestId,
            gameId,
            status,
            retryAfterSeconds,
            error,
        }, Wire.Options));
    }

    internal void ReloadGameList()
    {
        var games = AppOptions.LoadCatalogue(_settingsStore.Load(), _options.GameListJson,
            out var settingsMigrated, _gameIdAliases);
        if (settingsMigrated)
            _settingsStore.Save();
        lock (_gameListGate)
        {
            _catalogueGames = games;
            _libraryGames = new LibraryGames(games, _gameIdAliases);
        }
        EnsureModelsForGameList();
    }

    private void EnsureModelsForGameList()
    {
        var manager = _modelManager;
        if (manager is null || _disposed)
            return;

        var games = GameList;
        var modelGames = games.Where(game => !IsCustomGameId(game.Id)).ToArray();
        manager.PruneStatuses(modelGames.Select(game => game.Id).ToArray());
        foreach (var game in modelGames)
        {
            try
            {
                _ = manager.EnsureModelAsync(game.Id);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    internal void RememberDetectedExecutablePath(string gameId, string? executablePath)
    {
        var normalized = NormalizePickedExecutable(executablePath);
        if (normalized is null || IsCustomGameId(gameId) || _disposed)
            return;
        if (!GameList.Any(game => string.Equals(game.Id, gameId, StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(game.ExecutablePath)))
        {
            return;
        }

        lock (_settingsUpdateGate)
        {
            var changed = false;
            var saved = _settingsStore.TryUpdate(settings =>
            {
                var entry = settings.Game.GameList.FirstOrDefault(value =>
                    string.Equals(value.Id, gameId, StringComparison.OrdinalIgnoreCase));
                if (entry is null || !string.IsNullOrWhiteSpace(entry.ExecutablePath))
                    return null;

                entry.ExecutablePath = normalized;
                changed = true;
                return ValidateGameList(settings.Game.GameList, out var validationError) ? null : validationError;
            }, out _, out var failure);

            if (!saved)
            {
                Log.Warning("AppHost: the detected path for {GameId} was not saved: {Reason}", gameId, failure);
                return;
            }
            if (!changed)
                return;

            ReloadGameList();
            RebuildDetectionTargets();
            PushGameList();
            PushSettings();
        }
    }

    internal void DownloadGameModel(string? gameId)
    {
        var manager = _modelManager;
        gameId = gameId?.Trim();
        if (manager is null || _disposed || string.IsNullOrEmpty(gameId) || IsCustomGameId(gameId)
            || !GameList.Any(game => string.Equals(game.Id, gameId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        try
        {
            _ = manager.EnsureModelAsync(gameId);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    internal async Task ReconcileCustomGameIdentitiesAsync()
    {
        if (_resolverClient is null || _disposed)
            return;

        var candidates = GameList
            .Where(game => IsCustomGameId(game.Id)
                && !string.IsNullOrWhiteSpace(game.ExecutablePath))
            .ToArray();
        if (candidates.Length == 0)
            return;

        var inventory = _gameInventory.Inventory;

        var migrated = false;
        foreach (var game in candidates)
        {
            if (_disposed || _shuttingDown)
                return;

            var resolution = CandidateResolverInput(game.Executable ?? string.Empty, game.ExecutablePath!, inventory);
            if (!resolution.StoreBacked)
                continue;

            ResolvedGame resolved;
            try
            {
                resolved = await _resolverClient.ResolveAsync(resolution.Input, resolution.Name,
                    _discoveryCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_discoveryCancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException
                or OperationCanceledException)
            {
                Log.Debug(exception, "AppHost: identity recheck failed for {GameId}", game.Id);
                continue;
            }

            if (string.Equals(resolved.GameId, game.Id, StringComparison.OrdinalIgnoreCase))
                continue;

            var oldId = game.Id;
            var didMutate = false;
            bool saved;
            lock (_settingsUpdateGate)
            {
                saved = _settingsStore.TryUpdate(settings =>
                {
                    var entry = settings.Game.GameList.FirstOrDefault(value =>
                        string.Equals(value.Id, oldId, StringComparison.OrdinalIgnoreCase));
                    if (entry is null)
                        return null;

                    var existingCanonical = settings.Game.GameList.FirstOrDefault(value =>
                        !ReferenceEquals(value, entry)
                        && string.Equals(value.Id, resolved.GameId, StringComparison.OrdinalIgnoreCase));
                    if (existingCanonical is not null)
                    {
                        MergeInto(existingCanonical, entry);
                        settings.Game.GameList.Remove(entry);
                    }
                    else
                        entry.Id = resolved.GameId;

                    didMutate = true;
                    return ValidateGameList(settings.Game.GameList, out var validationError)
                        ? null
                        : validationError;
                }, out _, out var failure);

                if (!saved)
                    Log.Warning("AppHost: identity migration for {OldId} was not saved: {Reason}", oldId, failure);
            }

            if (!saved || !didMutate)
                continue;

            _gameIdAliases.TryAdd(oldId, resolved.GameId);
            migrated = true;
        }

        if (migrated)
        {
            ReloadGameList();
            RebuildDetectionTargets();
            PushGameList();
            PushSettings();
            PushModelStatus();
        }
    }

    internal bool ValidateGameList(IReadOnlyList<GameSetting> gameList, out string? failure,
        bool requireExistingExecutables = false, IReadOnlyDictionary<string, string?>? storedExecutables = null)
    {
        failure = null;
        var gameIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var customPaths = new HashSet<string>(FilePaths.Comparer);

        foreach (var game in gameList)
        {
            if (string.IsNullOrWhiteSpace(game.Id))
            {
                failure = "a game is missing its identity.";
                return false;
            }

            if (!gameIds.Add(game.Id))
            {
                failure = $"two games share the identity '{game.Id}'.";
                return false;
            }

            try
            {
                GameModelPaths.ValidateGameId(game.Id);
            }
            catch (ArgumentException)
            {
                failure = $"'{game.Id}' is not a safe game identity.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(game.Name))
            {
                failure = "a custom game is missing its name.";
                return false;
            }

            var path = game.ExecutablePath?.Trim();
            if (string.IsNullOrWhiteSpace(path) && !IsCustomGameId(game.Id))
                continue;

            if (string.IsNullOrWhiteSpace(path) || !FilePaths.IsFullyQualified(path))
            {
                failure = $"'{game.Id}' needs an exact absolute executable path.";
                return false;
            }

            string normalizedPath;
            try
            {
                normalizedPath = Path.GetFullPath(path);
            }
            catch (Exception exception) when (exception is ArgumentException or IOException
                or NotSupportedException or PathTooLongException)
            {
                failure = $"'{game.Id}' has an unusable executable path.";
                return false;
            }

            if (!customPaths.Add(normalizedPath))
            {
                failure = $"two custom games use the same executable: '{path}'.";
                return false;
            }

            // A stored entry whose game was uninstalled must not block saving the rest of the list.
            if (requireExistingExecutables && !IsStoredExecutable(storedExecutables, game.Id, normalizedPath)
                && !File.Exists(normalizedPath))
            {
                failure = $"'{game.Id}' points to an executable that does not exist.";
                return false;
            }

            if (OperatingSystem.IsWindows() && !ExecutableNames.HasExeExtension(normalizedPath))
            {
                failure = $"'{game.Id}' must point to an .exe.";
                return false;
            }
        }

        return true;
    }

    internal static Dictionary<string, string?> StoredExecutables(IEnumerable<GameSetting> gameList)
    {
        var stored = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in gameList)
        {
            if (string.IsNullOrWhiteSpace(game.Id))
                continue;
            stored.TryAdd(game.Id, NormalizedExecutablePath(game.ExecutablePath));
        }

        return stored;
    }

    private static bool IsStoredExecutable(IReadOnlyDictionary<string, string?>? stored, string gameId,
        string normalizedPath) =>
        stored is not null
        && stored.TryGetValue(gameId, out var storedPath)
        && storedPath is not null
        && FilePaths.Comparer.Equals(storedPath, normalizedPath);

    private static string? NormalizedExecutablePath(string? path)
    {
        path = path?.Trim();
        if (string.IsNullOrWhiteSpace(path) || !FilePaths.IsFullyQualified(path))
            return null;
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException
            or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static void MergeInto(GameSetting target, GameSetting source)
    {
        if (string.IsNullOrWhiteSpace(target.ExecutablePath))
            target.ExecutablePath = source.ExecutablePath;
        target.IconId ??= source.IconId;
        target.AutoRecordOverride ??= source.AutoRecordOverride;
        target.RecordingModeOverride ??= source.RecordingModeOverride;
        target.QualityOverride ??= source.QualityOverride;
        target.CaptureMethodOverride ??= source.CaptureMethodOverride;
        target.AutomaticClipOverride ??= source.AutomaticClipOverride;
    }

    private static bool IsCustomGameId(string gameId) =>
        gameId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase);

    internal static bool ValidateAutomaticClipWindows(SettingsModel settings, out string? failure)
    {
        failure = null;

        var globalBefore = settings.Recording.AutomaticClipBeforeSeconds;
        var globalAfter = settings.Recording.AutomaticClipAfterSeconds;
        if (globalAfter < globalBefore)
        {
            failure = "seconds after a bookmark cannot be lower than seconds before.";
            return false;
        }

        foreach (var game in settings.Game.GameList)
        {
            var effectiveBefore = game.AutomaticClipOverride?.BeforeSeconds ?? globalBefore;
            var effectiveAfter = game.AutomaticClipOverride?.AfterSeconds ?? globalAfter;
            if (effectiveAfter < effectiveBefore)
            {
                failure = $"'{game.Name}': seconds after a bookmark cannot be lower than seconds before.";
                return false;
            }
        }

        return true;
    }

    internal List<GameInfo> GameList
    {
        get
        {
            lock (_gameListGate)
                return _catalogueGames;
        }
    }

    private LibraryGames Games
    {
        get
        {
            lock (_gameListGate)
                return _libraryGames ??= new LibraryGames(_catalogueGames, _gameIdAliases);
        }
    }

    [return: NotNullIfNotNull(nameof(gameId))]
    internal string? GameDisplayName(string? gameId) => Games.Find(gameId)?.Name ?? gameId;
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Settings;
using Tript.Desktop.Toasts;

namespace Tript.Desktop.ViewModels.Settings;

internal sealed record GameModelStatus(string GameId, string Stage, double? CompletedBytes, double? TotalBytes, string? Message)
{
    public static List<GameModelStatus>? ReadAll(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty("models", out var models)
            || models.ValueKind != JsonValueKind.Array)
            return null;
        return models.EnumerateArray()
            .Where(model => model.ValueKind == JsonValueKind.Object)
            .Select(model => new GameModelStatus(
                GameSearchResult.Text(model, "gameId") ?? string.Empty,
                GameSearchResult.Text(model, "stage") ?? string.Empty,
                Number(model, "completedBytes"),
                Number(model, "totalBytes"),
                GameSearchResult.Text(model, "message")))
            .ToList();
    }

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}

internal sealed partial class GameRowViewModel : ViewModelBase
{
    private readonly GamePageViewModel _page;

    [ObservableProperty]
    private bool _highlighted;

    [ObservableProperty]
    private bool _overridesOpen;

    public GameRowViewModel(GamePageViewModel page, int index, JsonObject game)
    {
        _page = page;
        Index = index;
        Game = game;
        ExecutableMissing = IsMissing(game);
        RecordingMode = new SelectField(value => _page.SaveGame(Index, value.Length == 0
            ? Game.Without("recordingModeOverride")
            : With(Game, "recordingModeOverride", new JsonObject { ["mode"] = value })));
        AutoRecord = new SelectField(value => _page.SaveGame(Index,
            With(Game, "autoRecordOverride", value.Length == 0 ? null : JsonValue.Create(value == "true"))));
        CaptureMethod = new SelectField(value => _page.SaveGame(Index, value.Length == 0
            ? Game.Without("captureMethodOverride")
            : With(Game, "captureMethodOverride", new JsonObject { ["method"] = value })));
    }

    public int Index { get; private set; }

    public JsonObject Game { get; private set; }

    public string Id => Game.Str("id") ?? string.Empty;

    public string Name => Game.Str("name") ?? string.Empty;

    public string Executable => Game.Str("executablePath") ?? "Detected on first launch";

    public bool ExecutableMissing { get; private set; }

    private static bool IsMissing(JsonObject game) =>
        game.Str("executablePath") is { Length: > 0 } path && Path.IsPathFullyQualified(path) && !File.Exists(path);

    public bool HasOverrides => GameOverrides.HasOverrides(Game);

    public bool CanEdit => !_page.HasDraft;

    private GameModelStatus? Status => _page.StatusFor(Id);

    public string? SupportTag => Status is not { } status
        ? null
        : status.Stage switch
        {
            "unsupported" => "Not supported yet",
            "error" => "Model download failed",
            "ready" => "Supported",
            "checking" => "Checking for a model…",
            "downloading" when status.TotalBytes is { } total && total != 0 && status.CompletedBytes is { } completed =>
                $"Downloading model {SettingsJson.Text(Math.Floor(completed / total * 100))}%",
            _ => "Installing model…",
        };

    public bool ShowSupportTag => SupportTag is not null;

    public bool SupportReady => Status?.Stage == "ready";

    public bool SupportError => Status?.Stage == "error";

    public bool SupportMuted => Status is { Stage: not ("ready" or "error") };

    public string? SupportTitle => Status?.Stage is "ready" or "error" ? Status.Message : null;

    public bool ShowDownloadModel => Status?.Stage == "error";

    public bool ShowRequest => Status?.Stage == "unsupported";

    public string RequestText => _page.RequestState(Id) switch
    {
        "pending" => "Requesting…",
        "accepted" or "alreadyRequested" => "Requested",
        _ => "Request this game",
    };

    public bool CanRequest => _page.RequestState(Id) is not ("pending" or "accepted" or "alreadyRequested");

    public SelectField RecordingMode { get; }

    public SelectField AutoRecord { get; }

    public SelectField CaptureMethod { get; }

    private JsonObject Quality => Game.Obj("qualityOverride");

    public string Fps
    {
        get => SettingsJson.Text(Quality.Num("fps"));
        set => PatchQualityNumber("fps", value, Fps);
    }

    public string Encoder
    {
        get => Quality.Str("encoder") ?? string.Empty;
        set
        {
            if (value != Encoder)
                PatchQuality("encoder", value.Length == 0 ? null : value);
        }
    }

    public string QualityValue
    {
        get => SettingsJson.Text(Quality.Num("quality"));
        set => PatchQualityNumber("quality", value, QualityValue);
    }

    public bool ClipOverridesEnabled => !_page.ClipOverridesDisabled(Game);

    public string? ClipOverridesTip => ClipOverridesEnabled ? null : _page.ClipOverridesDisabledReason;

    public string BeforeSeconds
    {
        get => SettingsJson.Text(Game.ObjOrNull("automaticClipOverride").Num("beforeSeconds"));
        set
        {
            if (value != BeforeSeconds && Parse(value) is var (ok, before) && ok)
                _page.SaveGame(Index, _page.WithAutomaticClip(Game, before, Game.ObjOrNull("automaticClipOverride").Num("afterSeconds")));
        }
    }

    public string AfterSeconds
    {
        get => SettingsJson.Text(Game.ObjOrNull("automaticClipOverride").Num("afterSeconds"));
        set
        {
            if (value != AfterSeconds && Parse(value) is var (ok, after) && ok)
                _page.SaveGame(Index, _page.WithAutomaticClip(Game, Game.ObjOrNull("automaticClipOverride").Num("beforeSeconds"), after));
        }
    }

    [RelayCommand]
    private void ToggleOverrides() => OverridesOpen = !OverridesOpen;

    [RelayCommand]
    private void ResetOverrides() => _page.SaveGame(Index, Game.Without(GameOverrides.Keys));

    [RelayCommand]
    private void Edit() => _page.StartEdit(Index, Game);

    [RelayCommand]
    private void Remove() => _page.RemoveGame(Index);

    [RelayCommand]
    private void DownloadModel() => _page.DownloadModel(Id);

    [RelayCommand]
    private void Request() => _page.RequestGame(Id);

    public void Apply(int index, JsonObject game)
    {
        Index = index;
        Game = game;
        ExecutableMissing = IsMissing(game);
        RecordingMode.Set(GameOverrides.RecordingModes, game.ObjOrNull("recordingModeOverride").Str("mode") ?? string.Empty);
        AutoRecord.Set(GameOverrides.AutoRecord, game.Bool("autoRecordOverride") switch
        {
            true => "true",
            false => "false",
            _ => string.Empty,
        });
        CaptureMethod.Set(GameOverrides.CaptureMethods, game.ObjOrNull("captureMethodOverride").Str("method") ?? string.Empty);
        OnPropertyChanged(string.Empty);
    }

    public void Refresh() => OnPropertyChanged(string.Empty);

    // Blank inherits (null); anything else is Number(text), and text that is not a number is ignored.
    private static (bool Ok, double? Value) Parse(string text)
    {
        if (text.Trim().Length == 0)
            return (true, null);
        var number = SettingsJson.ParseNumber(text);
        return double.IsFinite(number) ? (true, number) : (false, null);
    }

    private void PatchQualityNumber(string name, string text, string current)
    {
        if (text == current || Parse(text) is not (true, var value))
            return;
        PatchQuality(name, SettingsJson.Number(value));
    }

    private void PatchQuality(string name, JsonNode? value)
    {
        var quality = Quality.Clone();
        quality[name] = value;
        _page.SaveGame(Index, With(Game, "qualityOverride", quality));
    }

    private static JsonObject With(JsonObject game, string name, JsonNode? value)
    {
        var copy = game.Clone();
        copy[name] = value;
        return copy;
    }
}

internal sealed record IgnoredApplication(int Index, string Path, string Name, string RemoveLabel);

// settings/pages/game/IgnoredApplicationsList.tsx.
internal sealed partial class IgnoredApplicationsViewModel(Action<int> remove) : ViewModelBase
{
    private IReadOnlyList<string> _all = [];

    [ObservableProperty]
    private bool _open;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Visible), nameof(NoMatches), nameof(HasMatches))]
    private string _filter = string.Empty;

    public string CountText => _all.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool Empty => _all.Count == 0;

    public bool Any => _all.Count > 0;

    public IReadOnlyList<IgnoredApplication> Visible
    {
        get
        {
            var filter = Filter.Trim().ToLowerInvariant();
            return _all.Select((path, index) => (path, index))
                .Where(entry => entry.path.ToLowerInvariant().Contains(filter, StringComparison.Ordinal))
                .Select(entry => new IgnoredApplication(entry.index, entry.path, GameOverrides.ApplicationName(entry.path),
                    $"Remove {GameOverrides.ApplicationName(entry.path)} from ignored applications"))
                .ToList();
        }
    }

    public bool NoMatches => Any && Visible.Count == 0;

    public bool HasMatches => Visible.Count > 0;

    [RelayCommand]
    private void ToggleOpen() => Open = !Open;

    [RelayCommand]
    private void Remove(IgnoredApplication application) => remove(application.Index);

    public void Apply(IReadOnlyList<string> applications)
    {
        _all = applications;
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(Empty));
        OnPropertyChanged(nameof(Any));
        OnPropertyChanged(nameof(Visible));
        OnPropertyChanged(nameof(NoMatches));
        OnPropertyChanged(nameof(HasMatches));
    }
}

// settings/pages/GamePage.tsx with GameSupport's useGameRequests.
internal sealed partial class GamePageViewModel : SettingsPageViewModel
{
    private const int FocusHighlightMilliseconds = 2000;
    private const double DefaultRetryHours = 6;

    private readonly Action<string, object?> _send;
    private readonly Func<string> _newId;
    private readonly Func<IReadOnlyList<GameModelStatus>> _statuses;
    private readonly Action<ToastSpec> _toast;
    private readonly IToastTimers _timers;
    private readonly Dictionary<string, string> _requestState = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pendingRequests = new(StringComparer.Ordinal);
    private IDisposable? _highlightTimer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDraft), nameof(CanAdd))]
    private CustomGameDraftViewModel? _draft;

    public GamePageViewModel(SettingsController controller, Action<string, object?> send, Func<string> newId,
        Func<IReadOnlyList<GameModelStatus>> statuses, Action<ToastSpec> toast, IToastTimers timers) : base(controller, "game")
    {
        _send = send;
        _newId = newId;
        _statuses = statuses;
        _toast = toast;
        _timers = timers;
        Ignored = new IgnoredApplicationsViewModel(index =>
            Update(new JsonObject
            {
                ["ignoredApplications"] = new JsonArray([.. IgnoredList().Where((_, i) => i != index).Select(path => (JsonNode)path)]),
            }));
        Refresh(true);
    }

    // Raised so the view can scroll a focused game into view.
    public event Action<GameRowViewModel>? FocusRequested;

    private JsonObject GameSettings => Page("game");

    private JsonObject Recording => Page("recording");

    public ObservableCollection<GameRowViewModel> Rows { get; } = [];

    public IgnoredApplicationsViewModel Ignored { get; }

    public bool HasDraft => Draft is not null;

    public bool CanAdd => Draft is null;

    public bool NoGames => Rows.Count == 0;

    public bool HasGames => Rows.Count > 0;

    public bool AutoRecordDetectedGames
    {
        get => GameSettings.Bool("autoRecordDetectedGames") != false;
        set
        {
            if (value != AutoRecordDetectedGames)
                Update(new JsonObject { ["autoRecordDetectedGames"] = value });
        }
    }

    private double ClipBefore => Recording.Num("automaticClipBeforeSeconds") ?? HighlightsPageViewModel.DefaultClipBeforeSeconds;

    private double ClipAfter => Recording.Num("automaticClipAfterSeconds") ?? HighlightsPageViewModel.DefaultClipAfterSeconds;

    private bool AutomaticClipsEnabled => Recording.IsTrue("automaticClipsEnabled");

    public string ClipOverridesDisabledReason => !AutomaticClipsEnabled
        ? "Automatic highlights are off in global settings."
        : "Automatic highlights need a replay buffer recording mode.";

    public bool ClipOverridesDisabled(JsonObject game)
    {
        var mode = game.ObjOrNull("recordingModeOverride").Str("mode") ?? Recording.Str("mode");
        return !AutomaticClipsEnabled || mode is not ("SessionWithReplayBuffer" or "ReplayBufferOnly");
    }

    public JsonObject WithAutomaticClip(JsonObject game, double? before, double? after) =>
        GameOverrides.WithAutomaticClip(game, before, after, ClipBefore, ClipAfter);

    public List<JsonObject> GameList() => GameSettings.Arr("gameList").OfType<JsonObject>().ToList();

    private List<string> IgnoredList() =>
        GameSettings.Arr("ignoredApplications").Select(node => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null)
            .OfType<string>().ToList();

    public string SaveGameList(List<JsonNode?> games) => Update(new JsonObject { ["gameList"] = new JsonArray([.. games]) });

    public void SaveGame(int index, JsonObject game) =>
        SaveGameList(GameList().Select((candidate, i) => i == index ? game : (JsonNode?)candidate.Clone()).ToList());

    public void RemoveGame(int index) =>
        SaveGameList(GameList().Where((_, i) => i != index).Select(game => (JsonNode?)game.Clone()).ToList());

    [RelayCommand]
    public void StartAdd() => OpenDraft(null, string.Empty, string.Empty);

    public void StartEdit(int index, JsonObject game) =>
        OpenDraft(index, game.Str("name") ?? string.Empty, game.Str("executablePath") ?? string.Empty);

    private void OpenDraft(int? index, string name, string executablePath)
    {
        Draft = new CustomGameDraftViewModel(index, name, executablePath, GameList, SaveGameList, _send, _newId,
            () => Draft = null, Capabilities.Paths.GameExecutable);
    }

    partial void OnDraftChanged(CustomGameDraftViewModel? value)
    {
        foreach (var row in Rows)
            row.Refresh();
    }

    public GameModelStatus? StatusFor(string gameId) =>
        _statuses().FirstOrDefault(status => string.Equals(status.GameId, gameId, StringComparison.OrdinalIgnoreCase));

    public string? RequestState(string gameId) => _requestState.GetValueOrDefault(gameId);

    public void DownloadModel(string gameId) => _send("DownloadGameModel", new JsonObject { ["gameId"] = gameId });

    public void RequestGame(string gameId)
    {
        var requestId = _newId();
        _pendingRequests[requestId] = gameId;
        _requestState[gameId] = "pending";
        RefreshRows();
        _send("RequestGameAdd", new JsonObject { ["requestId"] = requestId, ["gameId"] = gameId });
    }

    // GamePage's focusGameId effect: scroll to the row and ring it for two seconds.
    public void Focus(string gameId)
    {
        _highlightTimer?.Dispose();
        foreach (var row in Rows)
            row.Highlighted = row.Id == gameId;
        if (Rows.FirstOrDefault(row => row.Id == gameId) is { } focused)
            FocusRequested?.Invoke(focused);
        _highlightTimer = _timers.After(FocusHighlightMilliseconds, () =>
        {
            foreach (var row in Rows)
                row.Highlighted = false;
        });
    }

    public void OnUpdateResult(SettingsUpdateResult result) => Draft?.OnUpdateResult(result);

    public void ModelStatusChanged() => RefreshRows();

    public override void OnMessage(string method, JsonElement content)
    {
        Draft?.OnMessage(method, content);
        if (method == "gameAddRequested")
            OnGameAddRequested(content);
    }

    private void OnGameAddRequested(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || GameSearchResult.Text(content, "requestId") is not { } requestId
            || !_pendingRequests.Remove(requestId, out var gameId))
            return;
        var status = GameSearchResult.Text(content, "status");
        if (status == "rejected")
        {
            _requestState.Remove(gameId);
            RefreshRows();
            _toast(new ToastSpec { Kind = ToastKind.Error, Message = GameSearchResult.Text(content, "error") ?? "The request could not be sent." });
            return;
        }
        if (status is not null)
            _requestState[gameId] = status;
        RefreshRows();
        switch (status)
        {
            case "accepted":
                _toast(new ToastSpec { Kind = ToastKind.Success, Message = "Request received. Thanks!" });
                break;
            case "alreadyRequested":
                _toast(new ToastSpec { Kind = ToastKind.Info, Message = "You've already requested this game." });
                break;
            case "rateLimited":
                var retry = content.TryGetProperty("retryAfterSeconds", out var seconds) && seconds.ValueKind == JsonValueKind.Number
                    ? seconds.GetDouble()
                    : 0;
                var hours = retry != 0 ? Math.Max(1, SettingsJson.Round(retry / 3600)) : DefaultRetryHours;
                _toast(new ToastSpec
                {
                    Kind = ToastKind.Warning,
                    Message = $"Too many requests. Try again in about {SettingsJson.Text(hours)} hour{(hours == 1 ? string.Empty : "s")}.",
                });
                break;
        }
    }

    private void RefreshRows()
    {
        foreach (var row in Rows)
            row.Refresh();
    }

    protected override void Refresh(bool external)
    {
        var games = GameList();
        for (var i = 0; i < games.Count; i++)
        {
            var id = games[i].Str("id") ?? string.Empty;
            if (i < Rows.Count && Rows[i].Id == id)
            {
                Rows[i].Apply(i, games[i]);
                continue;
            }
            var row = new GameRowViewModel(this, i, games[i]);
            row.Apply(i, games[i]);
            if (i < Rows.Count)
                Rows[i] = row;
            else
                Rows.Add(row);
        }
        while (Rows.Count > games.Count)
            Rows.RemoveAt(Rows.Count - 1);
        Ignored.Apply(IgnoredList());
        OnPropertyChanged(nameof(AutoRecordDetectedGames));
        OnPropertyChanged(nameof(NoGames));
        OnPropertyChanged(nameof(HasGames));
    }

    public override void Dispose()
    {
        _highlightTimer?.Dispose();
        base.Dispose();
    }
}

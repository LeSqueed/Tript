// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;
using Tript.Desktop.Toasts;
using Tript.Desktop.Training;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.ViewModels.Training;

// TrainingView.tsx with useTrainingWorkspace, TrainingSampleList, TrainingControlsPanel and the
// LoadingOverlays: one game's training workspace. Mounted fresh each time the page opens.
internal sealed partial class TrainingViewModel : ViewModelBase
{
    public const int SamplePageSize = 8;
    public const int DefaultEpochs = 100;
    public const int DefaultOcrEpochs = 50;
    public const string DefaultDevice = "auto";

    public const string ImportConfirmation = "This training workspace already contains data. Importing will replace events.json and the imported model, add full-resolution samples, and remove the current model if the import has no model. Prepared dataset images are ignored; existing captured samples are preserved. Continue?";

    private static readonly Dictionary<string, string> TerminalLabels = new(StringComparer.Ordinal)
    {
        ["completed"] = "Done",
        ["cancelled"] = "Cancelled",
        ["error"] = "Failed",
        ["imported"] = "Imported",
    };

    private static readonly SelectOption[] DeviceOptions =
    [
        new("auto", "Auto GPU / CPU"),
        new("rocm", "ROCm / AMD GPU"),
        new("cuda", "CUDA GPU"),
        new("directml", "DirectML / AMD GPU"),
        new("cpu", "CPU"),
    ];

    private static readonly SelectOption[] AugmentOptions =
    [
        new("0", "Off"),
        new("2", "2 copies per crop"),
        new("4", "4 copies per crop"),
        new("8", "8 copies per crop"),
    ];

    private static readonly SelectOption[] ScopeOptions =
    [
        new("all", "Object + OCR"),
        new("object", "Object detection only"),
        new("ocr", "OCR recogniser only"),
    ];

    private readonly Action<string, object?> _send;
    private readonly IToastTimers _timers;
    private readonly Func<double> _nowMs;
    private readonly SamplePreviews _previews;
    private readonly Dictionary<string, TrainingSampleCardViewModel> _cards = new(StringComparer.Ordinal);
    private List<GameInfo> _games = [];
    private PendingEvents? _pendingEvents;
    private PendingGroups? _pendingGroups;
    private string? _latestEventsRequest;
    private string? _latestGroupsRequest;
    private int _editRequestCounter;
    private bool _importingFlag;
    private string? _loadedGameId;
    private string? _selectedSampleRequest;
    private string _trainingScope = "all";
    private string _sampleKind = "all";
    private List<TrainingSample> _filteredSamples = [];

    private sealed record PendingEvents(string GameId, string RequestId, IReadOnlyList<TrainingEvent> Events);

    private sealed record PendingGroups(string GameId, string RequestId, IReadOnlyList<TrainingRegionGroup> Groups);

    [ObservableProperty]
    private string _gameId = string.Empty;

    [ObservableProperty]
    private TrainingState _training = TrainingState.Empty;

    [ObservableProperty]
    private TrainingProgress? _progress;

    [ObservableProperty]
    private IReadOnlyList<TrainingEpochPoint> _epochHistory = [];

    [ObservableProperty]
    private string? _statusNote;

    [ObservableProperty]
    private bool _preparingDataset;

    [ObservableProperty]
    private string? _eventError;

    [ObservableProperty]
    private int _samplePage = 1;

    [ObservableProperty]
    private string? _deletingEventName;

    [ObservableProperty]
    private double? _deletePercent;

    [ObservableProperty]
    private bool _installedRegionsStale;

    [ObservableProperty]
    private int _epochs = DefaultEpochs;

    [ObservableProperty]
    private string _device = DefaultDevice;

    [ObservableProperty]
    private int _augmentCopies;

    [ObservableProperty]
    private int _ocrEpochs = DefaultOcrEpochs;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateRegionGroupCommand))]
    private string _newGroupName = string.Empty;

    [ObservableProperty]
    private string _sampleFilter = string.Empty;

    [ObservableProperty]
    private TrainingSampleEditorViewModel? _selectedSample;

    [ObservableProperty]
    private TrainingEventEditorViewModel? _eventEditor;

    [ObservableProperty]
    private TrainingRegionEditorViewModel? _regionEditor;

    [ObservableProperty]
    private ConfirmDialogViewModel? _confirmation;

    [ObservableProperty]
    private PromptDialogViewModel? _prompt;

    [ObservableProperty]
    private LoadingOverlayViewModel? _deleteOverlay;

    [ObservableProperty]
    private LoadingOverlayViewModel? _prepOverlay;

    [ObservableProperty]
    private IReadOnlyList<TrainingSampleCardViewModel> _pageCards = [];

    private string? _regionPreviewSampleId;

    public TrainingViewModel(Action<string, object?> send, IToastTimers timers, string folderPlaceholder,
        Func<double>? nowMs = null, Func<string>? newId = null)
    {
        _send = send;
        _timers = timers;
        _nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _previews = new SamplePreviews(send, () => GameId);
        _previews.Changed += OnPreviewsChanged;
        Import = new TrainingImportViewModel(send, ImportAssets, folderPlaceholder);
        Publish = new TrainingPublishViewModel(send, newId ?? (() => Guid.NewGuid().ToString()));
        Game = LocalSelect.Create(GameOptions(), string.Empty, SetGame);
        SampleKind = LocalSelect.Create([], "all", value =>
        {
            _sampleKind = value;
            SamplePage = 1;
            Refresh();
        });
        DeviceField = LocalSelect.Create(DeviceOptions, DefaultDevice, value => Device = value);
        AugmentField = LocalSelect.Create(AugmentOptions, "0",
            value => AugmentCopies = int.Parse(value, CultureInfo.InvariantCulture));
        ScopeField = LocalSelect.Create(ScopeOptions, "all", value =>
        {
            _trainingScope = value;
            Refresh();
        });
        Tree = new TrainingEventTreeViewModel(new TrainingTreeActions(
            Edit: item => EventEditor = NewEventEditor(item, false),
            Region: OpenRegion,
            Move: MoveEventToGroup,
            Delete: RequestDeleteEvent,
            EventMeta: EventMeta,
            RenameGroup: RenameRegionGroup,
            RegionGroup: group => OpenRegionEditor(group),
            DeleteGroup: RequestDeleteRegionGroup));
        Refresh();
    }

    public TrainingImportViewModel Import { get; }

    public TrainingPublishViewModel Publish { get; }

    public TrainingEventTreeViewModel Tree { get; }

    public SelectField Game { get; }

    public SelectField SampleKind { get; }

    public SelectField DeviceField { get; }

    public SelectField AugmentField { get; }

    public SelectField ScopeField { get; }

    public SamplePreviews Previews => _previews;

    public IReadOnlyList<GameInfo> Games => _games;

    public bool HasGame => GameId.Length > 0;

    public bool IsImporting => Import.Importing;

    // ---- Derived state (TrainingView.tsx) ----

    public IReadOnlyList<TrainingRegionGroup> RegionGroups => Training.RegionGroups ?? [];

    public IReadOnlyDictionary<string, string> InvalidById => (Training.InvalidSamples ?? [])
        .GroupBy(sample => sample.Id, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.Last().Reason, StringComparer.Ordinal);

    public int InvalidCount => Training.InvalidSamples?.Count ?? 0;

    public int ValidLabeledCount
    {
        get
        {
            var invalid = InvalidById;
            return Training.Samples.Count(sample =>
                (sample.Labels.Count > 0 || (sample.OcrRegions?.Count ?? 0) > 0) && !invalid.ContainsKey(sample.Id));
        }
    }

    public bool HasObjectEvents => Training.Events.Any(item => item.IsObject);

    public bool HasOcrEvents => Training.Events.Any(item => item.IsOcr);

    public bool CanPickScope => HasObjectEvents && HasOcrEvents;

    private string EffectiveScope => CanPickScope ? _trainingScope : "all";

    public bool WillTrainObject => HasObjectEvents && EffectiveScope != "ocr";

    public bool WillTrainOcr => HasOcrEvents && EffectiveScope != "object";

    public bool TrainingIsActive => Training.TrainingActive == true || Progress?.Status is "exporting" or "progress";

    public bool ExportingDataset => PreparingDataset || Training.TrainingPhase == "exporting";

    public TrainingEpochDetails? EpochDetails => Progress?.Details is { Epoch: > 0 } details ? details : null;

    public string ClassCountText => $"{Training.Events.Count} classes";

    public string ModelInput => Training.Model is { InputWidth: { } width and not 0, InputHeight: { } height and not 0 }
        ? $"{width} × {height}"
        : "No model";

    public string RuntimeClasses => Training.Model?.ClassCount?.ToString(CultureInfo.InvariantCulture) ?? "Not trained";

    public string EditableSamples => Training.Samples.Count.ToString(CultureInfo.InvariantCulture);

    public string TrainImages => Training.Dataset?.TrainingImages.ToString(CultureInfo.InvariantCulture) ?? "Not exported";

    public string ValidationImages => Training.Dataset?.ValidationImages.ToString(CultureInfo.InvariantCulture) ?? "Not exported";

    public IReadOnlyList<string> DatasetWarnings => Training.Dataset?.Warnings ?? [];

    // Samples (TrainingSampleList.tsx).

    public int TotalSampleCount => Training.Samples.Count;

    public bool HasSamples => TotalSampleCount > 0;

    public int FilteredCount => _filteredSamples.Count;

    public string SampleCountText => $"{FilteredCount} of {TotalSampleCount} frames";

    public int SamplePageCount => Math.Max(1, (int)Math.Ceiling(_filteredSamples.Count / (double)SamplePageSize));

    public string ShowingText => $"Showing {PageCards.Count} samples";

    public bool NoMatches => HasSamples && PageCards.Count == 0;

    public bool HasPageCards => PageCards.Count > 0;

    public string PageText => $"Page {Math.Min(SamplePage, SamplePageCount)} of {SamplePageCount}";

    public bool CanPreviousPage => SamplePage > 1;

    public bool CanNextPage => SamplePage < SamplePageCount;

    // Controls (TrainingControlsPanel.tsx).

    public string? InvalidWarning => InvalidCount > 0
        ? $"{InvalidCount} invalid {TrainingMetrics.Plural(InvalidCount, "sample", "samples")} will be skipped. {ValidLabeledCount} valid labeled {TrainingMetrics.Plural(ValidLabeledCount, "sample", "samples")} available."
        : null;

    public string EpochsLabel => HasOcrEvents ? "Object epochs" : "Epochs";

    public string DeviceLabel => HasOcrEvents ? "Object device" : "Device";

    public string OcrEpochsLabel => HasObjectEvents ? "OCR epochs" : "Epochs";

    public string EpochsText
    {
        get => Epochs.ToString(CultureInfo.InvariantCulture);
        set => Epochs = ParseNumber(value);
    }

    public string OcrEpochsText
    {
        get => OcrEpochs.ToString(CultureInfo.InvariantCulture);
        set => OcrEpochs = ParseNumber(value);
    }

    private int DisplayEpochs => WillTrainObject ? Epochs : OcrEpochs;

    private string DisplayDevice => WillTrainObject ? Device : "cpu";

    private int TotalEpochs => EpochDetails?.Epochs ?? DisplayEpochs;

    public string AccuracyLabel => WillTrainObject ? "mAP50" : "exact match";

    public string? EpochBadge => EpochDetails is { } details ? $"Epoch {details.Epoch}/{details.Epochs}" : null;

    public string RequestedDevice
    {
        get
        {
            var device = DisplayDevice == "auto" ? "Auto (actual device is shown in the console)" : DisplayDevice.ToUpperInvariant();
            var text = $"Requested device: {device} · {DisplayEpochs} epochs";
            if (WillTrainObject)
                text += $" · {Training.Model?.InputWidth ?? 640}x{Training.Model?.InputHeight ?? 640} input";
            return text;
        }
    }

    public double EpochPercent => EpochDetails is { } details
        ? Math.Min(100, Math.Round(details.Epoch / (double)details.Epochs * 100, MidpointRounding.AwayFromZero))
        : 0;

    public double EpochFraction => EpochDetails is { } details ? Math.Min(1, details.Epoch / (double)details.Epochs) : 0;

    public SparkChart? Sparkline => EpochHistory.Any(point => point.Loss is not null || point.Map50 is not null)
        ? TrainingSparkline.Build(EpochHistory, TotalEpochs)
        : null;

    public bool ShowLossLegend => EpochHistory.Any(point => point.Loss is not null);

    public bool ShowMapLegend => EpochHistory.Any(point => point.Map50 is not null);

    public IReadOnlyList<string> MetricNumbers
    {
        get
        {
            if (EpochDetails is not { } details)
                return [];
            var pace = TrainingMetrics.Pace(EpochHistory, TotalEpochs);
            var numbers = new List<string>();
            if (details.Loss is { } loss)
                numbers.Add(string.Create(CultureInfo.InvariantCulture, $"loss {loss:F4}"));
            if (details.Map50 is { } map)
                numbers.Add(string.Create(CultureInfo.InvariantCulture, $"{AccuracyLabel} {map:F4}"));
            if (pace.ElapsedMs > 0)
                numbers.Add($"{TrainingMetrics.FormatDuration(pace.ElapsedMs)} elapsed");
            if (pace.RemainingMs is { } remaining)
                numbers.Add($"~{TrainingMetrics.FormatDuration(remaining)} remaining");
            return numbers;
        }
    }

    public bool CanStartTraining => !TrainingIsActive && ValidLabeledCount > 0;

    public bool ShowTerminalProgress => Progress is not null && !TrainingIsActive;

    public string? TerminalLabel => Progress is { } progress
        ? TerminalLabels.GetValueOrDefault(progress.Status, progress.Status)
        : null;

    public bool PublishHasModel => Training.Model is not null || Training.Events.Any(item => item.IsOcr);

    // ---- Host messages ----

    public void Connect() => _send("ListGames", null);

    public void OnReceived(string method, JsonElement content)
    {
        Import.OnReceived(method, content);
        Publish.OnReceived(method, content);
        SelectedSample?.OnReceived(method, content);
        switch (method)
        {
            case "gameList":
                OnGameList(content);
                break;
            case "training":
                OnTraining(content);
                break;
            case "trainingProgress":
                OnProgress(content);
                break;
            case "error" when _importingFlag:
                _importingFlag = false;
                Import.Importing = false;
                ListTraining();
                break;
            case "trainingEventsUpdateResult":
                OnEventsResult(content);
                break;
            case "trainingRegionGroupsUpdateResult":
                OnGroupsResult(content);
                break;
            case "trainingSample":
                OnSample(content);
                break;
            case "trainingSamplePreview":
                _previews.OnPreview(content);
                break;
        }
    }

    private void ListTraining()
    {
        if (GameId.Length > 0)
            _send("ListTraining", new { gameId = GameId });
    }

    private void OnGameList(JsonElement content)
    {
        _games = content.ValueKind == JsonValueKind.Array ? TrainingJson.Read<List<GameInfo>>(content) ?? [] : [];
        Game.Set(GameOptions(), GameId);
        if (GameId.Length == 0 && _games.FirstOrDefault()?.Id is { Length: > 0 } first)
            SetGame(first);
        else
            Refresh();
    }

    private List<SelectOption> GameOptions() =>
        [new(string.Empty, "Choose a game"), .. _games.Select(game => new SelectOption(game.Id, game.Name))];

    private void SetGame(string gameId)
    {
        if (gameId == GameId)
            return;
        GameId = gameId;
        Game.Set(GameOptions(), gameId);
        if (gameId.Length == 0)
        {
            Refresh();
            return;
        }
        _loadedGameId = null;
        _send("ListTraining", new { gameId });
        SelectedSample = null;
        Progress = null;
        PreparingDataset = false;
        EpochHistory = [];
        StatusNote = null;
        InstalledRegionsStale = false;
        _previews.Reset();
        _cards.Clear();
        _selectedSampleRequest = null;
        _pendingEvents = null;
        _pendingGroups = null;
        _latestEventsRequest = null;
        _latestGroupsRequest = null;
        SamplePage = 1;
        Publish.GameId = gameId;
        Refresh();
    }

    private void OnTraining(JsonElement content)
    {
        if (TrainingJson.Read<TrainingPush>(content) is not { Training: { } message } push)
            return;
        if (message.GameId is { } messageGame && messageGame != GameId)
            return;
        if (push.UpdateKind == "events" && push.RequestId != _latestEventsRequest)
            return;
        if (push.UpdateKind == "regionGroups" && push.RequestId != _latestGroupsRequest)
            return;
        if (push.UpdateKind == "events")
            _pendingEvents = null;
        if (push.UpdateKind == "regionGroups")
            _pendingGroups = null;
        var freshLoad = _loadedGameId != message.GameId;
        _loadedGameId = message.GameId;
        Training = message with
        {
            Events = _pendingEvents is { } events && events.GameId == message.GameId ? events.Events.ToList() : message.Events ?? [],
            Samples = message.Samples ?? [],
            RegionGroups = _pendingGroups is { } groups && groups.GameId == message.GameId
                ? groups.Groups.ToList()
                : message.RegionGroups ?? [],
            InvalidSamples = message.InvalidSamples ?? [],
        };
        if (message.GameId is not null && freshLoad)
        {
            Epochs = message.Preferences?.Epochs ?? DefaultEpochs;
            Device = message.Preferences?.Device ?? DefaultDevice;
            AugmentCopies = message.Preferences?.AugmentCopies ?? 0;
            OcrEpochs = message.Preferences?.OcrEpochs ?? DefaultOcrEpochs;
        }
        _cards.Clear();
        SelectedSample?.ApplyEvents(Training.Events);
        SelectedSample?.ApplyRegionGroups(RegionGroups);
        Refresh();
    }

    private void OnProgress(JsonElement content)
    {
        if (TrainingJson.Read<TrainingProgress>(content) is not { } message || message.GameId != GameId)
            return;
        if (message.Status is "eventsUpdated" or "eventDeleteProgress" && message.RequestId != _latestEventsRequest)
            return;
        if (message.Status == "regionGroupsUpdated" && message.RequestId != _latestGroupsRequest)
            return;
        Progress = message;
        if (message.Details is { Epoch: > 0 } details)
        {
            PreparingDataset = false;
            EpochHistory = TrainingMetrics.RecordEpoch(EpochHistory,
                new TrainingEpochPoint(details.Epoch, details.Loss, details.Map50, _nowMs()));
        }
        else if (message.Status == "exporting")
        {
            PreparingDataset = true;
            EpochHistory = [];
            StatusNote = message.Message;
        }
        else if (message.Status == "progress")
        {
            StatusNote = message.Message;
        }
        if (message.Status == "eventsUpdated")
        {
            DeletingEventName = null;
            DeletePercent = null;
        }
        if (message.Status == "eventDeleteProgress")
            DeletePercent = message.Percent;
        if (message.Status == "imported")
        {
            InstalledRegionsStale = false;
            _importingFlag = false;
            Import.Importing = false;
            SelectedSample = null;
            _previews.Reset();
            _cards.Clear();
            _selectedSampleRequest = null;
            SamplePage = 1;
            _send("ListTraining", new { gameId = message.GameId });
        }
        if (message.Status == "completed")
            InstalledRegionsStale = false;
        if (message.Status is "completed" or "cancelled" or "error")
            PreparingDataset = false;
        Refresh();
    }

    private void OnEventsResult(JsonElement content)
    {
        if (TrainingJson.Read<TrainingUpdateResult>(content) is not { } result || result.RequestId != _latestEventsRequest)
            return;
        DeletingEventName = null;
        DeletePercent = null;
        if (result.Success)
        {
            EventError = null;
        }
        else
        {
            _pendingEvents = null;
            EventError = result.Error ?? "Could not update training events.";
            ListTraining();
        }
        Refresh();
    }

    private void OnGroupsResult(JsonElement content)
    {
        if (TrainingJson.Read<TrainingUpdateResult>(content) is not { } result || result.RequestId != _latestGroupsRequest)
            return;
        if (result.Success)
        {
            EventError = null;
        }
        else
        {
            _pendingGroups = null;
            EventError = result.Error ?? "Could not update training region groups.";
            ListTraining();
        }
        Refresh();
    }

    private void OnSample(JsonElement content)
    {
        if (TrainingJson.Read<TrainingSampleMessage>(content) is not { } message)
            return;
        if (message.RequestId is { Length: > 0 } requestId && requestId != _selectedSampleRequest)
            return;
        if (message.GameId != GameId)
            return;
        SelectedSample = new TrainingSampleEditorViewModel(_send, _timers, GameId, message, Training.Events, RegionGroups,
            new TrainingSampleEditorOptions(
                EventsChanged: (events, _) => SaveEvents(events),
                RegionGroupsChanged: (groups, _) => SaveRegionGroups(groups),
                Navigate: NavigateSample,
                HasModel: Training.Model is not null),
            () => SelectedSample = null, _nowMs);
        Refresh();
    }

    private void OnPreviewsChanged()
    {
        foreach (var card in PageCards)
            card.PreviewsChanged();
        if (RegionEditor is { } editor && _regionPreviewSampleId is { } id && _previews.Images.TryGetValue(id, out var image))
            editor.BackgroundImage = image;
    }

    // ---- Commands ----

    public IReadOnlyList<TrainingEvent> CurrentEvents() => _pendingEvents?.Events ?? Training.Events;

    public void ImportAssets(string sourcePath)
    {
        if (GameId.Length == 0 || sourcePath.Length == 0 || Import.Importing || _loadedGameId != GameId)
            return;
        var proceed = () =>
        {
            _importingFlag = true;
            Import.Importing = true;
            _send("ImportTrainingAssets", new
            {
                gameId = GameId,
                sourcePath,
                confirmOverwrite = true,
                expectedRevision = Training.Revision,
            });
        };
        if (Training.Events.Count > 0 || Training.Samples.Count > 0)
            Confirm("Import workspace", ImportConfirmation, "Import", proceed);
        else
            proceed();
    }

    public void SaveEvents(IReadOnlyList<TrainingEvent> events)
    {
        if (GameId.Length == 0)
            return;
        EventError = null;
        var previous = Training.Events;
        var regionsChanged = events.Count != previous.Count || events.Any(item =>
        {
            var before = previous.FirstOrDefault(candidate => candidate.Id == item.Id);
            return before is null || before.RegionGroupId != item.RegionGroupId || before.ScreenRegionX != item.ScreenRegionX
                || before.ScreenRegionY != item.ScreenRegionY || before.ScreenRegionW != item.ScreenRegionW
                || before.ScreenRegionH != item.ScreenRegionH;
        });
        if (Training.Model is not null && regionsChanged)
            InstalledRegionsStale = true;
        var requestId = $"events-{++_editRequestCounter}";
        _latestEventsRequest = requestId;
        _pendingEvents = new PendingEvents(GameId, requestId, events);
        Training = Training with { Events = events.ToList() };
        _send("UpdateTrainingEvents", new { gameId = GameId, requestId, events });
        SelectedSample?.ApplyEvents(Training.Events);
        Refresh();
    }

    public void SaveRegionGroups(IReadOnlyList<TrainingRegionGroup> groups)
    {
        if (GameId.Length == 0)
            return;
        EventError = null;
        var previous = RegionGroups;
        var regionsChanged = groups.Count != previous.Count || groups.Any(group =>
        {
            var before = previous.FirstOrDefault(candidate => candidate.Id == group.Id);
            return before is null || before.ScreenRegionX != group.ScreenRegionX || before.ScreenRegionY != group.ScreenRegionY
                || before.ScreenRegionW != group.ScreenRegionW || before.ScreenRegionH != group.ScreenRegionH;
        });
        if (Training.Model is not null && regionsChanged)
            InstalledRegionsStale = true;
        var requestId = $"region-groups-{++_editRequestCounter}";
        _latestGroupsRequest = requestId;
        _pendingGroups = new PendingGroups(GameId, requestId, groups);
        Training = Training with { RegionGroups = groups.ToList() };
        _send("UpdateTrainingRegionGroups", new { gameId = GameId, requestId, regionGroups = groups });
        SelectedSample?.ApplyRegionGroups(RegionGroups);
        Refresh();
    }

    public void DeleteEvent(int eventId)
    {
        if (GameId.Length == 0)
            return;
        var events = CurrentEvents();
        if (events.Count <= 1)
        {
            EventError = "A training workspace must keep at least one event.";
            Refresh();
            return;
        }
        DeletingEventName = events.FirstOrDefault(item => item.Id == eventId)?.Name ?? "event";
        DeletePercent = 0;
        SaveEvents(events.Where(item => item.Id != eventId).ToList());
    }

    public void LoadSample(TrainingSample sample)
    {
        if (GameId.Length == 0)
            return;
        var requestId = $"editor-{_previews.NextRequestNumber()}-{sample.Id}";
        _selectedSampleRequest = requestId;
        _send("GetTrainingSample", new { gameId = GameId, sampleId = sample.Id, requestId });
    }

    [RelayCommand]
    public void StartTraining()
    {
        if (GameId.Length == 0)
            return;
        _send("StartTraining", new
        {
            gameId = GameId,
            epochs = Epochs,
            device = Device,
            augmentCopies = AugmentCopies,
            ocrEpochs = OcrEpochs,
            scope = CanPickScope ? _trainingScope : "all",
        });
    }

    [RelayCommand]
    public void CancelTraining() => _send("CancelTraining", null);

    [RelayCommand]
    public void OpenNewEvent()
    {
        var nextId = Training.Events.Select(item => item.Id).Append(0).Max() + 1;
        var nextClassId = Training.Events.Where(item => item.IsObject).Select(item => item.ClassId).Append(-1).Max() + 1;
        EventEditor = NewEventEditor(new TrainingEvent
        {
            Id = nextId,
            ClassId = nextClassId,
            Name = "New event",
            Type = "Trigger",
            DetectionKind = "Object",
            BookmarkType = "Manual",
        }, true);
    }

    private TrainingEventEditorViewModel NewEventEditor(TrainingEvent trainingEvent, bool isNew) =>
        new(trainingEvent, Training.Events, isNew, SaveEvent, () => EventEditor = null);

    private void SaveEvent(TrainingEvent next)
    {
        if (GameId.Length == 0)
            return;
        var events = CurrentEvents();
        SaveEvents(events.Any(item => item.Id == next.Id)
            ? events.Select(item => item.Id == next.Id ? next : item).ToList()
            : [.. events, next]);
        EventError = null;
        EventEditor = null;
    }

    private string EventMeta(TrainingEvent trainingEvent)
    {
        var coverage = Training.Dataset?.EventCoverage?.LastOrDefault(item => item.ClassId == trainingEvent.ClassId);
        return coverage is null
            ? trainingEvent.Type
            : $"{trainingEvent.Type} · {coverage.TrainingSamples} train / {coverage.ValidationSamples} validation frames";
    }

    private TrainingSample? FindRegionPreviewSample(IReadOnlyList<TrainingEvent> events)
    {
        var objectClassIds = events.Where(item => item.IsObject).Select(item => item.ClassId).ToHashSet();
        var wantsOcr = events.Any(item => item.IsOcr);
        var matches = Training.Samples.Where(sample => sample.Labels.Any(label => objectClassIds.Contains(label.ClassId))
            || (wantsOcr && (sample.OcrRegions?.Count ?? 0) > 0)).ToList();
        return matches.FirstOrDefault(sample => _previews.Images.ContainsKey(sample.Id)) ?? matches.FirstOrDefault();
    }

    private void OpenRegion(TrainingEvent trainingEvent)
    {
        var group = trainingEvent.RegionGroupId is { } groupId ? RegionGroups.FirstOrDefault(item => item.Id == groupId) : null;
        if (group is not null)
            OpenRegionEditor(group);
        else
            OpenRegionEditor(trainingEvent);
    }

    private TrainingSample? PrepareRegionPreview(IReadOnlyList<TrainingEvent> events)
    {
        var sample = FindRegionPreviewSample(events);
        if (sample is not null)
            _previews.RequestMissing([sample]);
        _regionPreviewSampleId = sample?.Id;
        return sample;
    }

    private void OpenRegionEditor(TrainingEvent target)
    {
        var sample = PrepareRegionPreview([target]);
        RegionEditor = new TrainingRegionEditorViewModel(target.Name, false, TrainingRegions.FromTarget(target),
            sample is null ? null : _previews.Images.GetValueOrDefault(sample.Id), sample?.ImageWidth, sample?.ImageHeight,
            region =>
            {
                SaveEvents(CurrentEvents().Select(item => item.Id == target.Id ? TrainingRegionEditorViewModel.WithRegion(target, region) : item).ToList());
                CloseRegionEditor();
            }, CloseRegionEditor);
    }

    private void OpenRegionEditor(TrainingRegionGroup target)
    {
        var sample = PrepareRegionPreview(Training.Events.Where(item => item.RegionGroupId == target.Id).ToList());
        RegionEditor = new TrainingRegionEditorViewModel(target.Name, true, TrainingRegions.FromTarget(target),
            sample is null ? null : _previews.Images.GetValueOrDefault(sample.Id), sample?.ImageWidth, sample?.ImageHeight,
            region =>
            {
                SaveRegionGroups(RegionGroups.Select(item => item.Id == target.Id ? TrainingRegionEditorViewModel.WithRegion(target, region) : item).ToList());
                CloseRegionEditor();
            }, CloseRegionEditor);
    }

    private void CloseRegionEditor()
    {
        RegionEditor = null;
        _regionPreviewSampleId = null;
    }

    private void MoveEventToGroup(int eventId, int? groupId) =>
        SaveEvents(CurrentEvents().Select(item => item.Id == eventId ? item with { RegionGroupId = groupId } : item).ToList());

    private bool CanCreateRegionGroup() => NewGroupName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanCreateRegionGroup))]
    public void CreateRegionGroup()
    {
        var name = NewGroupName.Trim();
        if (name.Length == 0)
            return;
        SaveRegionGroups([.. RegionGroups, TrainingRegions.NewGroup(RegionGroups, name)]);
        NewGroupName = string.Empty;
    }

    private void RenameRegionGroup(TrainingRegionGroup group) =>
        Prompt = new PromptDialogViewModel("Region group name", group.Name, value =>
        {
            Prompt = null;
            var name = value?.Trim();
            if (!string.IsNullOrEmpty(name) && name != group.Name)
                SaveRegionGroups(RegionGroups.Select(item => item.Id == group.Id ? item with { Name = name } : item).ToList());
        });

    private void RequestDeleteRegionGroup(TrainingRegionGroup group) =>
        Confirm("Delete region group", $"Delete the {group.Name} region group? Its events will be detached.", "Delete", () =>
        {
            SaveRegionGroups(RegionGroups.Where(item => item.Id != group.Id).ToList());
            SaveEvents(CurrentEvents().Select(item => item.RegionGroupId == group.Id ? item with { RegionGroupId = null } : item).ToList());
        }, danger: true);

    private void RequestDeleteEvent(TrainingEvent trainingEvent) =>
        Confirm("Delete event", $"Delete the {trainingEvent.Name} event?", "Delete", () => DeleteEvent(trainingEvent.Id), danger: true);

    private void Confirm(string title, string notice, string confirmLabel, Action proceed, bool danger = false) =>
        Confirmation = new ConfirmDialogViewModel(title, notice, confirmLabel, () =>
        {
            Confirmation = null;
            proceed();
        }, () => Confirmation = null, danger: danger);

    private int SelectedSampleIndex => SelectedSample is { } selected
        ? _filteredSamples.FindIndex(sample => sample.Id == selected.SampleId)
        : -1;

    private void NavigateSample(int direction)
    {
        var index = SelectedSampleIndex;
        if (index < 0)
            return;
        var nextIndex = index + direction;
        if (nextIndex < 0 || nextIndex >= _filteredSamples.Count)
            return;
        SamplePage = nextIndex / SamplePageSize + 1;
        LoadSample(_filteredSamples[nextIndex]);
        Refresh();
    }

    [RelayCommand]
    public void PreviousPage()
    {
        SamplePage = Math.Max(1, SamplePage - 1);
        Refresh();
    }

    [RelayCommand]
    public void NextPage()
    {
        SamplePage = Math.Min(SamplePageCount, SamplePage + 1);
        Refresh();
    }

    // Escape in the page: the innermost dialog closes, as each web dialog's own key handler does.
    public bool Escape()
    {
        if (Confirmation is { } confirmation)
            confirmation.Cancel();
        else if (Prompt is { } prompt)
            prompt.Cancel();
        else if (PrepOverlay is { CanCancel: true } prep)
            prep.Cancel();
        else if (RegionEditor is { } region)
            region.Cancel();
        else if (EventEditor is { } editor)
            editor.Cancel();
        else if (SelectedSample is { } sample)
            sample.Escape();
        else
            return false;
        return true;
    }

    // ---- Refresh ----

    partial void OnSampleFilterChanged(string value)
    {
        SamplePage = 1;
        Refresh();
    }

    partial void OnEpochsChanged(int value) => OnPropertyChanged(nameof(EpochsText));

    partial void OnOcrEpochsChanged(int value) => OnPropertyChanged(nameof(OcrEpochsText));

    partial void OnDeviceChanged(string value) => DeviceField.Set(DeviceOptions, value);

    partial void OnAugmentCopiesChanged(int value) =>
        AugmentField.Set(AugmentOptions, value.ToString(CultureInfo.InvariantCulture));

    private static int ParseNumber(string value) =>
        int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

    private List<SelectOption> KindOptions()
    {
        var options = new List<SelectOption>
        {
            new("all", "All samples"),
            new("invalid", $"Invalid ({InvalidCount})"),
            new("valid", $"Valid ({Training.Samples.Count - InvalidCount})"),
        };
        if (HasOcrEvents)
            options.Add(new SelectOption("ocr", $"OCR regions ({Training.Samples.Count(sample => (sample.OcrRegions?.Count ?? 0) > 0)})"));
        if (HasOcrEvents && HasObjectEvents)
            options.Add(new SelectOption("object", $"Object labels ({Training.Samples.Count(sample => sample.Labels.Count > 0)})"));
        return options;
    }

    private void Refresh()
    {
        var invalid = InvalidById;
        _filteredSamples = TrainingMetrics.FilterSamples(Training.Samples, Training.Events, invalid, _sampleKind, SampleFilter);
        if (SamplePage > SamplePageCount)
            SamplePage = SamplePageCount;
        var page = _filteredSamples.Skip((SamplePage - 1) * SamplePageSize).Take(SamplePageSize).ToList();
        var cards = page.Select(sample =>
        {
            if (!_cards.TryGetValue(sample.Id, out var card))
            {
                card = new TrainingSampleCardViewModel(sample, Training.Events, invalid.GetValueOrDefault(sample.Id), _previews, LoadSample);
                _cards[sample.Id] = card;
            }
            return card;
        }).ToList();
        if (!cards.SequenceEqual(PageCards))
            PageCards = cards;
        if (GameId.Length > 0 && page.Count > 0)
            _previews.RequestMissing(page);

        SampleKind.Set(KindOptions(), _sampleKind);
        ScopeField.Set(ScopeOptions, _trainingScope);
        Tree.Update(Training.Events, RegionGroups);
        Publish.HasModel = PublishHasModel;
        Publish.GameId = GameId;
        SelectedSample?.SetNavigation(SelectedSampleIndex > 0,
            SelectedSampleIndex >= 0 && SelectedSampleIndex < _filteredSamples.Count - 1);
        UpdateOverlays();
        StartTrainingCommand.NotifyCanExecuteChanged();
        CancelTrainingCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(string.Empty);
    }

    private void UpdateOverlays()
    {
        if (DeletingEventName is { } name)
        {
            if (DeleteOverlay?.Title != $"Deleting {name} event")
                DeleteOverlay = new LoadingOverlayViewModel($"Deleting {name} event", "Removing its labels from every training sample.");
            DeleteOverlay.Progress = DeletePercent;
        }
        else
        {
            DeleteOverlay = null;
        }

        if (ExportingDataset)
        {
            var description = WillTrainObject && WillTrainOcr
                ? "Building the object-detection dataset and the OCR training crops. The workspace is locked until this finishes; the console window shows details."
                : WillTrainOcr
                    ? "Collecting the text crops you labelled and rendering synthetic feed lines. The workspace is locked until this finishes; the console window shows details."
                    : "Cropping, splitting and augmenting the object-detection dataset. The workspace is locked until this finishes; the console window shows details.";
            if (PrepOverlay?.Description != description)
                PrepOverlay = new LoadingOverlayViewModel("Preparing training data", description, () => _send("CancelTraining", null));
        }
        else
        {
            PrepOverlay = null;
        }
    }
}
#endif

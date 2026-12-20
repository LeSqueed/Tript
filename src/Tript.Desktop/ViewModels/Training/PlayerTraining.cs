// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Tript.App;
using Tript.Desktop.Toasts;
using Tript.Desktop.Training;

namespace Tript.Desktop.ViewModels.Training;

// usePlayerTraining.ts: the player's "Label frame" capture and the label editor it opens.
internal sealed partial class PlayerTraining(Action<string, object?> send, IToastTimers timers) : ViewModelBase
{
    private string? _gameId;
    private IReadOnlyList<TrainingEvent> _events = [];
    private IReadOnlyList<TrainingRegionGroup> _regionGroups = [];
    private bool _modelAvailable;

    [ObservableProperty]
    private TrainingSampleEditorViewModel? _editor;

    [ObservableProperty]
    private int _videoWidth;

    [ObservableProperty]
    private int _videoHeight;

    public string? GameId => _gameId;

    public void SetGame(string? gameId)
    {
        if (gameId == _gameId)
            return;
        _gameId = gameId;
        Editor = null;
        _modelAvailable = false;
        _regionGroups = [];
        if (!string.IsNullOrEmpty(gameId))
            send("ListTraining", new { gameId });
    }

    public void OnVideoSize(int width, int height)
    {
        VideoWidth = width;
        VideoHeight = height;
    }

    public bool CanCapture(bool durationKnown) => durationKnown && VideoWidth > 0;

    public void Capture(ContentItem item, double timestampSeconds)
    {
        var gameId = item.GameId ?? item.Game;
        if (string.IsNullOrEmpty(gameId) || VideoWidth == 0 || VideoHeight == 0)
            return;
        send("CaptureTrainingSample", new
        {
            gameId,
            filePath = item.FilePath,
            timestampSeconds,
            imageWidth = VideoWidth,
            imageHeight = VideoHeight,
            labels = Array.Empty<TrainingLabel>(),
        });
    }

    public void OnReceived(string method, JsonElement content)
    {
        if (string.IsNullOrEmpty(_gameId))
            return;
        Editor?.OnReceived(method, content);
        switch (method)
        {
            case "training" when TrainingJson.Read<TrainingPush>(content)?.Training is { } message:
                if (message.Events is not null && (message.GameId is null || message.GameId == _gameId))
                {
                    _events = message.Events;
                    _regionGroups = message.RegionGroups ?? [];
                    Editor?.ApplyEvents(_events);
                    Editor?.ApplyRegionGroups(_regionGroups);
                }
                if (message.GameId == _gameId)
                    _modelAvailable = message.Model is not null;
                break;
            case "trainingSample" when TrainingJson.Read<TrainingSampleMessage>(content) is { } sample
                                       && (sample.GameId is null || sample.GameId == _gameId):
                Editor = new TrainingSampleEditorViewModel(send, timers, _gameId, sample, _events, _regionGroups,
                    new TrainingSampleEditorOptions(HasModel: _modelAvailable), () => Editor = null);
                break;
        }
    }
}

// RecorderBar.tsx's "Detection model" picker while recording.
internal sealed partial class RecordingModelPickerViewModel(Action<string, object?> send) : ViewModelBase
{
    private IReadOnlyList<RecordingModelOption> _models = [];
    private string? _activeModelGameId;
    private bool _recording;

    public Settings.SelectField Model { get; } = Create(send);

    public bool Visible => _recording && _models.Count > 0;

    private static Settings.SelectField Create(Action<string, object?> send) => new(gameId =>
    {
        if (gameId.Length > 0)
            send("ActivateRecordingModel", new { gameId });
    });

    public void OnReceived(string method, JsonElement content)
    {
        switch (method)
        {
            case "state" when content.ValueKind == JsonValueKind.Object
                && content.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.Object
                && state.TryGetProperty("recording", out var recording):
                var wasRecording = _recording;
                _recording = recording.ValueKind == JsonValueKind.True;
                _activeModelGameId = state.TryGetProperty("activeModelGameId", out var active) && active.ValueKind == JsonValueKind.String
                    ? active.GetString()
                    : null;
                if (_recording && !wasRecording)
                    send("ListAvailableRecordingModels", null);
                Update();
                break;
            case "availableRecordingModels":
                _models = TrainingJson.Read<RecordingModelList>(content)?.Models ?? [];
                Update();
                break;
        }
    }

    private void Update()
    {
        var selected = _activeModelGameId is null
            ? string.Empty
            : _models.FirstOrDefault(model =>
                string.Compare(model.GameId, _activeModelGameId, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase) == 0)?.GameId
              ?? string.Empty;
        Model.Set([new Library.SelectOption(string.Empty, "Load model…"), .. _models.Select(model => new Library.SelectOption(model.GameId, model.Name))],
            selected);
        OnPropertyChanged(nameof(Visible));
    }
}
#endif

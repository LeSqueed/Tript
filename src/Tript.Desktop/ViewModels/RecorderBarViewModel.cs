// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Backend;

namespace Tript.Desktop.ViewModels;

// Mirrors the removed React UI's src/components/RecorderBar.tsx: idle shows Record, recording shows the
// elapsed time and Stop.
internal sealed partial class RecorderBarViewModel : ViewModelBase
{
    private readonly Action<string, object?> _send;
    private DateTimeOffset? _startedAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Idle))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    private bool _recording;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand))]
    private bool _pending;

    [ObservableProperty]
    private bool _buffering;

    [ObservableProperty]
    private string _elapsed = "0:00";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetectedGame))]
    private string? _detectedGame;

    [ObservableProperty]
    private bool _connected;

    public RecorderBarViewModel(Action<string, object?> send)
    {
        _send = send;
    }

    public bool Idle => !Recording;

    public bool HasDetectedGame => DetectedGame is not null && !Recording;

    public string RecordingLabel => Buffering ? "Buffering" : "Recording";

    public void Apply(RecorderSnapshot state)
    {
        Connected = true;
        Pending = false;
        Recording = state.Recording;
        Buffering = state.Recording && state.ActiveRecordingMode == "ReplayBufferOnly";
        OnPropertyChanged(nameof(RecordingLabel));
        DetectedGame = !state.Recording && state.Game is { Detected: true } game
            ? (string.IsNullOrWhiteSpace(game.Name) ? game.Id : game.Name)
            : null;
        _startedAt = state.Recording && state.StartedAt is { } started and > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(started * 1000))
            : state.Recording ? _startedAt ?? DateTimeOffset.Now : null;
        Tick(DateTimeOffset.Now);
    }

    public void Tick(DateTimeOffset now) =>
        Elapsed = _startedAt is { } started
            ? ContentPresentation.FormatTime(Math.Max(0, (now - started).TotalSeconds))
            : "0:00";

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        Pending = true;
        _send("StartRecording", new { });
    }

    private bool CanStart() => !Recording && !Pending;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        Pending = true;
        _send("StopRecording", null);
    }

    private bool CanStop() => Recording && !Pending;
}

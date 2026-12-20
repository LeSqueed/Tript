// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Training;

namespace Tript.Desktop.ViewModels.Training;

// TrainingImportPanel.tsx.
internal sealed partial class TrainingImportViewModel : ViewModelBase
{
    private readonly Action<string, object?> _send;
    private readonly Action<string> _import;
    private string _pickerStatus = "idle";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private string _sourcePath = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(ImportLabel))]
    [NotifyCanExecuteChangedFor(nameof(ImportCommand))]
    private bool _importing;

    public TrainingImportViewModel(Action<string, object?> send, Action<string> import, string placeholder)
    {
        _send = send;
        _import = import;
        Placeholder = placeholder;
    }

    public string Placeholder { get; }

    public string Status => Importing
        ? "Importing workspace..."
        : _pickerStatus == "cancelled"
            ? "Folder selection cancelled"
            : SourcePath.Trim().Length > 0 ? "Folder selected" : "No folder selected";

    public string ImportLabel => Importing ? "Importing..." : "Import workspace";

    public void OnReceived(string method, JsonElement content)
    {
        switch (method)
        {
            case "trainingFolderSelected" when content.ValueKind == JsonValueKind.Object
                && content.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String:
                SourcePath = path.GetString()!;
                _pickerStatus = "selected";
                OnPropertyChanged(nameof(Status));
                break;
            case "trainingFolderCancelled":
                _pickerStatus = "cancelled";
                OnPropertyChanged(nameof(Status));
                break;
        }
    }

    [RelayCommand]
    public void Browse() => _send("BrowseTrainingFolder", null);

    private bool CanImport() => SourcePath.Trim().Length > 0 && !Importing;

    [RelayCommand(CanExecute = nameof(CanImport))]
    public void Import() => _import(SourcePath.Trim());

    [RelayCommand]
    public void ImportOnEnter()
    {
        if (CanImport())
            _import(SourcePath.Trim());
    }
}

// TrainingPublishForm.tsx: admin credentials for one upload, never stored.
internal sealed partial class TrainingPublishViewModel : ViewModelBase
{
    private static readonly Regex VersionPattern = new(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant);

    private readonly Action<string, object?> _send;
    private readonly Func<string> _newId;
    private string? _request;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand))]
    private string _username = "admin";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand))]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MinimumVersionValid), nameof(VersionHint))]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand))]
    private string _minimumVersion = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PublishLabel))]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand))]
    private bool _publishing;

    [ObservableProperty]
    private string? _result;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PublishCommand))]
    private bool _hasModel;

    public TrainingPublishViewModel(Action<string, object?> send, Func<string> newId)
    {
        _send = send;
        _newId = newId;
    }

    public string GameId { get; set; } = string.Empty;

    public bool MinimumVersionValid => MinimumVersion.Trim().Length == 0 || VersionPattern.IsMatch(MinimumVersion.Trim());

    public string VersionHint => MinimumVersionValid
        ? "Set a minimum app version, such as 1.2.1, when older Tript versions cannot use this model. Leave it empty if every version can."
        : "Use the form 1.2.1.";

    public string PublishLabel => Publishing ? "Publishing…" : "Publish model";

    public void OnReceived(string method, JsonElement content)
    {
        if (method != "trainingPublishResult" || TrainingJson.Read<TrainingPublishResult>(content) is not { } message
            || message.RequestId != _request)
            return;
        _request = null;
        Publishing = false;
        Password = string.Empty;
        Result = message.Success
            ? $"Published revision {message.Revision}."
            : string.IsNullOrEmpty(message.Error) ? "The trained model could not be published." : message.Error;
    }

    private bool CanPublish() => HasModel && Username.Trim().Length > 0 && Password.Length > 0 && MinimumVersionValid && !Publishing;

    [RelayCommand(CanExecute = nameof(CanPublish))]
    public void Publish()
    {
        if (GameId.Length == 0 || Username.Trim().Length == 0 || Password.Length == 0)
            return;
        var requestId = _newId();
        _request = requestId;
        Publishing = true;
        Result = null;
        var minimum = MinimumVersion.Trim();
        _send("PublishTrainingModel", minimum.Length > 0
            ? new { requestId, gameId = GameId, username = Username.Trim(), password = Password, minimumAppVersion = minimum }
            : new { requestId, gameId = GameId, username = Username.Trim(), password = Password });
    }

    [RelayCommand]
    public void PublishOnEnter()
    {
        if (CanPublish())
            Publish();
    }
}

// LoadingOverlay.tsx: shown after a short delay; Escape runs the cancel action when there is one.
internal sealed partial class LoadingOverlayViewModel(string title, string description, Action? cancel = null) : ViewModelBase
{
    public const int DelayMs = 250;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress), nameof(ProgressValue))]
    private double? _progress;

    public string Title { get; } = title;

    public string Description { get; } = description;

    public string? CancelLabel => cancel is null ? null : "Cancel";

    public bool CanCancel => cancel is not null;

    public bool HasProgress => Progress is not null;

    public double ProgressValue => Progress is { } progress ? Math.Clamp(Math.Round(progress, MidpointRounding.AwayFromZero), 0, 100) : 0;

    [RelayCommand]
    public void Cancel() => cancel?.Invoke();
}

// A window.prompt for a single line of text.
internal sealed partial class PromptDialogViewModel(string title, string value, Action<string?> done) : ViewModelBase
{
    [ObservableProperty]
    private string _text = value;

    public string Title { get; } = title;

    [RelayCommand]
    public void Confirm() => done(Text);

    [RelayCommand]
    public void Cancel() => done(null);
}
#endif

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Library;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

internal sealed record UpdateProgress(string Stage, string? Version, string? ReleaseUrl, double? CompletedBytes,
    double? TotalBytes, string? Error)
{
    public static UpdateProgress? Read(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object)
            return null;
        return new UpdateProgress(Text(content, "stage") ?? string.Empty, Text(content, "version"), Text(content, "releaseUrl"),
            Number(content, "completedBytes"), Number(content, "totalBytes"), Text(content, "error"));
    }

    // GeneralPage's describeUpdateStatus.
    public static string? Describe(UpdateProgress? status)
    {
        if (status is null)
            return null;
        switch (status.Stage)
        {
            case "checking":
                return "Checking for updates…";
            case "upToDate":
                return "You're up to date.";
            case "available":
                return ReplaceFirst($"Tript {status.Version ?? string.Empty} is available.");
            case "downloading":
                if (status.CompletedBytes is { } completed && status.TotalBytes is { } total && total > 0)
                {
                    var percent = Math.Min(100, SettingsJson.Round(completed / total * 100));
                    return $"Downloading update… {SettingsJson.Text(percent)}%.";
                }
                return "Downloading update…";
            case "ready":
                return ReplaceFirst($"Tript {status.Version ?? string.Empty} is ready. Restart to finish updating.");
            case "error":
                return status.Error ?? "Could not check for updates.";
            default:
                return null;
        }
    }

    // String.replace('  ', ' '): only the first double space.
    private static string ReplaceFirst(string text)
    {
        var index = text.IndexOf("  ", StringComparison.Ordinal);
        return index < 0 ? text : text.Remove(index, 1);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}

internal sealed partial class NotificationRowViewModel(GeneralPageViewModel page, string label, string notification, string sound)
    : ViewModelBase
{
    public string Label { get; } = label;

    public bool ShowNotificationToggle => page.Capabilities.Notifications;

    public bool ShowSoundToggle => page.Capabilities.NotificationSounds;

    public bool Enabled => page.NotificationsEnabled;

    public bool ShowNotification
    {
        get => page.Notification(notification);
        set
        {
            if (value != page.Notification(notification))
                page.UpdateNotification(notification, value);
        }
    }

    public bool PlaySound
    {
        get => page.Notification(sound);
        set
        {
            if (value != page.Notification(sound))
                page.UpdateNotification(sound, value);
        }
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// settings/pages/GeneralPage.tsx.
internal sealed partial class GeneralPageViewModel : SettingsPageViewModel
{
    private static readonly SelectOption[] StartupVisibilityOptions =
    [
        new("Window", "Open the Tript window"),
        new("Minimized", "Start minimized"),
        new("Tray", "Start hidden in the tray"),
    ];

    private static readonly SelectOption[] MinimizeOptions =
    [
        new("Taskbar", "Minimize to the taskbar"),
        new("Tray", "Hide to the tray"),
    ];

    private static readonly SelectOption[] CloseOptions =
    [
        new("Exit", "Exit Tript"),
        new("HideToTray", "Hide Tript to the tray"),
    ];

    private readonly Action<string, object?> _send;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChecking), nameof(CheckButtonText), nameof(UpdateStatusText), nameof(ShowRestart),
        nameof(ReleaseUrl), nameof(ShowReleaseLink), nameof(ShowUpdateStatus))]
    private UpdateProgress? _updateStatus;

    public GeneralPageViewModel(SettingsController controller, Action<string, object?> send) : base(controller, "general")
    {
        _send = send;
        StartupVisibility = new SelectField(value => Update(new JsonObject { ["startupVisibility"] = value }));
        MinimizeBehavior = new SelectField(value => Update(new JsonObject { ["minimizeBehavior"] = value }));
        CloseBehavior = new SelectField(value => Update(new JsonObject { ["closeBehavior"] = value }));
        NotificationRows =
        [
            new NotificationRowViewModel(this, "Recording started", "recordingStarted", "recordingStartedSound"),
            new NotificationRowViewModel(this, "Recording stopped", "recordingStopped", "recordingStoppedSound"),
            new NotificationRowViewModel(this, "Errors", "errors", "errorsSound"),
        ];
        Refresh(true);
    }

    private JsonObject General => Page("general");

    public string VersionText => $"Tript {Controller.AppVersion ?? "unknown version"}";

    public bool CheckForUpdatesAutomatically
    {
        get => General.Bool("checkForUpdatesAutomatically") != false;
        set
        {
            if (value != (General.Bool("checkForUpdatesAutomatically") != false))
                Update(new JsonObject { ["checkForUpdatesAutomatically"] = value });
        }
    }

    public bool IsChecking => UpdateStatus?.Stage is "checking" or "downloading";

    public string CheckButtonText => IsChecking ? "Checking…" : "Check for Updates";

    public bool ShowRestart => UpdateStatus?.Stage == "ready";

    public string? ReleaseUrl => UpdateStatus?.Stage is "ready" or "available" ? UpdateStatus.ReleaseUrl : null;

    public bool ShowReleaseLink => !string.IsNullOrEmpty(ReleaseUrl);

    public string? UpdateStatusText => UpdateProgress.Describe(UpdateStatus);

    public bool ShowUpdateStatus => !string.IsNullOrEmpty(UpdateStatusText);

    public bool ShowStartWithWindows => Capabilities.StartWithSystem;

    public bool StartWithWindows
    {
        get => General.IsTrue("startWithWindows");
        set
        {
            if (value != General.IsTrue("startWithWindows"))
                Update(new JsonObject { ["startWithWindows"] = value });
        }
    }

    public SelectField StartupVisibility { get; }

    public string StartupVisibilityHint => Capabilities.Platform == "windows"
        ? "Choose whether the Windows desktop shell opens a window when it starts. Other platforms use their normal window behavior."
        : "Choose whether the Tript window opens or starts minimized.";

    public bool ConvertHdrClipsToSdr
    {
        get => General.IsTrue("convertHdrClipsToSdr");
        set
        {
            if (value != General.IsTrue("convertHdrClipsToSdr"))
                Update(new JsonObject { ["convertHdrClipsToSdr"] = value });
        }
    }

    public bool DeleteLinkedHighlightsByDefault
    {
        get => Page("recording").IsTrue("deleteLinkedHighlightsByDefault");
        set
        {
            if (value != Page("recording").IsTrue("deleteLinkedHighlightsByDefault"))
                Update("recording", new JsonObject { ["deleteLinkedHighlightsByDefault"] = value });
        }
    }

    public bool ShowWindowSection => Capabilities.HideToTray;

    public SelectField MinimizeBehavior { get; }

    public SelectField CloseBehavior { get; }

    public bool ShowNotificationSection => Capabilities.Notifications || Capabilities.NotificationSounds;

    public bool NotificationsEnabled
    {
        get => Notification("enabled");
        set
        {
            if (value != Notification("enabled"))
                UpdateNotification("enabled", value);
        }
    }

    public IReadOnlyList<NotificationRowViewModel> NotificationRows { get; }

    public bool DebugLogging
    {
        get => General.IsTrue("debugLogging");
        set
        {
            if (value != General.IsTrue("debugLogging"))
                Update(new JsonObject { ["debugLogging"] = value });
        }
    }

    public bool Notification(string name) => General.ObjOrNull("notifications") is { } notifications
        ? notifications.IsTrue(name)
        : true;

    public void UpdateNotification(string name, bool value) =>
        Update(new JsonObject { ["notifications"] = new JsonObject { [name] = value } });

    [RelayCommand]
    private void CheckForUpdates() => _send("CheckForUpdates", null);

    [RelayCommand]
    private void ApplyUpdate() => _send("ApplyUpdate", null);

    [RelayCommand]
    private void ViewRelease()
    {
        if (ReleaseUrl is { } url)
            _send("OpenInBrowser", new JsonObject { ["url"] = url });
    }

    [RelayCommand]
    private void OpenLogFolder() => _send("OpenLogFolder", null);

    public override void OnMessage(string method, JsonElement content)
    {
        if (method == "updateProgress")
            UpdateStatus = UpdateProgress.Read(content);
    }

    protected override void Refresh(bool external)
    {
        var tray = Capabilities.Tray;
        var stored = General.Str("startupVisibility") ?? "Window";
        StartupVisibility.Set(tray ? StartupVisibilityOptions : StartupVisibilityOptions.Where(option => option.Value != "Tray").ToArray(),
            !tray && stored == "Tray" ? "Minimized" : stored);
        MinimizeBehavior.Set(MinimizeOptions, General.Str("minimizeBehavior") ?? string.Empty);
        CloseBehavior.Set(CloseOptions, General.Str("closeBehavior") ?? string.Empty);
        foreach (var row in NotificationRows)
            row.Refresh();
        NotifyAll();
    }
}

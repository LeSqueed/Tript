// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels;

internal sealed record StreamerStatus(
    string State,
    bool ShareEnabled,
    bool ObsRunning,
    string? ObsVersion,
    string SenderName,
    double Width,
    double Height,
    string? AdapterName,
    bool HookConflictSuspected,
    bool RecordingBlocked,
    string? BlockedReason)
{
    private static readonly HashSet<string> States =
        ["off", "unsupported", "waitingForObs", "waitingForCapture", "live", "sharingOnly", "failed"];

    // StreamerView.tsx's readStreamerStatus: an unknown state is dropped, missing fields fall back.
    public static StreamerStatus? Read(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object
            || !content.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.String
            || !States.Contains(state.GetString()!))
            return null;
        return new StreamerStatus(
            state.GetString()!,
            Flag(content, "shareEnabled"),
            Flag(content, "obsRunning"),
            Text(content, "obsVersion"),
            Text(content, "senderName") ?? string.Empty,
            Number(content, "width"),
            Number(content, "height"),
            Text(content, "adapterName"),
            Flag(content, "hookConflictSuspected"),
            Flag(content, "recordingBlocked"),
            Text(content, "blockedReason"));
    }

    private static bool Flag(JsonElement content, string name) =>
        content.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement content, string name) =>
        content.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double Number(JsonElement content, string name) =>
        content.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
}

// StreamerView.tsx: OBS sharing settings, the live sharing status and the setup guide. Like the web
// view it has its own settings controller and starts fresh each time the page opens.
internal sealed partial class StreamerViewModel : ViewModelBase
{
    public const string SpoutPluginUrl = "https://github.com/Off-World-Live/obs-spout2-plugin";

    private static readonly Regex SenderNamePattern = new(@"^[\x20-\x7e]{1,255}$", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, (string Tone, string Title, string Detail)> StateText = new()
    {
        ["off"] = ("neutral", "Sharing is off",
            "Tript records games on its own. Turn sharing on to send the game picture to OBS."),
        ["unsupported"] = ("error", "Sharing is not available", "Sharing only works on Windows."),
        ["waitingForObs"] = ("neutral", "Waiting for OBS", "Tript starts sharing as soon as OBS opens."),
        ["waitingForCapture"] = ("warning", "Waiting for a game",
            "Tript sends the picture to OBS while it is recording a game."),
        ["live"] = ("success", "Sharing with OBS", "Add a Spout2 Capture source in OBS to show this picture."),
        ["sharingOnly"] = ("warning", "Sharing only, not recording",
            "Your stream keeps the picture. Tript cannot record because the drive is out of space."),
        ["failed"] = ("error", "Sharing stopped",
            "Your graphics card didn't allow the picture to be shared. Tript's log file has the details."),
    };

    private readonly Action<string, object?> _send;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SenderNameValid))]
    private string _senderName = "Tript";

    [ObservableProperty]
    private bool _advancedOpen;

    public StreamerViewModel(Action<string, object?> send, Func<string>? newId = null)
    {
        _send = send;
        Controller = new SettingsController(send, newId);
        Controller.Changed += external =>
        {
            if (external)
                SenderName = Streaming.Str("senderName") ?? string.Empty;
            OnPropertyChanged(string.Empty);
        };
        SenderName = Streaming.Str("senderName") ?? string.Empty;
    }

    public SettingsController Controller { get; }

    public StreamerStatus? Status { get; private set; }

    private JsonObject Streaming => Controller.Page("streaming");

    public bool HasSettings => Controller.HasSettings;

    // What useSettings and useSendOnConnect ask for when the view mounts.
    public void Connect()
    {
        _send("ListSettings", null);
        _send("GetStreamerStatus", null);
    }

    public void OnReceived(string method, JsonElement content)
    {
        switch (method)
        {
            case "settings":
                Controller.ApplySettings(content);
                break;
            case "settingsUpdateResult":
                Controller.ApplyUpdateResult(content);
                break;
            case "streamerStatus" when StreamerStatus.Read(content) is { } status:
                Status = status;
                OnPropertyChanged(string.Empty);
                break;
        }
    }

    public bool ShareEnabled
    {
        get => Streaming.IsTrue("shareEnabled");
        set
        {
            if (value != ShareEnabled)
                Controller.Update("streaming", new JsonObject { ["shareEnabled"] = value });
        }
    }

    public bool ShowShareWhen => ShareEnabled;

    public bool ShareWhileObsRuns => Streaming.Str("shareWhen") == "WhileObsRuns";

    public bool ShareAlways => Streaming.Str("shareWhen") == "Always";

    [RelayCommand]
    private void ChooseShareWhen(string value) =>
        Controller.Update("streaming", new JsonObject { ["shareWhen"] = value });

    public string State => Status?.State ?? (ShareEnabled ? "waitingForObs" : "off");

    public string Tone => StateText[State].Tone;

    public bool ToneNeutral => Tone == "neutral";

    public bool ToneSuccess => Tone == "success";

    public bool ToneWarning => Tone == "warning";

    public bool ToneError => Tone == "error";

    public string StatusTitle => StateText[State].Title;

    public string StatusDetail => State is "live" or "sharingOnly" && Status is { } status
        ? $"{SettingsJson.Text(status.Width)} x {SettingsJson.Text(status.Height)}. {StateText[State].Detail}"
        : StateText[State].Detail;

    public string? BlockedReason => string.IsNullOrEmpty(Status?.BlockedReason) ? null : Status.BlockedReason;

    public bool ShowBlockedReason => BlockedReason is not null;

    public bool ShowConflict => Status?.HookConflictSuspected == true && State is not ("live" or "sharingOnly");

    public string ObsText => Status?.ObsRunning == true
        ? "Open" + (string.IsNullOrEmpty(Status.ObsVersion) ? string.Empty : $", version {Status.ObsVersion}")
        : "Not open";

    public string ShownName => string.IsNullOrEmpty(Status?.SenderName) ? Streaming.Str("senderName") ?? string.Empty : Status.SenderName;

    public string? AdapterName => string.IsNullOrEmpty(Status?.AdapterName) ? null : Status.AdapterName;

    public bool ShowAdapter => AdapterName is not null;

    public bool SenderNameValid => SenderNamePattern.IsMatch(SenderName ?? string.Empty);

    // onBlur and Enter: a valid change is saved, an invalid one goes back to what is stored.
    [RelayCommand]
    public void CommitSenderName()
    {
        var stored = Streaming.Str("senderName") ?? string.Empty;
        if (SenderNameValid && SenderName != stored)
            Controller.Update("streaming", new JsonObject { ["senderName"] = SenderName });
        else if (!SenderNameValid)
            SenderName = stored;
    }

    [RelayCommand]
    private void OpenSpoutPlugin() => _send("OpenInBrowser", new JsonObject { ["url"] = SpoutPluginUrl });
}

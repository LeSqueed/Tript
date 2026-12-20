// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tript.Desktop.Settings;

internal sealed record SettingsUpdateResult(string RequestId, bool Success, string? Error);

// settings/useSettings.ts: the last pushed settings merged over the defaults, the extras sent beside
// them, and page-scoped partial updates correlated by request id.
internal sealed class SettingsController
{
    private const string DefaultsJson = """
        {
          "recording": {
            "mode": "SessionWithReplayBuffer", "resolutionWidth": 1920, "resolutionHeight": 1080, "fps": 60,
            "encoder": "x264", "quality": 10, "rateControl": "Cqp", "bitrateKbps": 15000, "maxBitrateKbps": 0,
            "outputDirectory": null, "trashRetentionHours": 24
          },
          "buffer": { "enabled": false, "duration": 30, "maxSizeBytes": 4294967296 },
          "audio": { "outputMode": "Normal", "tracks": [], "devices": [], "mic": null, "desktop": null },
          "capture": { "method": "Auto", "display": null, "displayLabel": null },
          "game": { "gameCaptureTimeout": 10, "gameList": [], "autoRecordDetectedGames": true, "ignoredApplications": [] },
          "general": {
            "startWithWindows": false, "startupVisibility": "Window", "minimizeBehavior": "Taskbar", "closeBehavior": "Exit",
            "checkForUpdatesAutomatically": true, "debugLogging": false, "clipOutputMode": "Combine",
            "notifications": {
              "enabled": true, "recordingStarted": true, "recordingStartedSound": true, "recordingStopped": true,
              "recordingStoppedSound": true, "errors": true, "errorsSound": true
            }
          },
          "hotkeys": {
            "enabled": true,
            "toggleRecording": { "modifiers": ["Control"], "key": "F9" },
            "manualBookmark": { "modifiers": ["Control"], "key": "F10" },
            "quickClip": { "modifiers": ["Control"], "key": "F7" },
            "quickClipSeconds": 30
          },
          "streaming": { "shareEnabled": false, "shareWhen": "WhileObsRuns", "senderName": "Tript" },
          "storage": { "minimumFreeBytes": 21474836480, "whenFull": "PauseRecording", "policyConfirmed": false, "keepSharingWhenFull": true }
        }
        """;

    private static readonly string[] Pages = ["recording", "buffer", "audio", "capture", "game", "streaming", "storage"];

    private readonly Action<string, object?> _send;
    private readonly Func<string> _newId;
    private readonly HashSet<string> _pendingCauses = [];

    public SettingsController(Action<string, object?> send, Func<string>? newId = null)
    {
        _send = send;
        _newId = newId ?? (() => Guid.NewGuid().ToString());
    }

    public static JsonObject Defaults => SettingsJson.Parse(DefaultsJson);

    public JsonObject Settings { get; private set; } = Defaults;

    public bool HasSettings { get; private set; }

    public string? LastCause { get; private set; }

    public int ExternalPushCount { get; private set; }

    public IReadOnlyList<string>? AvailableEncoders { get; private set; }

    public DisplayResolution? DisplayResolution { get; private set; }

    public IReadOnlyList<DisplayInfo>? AvailableDisplays { get; private set; }

    public DisplayFallbackWarning? DisplayFallbackWarning { get; private set; }

    public string? AppVersion { get; private set; }

    public PlatformCaps? PushedCapabilities { get; private set; }

    public PlatformCaps Capabilities => PushedCapabilities ?? PlatformCaps.Windows;

    public SettingsUpdateResult? UpdateResult { get; private set; }

    public JsonObject Page(string page) => Settings.Obj(page);

    // Raised after every applied push; the flag is false for the echo of one of our own updates.
    public event Action<bool>? Changed;

    public event Action<SettingsUpdateResult>? UpdateResultChanged;

    public void ApplySettings(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || JsonNode.Parse(content.GetRawText()) is not JsonObject message
            || message["settings"] is not JsonObject pushed)
            return;
        var cause = message.Str("cause");
        var selfEcho = cause is not null && _pendingCauses.Remove(cause);
        LastCause = cause;
        Settings = Merge(pushed);
        AvailableEncoders = message["availableEncoders"] is JsonArray encoders
            ? encoders.Select(id => id is JsonValue value && value.TryGetValue<string>(out var text) ? text : null)
                .Where(id => !string.IsNullOrEmpty(id)).Select(id => id!).ToList()
            : null;
        DisplayResolution = DisplayModel.ReadResolution(message["displayResolution"]);
        AvailableDisplays = DisplayModel.ReadAvailable(message["availableDisplays"]);
        DisplayFallbackWarning = DisplayModel.ReadFallbackWarning(message["displayFallbackWarning"]);
        AppVersion = message.Str("appVersion");
        if (PlatformCaps.Read(message["platformCapabilities"]) is { } capabilities)
            PushedCapabilities = capabilities;
        HasSettings = true;
        if (!selfEcho)
            ExternalPushCount++;
        Changed?.Invoke(!selfEcho);
    }

    public void ApplyUpdateResult(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object
            || !content.TryGetProperty("requestId", out var id) || id.ValueKind != JsonValueKind.String
            || !content.TryGetProperty("success", out var success) || success.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return;
        var requestId = id.GetString()!;
        _pendingCauses.Remove(requestId);
        var error = content.TryGetProperty("error", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
        Report(new SettingsUpdateResult(requestId, success.GetBoolean(), error));
    }

    // update(page, patch): sends { [page]: patch } and returns the request id the result will carry.
    public string Update(string page, JsonObject patch)
    {
        var cause = $"tript:{page}:{_newId()}";
        _pendingCauses.Add(cause);
        _send("UpdateSettings", new JsonObject
        {
            ["requestId"] = cause,
            ["settings"] = new JsonObject { [page] = patch },
        });
        return cause;
    }

    private void Report(SettingsUpdateResult result)
    {
        UpdateResult = result;
        UpdateResultChanged?.Invoke(result);
    }

    public static JsonObject Merge(JsonObject pushed)
    {
        var defaults = Defaults;
        var merged = SettingsJson.Spread(defaults, pushed);
        foreach (var page in Pages)
            merged[page] = SettingsJson.Spread(defaults.Obj(page), pushed.ObjOrNull(page));

        var general = SettingsJson.Spread(defaults.Obj("general"), pushed.ObjOrNull("general"));
        general["notifications"] = SettingsJson.Spread(defaults.Obj("general").Obj("notifications"),
            pushed.ObjOrNull("general").ObjOrNull("notifications"));
        merged["general"] = general;

        var hotkeys = SettingsJson.Spread(defaults.Obj("hotkeys"), pushed.ObjOrNull("hotkeys"));
        foreach (var binding in new[] { "toggleRecording", "manualBookmark", "quickClip" })
            hotkeys[binding] = SettingsJson.Spread(defaults.Obj("hotkeys").Obj(binding), pushed.ObjOrNull("hotkeys").ObjOrNull(binding));
        merged["hotkeys"] = hotkeys;
        return merged;
    }
}

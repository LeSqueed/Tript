// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using Tript.Desktop.Settings;
using Tript.Desktop.Toasts;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// The web tests' mock socket around SettingsView: every frame sent, every toast pushed, fake timers,
// and request ids that count up so a test can name the one it expects.
internal sealed class SettingsHarness
{
    // SettingsView.test.tsx's makeSettings().
    public const string BaseSettings = """
        {
          "recording": {
            "mode": "SessionWithReplayBuffer", "resolutionWidth": 1920, "resolutionHeight": 1080, "fps": 60,
            "encoder": "x264", "quality": 10, "rateControl": "Cqp", "bitrateKbps": 15000, "maxBitrateKbps": 0,
            "outputDirectory": null
          },
          "buffer": { "enabled": false, "duration": 30, "maxSizeBytes": 4294967296 },
          "audio": {
            "outputMode": "Normal",
            "devices": [ { "id": "mic-1", "name": "Blue Yeti" }, { "id": "speaker-1", "name": "Speakers" } ],
            "tracks": [], "mic": null, "desktop": null
          },
          "capture": { "method": "Auto", "display": null },
          "game": { "captureMode": "Auto", "gameCaptureTimeout": 10, "gameList": [] },
          "general": {
            "startWithWindows": false, "startupVisibility": "Window", "minimizeBehavior": "Taskbar", "closeBehavior": "Exit",
            "notifications": {
              "enabled": true, "recordingStarted": true, "recordingStartedSound": true, "recordingStopped": true,
              "recordingStoppedSound": true, "errors": true, "errorsSound": true
            }
          },
          "hotkeys": {
            "enabled": true,
            "toggleRecording": { "modifiers": ["Control", "Alt"], "key": "KeyR" },
            "manualBookmark": { "modifiers": ["Control", "Alt"], "key": "KeyB" },
            "quickClip": { "modifiers": ["Control", "Alt"], "key": "KeyC" },
            "quickClipSeconds": 30
          },
          "streaming": { "shareEnabled": false, "shareWhen": "WhileObsRuns", "senderName": "Tript" },
          "storage": { "minimumFreeBytes": 21474836480, "whenFull": "PauseRecording", "policyConfirmed": false, "keepSharingWhenFull": true }
        }
        """;

    public const string Linux = """
        {
          "platform": "linux", "tray": false, "startWithSystem": false, "hideToTray": false, "obsSharing": false,
          "globalHotkeys": true, "globalHotkeysNote": null, "notifications": true, "notificationSounds": true,
          "globalHotkeysManagedByDesktop": false, "globalHotkeysConfigurable": false,
          "desktopHotkeyTriggers": { "toggleRecording": null, "manualBookmark": null, "quickClip": null },
          "screenChosenByDesktop": false, "screenChoiceRemembered": false
        }
        """;

    public const string WindowsCaps = """
        {
          "platform": "windows", "tray": true, "startWithSystem": true, "hideToTray": true, "obsSharing": true,
          "globalHotkeys": true, "globalHotkeysNote": null, "notifications": true, "notificationSounds": true,
          "globalHotkeysManagedByDesktop": false, "globalHotkeysConfigurable": false,
          "desktopHotkeyTriggers": { "toggleRecording": null, "manualBookmark": null, "quickClip": null },
          "screenChosenByDesktop": false, "screenChoiceRemembered": false
        }
        """;

    private int _ids;

    public SettingsHarness()
    {
        View = new SettingsViewModel((method, parameters) => Sent.Add((method, parameters)), Toasts.Add, Timers,
            () => $"id-{++_ids}");
    }

    public SettingsViewModel View { get; }

    public ManualTimers Timers { get; } = new();

    public List<(string Method, object? Parameters)> Sent { get; } = [];

    public List<ToastSpec> Toasts { get; } = [];

    // The id the next request will carry.
    public string NextId => $"id-{_ids + 1}";

    public static JsonObject Settings(Action<JsonObject>? edit = null)
    {
        var settings = SettingsJson.Parse(BaseSettings);
        edit?.Invoke(settings);
        return settings;
    }

    public static JsonObject Caps(string caps, Action<JsonObject>? edit = null)
    {
        var parsed = SettingsJson.Parse(caps);
        edit?.Invoke(parsed);
        return parsed;
    }

    public static JsonElement Element(JsonNode? node)
    {
        using var document = JsonDocument.Parse(node?.ToJsonString() ?? "null");
        return document.RootElement.Clone();
    }

    public void Push(string method, JsonNode? content) => View.OnReceived(method, Element(content));

    public void Push(string method, string json) => View.OnReceived(method, Element(JsonNode.Parse(json)));

    public void PushSettings(JsonObject? settings = null, string? cause = null, Action<JsonObject>? extras = null)
    {
        var content = new JsonObject { ["settings"] = (settings ?? Settings()).DeepClone() };
        if (cause is not null)
            content["cause"] = cause;
        extras?.Invoke(content);
        Push("settings", content);
    }

    // renderSettings(): the handshake, the first push, then a tab.
    public static SettingsHarness Open(string page = "recording", JsonObject? settings = null, Action<JsonObject>? extras = null)
    {
        var harness = new SettingsHarness();
        harness.View.Connect();
        harness.PushSettings(settings, extras: extras);
        harness.View.ShowPage(page);
        harness.Sent.Clear();
        return harness;
    }

    public T Page<T>() where T : SettingsPageViewModel => Assert.IsType<T>(View.CurrentPage);

    public IEnumerable<string> Methods => Sent.Select(frame => frame.Method);

    public int Count(string method) => Sent.Count(frame => frame.Method == method);

    public JsonObject Parameters(string method) =>
        Assert.IsType<JsonObject>(Sent.Last(frame => frame.Method == method).Parameters);

    // sentUpdates(ws): the settings object of every UpdateSettings frame.
    public List<JsonObject> Updates => Sent.Where(frame => frame.Method == "UpdateSettings")
        .Select(frame => Assert.IsType<JsonObject>(Assert.IsType<JsonObject>(frame.Parameters)["settings"]))
        .ToList();

    public string LastRequestId => Parameters("UpdateSettings")["requestId"]!.GetValue<string>();

    public JsonObject LastUpdate() => Assert.IsType<JsonObject>(Updates.LastOrDefault());

    public JsonObject OnlyUpdate() => Assert.Single(Updates);

    public void AssertNoUpdates() => Assert.Empty(Updates);
}

internal static class JsonAssert
{
    public static void Equal(string expected, JsonNode? actual)
    {
        var want = JsonNode.Parse(expected);
        var got = JsonNode.Parse(actual?.ToJsonString() ?? "null");
        Assert.True(JsonNode.DeepEquals(want, got), $"Expected {want?.ToJsonString()}\nActual   {got?.ToJsonString()}");
    }
}

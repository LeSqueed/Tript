// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;

namespace Tript.Desktop.Settings;

internal sealed record DesktopHotkeyTriggers(string? ToggleRecording, string? ManualBookmark, string? QuickClip)
{
    public static readonly DesktopHotkeyTriggers None = new(null, null, null);

    public string? For(string binding) => binding switch
    {
        "toggleRecording" => ToggleRecording,
        "manualBookmark" => ManualBookmark,
        "quickClip" => QuickClip,
        _ => null,
    };
}

internal sealed record ExamplePaths(string RecordingFolder, string DefaultRecordingFolder, string TrainingFolder,
    string GameExecutable);

// app/platformCapabilities.ts.
internal sealed record PlatformCaps
{
    public static readonly PlatformCaps Windows = new();

    public string Platform { get; init; } = "windows";
    public bool Tray { get; init; } = true;
    public bool StartWithSystem { get; init; } = true;
    public bool HideToTray { get; init; } = true;
    public bool ObsSharing { get; init; } = true;
    public bool GlobalHotkeys { get; init; } = true;
    public string? GlobalHotkeysNote { get; init; }
    public bool Notifications { get; init; } = true;
    public bool NotificationSounds { get; init; } = true;
    public bool GlobalHotkeysManagedByDesktop { get; init; }
    public bool GlobalHotkeysConfigurable { get; init; }
    public DesktopHotkeyTriggers DesktopHotkeyTriggers { get; init; } = DesktopHotkeyTriggers.None;
    public bool ScreenChosenByDesktop { get; init; }
    public bool ScreenChoiceRemembered { get; init; }

    public static PlatformCaps? Read(JsonNode? value)
    {
        if (value is not JsonObject wire || wire.Str("platform") is not { } platform
            || platform is not ("windows" or "linux" or "macos"))
            return null;
        var triggers = wire.ObjOrNull("desktopHotkeyTriggers");
        return new PlatformCaps
        {
            Platform = platform,
            GlobalHotkeysNote = wire.Str("globalHotkeysNote"),
            DesktopHotkeyTriggers = triggers is null
                ? DesktopHotkeyTriggers.None
                : new DesktopHotkeyTriggers(Trigger(triggers, "toggleRecording"), Trigger(triggers, "manualBookmark"),
                    Trigger(triggers, "quickClip")),
            Tray = wire.IsTrue("tray"),
            StartWithSystem = wire.IsTrue("startWithSystem"),
            HideToTray = wire.IsTrue("hideToTray"),
            ObsSharing = wire.IsTrue("obsSharing"),
            GlobalHotkeys = wire.IsTrue("globalHotkeys"),
            Notifications = wire.IsTrue("notifications"),
            NotificationSounds = wire.IsTrue("notificationSounds"),
            GlobalHotkeysManagedByDesktop = wire.IsTrue("globalHotkeysManagedByDesktop"),
            GlobalHotkeysConfigurable = wire.IsTrue("globalHotkeysConfigurable"),
            ScreenChosenByDesktop = wire.IsTrue("screenChosenByDesktop"),
            ScreenChoiceRemembered = wire.IsTrue("screenChoiceRemembered"),
        };
    }

    public ExamplePaths Paths
    {
        get
        {
            if (Platform == "windows")
                return new ExamplePaths(@"D:\Recordings", @"Videos\Tript", @"C:\Users\You\Documents\Tript training",
                    @"C:\Games\Example\game.exe");
            var home = Platform == "macos" ? "/Users/you" : "/home/you";
            return new ExamplePaths($"{home}/Videos/Tript", "Videos/Tript", $"{home}/tript-training",
                $"{home}/Games/Example/game");
        }
    }

    private static string? Trigger(JsonObject triggers, string name) => triggers.Str(name) is { Length: > 0 } text ? text : null;
}

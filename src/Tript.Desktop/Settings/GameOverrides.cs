// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Tript.Desktop.Library;

namespace Tript.Desktop.Settings;

// settings/pages/game/GameOverrideFields.tsx and the custom-game rules of useCustomGameDraft.ts.
internal static partial class GameOverrides
{
    public static readonly string[] Keys =
        ["autoRecordOverride", "recordingModeOverride", "qualityOverride", "captureMethodOverride", "automaticClipOverride"];

    public static readonly SelectOption[] CaptureMethods =
    [
        new(string.Empty, "Global"),
        new("Auto", "Auto"),
        new("Game", "Game capture only"),
        new("Display", "Display capture only"),
    ];

    public static readonly SelectOption[] RecordingModes =
    [
        new(string.Empty, "Inherit global setting"),
        new("Session", "Session"),
        new("SessionWithReplayBuffer", "Session + Replay Buffer"),
        new("ReplayBufferOnly", "Replay buffer only"),
    ];

    public static readonly SelectOption[] AutoRecord =
    [
        new(string.Empty, "Inherit global setting"),
        new("true", "Always"),
        new("false", "Never"),
    ];

    public static bool HasOverrides(JsonObject game)
    {
        if (game.IsSet("autoRecordOverride"))
            return true;
        if (game.ObjOrNull("recordingModeOverride").IsSet("mode"))
            return true;
        if (game.ObjOrNull("captureMethodOverride").IsSet("method"))
            return true;
        if (game.ObjOrNull("qualityOverride") is { } quality
            && new[] { "resolutionWidth", "resolutionHeight", "fps", "encoder", "quality" }.Any(quality.IsSet))
            return true;
        return game.ObjOrNull("automaticClipOverride") is { } clip && (clip.IsSet("beforeSeconds") || clip.IsSet("afterSeconds"));
    }

    // patchAutomaticClipOverride: the new game, after never below before, the override dropped when both inherit.
    public static JsonObject WithAutomaticClip(JsonObject game, double? before, double? after, double globalBefore, double globalAfter)
    {
        var effectiveBefore = before ?? globalBefore;
        var effectiveAfter = after ?? globalAfter;
        var nextAfter = effectiveAfter < effectiveBefore ? effectiveBefore : after;
        if (before is null && nextAfter is null)
            return game.Without("automaticClipOverride");
        var copy = game.Clone();
        copy["automaticClipOverride"] = new JsonObject
        {
            ["beforeSeconds"] = SettingsJson.Number(before),
            ["afterSeconds"] = SettingsJson.Number(nextAfter),
        };
        return copy;
    }

    public static bool IsAbsoluteExecutablePath(string path) => AbsoluteExecutablePattern().IsMatch(path);

    public static string ApplicationName(string path) =>
        path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).LastOrDefault() is { Length: > 0 } name ? name : path;

    [GeneratedRegex(@"^(?:[a-zA-Z]:[\\/]|\\\\|/).+[^\\/]$")]
    private static partial Regex AbsoluteExecutablePattern();
}

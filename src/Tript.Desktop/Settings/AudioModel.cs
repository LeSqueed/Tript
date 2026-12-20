// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using Tript.Desktop.Library;

namespace Tript.Desktop.Settings;

internal sealed record AudioSourceOption(string Id, string Label, string Kind, string? DeviceId = null);

// The helpers of settings/pages/AudioPage.tsx and settings/useAudioLevels.ts.
internal static class AudioModel
{
    public const int LevelRenewMilliseconds = 2000;

    public static readonly SelectOption[] OutputModes =
    [
        new("Normal", "Normal (hear it as usual)"),
        new("Mute", "Mute (silent while recording)"),
        new("Disable", "Disable (off entirely while recording)"),
    ];

    public static string KindLabel(string kind) => kind switch
    {
        "Input" => "Mic",
        "Output" => "Playback",
        _ => kind,
    };

    public static string? KindTitle(string kind) => kind switch
    {
        "Input" => "WASAPI capture endpoint (input)",
        "Output" => "WASAPI render endpoint (output)",
        _ => null,
    };

    public static List<AudioSourceOption> BuildSourceOptions(JsonArray devices)
    {
        var options = new List<AudioSourceOption>
        {
            new("mic", "Microphone", "Input"),
            new("system", "System output", "Output"),
            new("game", "Game audio", "Output"),
        };
        var deviceOptions = new List<AudioSourceOption>();
        foreach (var node in devices)
        {
            if (node is not JsonObject device || device.Str("id") is not { Length: > 0 } id || device.Str("name") is not { Length: > 0 } name)
                continue;
            if (deviceOptions.Any(option => option.DeviceId == id || option.Id == id))
                continue;
            deviceOptions.Add(new AudioSourceOption(id, name, device.Str("direction") == "Output" ? "Output" : "Input", id));
        }
        deviceOptions.Sort((left, right) =>
        {
            var byLabel = string.Compare(left.Label, right.Label, StringComparison.CurrentCultureIgnoreCase);
            return byLabel != 0 ? byLabel : string.CompareOrdinal(left.Id, right.Id);
        });
        options.AddRange(deviceOptions);
        return options;
    }

    public static string SourceIdentity(JsonObject source)
    {
        if (source.Str("deviceId") is { Length: > 0 } deviceId)
            return deviceId;
        if (source.Str("sourceKey") is { Length: > 0 } sourceKey)
            return sourceKey;
        var kind = source.Str("kind");
        var name = source.Str("name");
        if (kind == "Input" && name == "Microphone")
            return "mic";
        if (kind == "Output" && name == "System output")
            return "system";
        if (kind == "Output" && name == "Game audio")
            return "game";
        return $"{kind}:{name}";
    }

    public static JsonObject MakeSource(AudioSourceOption option)
    {
        var source = new JsonObject
        {
            ["name"] = option.Label,
            ["kind"] = option.Kind,
            ["label"] = option.Label,
            ["volume"] = 1,
            ["sourceKey"] = option.DeviceId ?? option.Id,
        };
        if (option.DeviceId is not null)
            source["deviceId"] = option.DeviceId;
        return source;
    }

    public static JsonObject MakeTrack(int index, string id) =>
        new() { ["id"] = id, ["name"] = $"Track {index}", ["sources"] = new JsonArray() };

    public static double ClampVolume(double value) => double.IsFinite(value) ? Math.Min(1, Math.Max(0, value)) : 1;

    public static double ClampLevel(double value) => double.IsFinite(value) ? Math.Min(1, Math.Max(0, value)) : 0;

    public static Dictionary<string, double>? ParseLevels(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || !content.TryGetProperty("levels", out var list)
            || list.ValueKind != JsonValueKind.Array)
            return null;
        var levels = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var level in list.EnumerateArray())
        {
            if (level.ValueKind != JsonValueKind.Object
                || !level.TryGetProperty("deviceId", out var id) || id.ValueKind != JsonValueKind.String
                || !level.TryGetProperty("peak", out var peak) || peak.ValueKind != JsonValueKind.Number)
                continue;
            levels[id.GetString()!] = ClampLevel(peak.GetDouble());
        }
        return levels;
    }
}

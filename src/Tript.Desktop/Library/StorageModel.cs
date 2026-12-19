// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Library;

internal sealed record StorageStatus(
    string Pressure,
    long FreeBytes,
    bool RecordingBlocked,
    bool PolicyConfirmed,
    string WhenFull,
    string? VolumeRoot,
    string Root);

// The parts of src/Tript.Web/src/components/storage/storageModel.ts the library and the toasts use.
internal static class StorageModel
{
    private static readonly HashSet<string> Pressures = ["unknown", "ok", "warning", "critical"];

    public static string FormatSize(long bytes) => ContentPresentation.Size(bytes) ?? "0 B";

    public static StorageStatus? ParseStatus(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object
            || !content.TryGetProperty("pressure", out var pressure) || pressure.ValueKind != JsonValueKind.String
            || pressure.GetString() is not { } value || !Pressures.Contains(value))
            return null;
        var whenFull = Text(content, "whenFull") is "PauseRecording" or "ReclaimOldest" ? Text(content, "whenFull")! : "PauseRecording";
        return new StorageStatus(
            value,
            Number(content, "freeBytes"),
            Flag(content, "recordingBlocked"),
            Flag(content, "policyConfirmed"),
            whenFull,
            Text(content, "volumeRoot"),
            Text(content, "root") ?? string.Empty);
    }

    // StorageFreeChip's StatusDot tone.
    public static string Tone(string pressure) => pressure switch
    {
        "ok" => "success",
        "warning" => "warning",
        "critical" => "error",
        _ => "neutral",
    };

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static long Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetDouble(out var number) && double.IsFinite(number) && number >= 0
            ? (long)number
            : 0;
}

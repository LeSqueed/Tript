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
    string Root)
{
    public long TotalBytes { get; init; }

    public long MinimumFreeBytes { get; init; }

    public long WarnFreeBytes { get; init; }

    public bool KeepSharingWhenFull { get; init; }

    public string? ScratchRoot { get; init; }

    public long ScratchFreeBytes { get; init; }

    public bool ScratchLow { get; init; }
}

internal sealed record StorageGameUsage(string? GameId, string? Name, long TotalBytes, long SessionBytes, long HighlightBytes,
    long ClipBytes);

internal sealed record StorageReport
{
    public string Root { get; init; } = string.Empty;
    public string? VolumeRoot { get; init; }
    public long VolumeTotalBytes { get; init; }
    public long VolumeFreeBytes { get; init; }
    public long LibraryBytes { get; init; }
    public long SessionBytes { get; init; }
    public long HighlightBytes { get; init; }
    public long ClipBytes { get; init; }
    public long TrashBytes { get; init; }
    public long SidecarBytes { get; init; }
    public long FavoriteBytes { get; init; }
    public long SessionCount { get; init; }
    public long HighlightCount { get; init; }
    public long ClipCount { get; init; }
    public long TrashCount { get; init; }
    public IReadOnlyList<StorageGameUsage> Games { get; init; } = [];
}

internal sealed record StorageSegment(string Kind, string Label, long Bytes, double Share);

// the removed React UI's src/components/storage/storageModel.ts.
internal static class StorageModel
{
    public const double Gigabyte = 1024d * 1024 * 1024;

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
            Text(content, "root") ?? string.Empty)
        {
            TotalBytes = Number(content, "totalBytes"),
            MinimumFreeBytes = Number(content, "minimumFreeBytes"),
            WarnFreeBytes = Number(content, "warnFreeBytes"),
            KeepSharingWhenFull = Flag(content, "keepSharingWhenFull"),
            ScratchRoot = Text(content, "scratchRoot"),
            ScratchFreeBytes = Number(content, "scratchFreeBytes"),
            ScratchLow = Flag(content, "scratchLow"),
        };
    }

    public static StorageReport? ParseReport(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object || Text(content, "root") is not { } root)
            return null;
        var games = new List<StorageGameUsage>();
        if (content.TryGetProperty("games", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var game in list.EnumerateArray().Where(game => game.ValueKind == JsonValueKind.Object))
            {
                games.Add(new StorageGameUsage(Text(game, "gameId"), Text(game, "name"), Number(game, "totalBytes"),
                    Number(game, "sessionBytes"), Number(game, "highlightBytes"), Number(game, "clipBytes")));
            }
        }
        return new StorageReport
        {
            Root = root,
            VolumeRoot = Text(content, "volumeRoot"),
            VolumeTotalBytes = Number(content, "volumeTotalBytes"),
            VolumeFreeBytes = Number(content, "volumeFreeBytes"),
            LibraryBytes = Number(content, "libraryBytes"),
            SessionBytes = Number(content, "sessionBytes"),
            HighlightBytes = Number(content, "highlightBytes"),
            ClipBytes = Number(content, "clipBytes"),
            TrashBytes = Number(content, "trashBytes"),
            SidecarBytes = Number(content, "sidecarBytes"),
            FavoriteBytes = Number(content, "favoriteBytes"),
            SessionCount = Number(content, "sessionCount"),
            HighlightCount = Number(content, "highlightCount"),
            ClipCount = Number(content, "clipCount"),
            TrashCount = Number(content, "trashCount"),
            Games = games,
        };
    }

    public static IReadOnlyList<StorageSegment> Segments(StorageReport report)
    {
        var elsewhere = Math.Max(0, report.VolumeTotalBytes - report.VolumeFreeBytes - report.LibraryBytes);
        double scale = report.VolumeTotalBytes > 0 ? report.VolumeTotalBytes : report.LibraryBytes + report.VolumeFreeBytes;
        (string Kind, string Label, long Bytes)[] raw =
        [
            ("sessions", "Sessions", report.SessionBytes),
            ("highlights", "Highlights", report.HighlightBytes),
            ("clips", "Clips", report.ClipBytes),
            ("trash", "Trash", report.TrashBytes),
            ("other", "Thumbnails and working files", report.SidecarBytes),
            ("elsewhere", "Other data on this drive", elsewhere),
            ("free", "Free", report.VolumeFreeBytes),
        ];
        return raw.Select(segment => new StorageSegment(segment.Kind, segment.Label, segment.Bytes,
            scale > 0 ? segment.Bytes / scale : 0)).ToList();
    }

    public static string GameUsageLabel(StorageGameUsage usage) => usage.Name ?? "Not linked to a game";

    public static double ToGigabytes(double bytes) => Math.Round(bytes / Gigabyte * 10, MidpointRounding.AwayFromZero) / 10;

    public static long FromGigabytes(double gigabytes) => (long)Math.Round(gigabytes * Gigabyte, MidpointRounding.AwayFromZero);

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

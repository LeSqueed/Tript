// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Tript.App;

namespace Tript.Desktop.ViewModels;

// Mirrors the removed React UI's src/components/contentPresentation.ts and library/libraryModel.ts.
internal static class ContentPresentation
{
    public const string UnknownGame = "Unknown game";
    public const string UnknownDate = "Unknown date";

    public static string Label(ContentItem item) =>
        string.IsNullOrWhiteSpace(item.Title) ? item.FileName : item.Title.Trim();

    public static string TypeLabel(string contentType) => contentType switch
    {
        "clip" => "Clip",
        "highlight" => "Highlight",
        "buffer" => "Buffer",
        _ => "Recording",
    };

    public static bool IsClip(ContentItem item) => item.ContentType is "clip" or "highlight";

    public static double? Date(ContentItem item) =>
        item.StartTime is { } start && double.IsFinite(start) && start > 0 ? start : null;

    public static string DateChip(ContentItem item, CultureInfo culture) =>
        Date(item) is { } seconds
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000)).ToLocalTime()
                .ToString("d MMM yyyy", culture)
            : UnknownDate;

    public static string? Duration(ContentItem item)
    {
        foreach (var candidate in new[] { item.DurationSeconds, item.EndTime })
        {
            if (candidate is { } seconds && double.IsFinite(seconds) && seconds > 0)
                return FormatTime(seconds);
        }
        return null;
    }

    public static string FormatTime(double seconds)
    {
        var whole = (long)Math.Floor(Math.Max(0, seconds));
        var hours = whole / 3600;
        var minutes = whole % 3600 / 60;
        var rest = whole % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{rest:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{rest:00}");
    }

    public static string? Size(long bytes)
    {
        if (bytes <= 0)
            return null;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        var rounded = unit == 0 || value >= 10 ? Math.Round(value) : Math.Round(value * 10) / 10;
        return string.Create(CultureInfo.InvariantCulture, $"{rounded} {units[unit]}");
    }

    public static string? Game(ContentItem item) =>
        string.IsNullOrWhiteSpace(item.Game) ? null : item.Game.Trim();
}

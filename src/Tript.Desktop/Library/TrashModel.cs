// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using System.Text.Json;
using Tript.App;
using Tript.Desktop.Player.Model;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Library;

internal sealed record TrashState(IReadOnlyList<TrashEntry> Entries, double RetentionHours);

// Port of the removed React UI's src/components/trash/trashModel.ts.
internal static class TrashModel
{
    public const double DefaultRetentionHours = 24;

    private const long Minute = 60;
    private const long Hour = 60 * Minute;
    private const long Day = 24 * Hour;

    public static TrashState Empty { get; } = new([], DefaultRetentionHours);

    public static TrashState? Parse(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Object
            || !content.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
            return null;
        var retention = content.TryGetProperty("retentionHours", out var hours) && hours.ValueKind == JsonValueKind.Number
            && double.IsFinite(hours.GetDouble())
            ? hours.GetDouble()
            : DefaultRetentionHours;
        var parsed = new List<TrashEntry>();
        foreach (var element in entries.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object
                || !element.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() is not { Length: > 0 }
                || !element.TryGetProperty("fileName", out var fileName) || fileName.ValueKind != JsonValueKind.String)
                continue;
            try
            {
                if (element.Deserialize<TrashEntry>(Wire.Options) is { } entry)
                    parsed.Add(entry);
            }
            catch (JsonException)
            {
            }
        }
        return new TrashState(Sort(parsed), retention);
    }

    public static List<TrashEntry> Sort(IEnumerable<TrashEntry> entries) =>
        entries.OrderBy(entry => entry, Comparer<TrashEntry>.Create((a, b) =>
        {
            var byTime = b.DeletedAt.CompareTo(a.DeletedAt);
            return byTime != 0 ? byTime : string.Compare(Label(a), Label(b), CultureInfo.CurrentCulture, CompareOptions.None);
        })).ToList();

    public static CatalogueRecord ToRecord(TrashEntry entry) =>
        new(entry.ContentType, Catalogue.CleanGame(entry.Game), entry.Title ?? string.Empty, entry.FileName,
            entry.DeletedAt > 0 ? entry.DeletedAt : null, Label(entry));

    public static List<TrashEntry> Filter(IEnumerable<TrashEntry> entries, LibraryQuery query, double nowSeconds) =>
        Catalogue.Sort(Catalogue.Filter(entries, query, nowSeconds, ToRecord), query.Sort, ToRecord);

    public static string Label(TrashEntry entry) =>
        string.IsNullOrWhiteSpace(entry.Title) ? entry.FileName : entry.Title.Trim();

    public static string TypeLabel(TrashEntry entry) => ContentPresentation.TypeLabel(entry.ContentType);

    public static string? FormatSize(TrashEntry entry) => ContentPresentation.Size(entry.FileSizeBytes ?? 0);

    public static string? FormatDuration(TrashEntry entry) =>
        entry.DurationSeconds is { } seconds && double.IsFinite(seconds) && seconds > 0 ? ContentPresentation.FormatTime(seconds) : null;

    private static string Plural(long count, string unit) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {unit}{(count == 1 ? string.Empty : "s")}");

    public static string FormatElapsed(double seconds)
    {
        var total = double.IsFinite(seconds) ? Math.Max(0, (long)Math.Floor(seconds + 0.5)) : 0;
        if (total < Minute)
            return "less than a minute";
        if (total < Hour)
            return Plural(total / Minute, "minute");
        if (total < Day)
            return Plural(total / Hour, "hour");
        return Plural(total / Day, "day");
    }

    public static string FormatDeletedAt(TrashEntry entry, double nowSeconds) =>
        entry.DeletedAt <= 0 ? "Deleted at an unknown time" : $"Deleted {FormatElapsed(nowSeconds - entry.DeletedAt)} ago";

    public static string FormatPurgeAt(TrashEntry entry, double nowSeconds)
    {
        if (entry.PurgeAt <= 0)
            return "Kept until you empty the trash";
        if (entry.PurgeAt <= nowSeconds)
            return "Due to be deleted";
        return $"Deleted for good in {FormatElapsed(entry.PurgeAt - nowSeconds)}";
    }

    public static string RetentionNotice(double retentionHours) =>
        DeleteText.FormatRetention(retentionHours) is { } retention
            ? $"Items are kept for {retention}, then deleted for good."
            : "Items stay here until you delete them permanently or empty the trash.";

    public static string DeletionNotice(int count, bool permanent, double retentionHours) =>
        DeleteText.Notice(count, permanent, retentionHours);
}

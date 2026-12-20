// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;

namespace Tript.Desktop.Player.Model;

internal sealed record BookmarkKindSummary(string Type, string Label, string Color, int Count);

// Mirrors the removed React UI's src/components/player/bookmarks.ts and BookmarkPanel.activeBookmarkId.
internal static class BookmarkModel
{
    public const string UnknownColor = "#22d3ee";

    public static readonly IReadOnlyList<string> Kinds = ["kill", "death", "assist", "goal", "play", "manual"];

    private static readonly Dictionary<string, string> Colors = new(StringComparer.Ordinal)
    {
        ["kill"] = "#f87171",
        ["death"] = "#f0b429",
        ["assist"] = "#36d399",
        ["goal"] = "#4aa8ff",
        ["play"] = "#f472b6",
        ["manual"] = "#a78bfa",
    };

    public static string Color(string type) => Colors.GetValueOrDefault(type, UnknownColor);

    public static string KindLabel(string type) =>
        type.Length == 0 ? "Bookmark" : char.ToUpperInvariant(type[0]) + type[1..];

    public static string RowLabel(BookmarkItem bookmark) =>
        string.IsNullOrEmpty(bookmark.Subtype) ? KindLabel(bookmark.Type) : $"{KindLabel(bookmark.Type)} · {bookmark.Subtype}";

    // The hover text on the zoomed timeline.
    public static string BubbleText(BookmarkItem bookmark)
    {
        var type = string.IsNullOrEmpty(bookmark.Subtype) ? bookmark.Type : $"{bookmark.Type} · {bookmark.Subtype}";
        var label = string.IsNullOrEmpty(bookmark.Label) ? string.Empty : $" · {bookmark.Label}";
        return $"{type} · {TimelineModel.FormatTime(bookmark.Time)}{label}";
    }

    public static IReadOnlyList<BookmarkKindSummary> Summarize(IReadOnlyList<BookmarkItem> bookmarks)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bookmark in bookmarks)
            counts[bookmark.Type] = counts.GetValueOrDefault(bookmark.Type) + 1;

        var known = Kinds.Where(counts.ContainsKey);
        var unknown = counts.Keys.Where(type => !Kinds.Contains(type)).Order(StringComparer.Ordinal);
        return known.Concat(unknown)
            .Select(type => new BookmarkKindSummary(type, KindLabel(type), Color(type), counts[type]))
            .ToList();
    }

    public static IReadOnlyList<BookmarkItem> Filter(IReadOnlyList<BookmarkItem> bookmarks, IReadOnlySet<string> hiddenKinds) =>
        hiddenKinds.Count == 0 ? bookmarks : bookmarks.Where(bookmark => !hiddenKinds.Contains(bookmark.Type)).ToList();

    public static string? ActiveBookmarkId(IEnumerable<BookmarkItem> bookmarks, double currentTime)
    {
        BookmarkItem? active = null;
        foreach (var bookmark in bookmarks)
        {
            if (bookmark.Time <= currentTime + 0.25 && (active is null || bookmark.Time >= active.Time))
                active = bookmark;
        }
        return active?.Id;
    }
}

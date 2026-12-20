// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Tript.App;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Library;

internal sealed record RecordingGroup(ContentItem? Recording, List<ContentItem> Clips);

internal sealed record ChildCounts(int Clips, int Highlights);

internal sealed record GameNames(IReadOnlyList<string> Names, bool HasUnknown);

internal sealed record LibraryPage(
    IReadOnlyList<ContentItem> Items,
    IReadOnlyList<ContentItem> ResultItems,
    int MatchCount,
    int TotalCount,
    int Page,
    int PageCount,
    int FirstIndex,
    int LastIndex,
    bool Filtered);

internal sealed record LibraryGroupPage(
    IReadOnlyList<RecordingGroup> Groups,
    IReadOnlyList<ContentItem> ResultItems,
    int MatchCount,
    int TotalCount,
    int GroupCount,
    int Page,
    int PageCount,
    bool Filtered);

// Port of the removed React UI's src/components/library/libraryModel.ts.
internal static class LibraryModel
{
    public const string UnknownGameLabel = "Unknown game";
    public const string UnknownDateLabel = "No date";
    public const int DefaultPageSize = 12;

    public static string? ItemGame(ContentItem item) => Catalogue.CleanGame(item.Game);

    public static double? ItemDate(ContentItem item) => ContentPresentation.Date(item);

    public static string ItemLabel(ContentItem item) => ContentPresentation.Label(item);

    public static CatalogueRecord ToRecord(ContentItem item) =>
        new(item.ContentType, ItemGame(item), item.Title ?? string.Empty, item.FileName, ItemDate(item), ItemLabel(item));

    public static bool IsClip(ContentItem item) => item.ContentType is "clip" or "highlight";

    private static int ByClipStart(ContentItem left, ContentItem right) =>
        (left.ClipStartTime ?? double.PositiveInfinity).CompareTo(right.ClipStartTime ?? double.PositiveInfinity);

    public static List<ContentItem> LinkedAutomaticHighlights(ContentItem recording, IEnumerable<ContentItem> candidates) =>
        candidates.Where(item => item.Automated && item.SourceSessionPath == recording.FilePath)
            .OrderBy(item => item, Comparer<ContentItem>.Create(ByClipStart))
            .ToList();

    public static List<ContentItem> CascadableLinkedHighlights(ContentItem recording, IEnumerable<ContentItem> candidates) =>
        LinkedAutomaticHighlights(recording, candidates).Where(item => !item.Favorite).ToList();

    private static string BaseName(string fileName)
    {
        var dot = fileName.LastIndexOf('.');
        return dot <= 0 ? fileName : fileName[..dot];
    }

    public static ContentItem? SourceOf(ContentItem clip, IEnumerable<ContentItem> recordings)
    {
        if (!string.IsNullOrEmpty(clip.SourceSessionPath))
            return recordings.FirstOrDefault(recording => recording.FilePath == clip.SourceSessionPath);

        var clipBase = BaseName(clip.FileName);
        ContentItem? source = null;
        var matched = 0;
        foreach (var recording in recordings)
        {
            var recordingBase = BaseName(recording.FileName);
            if (recordingBase.Length <= matched || !clipBase.StartsWith(recordingBase, StringComparison.Ordinal))
                continue;
            if (clipBase.Length != recordingBase.Length && clipBase[recordingBase.Length] != '-')
                continue;
            source = recording;
            matched = recordingBase.Length;
        }
        return source;
    }

    public static ContentItem? SourceSession(ContentItem item, IEnumerable<ContentItem> candidates)
    {
        if (item.ContentType == "recording")
            return item;
        if (!IsClip(item))
            return null;
        return SourceOf(item, candidates.Where(candidate => candidate.ContentType == "recording").ToList());
    }

    public static List<ContentItem> SessionPlaylist(ContentItem recording, IEnumerable<ContentItem> candidates)
    {
        var children = candidates
            .Where(item => IsClip(item) && SourceOf(item, [recording]) is not null)
            .OrderBy(item => item, Comparer<ContentItem>.Create((left, right) =>
            {
                var byTimeline = ByClipStart(left, right);
                return byTimeline != 0
                    ? byTimeline
                    : string.Compare(ItemLabel(left), ItemLabel(right), CultureInfo.CurrentCulture, CompareOptions.None);
            }))
            .ToList();
        var playableMain = recording.VideoMissing != true && recording.HighlightsOnly != true && recording.Recording != true;
        return playableMain ? [recording, .. children] : children;
    }

    public static List<ContentItem> OrderedHighlights(string recordingPath, IEnumerable<ContentItem> items) =>
        items.Where(item => item.Automated && item.SourceSessionPath == recordingPath)
            .OrderBy(item => item, Comparer<ContentItem>.Create(ByClipStart))
            .ToList();

    public static bool LacksMainVideo(ContentItem item) =>
        !IsClip(item) && (item.VideoMissing == true || item.HighlightsOnly == true);

    public static Dictionary<string, ChildCounts> RecordingChildCounts(IReadOnlyList<ContentItem> items)
    {
        var counts = new Dictionary<string, ChildCounts>(StringComparer.Ordinal);
        foreach (var group in GroupByRecording(items))
        {
            if (group.Recording is null)
                continue;
            counts[group.Recording.FilePath] = new ChildCounts(group.Clips.Count, group.Clips.Count(clip => clip.Automated));
        }
        return counts;
    }

    public static Dictionary<string, long> SessionSizeTotals(IReadOnlyList<ContentItem> items)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var group in GroupByRecording(items))
        {
            if (group.Recording is null)
                continue;
            totals[group.Recording.FilePath] = group.Recording.FileSizeBytes + group.Clips.Sum(clip => clip.FileSizeBytes);
        }
        return totals;
    }

    public static List<ContentItem>? SessionPreviewHighlights(ContentItem item, IEnumerable<ContentItem> items) =>
        item.VideoMissing == true || item.HighlightsOnly == true || item.Recording == true
            ? LinkedAutomaticHighlights(item, items)
            : null;

    public static List<RecordingGroup> GroupByRecording(IReadOnlyList<ContentItem> items)
    {
        var recordings = items.Where(item => !IsClip(item)).ToList();
        var groups = new Dictionary<ContentItem, RecordingGroup>(ReferenceEqualityComparer.Instance);
        var ordered = new List<RecordingGroup>();
        var sources = new Dictionary<ContentItem, ContentItem?>(ReferenceEqualityComparer.Instance);

        foreach (var item in items)
        {
            if (!IsClip(item))
            {
                var group = new RecordingGroup(item, []);
                groups[item] = group;
                ordered.Add(group);
            }
            else
            {
                var source = SourceOf(item, recordings);
                sources[item] = source;
                if (source is null)
                    ordered.Add(new RecordingGroup(null, [item]));
            }
        }

        foreach (var item in items)
        {
            if (IsClip(item) && sources[item] is { } source)
                groups[source].Clips.Add(item);
        }
        return ordered;
    }

    public static string FormatDateChip(ContentItem item, CultureInfo culture) =>
        ItemDate(item) is { } seconds
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds * 1000)).ToLocalTime().ToString("d MMM yyyy", culture)
            : UnknownDateLabel;

    public static List<ContentItem> FilterItems(IEnumerable<ContentItem> items, LibraryQuery query, double nowSeconds) =>
        Catalogue.Filter(items, query, nowSeconds, ToRecord,
            item => (query.Type != ContentTypeFilter.Sessions || !LacksMainVideo(item)) && (!query.FavoriteOnly || item.Favorite));

    public static bool IsFiltered(LibraryQuery query) =>
        query.Type != ContentTypeFilter.All
        || query.Game != Catalogue.AnyGame
        || query.Range != DateRangeFilter.Any
        || query.Search.Trim().Length > 0
        || query.FavoriteOnly;

    public static GameNames AvailableGames(IEnumerable<string?> games)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var hasUnknown = false;
        foreach (var raw in games)
        {
            var game = Catalogue.CleanGame(raw);
            if (game is null)
            {
                hasUnknown = true;
                continue;
            }
            seen.TryAdd(game.ToLowerInvariant(), game);
        }
        var names = seen.Values.OrderBy(name => name, Comparer<string>.Create(Catalogue.CompareBase)).ToList();
        return new GameNames(names, hasUnknown);
    }

    public static GameNames AvailableGames(IEnumerable<ContentItem> items) =>
        AvailableGames(items.Select(item => item.Game));

    // The Game select: All games, the names, Unknown game, and the current value even when nothing has it.
    public static List<SelectOption> GameOptions(GameNames games, string current)
    {
        var options = new List<SelectOption> { new(Catalogue.AnyGame, "All games") };
        options.AddRange(games.Names.Select(name => new SelectOption(name, name)));
        if (games.HasUnknown)
            options.Add(new SelectOption(Catalogue.NoGame, UnknownGameLabel));
        if (options.All(option => option.Value != current))
            options.Add(new SelectOption(current, current == Catalogue.NoGame ? UnknownGameLabel : current));
        return options;
    }

    public static List<ContentItem> SortItems(IEnumerable<ContentItem> items, LibrarySort sort) =>
        Catalogue.Sort(items, sort, ToRecord);

    private static int NormalizePageSize(int pageSize) => pageSize >= 1 ? pageSize : DefaultPageSize;

    public static int PageCountFor(int total, int pageSize)
    {
        var size = NormalizePageSize(pageSize);
        return Math.Max(1, (int)Math.Ceiling(Math.Max(0, total) / (double)size));
    }

    public static int ClampPage(int page, int pageCount) => Math.Min(Math.Max(1, page), Math.Max(1, pageCount));

    public static LibraryGroupPage DeriveGroupedLibrary(IReadOnlyList<ContentItem> items, LibraryQuery query, double nowSeconds)
    {
        var matched = SortItems(FilterItems(items, query, nowSeconds), query.Sort);
        var groups = GroupByRecording(matched);
        var pageSize = NormalizePageSize(query.PageSize);
        var pageCount = PageCountFor(groups.Count, pageSize);
        var page = ClampPage(query.Page, pageCount);
        var start = (page - 1) * pageSize;
        return new LibraryGroupPage(groups.Skip(start).Take(pageSize).ToList(), matched, matched.Count, items.Count,
            groups.Count, page, pageCount, IsFiltered(query));
    }

    public static LibraryPage DeriveLibrary(IReadOnlyList<ContentItem> items, LibraryQuery query, double nowSeconds) =>
        Paginate(SortItems(FilterItems(items, query, nowSeconds), query.Sort), items.Count, query, IsFiltered(query));

    public static LibraryPage DeriveSessions(IReadOnlyList<ContentItem> items, LibraryQuery query, double nowSeconds)
    {
        var sessions = items.Where(item => !IsClip(item)).ToList();
        var matched = SortItems(sessions.Where(item =>
        {
            var record = ToRecord(item);
            return Catalogue.GameMatches(record, query.Game)
                && Catalogue.DateMatches(record, query.Range, nowSeconds)
                && (!query.FavoriteOnly || item.Favorite)
                && Catalogue.SearchMatches(record, query.Search);
        }), query.Sort);
        var filtered = query.Game != Catalogue.AnyGame || query.Range != DateRangeFilter.Any
            || query.Search.Trim().Length > 0 || query.FavoriteOnly;
        return Paginate(matched, sessions.Count, query, filtered);
    }

    private static LibraryPage Paginate(List<ContentItem> matched, int total, LibraryQuery query, bool filtered)
    {
        var pageSize = NormalizePageSize(query.PageSize);
        var pageCount = PageCountFor(matched.Count, pageSize);
        var page = ClampPage(query.Page, pageCount);
        var start = (page - 1) * pageSize;
        var pageItems = matched.Skip(start).Take(pageSize).ToList();
        return new LibraryPage(pageItems, matched, matched.Count, total, page, pageCount,
            pageItems.Count == 0 ? 0 : start + 1, pageItems.Count == 0 ? 0 : start + pageItems.Count, filtered);
    }

    public static string SelectionKey(ContentItem item) => $"{item.ContentType}:{item.FilePath}";
}

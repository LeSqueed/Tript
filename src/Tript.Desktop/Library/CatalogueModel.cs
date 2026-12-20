// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;

namespace Tript.Desktop.Library;

internal enum ContentTypeFilter
{
    All,
    Sessions,
    Clips,
    Highlights,
    Trash,
}

internal enum DateRangeFilter
{
    Any,
    Day,
    Week,
    Month,
    Year,
}

internal enum LibrarySort
{
    Newest,
    Oldest,
    Game,
}

internal sealed record CatalogueRecord(string ContentType, string? Game, string Title, string FileName, double? Date, string Label);

internal sealed record LibraryQuery
{
    public ContentTypeFilter Type { get; init; } = ContentTypeFilter.All;

    public string Game { get; init; } = Catalogue.AnyGame;

    public DateRangeFilter Range { get; init; } = DateRangeFilter.Any;

    public string Search { get; init; } = string.Empty;

    public LibrarySort Sort { get; init; } = LibrarySort.Newest;

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = LibraryModel.DefaultPageSize;

    public bool FavoriteOnly { get; init; }
}

internal sealed record SelectOption(string Value, string Label);

// Port of the removed React UI's src/components/catalogueModel.ts: the filters and sort shared by the library
// and the trash.
internal static class Catalogue
{
    public const string AnyGame = "__any_game__";
    public const string NoGame = "__no_game__";

    public static double? RangeSeconds(DateRangeFilter range) => range switch
    {
        DateRangeFilter.Day => 24 * 60 * 60,
        DateRangeFilter.Week => 7 * 24 * 60 * 60,
        DateRangeFilter.Month => 30 * 24 * 60 * 60,
        DateRangeFilter.Year => 365 * 24 * 60 * 60,
        _ => null,
    };

    public static string? CleanGame(string? raw)
    {
        var trimmed = raw?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    public static bool TypeMatches(CatalogueRecord record, ContentTypeFilter filter) => filter switch
    {
        ContentTypeFilter.All or ContentTypeFilter.Trash => true,
        ContentTypeFilter.Clips => record.ContentType == "clip",
        ContentTypeFilter.Highlights => record.ContentType == "highlight",
        _ => record.ContentType is not ("clip" or "highlight"),
    };

    public static bool GameMatches(CatalogueRecord record, string game)
    {
        if (game == AnyGame)
            return true;
        if (game == NoGame)
            return record.Game is null;
        return record.Game is not null && string.Equals(record.Game, game, StringComparison.OrdinalIgnoreCase);
    }

    public static bool DateMatches(CatalogueRecord record, DateRangeFilter range, double nowSeconds)
    {
        if (RangeSeconds(range) is not { } window)
            return true;
        return record.Date is { } date && date >= nowSeconds - window;
    }

    public static bool SearchMatches(CatalogueRecord record, string search)
    {
        var needle = search.Trim().ToLowerInvariant();
        if (needle.Length == 0)
            return true;
        var parts = new List<string> { record.Title, record.FileName };
        if (record.Game is not null)
            parts.Add(record.Game);
        return string.Join(' ', parts).ToLowerInvariant().Contains(needle, StringComparison.Ordinal);
    }

    public static List<T> Filter<T>(IEnumerable<T> items, LibraryQuery query, double nowSeconds,
        Func<T, CatalogueRecord> toRecord, Func<T, bool>? guard = null) =>
        items.Where(item =>
        {
            var record = toRecord(item);
            return TypeMatches(record, query.Type)
                && GameMatches(record, query.Game)
                && DateMatches(record, query.Range, nowSeconds)
                && SearchMatches(record, query.Search)
                && (guard?.Invoke(item) ?? true);
        }).ToList();

    // localeCompare(..., { sensitivity: 'base' }).
    public static int CompareBase(string left, string right) =>
        string.Compare(left, right, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    public static int Compare(CatalogueRecord a, CatalogueRecord b, LibrarySort sort)
    {
        static int ByLabel(CatalogueRecord x, CatalogueRecord y) => CompareBase(x.Label, y.Label);

        static int ByDate(CatalogueRecord x, CatalogueRecord y, int direction)
        {
            if (x.Date is null && y.Date is null)
                return ByLabel(x, y);
            if (x.Date is null)
                return 1;
            if (y.Date is null)
                return -1;
            return x.Date == y.Date ? ByLabel(x, y) : x.Date.Value.CompareTo(y.Date.Value) * direction;
        }

        if (sort == LibrarySort.Oldest)
            return ByDate(a, b, 1);
        if (sort == LibrarySort.Game && a.Game != b.Game)
        {
            if (a.Game is null)
                return 1;
            if (b.Game is null)
                return -1;
            var byGame = CompareBase(a.Game, b.Game);
            if (byGame != 0)
                return byGame;
        }
        return ByDate(a, b, -1);
    }

    // Array.prototype.sort is stable; so is OrderBy.
    public static List<T> Sort<T>(IEnumerable<T> items, LibrarySort sort, Func<T, CatalogueRecord> toRecord) =>
        items.OrderBy(item => item, Comparer<T>.Create((a, b) => Compare(toRecord(a), toRecord(b), sort))).ToList();

    public static readonly IReadOnlyList<SelectOption> DateOptions =
    [
        new("any", "Any time"),
        new("day", "Last 24 hours"),
        new("week", "Last 7 days"),
        new("month", "Last 30 days"),
        new("year", "Last year"),
    ];

    public static readonly IReadOnlyList<SelectOption> SortOptions =
    [
        new("newest", "Newest first"),
        new("oldest", "Oldest first"),
        new("game", "Game (A–Z)"),
    ];

    public static string RangeValue(DateRangeFilter range) => range.ToString().ToLowerInvariant();

    public static DateRangeFilter ParseRange(string? value) =>
        Enum.TryParse<DateRangeFilter>(value, ignoreCase: true, out var range) ? range : DateRangeFilter.Any;

    public static string SortValue(LibrarySort sort) => sort.ToString().ToLowerInvariant();

    public static LibrarySort ParseSort(string? value) =>
        Enum.TryParse<LibrarySort>(value, ignoreCase: true, out var sort) ? sort : LibrarySort.Newest;
}

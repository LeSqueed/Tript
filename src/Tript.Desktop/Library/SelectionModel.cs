// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;

namespace Tript.Desktop.Library;

// Port of the removed React UI's src/components/library/selectionModel.ts. Selections keep their pick order.
internal static class SelectionModel
{
    public static List<string> Toggle(IReadOnlyList<string> selected, string key) =>
        selected.Contains(key) ? selected.Where(k => k != key).ToList() : [.. selected, key];

    public static List<string> Add(IReadOnlyList<string> selected, IEnumerable<string> keys)
    {
        var next = selected.ToList();
        foreach (var key in keys)
        {
            if (!next.Contains(key))
                next.Add(key);
        }
        return next;
    }

    public static List<string> Remove(IReadOnlyList<string> selected, IEnumerable<string> keys)
    {
        var drop = keys.ToHashSet(StringComparer.Ordinal);
        return selected.Where(key => !drop.Contains(key)).ToList();
    }

    public static List<string> Prune(IReadOnlyList<string> selected, IEnumerable<string> available)
    {
        var keep = available as ISet<string> ?? available.ToHashSet(StringComparer.Ordinal);
        return selected.Where(keep.Contains).ToList();
    }

    public static bool AllSelected(IReadOnlyList<string> keys, IReadOnlyList<string> selected)
    {
        if (keys.Count == 0)
            return false;
        var chosen = selected.ToHashSet(StringComparer.Ordinal);
        return keys.All(chosen.Contains);
    }

    public static List<ContentItem> SelectedItems(IEnumerable<ContentItem> items, IReadOnlyList<string> selected)
    {
        var chosen = selected.ToHashSet(StringComparer.Ordinal);
        return items.Where(item => chosen.Contains(LibraryModel.SelectionKey(item))).ToList();
    }

    public static string SummarizeNames(IEnumerable<string> names, int max = 3)
    {
        var list = names.Where(name => name.Trim().Length > 0).ToList();
        if (list.Count == 0)
            return string.Empty;
        if (list.Count == 1)
            return list[0];
        if (list.Count <= max)
            return $"{string.Join(", ", list.Take(list.Count - 1))} and {list[^1]}";
        return $"{string.Join(", ", list.Take(max))} and {list.Count - max} more";
    }
}

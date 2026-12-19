// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;

namespace Tript.Desktop.Player.Model;

// The wording of the delete confirmation, from trash/trashModel.ts and ConfirmDeleteDialog.tsx.
internal static class DeleteText
{
    public const string CascadeLabel = "Delete linked highlights (favourited highlights are kept)";

    public static string? FormatRetention(double hours)
    {
        if (!double.IsFinite(hours) || hours <= 0)
            return null;
        var whole = Math.Max(1, (long)Math.Round(hours, MidpointRounding.AwayFromZero));
        return whole >= 24 && whole % 24 == 0 ? Plural(whole / 24, "day") : Plural(whole, "hour");
    }

    public static string Notice(int count, bool permanent, double retentionHours)
    {
        var items = Plural(count, "item");
        if (permanent)
            return $"{items} will be deleted from disk immediately. This cannot be undone.";
        var they = count == 1 ? "it can be restored" : "they can be restored";
        return FormatRetention(retentionHours) is { } retention
            ? $"{items} will be moved to the trash, where {they} for the next {retention}."
            : $"{items} will be moved to the trash, where {they} until you empty it.";
    }

    private static string Plural(long count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");
}

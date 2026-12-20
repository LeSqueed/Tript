// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.RegularExpressions;
using Tript.Core;

namespace Tript.App.Content;

internal static class ContentPaths
{
    private static readonly Regex PathSegment =
        new(@"(^|[/\\])\.\.([/\\]|$)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Every wire path from a client goes through here, so nothing outside the recording folder, and
    // nothing in its scratch or trash, can be opened, moved or deleted by a command.
    internal static string? ResolveWithinRoot(string contentRoot, string requestPath, bool allowTrash = false)
    {
        if (string.IsNullOrWhiteSpace(requestPath))
            return null;

        if (PathSegment.IsMatch(requestPath))
            return null;

        try
        {
            var root = Path.GetFullPath(contentRoot);
            var candidate = Path.GetFullPath(Path.Combine(root, requestPath));
            if (!FilePaths.IsAtOrUnder(candidate, root))
                return null;
            return IsReserved(candidate, root, allowTrash) ? null : candidate;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                             or PathTooLongException)
        {
            return null;
        }
    }

    private static bool IsReserved(string candidate, string root, bool allowTrash)
    {
        var relative = Path.GetRelativePath(root, candidate);
        var separator = relative.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        var first = separator >= 0 ? relative[..separator] : relative;

        if (first.Equals(ContentLayout.Scratch, FilePaths.Comparison))
            return true;

        return !allowTrash && first.Equals(TrashStore.DirectoryName, FilePaths.Comparison);
    }
}

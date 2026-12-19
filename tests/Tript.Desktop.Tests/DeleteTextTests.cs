// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Player.Model;
using Xunit;

namespace Tript.Desktop.Tests;

// trashModel.test.ts: formatRetention and deletionNotice.
public sealed class DeleteTextTests
{
    [Theory]
    [InlineData(1, "1 hour")]
    [InlineData(24, "1 day")]
    [InlineData(72, "3 days")]
    [InlineData(36, "36 hours")]
    [InlineData(0.2, "1 hour")]
    [InlineData(47.5, "2 days")]
    public void RetentionUsesTheLargestWholeUnit(double hours, string expected) =>
        Assert.Equal(expected, DeleteText.FormatRetention(hours));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void ANonPositiveRetentionNeverPurges(double hours) => Assert.Null(DeleteText.FormatRetention(hours));

    [Fact]
    public void NoticeQuotesTheBackendRetention()
    {
        Assert.Equal("1 item will be moved to the trash, where it can be restored for the next 3 days.",
            DeleteText.Notice(1, false, 72));
        Assert.Equal("3 items will be moved to the trash, where they can be restored for the next 1 day.",
            DeleteText.Notice(3, false, 24));
    }

    [Fact]
    public void NoticePromisesNoWindowWhenNothingIsPurged() =>
        Assert.Equal("2 items will be moved to the trash, where they can be restored until you empty it.",
            DeleteText.Notice(2, false, 0));

    [Fact]
    public void ThePermanentPathCannotBeUndone() =>
        Assert.Equal("2 items will be deleted from disk immediately. This cannot be undone.",
            DeleteText.Notice(2, true, 24));
}

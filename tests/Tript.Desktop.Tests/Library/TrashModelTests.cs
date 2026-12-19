// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Library;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.Library;

// trashModel.test.ts. formatRetention is covered by DeleteTextTests.
public sealed class TrashModelTests
{
    private static TrashEntry Entry(string id, Action<TrashEntry>? edit = null)
    {
        var entry = new TrashEntry
        {
            Id = id,
            ContentType = "recording",
            FileName = $"{id}.mp4",
            DeletedAt = (long)(Now - Hour),
            PurgeAt = (long)(Now + 23 * Hour),
        };
        edit?.Invoke(entry);
        return entry;
    }

    // ---- Parsing the push ----

    [Fact]
    public void ReadsTheEntriesAndTheRetentionOffThePush()
    {
        var state = TrashModel.Parse(Json(new { entries = new[] { Entry("one") }, retentionHours = 72 }));
        Assert.Equal(72, state?.RetentionHours);
        Assert.Equal(["one"], state!.Entries.Select(entry => entry.Id));
    }

    [Fact]
    public void RejectsAFrameThatIsNotATrashMessageRatherThanHalfBuildingOne()
    {
        Assert.Null(TrashModel.Parse(Json(null)));
        Assert.Null(TrashModel.Parse(Json("trash")));
        Assert.Null(TrashModel.Parse(Json(new { retentionHours = 24 })));
    }

    [Fact]
    public void FallsBackToTheBackendDefaultWhenRetentionIsMissingOrNotANumber()
    {
        Assert.Equal(TrashModel.DefaultRetentionHours, TrashModel.Parse(Json(new { entries = Array.Empty<object>() }))?.RetentionHours);
        Assert.Equal(TrashModel.DefaultRetentionHours,
            TrashModel.Parse(Json(new { entries = Array.Empty<object>(), retentionHours = "lots" }))?.RetentionHours);
    }

    [Fact]
    public void DropsEntriesWithNoId()
    {
        var state = TrashModel.Parse(Json(new
        {
            entries = new object[] { Entry("good"), new { fileName = "orphan.mp4", deletedAt = Now }, 7 },
            retentionHours = 24,
        }));
        Assert.Equal(["good"], state!.Entries.Select(entry => entry.Id));
    }

    [Fact]
    public void ReturnsTheEntriesNewestDeletedFirst()
    {
        var state = TrashModel.Parse(Json(new
        {
            entries = new[]
            {
                Entry("old", entry => entry.DeletedAt = (long)(Now - 3 * Day)),
                Entry("new", entry => entry.DeletedAt = (long)(Now - 60)),
            },
            retentionHours = 24,
        }));
        Assert.Equal(["new", "old"], state!.Entries.Select(entry => entry.Id));
    }

    [Fact]
    public void NeverMutatesTheListItSorts()
    {
        List<TrashEntry> entries = [Entry("old", entry => entry.DeletedAt = 1), Entry("new", entry => entry.DeletedAt = 2)];
        TrashModel.Sort(entries);
        Assert.Equal(["old", "new"], entries.Select(entry => entry.Id));
    }

    // ---- Reading an entry ----

    [Fact]
    public void PrefersTheTitleAndFallsBackToTheFileName()
    {
        Assert.Equal("Ranked win", TrashModel.Label(Entry("a", entry => entry.Title = "Ranked win")));
        Assert.Equal("a.mp4", TrashModel.Label(Entry("a", entry => entry.Title = "   ")));
        Assert.Equal("a.mp4", TrashModel.Label(Entry("a")));
    }

    [Fact]
    public void LabelsWhatTheEntryWas()
    {
        Assert.Equal("Recording", TrashModel.TypeLabel(Entry("a")));
        Assert.Equal("Clip", TrashModel.TypeLabel(Entry("a", entry => entry.ContentType = "clip")));
        Assert.Equal("Buffer", TrashModel.TypeLabel(Entry("a", entry => entry.ContentType = "buffer")));
    }

    [Fact]
    public void OmitsTheSizeAndDurationChipsRatherThanShowingAnEmptyOne()
    {
        Assert.Null(TrashModel.FormatSize(Entry("a")));
        Assert.Equal("33 KB", TrashModel.FormatSize(Entry("a", entry => entry.FileSizeBytes = 33338)));
        Assert.Null(TrashModel.FormatDuration(Entry("a")));
        Assert.Equal("30:30", TrashModel.FormatDuration(Entry("a", entry => entry.DurationSeconds = 1830)));
    }

    [Fact]
    public void KeepsClipsAndHighlightsInSeparateFilters()
    {
        var clip = Entry("clip", entry => entry.ContentType = "clip");
        var highlight = Entry("highlight", entry => entry.ContentType = "highlight");
        Assert.Equal([clip], TrashModel.Filter([clip, highlight], new LibraryQuery { Type = ContentTypeFilter.Clips }, Now));
        Assert.Equal([highlight], TrashModel.Filter([clip, highlight], new LibraryQuery { Type = ContentTypeFilter.Highlights }, Now));
    }

    // ---- Times ----

    [Fact]
    public void StatesAnElapsedSpanAtTheCoarsestUsefulUnit()
    {
        Assert.Equal("less than a minute", TrashModel.FormatElapsed(5));
        Assert.Equal("1 minute", TrashModel.FormatElapsed(60));
        Assert.Equal("30 minutes", TrashModel.FormatElapsed(30 * 60));
        Assert.Equal("1 hour", TrashModel.FormatElapsed(Hour));
        Assert.Equal("22 hours", TrashModel.FormatElapsed(22 * Hour));
        Assert.Equal("3 days", TrashModel.FormatElapsed(3 * Day));
    }

    [Fact]
    public void SaysWhenTheEntryWasDeletedAndAdmitsWhenItCannot()
    {
        Assert.Equal("Deleted 2 hours ago", TrashModel.FormatDeletedAt(Entry("a", entry => entry.DeletedAt = (long)(Now - 2 * Hour)), Now));
        Assert.Equal("Deleted at an unknown time", TrashModel.FormatDeletedAt(Entry("a", entry => entry.DeletedAt = 0), Now));
    }

    [Fact]
    public void SaysWhenTheEntryGoesForGoodIncludingNever()
    {
        Assert.Equal("Deleted for good in 22 hours", TrashModel.FormatPurgeAt(Entry("a", entry => entry.PurgeAt = (long)(Now + 22 * Hour)), Now));
        Assert.Equal("Kept until you empty the trash", TrashModel.FormatPurgeAt(Entry("a", entry => entry.PurgeAt = 0), Now));
        Assert.Equal("Due to be deleted", TrashModel.FormatPurgeAt(Entry("a", entry => entry.PurgeAt = (long)(Now - 60)), Now));
    }

    // ---- Retention and the deletion notice ----

    [Fact]
    public void ReadsANonPositiveRetentionAsNeverAutoPurge()
    {
        Assert.Contains("until you delete them permanently", TrashModel.RetentionNotice(0), StringComparison.Ordinal);
        Assert.Equal("Items are kept for 1 day, then deleted for good.", TrashModel.RetentionNotice(24));
    }

    [Fact]
    public void DeletionNoticeQuotesTheBackendRetentionRatherThanAConstant()
    {
        Assert.Equal("1 item will be moved to the trash, where it can be restored for the next 3 days.",
            TrashModel.DeletionNotice(1, false, 72));
        Assert.Equal("3 items will be moved to the trash, where they can be restored for the next 1 day.",
            TrashModel.DeletionNotice(3, false, 24));
        Assert.Equal("2 items will be moved to the trash, where they can be restored until you empty it.",
            TrashModel.DeletionNotice(2, false, 0));
        Assert.Equal("2 items will be deleted from disk immediately. This cannot be undone.",
            TrashModel.DeletionNotice(2, true, 24));
    }
}

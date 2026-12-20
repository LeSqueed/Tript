// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Library;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.Settings;

// storageModel.test.ts: the report, its segments and the gigabyte conversions the settings page uses.
// The status parsing and sizes are in Library/StorageModelTests.
public sealed class StorageReportTests
{
    private static StorageReport Report(Func<StorageReport, StorageReport>? patch = null)
    {
        var report = new StorageReport
        {
            Root = "T:\\Tript",
            VolumeRoot = "T:\\",
            VolumeTotalBytes = 100 * Gigabyte,
            VolumeFreeBytes = 40 * Gigabyte,
            LibraryBytes = 50 * Gigabyte,
            SessionBytes = 40 * Gigabyte,
            HighlightBytes = 6 * Gigabyte,
            ClipBytes = 2 * Gigabyte,
            TrashBytes = 1 * Gigabyte,
            SidecarBytes = 1 * Gigabyte,
            FavoriteBytes = 3 * Gigabyte,
            SessionCount = 4,
            HighlightCount = 9,
            ClipCount = 2,
            TrashCount = 1,
        };
        return patch?.Invoke(report) ?? report;
    }

    [Fact]
    public void RoundTripsAWholeNumberOfGigabytes() => Assert.Equal(20, StorageModel.ToGigabytes(StorageModel.FromGigabytes(20)));

    [Fact]
    public void KeepsOneDecimalPlaceOfGigabytes() => Assert.Equal(1.5, StorageModel.ToGigabytes(StorageModel.FromGigabytes(1.5)));

    [Fact]
    public void ReadsTheScratchDriveWhenTheHostReportsOne()
    {
        var parsed = StorageModel.ParseStatus(Json(new { pressure = "ok", scratchRoot = "C:", scratchFreeBytes = 2 * Gigabyte, scratchLow = true }));

        Assert.Equal("C:", parsed?.ScratchRoot);
        Assert.Equal(2 * Gigabyte, parsed?.ScratchFreeBytes);
        Assert.True(parsed?.ScratchLow);
    }

    [Fact]
    public void RefusesAReportWithNoRoot() => Assert.Null(StorageModel.ParseReport(Json(new { volumeFreeBytes = 10 })));

    [Fact]
    public void DropsANegativeFigureRatherThanDrawingIt() =>
        Assert.Equal(0L, StorageModel.ParseReport(Json(new { root = "T:\\", sessionBytes = -5 }))?.SessionBytes);

    [Fact]
    public void KeepsAnAbsentGamesListAsAnEmptyOne() => Assert.Empty(StorageModel.ParseReport(Json(new { root = "T:\\" }))!.Games);

    [Fact]
    public void ReadsEachGamesFigures()
    {
        var report = StorageModel.ParseReport(Json(new
        {
            root = "T:\\",
            games = new object[]
            {
                new { gameId = "ow", name = "Overwatch", totalBytes = 30, sessionBytes = 25, highlightBytes = 4, clipBytes = 1 },
                "not a game",
            },
        }));

        Assert.Equal(new StorageGameUsage("ow", "Overwatch", 30, 25, 4, 1), Assert.Single(report!.Games));
    }

    [Fact]
    public void SplitsSessionsHighlightsAndClipsApart()
    {
        var byKind = StorageModel.Segments(Report()).ToDictionary(segment => segment.Kind, segment => segment.Bytes);

        Assert.Equal(40 * Gigabyte, byKind["sessions"]);
        Assert.Equal(6 * Gigabyte, byKind["highlights"]);
        Assert.Equal(2 * Gigabyte, byKind["clips"]);
        Assert.Equal(1 * Gigabyte, byKind["trash"]);
    }

    [Fact]
    public void CountsWhatOtherSoftwareHoldsOnTheSameDrive() =>
        Assert.Equal(10 * Gigabyte, StorageModel.Segments(Report()).Single(segment => segment.Kind == "elsewhere").Bytes);

    [Fact]
    public void NeverReportsANegativeSliceWhenTheFiguresDisagree() =>
        Assert.Equal(0L, StorageModel.Segments(Report(report => report with { LibraryBytes = 90 * Gigabyte }))
            .Single(segment => segment.Kind == "elsewhere").Bytes);

    [Fact]
    public void SharesAddUpToTheWholeDrive() =>
        Assert.Equal(1, StorageModel.Segments(Report()).Sum(segment => segment.Share), 5);

    [Fact]
    public void SurvivesADriveWhoseSizeCouldNotBeRead() =>
        Assert.All(StorageModel.Segments(Report(report => report with { VolumeTotalBytes = 0, VolumeFreeBytes = 0 })),
            segment => Assert.True(double.IsFinite(segment.Share)));

    [Fact]
    public void NamesContentThatBelongsToNoGame() =>
        Assert.Equal("Not linked to a game", StorageModel.GameUsageLabel(new StorageGameUsage(null, null, 1, 1, 0, 0)));
}

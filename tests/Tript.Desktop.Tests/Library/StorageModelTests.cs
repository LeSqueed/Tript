// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Library;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;

namespace Tript.Desktop.Tests.Library;

// storageModel.test.ts: the parts the library and the toasts use. The storage report, segments and
// gigabyte conversions the settings page uses are in Settings/StorageReportTests.
public sealed class StorageModelTests
{
    [Fact]
    public void ReadsZeroAsASizeRatherThanAsNothing() => Assert.Equal("0 B", StorageModel.FormatSize(0));

    [Fact]
    public void StepsUpThroughTheUnits() => Assert.Equal("2 GB", StorageModel.FormatSize(2 * Gigabyte));

    [Fact]
    public void RefusesAPayloadWithNoPressureItKnows()
    {
        Assert.Null(StorageModel.ParseStatus(Json(new { pressure = "from-the-future" })));
        Assert.Null(StorageModel.ParseStatus(Json(null)));
        Assert.Null(StorageModel.ParseStatus(Json("critical")));
    }

    [Fact]
    public void FillsInWhatTheHostLeftOut() =>
        Assert.Equal(new StorageStatus("ok", 0, false, false, "PauseRecording", null, string.Empty),
            StorageModel.ParseStatus(Json(new { pressure = "ok" })));

    [Fact]
    public void FallsBackToPausingWhenThePolicyIsNotOneItKnows() =>
        Assert.Equal("PauseRecording", StorageModel.ParseStatus(Json(new { pressure = "ok", whenFull = "DeleteEverything" }))?.WhenFull);

    [Fact]
    public void ReadsTheReportedFigures()
    {
        var status = StorageModel.ParseStatus(Json(new
        {
            pressure = "critical",
            freeBytes = 2 * Gigabyte,
            recordingBlocked = true,
            policyConfirmed = true,
            whenFull = "ReclaimOldest",
            volumeRoot = "T:\\",
            root = "T:\\Tript",
        }));
        Assert.Equal(new StorageStatus("critical", 2 * Gigabyte, true, true, "ReclaimOldest", "T:\\", "T:\\Tript"), status);
    }

    [Theory]
    [InlineData("ok", "success")]
    [InlineData("warning", "warning")]
    [InlineData("critical", "error")]
    [InlineData("unknown", "neutral")]
    public void TurnsTheDotGreenAmberAndRedAsTheDriveFills(string pressure, string tone) =>
        Assert.Equal(tone, StorageModel.Tone(pressure));
}

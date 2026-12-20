// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using Tript.Desktop.Training;
using Xunit;

namespace Tript.Desktop.Tests.Training;

// trainingCoordinates.test.ts, trainingRegions.test.ts and trainingMetrics.test.ts.
public sealed class TrainingGeometryTests
{
    private const int Precision = 6;

    [Fact]
    public void CreatesNormalizedBoxesRegardlessOfDragDirection()
    {
        var box = TrainingCoordinates.BoxFromPoints(new(0.8, 0.7), new(0.2, 0.1), 3);

        Assert.Equal(3, box.ClassId);
        Assert.Equal(0.5, box.CenterX, Precision);
        Assert.Equal(0.4, box.CenterY, Precision);
        Assert.Equal(0.6, box.Width, Precision);
        Assert.Equal(0.6, box.Height, Precision);
    }

    [Fact]
    public void KeepsMovedBoxesInsideTheImage()
    {
        var box = new TrainingLabel(0, 0.5, 0.5, 0.4, 0.2);

        var moved = TrainingCoordinates.MoveBox(box, new(1, -1));

        Assert.Equal(new TrainingLabel(0, 0.8, 0.1, 0.4, 0.2), Rounded(moved));
    }

    [Fact]
    public void ResizesFromTheOriginalTopLeftEdgeAndClampsTheHandle()
    {
        var box = new TrainingLabel(0, 0.3, 0.3, 0.2, 0.2);

        var resized = TrainingCoordinates.ResizeBottomRight(box, new(2, 2));

        Assert.Equal(new TrainingLabel(0, 0.6, 0.6, 0.8, 0.8), Rounded(resized));
    }

    [Fact]
    public void UsesAGroupRegionInsteadOfTheEventRegion()
    {
        var trainingEvent = new TrainingEvent
        {
            Id = 1, ClassId = 0, Name = "Event", Type = "Trigger", RegionGroupId = 4,
            ScreenRegionX = 0.1, ScreenRegionY = 0.1, ScreenRegionW = 0.2, ScreenRegionH = 0.2,
        };
        TrainingRegionGroup[] groups =
        [
            new() { Id = 4, Name = "HUD", ScreenRegionX = 0.5, ScreenRegionY = 0.5, ScreenRegionW = 0.4, ScreenRegionH = 0.4 },
        ];

        Assert.Equal(new TrainingRegion(0.5, 0.5, 0.4, 0.4), TrainingRegions.Effective(trainingEvent, groups));
    }

    [Fact]
    public void AcceptsTinyBoundaryDriftButRejectsAnOutsideLabel()
    {
        var region = new TrainingRegion(0.2, 0.2, 0.4, 0.4);

        Assert.True(TrainingRegions.IsLabelInside(new TrainingLabel(0, 0.4, 0.4, 0.400001, 0.400001), region));
        Assert.False(TrainingRegions.IsLabelInside(new TrainingLabel(0, 0.4, 0.4, 0.41, 0.4), region));
    }

    [Fact]
    public void RejectsMalformedImageGeometryAndMissingGroupReferences()
    {
        Assert.False(TrainingRegions.IsLabelInside(new TrainingLabel(0, 0.98, 0.5, 0.1, 0.1), null));
        Assert.False(TrainingRegions.IsLabelInside(new TrainingLabel(0, 0.5, 0.5, double.NaN, 0.1), null));
        Assert.False(TrainingRegions.IsLabelInsideEffective(new TrainingLabel(0, 0.5, 0.5, 0.1, 0.1),
            [new TrainingEvent { Id = 1, ClassId = 0, Name = "Event", Type = "Trigger", RegionGroupId = 99 }], []));
    }

    [Fact]
    public void GivesANewRegionGroupTheNextFreeIdAndNoRegion()
    {
        Assert.Equal(new TrainingRegionGroup { Id = 1, Name = "First" }, TrainingRegions.NewGroup([], "First"));
        Assert.Equal(8, TrainingRegions.NewGroup([new() { Id = 2, Name = "A" }, new() { Id = 7, Name = "B" }], "C").Id);
    }

    [Fact]
    public void FormatDurationShowsSecondsAloneUnderAMinuteAndPadsThemAfter()
    {
        Assert.Equal("0s", TrainingMetrics.FormatDuration(0));
        Assert.Equal("42s", TrainingMetrics.FormatDuration(42_400));
        Assert.Equal("1m 05s", TrainingMetrics.FormatDuration(65_000));
        Assert.Equal("0s", TrainingMetrics.FormatDuration(-5));
    }

    [Fact]
    public void PaceNeedsTwoEpochsBeforeItCanEstimate() =>
        Assert.Equal(new TrainingPace(0, null), TrainingMetrics.Pace([new TrainingEpochPoint(1, 1, null, 0)], 10));

    [Fact]
    public void PaceUsesTheMedianEpochTimeSoOneSlowEpochDoesNotSkewIt()
    {
        var history = new double[] { 0, 1000, 2000, 9000, 10_000 }
            .Select((receivedAt, index) => new TrainingEpochPoint(index + 1, null, null, receivedAt))
            .ToList();

        Assert.Equal(new TrainingPace(5000, 5000), TrainingMetrics.Pace(history, 10));
    }

    [Fact]
    public void RecordEpochReplacesARepeatedEpochAndKeepsTheHistoryOrdered()
    {
        var history = TrainingMetrics.RecordEpoch(
            [new TrainingEpochPoint(2, 0.5, null, 2), new TrainingEpochPoint(1, 0.9, null, 1)],
            new TrainingEpochPoint(2, 0.4, null, 3));

        Assert.Equal([(1, (double?)0.9), (2, 0.4)], history.Select(point => (point.Epoch, point.Loss)));
    }

    private static readonly TrainingEvent[] FilterEvents = [new() { Id = 1, ClassId = 0, Name = "Kill" }];

    private static readonly TrainingSample[] FilterSamples =
    [
        new() { Id = "a", TimestampSeconds = 1, Labels = [new TrainingLabel(0, 0.5, 0.5, 0.1, 0.1)], OcrRegions = [] },
        new() { Id = "b", TimestampSeconds = 2.5, OcrRegions = [new TrainingOcrRegion(0, 0, 0.1, 0.1, "VICTORY")] },
        new() { Id = "c", TimestampSeconds = 3, OcrRegions = [] },
    ];

    private static string[] Filter(string kind, string query) => TrainingMetrics
        .FilterSamples(FilterSamples, FilterEvents, new Dictionary<string, string> { ["c"] = "empty" }, kind, query)
        .Select(sample => sample.Id)
        .ToArray();

    [Fact]
    public void FilterSamplesByKind()
    {
        Assert.Equal(["a", "b", "c"], Filter("all", ""));
        Assert.Equal(["c"], Filter("invalid", ""));
        Assert.Equal(["a", "b"], Filter("valid", ""));
        Assert.Equal(["b"], Filter("ocr", ""));
        Assert.Equal(["a"], Filter("object", ""));
    }

    [Fact]
    public void FilterSamplesMatchesEventNamesOcrTextAndTimestampsWithoutRegardToCase()
    {
        Assert.Equal(["a"], Filter("all", " kill "));
        Assert.Equal(["b"], Filter("all", "victory"));
        Assert.Equal(["b"], Filter("all", "2.50"));
    }

    private static TrainingLabel Rounded(TrainingLabel label) => new(label.ClassId, Math.Round(label.CenterX, 9),
        Math.Round(label.CenterY, 9), Math.Round(label.Width, 9), Math.Round(label.Height, 9));
}
#endif

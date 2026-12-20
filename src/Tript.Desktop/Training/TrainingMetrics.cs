// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;

namespace Tript.Desktop.Training;

internal sealed record TrainingEpochPoint(int Epoch, double? Loss, double? Map50, double ReceivedAt);

internal sealed record TrainingPace(double ElapsedMs, double? RemainingMs);

// trainingMetrics.ts.
internal static class TrainingMetrics
{
    private const int PaceWindow = 7;

    public static string FormatDuration(double totalMs)
    {
        var totalSeconds = (long)Math.Max(0, Math.Round(totalMs / 1000, MidpointRounding.AwayFromZero));
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return minutes == 0
            ? $"{seconds}s"
            : $"{minutes}m {seconds.ToString("00", CultureInfo.InvariantCulture)}s";
    }

    public static TrainingPace Pace(IReadOnlyList<TrainingEpochPoint> history, int totalEpochs)
    {
        if (history.Count < 2)
            return new TrainingPace(0, null);
        var last = history[^1];
        var intervals = history.Skip(1)
            .Select((point, index) =>
            {
                var previous = history[index];
                return Math.Max(0, point.ReceivedAt - previous.ReceivedAt) / Math.Max(1, point.Epoch - previous.Epoch);
            })
            .TakeLast(PaceWindow)
            .Order()
            .ToList();
        var middle = intervals.Count / 2;
        var perEpochMs = intervals.Count % 2 == 0 ? (intervals[middle - 1] + intervals[middle]) / 2 : intervals[middle];
        return new TrainingPace(perEpochMs * last.Epoch, perEpochMs * Math.Max(0, totalEpochs - last.Epoch));
    }

    public static List<TrainingEpochPoint> RecordEpoch(IReadOnlyList<TrainingEpochPoint> history, TrainingEpochPoint point) =>
        history.Where(entry => entry.Epoch != point.Epoch).Append(point).OrderBy(entry => entry.Epoch).ToList();

    public static List<TrainingSample> FilterSamples(IReadOnlyList<TrainingSample> samples, IReadOnlyList<TrainingEvent> events,
        IReadOnlyDictionary<string, string> invalidById, string kind, string query)
    {
        var normalized = query.Trim().ToLowerInvariant();
        return samples.Where(sample =>
        {
            var isInvalid = invalidById.ContainsKey(sample.Id);
            if (kind == "invalid" && !isInvalid)
                return false;
            if (kind == "valid" && isInvalid)
                return false;
            if (kind == "ocr" && (sample.OcrRegions?.Count ?? 0) == 0)
                return false;
            if (kind == "object" && sample.Labels.Count == 0)
                return false;
            if (normalized.Length == 0)
                return true;
            var labelNames = sample.Labels.Select(label =>
                events.FirstOrDefault(candidate => candidate.ClassId == label.ClassId)?.Name
                ?? label.ClassId.ToString(CultureInfo.InvariantCulture));
            var ocrText = (sample.OcrRegions ?? []).Select(region => region.Text);
            return new[] { sample.Id, sample.TimestampSeconds.ToString("F2", CultureInfo.InvariantCulture) }
                .Concat(labelNames).Concat(ocrText)
                .Any(value => value.ToLowerInvariant().Contains(normalized, StringComparison.Ordinal));
        }).ToList();
    }

    public static string Plural(int count, string singular, string plural) => count == 1 ? singular : plural;
}
#endif

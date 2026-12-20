// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;

namespace Tript.Desktop.Training;

internal sealed record SparkSeries(IReadOnlyList<TrainingPoint> Line, TrainingPoint First, TrainingPoint Last)
{
    public string Points => string.Join(' ', Line.Select(point =>
        string.Create(CultureInfo.InvariantCulture, $"{point.X:F2},{point.Y:F2}")));
}

internal sealed record SparkChart(SparkSeries? Loss, SparkSeries? Map50, IReadOnlyList<double> Grid, double Baseline);

// TrainingSparkline.tsx's geometry in its 100 x 40 view box: loss and accuracy each normalised to their
// own range, x by epoch so skipped epochs leave gaps.
internal static class TrainingSparkline
{
    public const double Width = 100;
    public const double Height = 40;
    private const double Pad = 4;

    public static SparkChart? Build(IReadOnlyList<TrainingEpochPoint> points, int totalEpochs)
    {
        double X(int epoch) => totalEpochs <= 1 ? Width / 2 : (epoch - 1) / (double)(totalEpochs - 1) * Width;

        SparkSeries? Series(Func<TrainingEpochPoint, double?> pick)
        {
            var series = points.Where(point => pick(point) is not null).ToList();
            if (series.Count == 0)
                return null;
            var values = series.Select(point => pick(point)!.Value).ToList();
            var min = values.Min();
            var span = values.Max() - min;
            var coords = series.Select(point =>
            {
                var normalized = span == 0 ? 0.5 : (pick(point)!.Value - min) / span;
                return new TrainingPoint(X(point.Epoch), Pad + (1 - normalized) * (Height - Pad * 2));
            }).ToList();
            IReadOnlyList<TrainingPoint> drawn = coords.Count == 1
                ? [coords[0] with { X = coords[0].X - 1.5 }, coords[0] with { X = coords[0].X + 1.5 }]
                : coords;
            return new SparkSeries(drawn, coords[0], coords[^1]);
        }

        var loss = Series(point => point.Loss);
        var map = Series(point => point.Map50);
        if (loss is null && map is null)
            return null;
        return new SparkChart(loss, map, new[] { 0.25, 0.5, 0.75 }.Select(fraction => Pad + fraction * (Height - Pad * 2)).ToList(),
            Height - Pad);
    }
}
#endif

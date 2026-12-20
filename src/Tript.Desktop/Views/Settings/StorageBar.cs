// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.Views.Settings;

// storage/StorageBar.tsx's track: each kind's share of the drive side by side. The segments are real
// elements (the web's <span title>) so each carries its own tooltip.
internal sealed class StorageBar : Panel
{
    public static IBrush BrushFor(string kind) => new SolidColorBrush(Color.Parse(kind switch
    {
        "sessions" => "#f08a72",
        "highlights" => "#a79be3",
        "clips" => "#4aa8ff",
        "trash" => "#f0b429",
        "other" => "#777b87",
        "elsewhere" => "#181a21",
        _ => "#22252e",
    }));

    // Each segment's width: its share of the track, never under the CSS min-width of 2 px.
    public static IReadOnlyList<double> Widths(IEnumerable<double> shares, double trackWidth) =>
        shares.Select(share => Math.Max(2, trackWidth * share / 100)).ToList();

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        var widths = Widths(Shares(), width);
        for (var index = 0; index < Children.Count; index++)
            Children[index].Measure(new Size(widths[index], availableSize.Height));
        return new Size(width, double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = Widths(Shares(), finalSize.Width);
        var x = 0.0;
        for (var index = 0; index < Children.Count; index++)
        {
            Children[index].Arrange(new Rect(x, 0, widths[index], finalSize.Height));
            x += widths[index];
        }
        return finalSize;
    }

    private List<double> Shares() =>
        Children.Select(child => (child.DataContext as StorageBarSegment)?.Share ?? 0).ToList();
}

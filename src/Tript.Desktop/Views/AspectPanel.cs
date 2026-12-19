// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;

namespace Tript.Desktop.Views;

// Lays its children out stacked at a fixed aspect ratio of the available width (CSS aspect-ratio).
internal sealed class AspectPanel : Panel
{
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<AspectPanel, double>(nameof(Ratio), 16.0 / 9.0);

    static AspectPanel() => AffectsMeasure<AspectPanel>(RatioProperty);

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        var size = new Size(width, width / Ratio);
        foreach (var child in Children)
            child.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = new Size(finalSize.Width, finalSize.Width / Ratio);
        foreach (var child in Children)
            child.Arrange(new Rect(size));
        return size;
    }
}

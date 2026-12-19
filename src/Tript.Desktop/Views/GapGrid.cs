// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;

namespace Tript.Desktop.Views;

// CSS grid-template-columns: either a fixed column count or repeat(auto-fill, minmax(MinColumnWidth, 1fr)),
// with a gap between cells. Rows take the tallest cell in them.
internal sealed class GapGrid : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty =
        AvaloniaProperty.Register<GapGrid, int>(nameof(Columns));

    public static readonly StyledProperty<double> MinColumnWidthProperty =
        AvaloniaProperty.Register<GapGrid, double>(nameof(MinColumnWidth), 270);

    public static readonly StyledProperty<double> GapProperty =
        AvaloniaProperty.Register<GapGrid, double>(nameof(Gap), 18);

    static GapGrid() => AffectsMeasure<GapGrid>(ColumnsProperty, MinColumnWidthProperty, GapProperty);

    public int Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public double MinColumnWidth
    {
        get => GetValue(MinColumnWidthProperty);
        set => SetValue(MinColumnWidthProperty, value);
    }

    public double Gap
    {
        get => GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    private int ColumnCount(double width) =>
        Columns > 0 ? Columns : Math.Max(1, (int)Math.Floor((width + Gap) / (MinColumnWidth + Gap)));

    private double CellWidth(double width, int columns) => Math.Max(0, (width - Gap * (columns - 1)) / columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 1200 : availableSize.Width;
        var columns = ColumnCount(width);
        var cell = CellWidth(width, columns);
        double height = 0;
        double rowHeight = 0;
        for (var index = 0; index < Children.Count; index++)
        {
            var child = Children[index];
            child.Measure(new Size(cell, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            if (index % columns == columns - 1 || index == Children.Count - 1)
            {
                height += rowHeight + (height > 0 ? Gap : 0);
                rowHeight = 0;
            }
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = ColumnCount(finalSize.Width);
        var cell = CellWidth(finalSize.Width, columns);
        double top = 0;
        for (var start = 0; start < Children.Count; start += columns)
        {
            var end = Math.Min(start + columns, Children.Count);
            double rowHeight = 0;
            for (var index = start; index < end; index++)
                rowHeight = Math.Max(rowHeight, Children[index].DesiredSize.Height);
            for (var index = start; index < end; index++)
                Children[index].Arrange(new Rect((index - start) * (cell + Gap), top, cell, rowHeight));
            top += rowHeight + Gap;
        }
        return finalSize;
    }
}

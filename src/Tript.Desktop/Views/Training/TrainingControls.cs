// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tript.Desktop.Training;

namespace Tript.Desktop.Views.Training;

// TextField's onEnter: Enter runs the command (no commit on blur, unlike Settings' Commit).
internal static class Enter
{
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<TextBox, ICommand?>("Command", typeof(Enter));

    static Enter()
    {
        CommandProperty.Changed.AddClassHandler<TextBox>((box, change) =>
        {
            box.RemoveHandler(InputElement.KeyDownEvent, OnKeyDown);
            if (change.NewValue is ICommand)
                box.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        });
    }

    public static ICommand? GetCommand(TextBox box) => box.GetValue(CommandProperty);

    public static void SetCommand(TextBox box, ICommand? value) => box.SetValue(CommandProperty, value);

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None || sender is not TextBox box)
            return;
        e.Handled = true;
        if (GetCommand(box) is { } command && command.CanExecute(null))
            command.Execute(null);
    }
}

// Training frames arrive as data:image/png;base64 URLs; decoded once and kept while in use.
internal static class TrainingImages
{
    private static readonly Dictionary<string, Bitmap> Cache = new(StringComparer.Ordinal);
    private static readonly Queue<string> Order = new();
    private const int Capacity = 48;

    public static Bitmap? Decode(string? dataUrl)
    {
        if (string.IsNullOrEmpty(dataUrl))
            return null;
        if (Cache.TryGetValue(dataUrl, out var cached))
            return cached;
        var comma = dataUrl.IndexOf(',', StringComparison.Ordinal);
        if (!dataUrl.StartsWith("data:", StringComparison.Ordinal) || comma < 0)
            return null;
        var bytes = Convert.FromBase64String(dataUrl[(comma + 1)..]);
        using var stream = new MemoryStream(bytes);
        var bitmap = new Bitmap(stream);
        Cache[dataUrl] = bitmap;
        Order.Enqueue(dataUrl);
        // Bitmaps evicted here may still be on screen, so they are dropped rather than disposed.
        while (Order.Count > Capacity)
            Cache.Remove(Order.Dequeue());
        return bitmap;
    }

    public static Bitmap? TryDecode(string? dataUrl)
    {
        try
        {
            return Decode(dataUrl);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or InvalidOperationException
                                              or NotSupportedException or IOException)
        {
            return null;
        }
    }
}

// A box with a fixed width:height ratio (the sample card's aspect-ratio).
internal sealed class AspectBox : Border
{
    public static readonly StyledProperty<double> RatioProperty =
        AvaloniaProperty.Register<AspectBox, double>(nameof(Ratio), 16.0 / 9);

    static AspectBox() => AffectsMeasure<AspectBox>(RatioProperty);

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        base.MeasureOverride(availableSize);
        var width = double.IsInfinity(availableSize.Width) ? 240 : availableSize.Width;
        var height = Math.Min(width / Math.Max(0.01, Ratio), 288);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Child?.Arrange(new Rect(finalSize));
        return finalSize;
    }
}

// TrainingSparkline.tsx: loss and accuracy polylines in a 100 x 40 view box, stretched to the control.
internal sealed class SparklineView : Control
{
    public static readonly StyledProperty<SparkChart?> ChartProperty =
        AvaloniaProperty.Register<SparklineView, SparkChart?>(nameof(Chart));

    static SparklineView() => AffectsRender<SparklineView>(ChartProperty);

    public SparkChart? Chart
    {
        get => GetValue(ChartProperty);
        set => SetValue(ChartProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Chart is not { } chart || Bounds.Width <= 0)
            return;
        var sx = Bounds.Width / TrainingSparkline.Width;
        var sy = Bounds.Height / TrainingSparkline.Height;
        Point Map(TrainingPoint point) => new(point.X * sx, point.Y * sy);
        var line = TrainingBrushes.Line;
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(0x80, line.R, line.G, line.B)), 1);
        foreach (var y in chart.Grid)
            context.DrawLine(grid, new Point(0, y * sy), new Point(Bounds.Width, y * sy));
        context.DrawLine(new Pen(new SolidColorBrush(line), 1), new Point(0, chart.Baseline * sy), new Point(Bounds.Width, chart.Baseline * sy));
        if (chart.Loss is { } loss && loss.Line.Count > 0)
        {
            var fill = new StreamGeometry();
            using (var g = fill.Open())
            {
                g.BeginFigure(new Point(Map(loss.First).X, chart.Baseline * sy), true);
                foreach (var point in loss.Line)
                    g.LineTo(Map(point));
                g.LineTo(new Point(Map(loss.Last).X, chart.Baseline * sy));
                g.EndFigure(true);
            }
            var accent = TrainingBrushes.Accent;
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x24, accent.R, accent.G, accent.B)), null, fill);
            DrawSeries(context, loss, new SolidColorBrush(accent), Map);
        }
        if (chart.Map50 is { } map && map.Line.Count > 0)
            DrawSeries(context, map, new SolidColorBrush(TrainingBrushes.Success), Map);
    }

    private static void DrawSeries(DrawingContext context, SparkSeries series, IBrush brush, Func<TrainingPoint, Point> map)
    {
        var pen = new Pen(brush, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(map(series.Line[0]), false);
            foreach (var point in series.Line.Skip(1))
                g.LineTo(map(point));
            g.EndFigure(false);
        }
        context.DrawGeometry(null, pen, geometry);
        // The last point gets a short tick so a single epoch is still visible.
        var last = map(series.Last);
        context.DrawLine(new Pen(brush, 2.5, lineCap: PenLineCap.Round), last, last + new Vector(0.01, 0));
    }
}

internal static class TrainingBrushes
{
    public static readonly Color Accent = Color.Parse("#f08a72");
    public static readonly Color Success = Color.Parse("#36d399");
    public static readonly Color Warning = Color.Parse("#f0b429");
    public static readonly Color Error = Color.Parse("#f87171");
    public static readonly Color Line = Color.Parse("#292c35");
    public static readonly Color Panel = Color.Parse("#17191f");
    public static readonly Color PrimaryContent = Color.Parse("#ffffff");

    public static IBrush Fill(Color color, byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));

    public static FormattedText Caption(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI"), 11.2, new SolidColorBrush(PrimaryContent));
}
#endif

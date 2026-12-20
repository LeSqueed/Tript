// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Tript.Desktop.Views.Settings;

// .audio-source-meter-track: one drawn bar per source, so a level update is a single invalidate.
internal sealed class LevelMeter : Control
{
    public static readonly StyledProperty<double> LevelProperty = AvaloniaProperty.Register<LevelMeter, double>(nameof(Level));

    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#101116"));
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.Parse("#292c35")));
    private static readonly IBrush Fill = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.Parse("#36d399"), 0),
            new GradientStop(Color.Parse("#36d399"), 0.68),
            new GradientStop(Color.Parse("#f0b429"), 0.82),
            new GradientStop(Color.Parse("#f87171"), 1),
        },
    };

    static LevelMeter()
    {
        AffectsRender<LevelMeter>(LevelProperty);
    }

    public double Level
    {
        get => GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var radius = bounds.Height / 2;
        context.DrawRectangle(Track, Border, bounds, radius, radius);
        var level = Math.Clamp(Level, 0, 1);
        if (level <= 0)
            return;
        using (context.PushClip(new RoundedRect(bounds, radius)))
        using (context.PushTransform(Matrix.CreateScale(level, 1)))
            context.DrawRectangle(Fill, null, bounds);
    }
}

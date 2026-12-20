// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.Views.Settings;

// storage/StorageBar.tsx's track: each kind's share of the drive side by side.
internal sealed class StorageBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<StorageBarSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<StorageBar, IReadOnlyList<StorageBarSegment>?>(nameof(Segments));

    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.Parse("#292c35")));
    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#22252e"));

    static StorageBar()
    {
        AffectsRender<StorageBar>(SegmentsProperty);
    }

    public IReadOnlyList<StorageBarSegment>? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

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

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.DrawRectangle(Track, null, bounds, 6, 6);
        using (context.PushClip(new RoundedRect(bounds, 6)))
        {
            var x = 0.0;
            foreach (var segment in Segments ?? [])
            {
                var width = Math.Max(2, bounds.Width * segment.Share / 100);
                context.DrawRectangle(BrushFor(segment.Kind), null, new Rect(x, 0, width, bounds.Height));
                x += width;
            }
        }
        context.DrawRectangle(null, Border, bounds.Deflate(0.5), 6, 6);
    }
}

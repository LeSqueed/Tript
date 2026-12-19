// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Tript.App;
using Tript.Desktop.Player.Model;

namespace Tript.Desktop.Views;

internal static class TimelinePaint
{
    public static readonly IBrush Track = Brush.Parse("#22252e");
    public static readonly IBrush Accent = Brush.Parse("#f08a72");
    public static readonly IBrush AccentSoft = Brush.Parse("#1Ff08a72");
    public static readonly IBrush AccentSelected = Brush.Parse("#33f08a72");
    public static readonly IBrush AccentLine = Brush.Parse("#57f08a72");
    public static readonly IBrush MutedStrong = Brush.Parse("#b4b1b0");
    public static readonly IBrush Muted = Brush.Parse("#777b87");
    public static readonly IBrush Content = Brush.Parse("#8Ceee9e4");
    public static readonly IBrush Info = Brush.Parse("#4aa8ff");
    public static readonly Typeface Face = new("Segoe UI, Roboto, Helvetica Neue, Arial, sans-serif");

    private static readonly Dictionary<string, IBrush> Colors = new(StringComparer.Ordinal);

    public static IBrush Bookmark(string type)
    {
        var color = BookmarkModel.Color(type);
        if (!Colors.TryGetValue(color, out var brush))
            Colors[color] = brush = Brush.Parse(color);
        return brush;
    }

    public static FormattedText Text(string text, double size, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush);
}

// FullSessionBar.tsx: the whole recording, its bookmark ticks and the zoomed window's bracket.
// Pressing seeks; a drag scrubs on keyframes and lands exactly where it is let go.
internal sealed class FullSessionBar : Control
{
    private const double BarHeight = 6;
    private const double TickHitPx = 4;
    private bool _scrubbing;

    public FullSessionBar()
    {
        Height = 16;
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = false;
    }

    public double Duration { get; set; }

    public double CurrentTime { get; set; }

    public IReadOnlyList<BookmarkItem> Bookmarks { get; set; } = [];

    public TimelineWindow? Window { get; set; }

    public event Action<double, bool>? SeekRequested;

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var top = (Bounds.Height - BarHeight) / 2;
        context.DrawRectangle(TimelinePaint.Track, null, new Rect(0, top, width, BarHeight), 3, 3);
        var play = Fraction(CurrentTime);
        if (play > 0)
            context.DrawRectangle(TimelinePaint.Accent, null, new Rect(0, top, width * play, BarHeight), 3, 3);
        foreach (var bookmark in Bookmarks)
            context.FillRectangle(TimelinePaint.Bookmark(bookmark.Type), new Rect(Fraction(bookmark.Time) * width - 1, top + 1, 2, BarHeight - 2), 1);
        if (Window is { } window && Duration > 0)
        {
            var start = Fraction(window.Start) * width;
            var end = Fraction(window.Start + window.Seconds) * width;
            using (context.PushOpacity(0.5))
                context.DrawRectangle(null, new Pen(TimelinePaint.MutedStrong, 1), new Rect(start, top - 2, Math.Max(0, end - start), BarHeight + 4), 4, 4);
        }
        context.FillRectangle(TimelinePaint.Accent, new Rect(play * width - 1, top, 2, BarHeight), 1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var x = e.GetPosition(this).X;
        if (TickAt(x) is { } bookmark)
        {
            SeekRequested?.Invoke(bookmark.Time, true);
            e.Handled = true;
            return;
        }
        _scrubbing = true;
        e.Pointer.Capture(this);
        SeekRequested?.Invoke(TimeAt(x), false);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var x = e.GetPosition(this).X;
        if (_scrubbing)
        {
            SeekRequested?.Invoke(TimeAt(x), false);
            return;
        }
        ToolTip.SetTip(this, TickAt(x) is { } bookmark
            ? $"{BookmarkModel.KindLabel(bookmark.Type)} at {TimelineModel.FormatTime(bookmark.Time)}"
            : null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_scrubbing)
            return;
        _scrubbing = false;
        e.Pointer.Capture(null);
        SeekRequested?.Invoke(TimeAt(e.GetPosition(this).X), true);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _scrubbing = false;
    }

    private double Fraction(double time) => Duration > 0 ? TimelineModel.Clamp(time / Duration, 0, 1) : 0;

    private double TimeAt(double x) => TimelineModel.PositionToTime(x, 0, Bounds.Width, 0, Duration);

    private BookmarkItem? TickAt(double x)
    {
        BookmarkItem? best = null;
        var bestDistance = TickHitPx;
        foreach (var bookmark in Bookmarks)
        {
            var distance = Math.Abs(Fraction(bookmark.Time) * Bounds.Width - x);
            if (distance <= bestDistance)
            {
                best = bookmark;
                bestDistance = distance;
            }
        }
        return best;
    }
}

// ZoomedTimeline.tsx: the window around the playhead with its ruler, bookmarks, marked segments
// and the pending clip start. Wheel zooms around the pointer, a drag pans, a click seeks,
// Shift+click moves the window there; segments are dragged whole or by an edge.
internal sealed class ZoomedTimeline : Control
{
    private const double RulerHeight = 16;
    private const double Gap = 4;
    private const double TrackHeight = 44;
    private const double ScaleHeight = 14;
    private const double BookmarkSize = 12;
    private const double HandleWidth = 8;
    private const double DragSlopPx = 3;

    private PanDrag? _pan;
    private RegionDrag? _regionDrag;

    public ZoomedTimeline()
    {
        Height = RulerHeight + Gap + TrackHeight + Gap + ScaleHeight;
        Focusable = false;
        ClipToBounds = true;
    }

    private enum RegionDragMode
    {
        Move,
        Start,
        End,
    }

    public double Duration { get; set; }

    public double CurrentTime { get; set; }

    public TimelineWindow Window { get; set; }

    public IReadOnlyList<BookmarkItem> Bookmarks { get; set; } = [];

    public IReadOnlyList<TimelineRegion> Regions { get; set; } = [];

    public string? SelectedRegionId { get; set; }

    public double? MarkInTime { get; set; }

    public event Action<double, bool>? SeekRequested;

    public event Action<TimelineWindow>? WindowChanged;

    public event Action<TimelineRegion>? RegionSelected;

    public event Action<string, double, double>? RegionChanged;

    private double TrackTop => RulerHeight + Gap;

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var window = Window;

        foreach (var tick in TimelineModel.RulerTicks(window))
        {
            var text = TimelinePaint.Text(TimelineModel.FormatTime(tick), 10, TimelinePaint.Content);
            var x = X(tick) - text.Width / 2;
            context.DrawText(text, new Point(Math.Clamp(x, 0, Math.Max(0, width - text.Width)), 0));
        }

        var track = new Rect(0, TrackTop, width, TrackHeight);
        using (context.PushClip(new RoundedRect(track, 4)))
        {
            context.FillRectangle(TimelinePaint.Track, track);

            foreach (var region in Regions)
            {
                var left = X(region.Start);
                var rect = new Rect(left, TrackTop, Math.Max(0, X(region.End) - left), TrackHeight);
                var selected = region.Id == SelectedRegionId;
                var dragging = _regionDrag is { Moved: true } drag && drag.Origin.Id == region.Id;
                context.DrawRectangle(selected ? TimelinePaint.AccentSelected : TimelinePaint.AccentSoft,
                    new Pen(selected || dragging ? TimelinePaint.Accent : TimelinePaint.AccentLine, 1), rect.Deflate(0.5), 4, 4);
                using (context.PushOpacity(selected ? 1 : 0.75))
                {
                    context.FillRectangle(TimelinePaint.Accent, new Rect(rect.Left + 3, rect.Top + 3, 2, rect.Height - 6), 1);
                    context.FillRectangle(TimelinePaint.Accent, new Rect(rect.Right - 5, rect.Top + 3, 2, rect.Height - 6), 1);
                }
            }

            if (MarkInTime is { } markIn && markIn >= window.Start && markIn <= window.Start + window.Seconds)
            {
                using (context.PushOpacity(0.9))
                    context.FillRectangle(TimelinePaint.Info, new Rect(X(markIn) - 1, TrackTop, 2, TrackHeight));
            }

            foreach (var bookmark in Bookmarks)
            {
                if (!InWindow(bookmark))
                    continue;
                context.DrawEllipse(TimelinePaint.Bookmark(bookmark.Type), null,
                    new Rect(X(bookmark.Time) - BookmarkSize / 2, TrackTop + 6, BookmarkSize, BookmarkSize));
            }

            context.FillRectangle(TimelinePaint.Accent, new Rect(X(CurrentTime) - 1, TrackTop, 2, TrackHeight), 1);
        }

        if (window.Seconds < Duration - 0.01)
        {
            var top = TrackTop + TrackHeight + Gap;
            var start = TimelinePaint.Text(TimelineModel.FormatTime(window.Start), 11, TimelinePaint.Muted);
            var end = TimelinePaint.Text(TimelineModel.FormatTime(Math.Min(window.Start + window.Seconds, Duration)), 11, TimelinePaint.Muted);
            context.DrawText(start, new Point(0, top));
            context.DrawText(end, new Point(width - end.Width, top));
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y == 0)
            return;
        e.Handled = true;
        var x = e.GetPosition(this).X;
        var window = Window;
        var focus = TimeAt(x);
        var seconds = Math.Min(Duration, Math.Max(1, window.Seconds * (e.Delta.Y < 0 ? 1.25 : 0.8)));
        var start = Math.Max(0, focus - x / Math.Max(1, Bounds.Width) * seconds);
        WindowChanged?.Invoke(new TimelineWindow(start, seconds));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
            return;
        var position = point.Position;
        e.Handled = true;

        if (OnTrack(position.Y) && BookmarkAt(position) is { } bookmark)
        {
            SeekRequested?.Invoke(bookmark.Time, true);
            return;
        }

        if (OnTrack(position.Y) && RegionAt(position.X) is { } hit)
        {
            _regionDrag = new RegionDrag(hit.Region, hit.Mode, position.X);
            e.Pointer.Capture(this);
            return;
        }

        if ((e.KeyModifiers & KeyModifiers.Shift) != 0)
        {
            WindowChanged?.Invoke(new TimelineWindow(Math.Max(0, TimeAt(position.X)), Window.Seconds));
            return;
        }

        _pan = new PanDrag(position.X);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var position = e.GetPosition(this);
        if (_regionDrag is { } drag)
        {
            if (!drag.Moved)
            {
                if (Math.Abs(position.X - drag.OriginX) <= DragSlopPx)
                    return;
                drag.Moved = true;
            }
            var next = drag.Mode switch
            {
                RegionDragMode.Move => ClipModel.MoveRegionBy(drag.Origin, (position.X - drag.OriginX) * SecondsPerPixel, Duration),
                RegionDragMode.Start => ClipModel.ResizeRegionStart(drag.Origin, TimeAt(position.X), Duration),
                _ => ClipModel.ResizeRegionEnd(drag.Origin, TimeAt(position.X), Duration),
            };
            RegionChanged?.Invoke(drag.Origin.Id, next.Start, next.End);
            return;
        }

        if (_pan is { } pan)
        {
            if (!pan.Dragging)
                pan.Dragging = Math.Abs(position.X - pan.LastX) > DragSlopPx;
            if (pan.Dragging)
                WindowChanged?.Invoke(TimelineModel.Pan(Window, -(position.X - pan.LastX) * SecondsPerPixel, Duration));
            pan.LastX = position.X;
            return;
        }

        Cursor = OnTrack(position.Y) && BookmarkAt(position) is not null ? new Cursor(StandardCursorType.Hand)
            : OnTrack(position.Y) && RegionAt(position.X) is { } hit
                ? new Cursor(hit.Mode == RegionDragMode.Move ? StandardCursorType.SizeAll : StandardCursorType.SizeWestEast)
                : Cursor.Default;
        ToolTip.SetTip(this, OnTrack(position.Y) && BookmarkAt(position) is { } bookmark
            ? BookmarkModel.BubbleText(bookmark)
            : OnTrack(position.Y) && RegionAt(position.X) is not null
                ? "Drag to move the clip · drag an edge to trim it · click to loop it"
                : null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var x = e.GetPosition(this).X;
        if (_regionDrag is { } drag)
        {
            _regionDrag = null;
            e.Pointer.Capture(null);
            if (!drag.Moved)
                RegionSelected?.Invoke(drag.Origin);
            InvalidateVisual();
            return;
        }
        if (_pan is { } pan)
        {
            _pan = null;
            e.Pointer.Capture(null);
            if (!pan.Dragging)
                SeekRequested?.Invoke(TimeAt(x), true);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pan = null;
        _regionDrag = null;
    }

    private double SecondsPerPixel => Bounds.Width > 0 ? Window.Seconds / Bounds.Width : 0;

    private double X(double time) => TimelineModel.TimeToPosition(time, 0, Bounds.Width, Window.Start, Window.Seconds);

    private double TimeAt(double x) => TimelineModel.PositionToTime(x, 0, Bounds.Width, Window.Start, Window.Seconds);

    private bool OnTrack(double y) => y >= TrackTop && y <= TrackTop + TrackHeight;

    private bool InWindow(BookmarkItem bookmark) =>
        bookmark.Time >= Window.Start && bookmark.Time <= Window.Start + Window.Seconds;

    private BookmarkItem? BookmarkAt(Point position)
    {
        if (position.Y < TrackTop + 6 - 2 || position.Y > TrackTop + 6 + BookmarkSize + 2)
            return null;
        BookmarkItem? best = null;
        var bestDistance = BookmarkSize / 2 + 1;
        foreach (var bookmark in Bookmarks)
        {
            if (!InWindow(bookmark))
                continue;
            var distance = Math.Abs(X(bookmark.Time) - position.X);
            if (distance <= bestDistance)
            {
                best = bookmark;
                bestDistance = distance;
            }
        }
        return best;
    }

    // The last region drawn wins, as the topmost button does in the web timeline.
    private (TimelineRegion Region, RegionDragMode Mode)? RegionAt(double x)
    {
        for (var i = Regions.Count - 1; i >= 0; i--)
        {
            var region = Regions[i];
            var left = X(region.Start);
            var right = X(region.End);
            if (x < left || x > right)
                continue;
            var mode = x <= left + HandleWidth ? RegionDragMode.Start
                : x >= right - HandleWidth ? RegionDragMode.End
                : RegionDragMode.Move;
            return (region, mode);
        }
        return null;
    }

    private sealed class PanDrag(double lastX)
    {
        public double LastX { get; set; } = lastX;

        public bool Dragging { get; set; }
    }

    private sealed class RegionDrag(TimelineRegion origin, RegionDragMode mode, double originX)
    {
        public TimelineRegion Origin { get; } = origin;

        public RegionDragMode Mode { get; } = mode;

        public double OriginX { get; } = originX;

        public bool Moved { get; set; }
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;

namespace Tript.Desktop.Player.Model;

// The visible span of the zoomed timeline.
internal readonly record struct TimelineWindow(double Start, double Seconds);

// Mirrors the removed React UI's src/components/player/timelineModel.ts.
internal static class TimelineModel
{
    public const double MinWindowSeconds = 1;

    private static readonly double[] TickIntervals = [0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];

    public static double Clamp(double x, double lo, double hi) => Math.Min(hi, Math.Max(lo, x));

    public static TimelineWindow Zoom(double focus, double seconds, double duration)
    {
        var d = Math.Max(0, duration);
        if (d <= 0)
            return new TimelineWindow(0, 0);
        var s = Clamp(seconds, MinWindowSeconds, d);
        var start = Clamp(focus, 0, d) - s / 2;
        if (start < 0)
            start = 0;
        if (start + s > d)
            start = Math.Max(0, d - s);
        return new TimelineWindow(start, s);
    }

    public static TimelineWindow ClampWindow(TimelineWindow window, double duration)
    {
        var d = Math.Max(0, duration);
        if (d <= 0)
            return window;
        var seconds = Clamp(window.Seconds, MinWindowSeconds, d);
        var maxStart = Math.Max(0, d - seconds);
        return new TimelineWindow(Clamp(window.Start, 0, maxStart), seconds);
    }

    public static TimelineWindow Pan(TimelineWindow window, double deltaSeconds, double duration)
    {
        var d = Math.Max(0, duration);
        if (d <= 0)
            return window;
        var seconds = Clamp(window.Seconds, MinWindowSeconds, d);
        var maxStart = Math.Max(0, d - seconds);
        return new TimelineWindow(Clamp(window.Start + deltaSeconds, 0, maxStart), seconds);
    }

    public static double PositionToTime(double x, double left, double width, double start, double seconds)
    {
        if (width <= 0)
            return start;
        var fraction = Clamp(x - left, 0, width) / width;
        return start + fraction * seconds;
    }

    public static double TimeToPosition(double time, double left, double width, double start, double seconds) =>
        seconds <= 0 ? left : left + (time - start) / seconds * width;

    public static string FormatTime(double seconds)
    {
        var s = double.IsFinite(seconds) ? (long)Math.Max(0, Math.Floor(seconds)) : 0;
        var h = s / 3600;
        var m = s % 3600 / 60;
        var sec = s % 60;
        return h > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{sec:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{m}:{sec:00}");
    }

    public static double NiceTickInterval(double windowSeconds)
    {
        var target = windowSeconds / 6;
        foreach (var interval in TickIntervals)
        {
            if (interval >= target)
                return interval;
        }
        return 3600;
    }

    public static IReadOnlyList<double> RulerTicks(TimelineWindow window)
    {
        var interval = NiceTickInterval(window.Seconds);
        var ticks = new List<double>();
        if (interval <= 0 || !double.IsFinite(window.Start) || !double.IsFinite(window.Seconds))
            return ticks;
        for (var t = Math.Ceiling(window.Start / interval) * interval; t <= window.Start + window.Seconds; t += interval)
            ticks.Add(t);
        return ticks;
    }
}

// useTimelineWindow.ts: fully zoomed out until the user zooms or pans; after that the window keeps
// its size and follows the playhead.
internal sealed class TimelineWindowState
{
    private string? _item;
    private bool _adjusted;

    public TimelineWindow Window { get; private set; }

    public void Reset(string? item, double duration)
    {
        _item = item;
        _adjusted = false;
        Window = TimelineModel.Zoom(0, duration, duration);
    }

    // Called whenever the playhead or the duration changes.
    public void Follow(string? item, double currentTime, double duration)
    {
        if (!string.Equals(item, _item, StringComparison.Ordinal))
        {
            Reset(item, duration);
            return;
        }
        Window = _adjusted
            ? TimelineModel.Zoom(currentTime, Window.Seconds, duration)
            : TimelineModel.Zoom(0, duration, duration);
    }

    public void Adjust(TimelineWindow next)
    {
        _adjusted = true;
        Window = next;
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
namespace Tript.Desktop.Training;

internal readonly record struct TrainingPoint(double X, double Y);

internal sealed record TrainingRegion(double X, double Y, double Width, double Height);

// trainingCoordinates.ts: normalised (0..1) boxes drawn, moved and resized over a frame.
internal static class TrainingCoordinates
{
    public static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));

    public static TrainingPoint Normalized(double x, double y, double width, double height) =>
        new(Clamp(x / width, 0, 1), Clamp(y / height, 0, 1));

    public static TrainingLabel BoxFromPoints(TrainingPoint start, TrainingPoint end, int classId)
    {
        var left = Math.Min(start.X, end.X);
        var top = Math.Min(start.Y, end.Y);
        var right = Math.Max(start.X, end.X);
        var bottom = Math.Max(start.Y, end.Y);
        return new TrainingLabel(classId, (left + right) / 2, (top + bottom) / 2, right - left, bottom - top);
    }

    public static TrainingLabel MoveBox(TrainingLabel box, TrainingPoint delta)
    {
        var halfWidth = box.Width / 2;
        var halfHeight = box.Height / 2;
        return box with
        {
            CenterX = Clamp(box.CenterX + delta.X, halfWidth, 1 - halfWidth),
            CenterY = Clamp(box.CenterY + delta.Y, halfHeight, 1 - halfHeight),
        };
    }

    public static TrainingLabel ResizeBottomRight(TrainingLabel box, TrainingPoint point)
    {
        var left = box.CenterX - box.Width / 2;
        var top = box.CenterY - box.Height / 2;
        var right = Clamp(point.X, left + 0.001, 1);
        var bottom = Clamp(point.Y, top + 0.001, 1);
        return box with { CenterX = (left + right) / 2, CenterY = (top + bottom) / 2, Width = right - left, Height = bottom - top };
    }

    public static TrainingRegion RegionFromPoints(TrainingPoint start, TrainingPoint end) =>
        new(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y), Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));

    public static TrainingRegion MoveRegion(TrainingRegion region, TrainingPoint delta) => region with
    {
        X = Clamp(region.X + delta.X, 0, 1 - region.Width),
        Y = Clamp(region.Y + delta.Y, 0, 1 - region.Height),
    };

    public static TrainingRegion ResizeRegionBottomRight(TrainingRegion region, TrainingPoint point)
    {
        var right = Clamp(point.X, region.X + 0.001, 1);
        var bottom = Clamp(point.Y, region.Y + 0.001, 1);
        return region with { Width = right - region.X, Height = bottom - region.Y };
    }
}

// trainingRegions.ts: an event's own screen region, or its group's, and whether a label sits inside it.
internal static class TrainingRegions
{
    public const double ContainmentEpsilon = 0.000001;

    public static TrainingRegion? FromValues(double? x, double? y, double? width, double? height)
    {
        if (x is not { } left || y is not { } top || width is not { } w || height is not { } h
            || !double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(w) || !double.IsFinite(h))
            return null;
        if (w <= 0 || h <= 0 || left < 0 || top < 0 || left + w > 1 || top + h > 1)
            return null;
        return new TrainingRegion(left, top, w, h);
    }

    public static TrainingRegion? FromTarget(TrainingEvent target) =>
        FromValues(target.ScreenRegionX, target.ScreenRegionY, target.ScreenRegionW, target.ScreenRegionH);

    public static TrainingRegion? FromTarget(TrainingRegionGroup target) =>
        FromValues(target.ScreenRegionX, target.ScreenRegionY, target.ScreenRegionW, target.ScreenRegionH);

    public static TrainingRegion? Effective(TrainingEvent trainingEvent, IReadOnlyList<TrainingRegionGroup> groups)
    {
        var group = trainingEvent.RegionGroupId is { } groupId ? groups.FirstOrDefault(candidate => candidate.Id == groupId) : null;
        return group is not null ? FromTarget(group) : FromTarget(trainingEvent);
    }

    public static bool IsLabelInside(TrainingLabel label, TrainingRegion? region)
    {
        if (!double.IsFinite(label.CenterX) || !double.IsFinite(label.CenterY) || !double.IsFinite(label.Width)
            || !double.IsFinite(label.Height) || label.Width <= 0 || label.Height <= 0)
            return false;
        var left = label.CenterX - label.Width / 2;
        var right = label.CenterX + label.Width / 2;
        var top = label.CenterY - label.Height / 2;
        var bottom = label.CenterY + label.Height / 2;
        if (left < 0 || top < 0 || right > 1 || bottom > 1)
            return false;
        if (region is null)
            return true;
        return left + ContainmentEpsilon >= region.X
            && top + ContainmentEpsilon >= region.Y
            && right <= region.X + region.Width + ContainmentEpsilon
            && bottom <= region.Y + region.Height + ContainmentEpsilon;
    }

    public static bool IsLabelInsideEffective(TrainingLabel label, IReadOnlyList<TrainingEvent> events,
        IReadOnlyList<TrainingRegionGroup> groups)
    {
        var trainingEvent = events.FirstOrDefault(candidate => candidate.ClassId == label.ClassId);
        if (trainingEvent is null
            || (trainingEvent.RegionGroupId is { } groupId && !groups.Any(group => group.Id == groupId)))
            return false;
        return IsLabelInside(label, Effective(trainingEvent, groups));
    }

    public static TrainingRegionGroup NewGroup(IReadOnlyList<TrainingRegionGroup> groups, string name) => new()
    {
        Id = groups.Select(group => group.Id).Append(0).Max() + 1,
        Name = name,
    };
}
#endif

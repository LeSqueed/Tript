// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Training;

namespace Tript.Desktop.ViewModels.Training;

internal sealed record RegionBox(double CenterX, double CenterY, double Width, double Height);

// TrainingRegionEditor.tsx: draw, move or resize (eight handles) one normalised region over a frame.
internal sealed partial class TrainingRegionEditorViewModel : ViewModelBase
{
    public static readonly string[] Handles = ["nw", "n", "ne", "e", "se", "s", "sw", "w"];

    private readonly Action<TrainingRegion?> _onSave;
    private readonly Action _onCancel;
    private Gesture? _gesture;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    private RegionBox? _region;

    [ObservableProperty]
    private string? _backgroundImage;

    private abstract record Gesture(RegionBox? Restore);

    private sealed record DrawGesture(TrainingPoint Start, RegionBox? Original) : Gesture(Original);

    private sealed record MoveGesture(TrainingPoint Start, RegionBox Original) : Gesture(Original);

    private sealed record ResizeGesture(RegionBox Original, string Handle) : Gesture(Original);

    public TrainingRegionEditorViewModel(string name, bool isGroup, TrainingRegion? region, string? backgroundImage,
        int? imageWidth, int? imageHeight, Action<TrainingRegion?> onSave, Action onCancel)
    {
        Name = name;
        IsGroup = isGroup;
        _region = region is null ? null : new RegionBox(region.X + region.Width / 2, region.Y + region.Height / 2, region.Width, region.Height);
        _backgroundImage = backgroundImage;
        ImageWidth = imageWidth ?? 16;
        ImageHeight = imageHeight ?? 9;
        _onSave = onSave;
        _onCancel = onCancel;
    }

    public string Name { get; }

    public bool IsGroup { get; }

    public int ImageWidth { get; }

    public int ImageHeight { get; }

    public string Explanation => IsGroup
        ? "Draw the part of the screen this group should use. All group members share this region."
        : "Draw the part of the screen this event should use. Coordinates are saved normalized to the full frame.";

    public static TrainingEvent WithRegion(TrainingEvent target, TrainingRegion? region) => target with
    {
        ScreenRegionX = region?.X,
        ScreenRegionY = region?.Y,
        ScreenRegionW = region?.Width,
        ScreenRegionH = region?.Height,
    };

    public static TrainingRegionGroup WithRegion(TrainingRegionGroup target, TrainingRegion? region) => target with
    {
        ScreenRegionX = region?.X,
        ScreenRegionY = region?.Y,
        ScreenRegionW = region?.Width,
        ScreenRegionH = region?.Height,
    };

    public static RegionBox ResizeRegion(RegionBox box, TrainingPoint point, string handle)
    {
        var left = box.CenterX - box.Width / 2;
        var right = box.CenterX + box.Width / 2;
        var top = box.CenterY - box.Height / 2;
        var bottom = box.CenterY + box.Height / 2;
        if (handle.Contains('w', StringComparison.Ordinal))
            left = Math.Min(point.X, right - 0.001);
        if (handle.Contains('e', StringComparison.Ordinal))
            right = Math.Max(point.X, left + 0.001);
        if (handle.Contains('n', StringComparison.Ordinal))
            top = Math.Min(point.Y, bottom - 0.001);
        if (handle.Contains('s', StringComparison.Ordinal))
            bottom = Math.Max(point.Y, top + 0.001);
        left = Math.Max(0, left);
        top = Math.Max(0, top);
        right = Math.Min(1, right);
        bottom = Math.Min(1, bottom);
        return new RegionBox((left + right) / 2, (top + bottom) / 2, right - left, bottom - top);
    }

    public void BeginDraw(TrainingPoint point)
    {
        _gesture = new DrawGesture(point, Region);
        Region = new RegionBox(point.X, point.Y, 0, 0);
    }

    public void BeginMove(TrainingPoint point)
    {
        if (Region is not { } region)
            return;
        _gesture = new MoveGesture(point, region);
    }

    public void BeginResize(string handle)
    {
        if (Region is not { } region)
            return;
        _gesture = new ResizeGesture(region, handle);
    }

    public void UpdateGesture(TrainingPoint point)
    {
        switch (_gesture)
        {
            case DrawGesture draw:
                var box = TrainingCoordinates.BoxFromPoints(draw.Start, point, 0);
                Region = new RegionBox(box.CenterX, box.CenterY, box.Width, box.Height);
                break;
            case MoveGesture move:
                var moved = TrainingCoordinates.MoveBox(
                    new TrainingLabel(0, move.Original.CenterX, move.Original.CenterY, move.Original.Width, move.Original.Height),
                    new TrainingPoint(point.X - move.Start.X, point.Y - move.Start.Y));
                Region = new RegionBox(moved.CenterX, moved.CenterY, moved.Width, moved.Height);
                break;
            case ResizeGesture resize:
                Region = ResizeRegion(resize.Original, point, resize.Handle);
                break;
        }
    }

    public void FinishGesture()
    {
        if (_gesture is DrawGesture draw && (Region is null || Region.Width <= 0.001 || Region.Height <= 0.001))
            Region = draw.Original;
        _gesture = null;
    }

    public void CancelGesture()
    {
        if (_gesture is { } gesture)
            Region = gesture.Restore;
        _gesture = null;
    }

    private bool CanClear() => Region is not null;

    [RelayCommand(CanExecute = nameof(CanClear))]
    public void Clear() => Region = null;

    [RelayCommand]
    public void Cancel() => _onCancel();

    [RelayCommand]
    public void Save() => _onSave(Region is { } region
        ? new TrainingRegion(region.CenterX - region.Width / 2, region.CenterY - region.Height / 2, region.Width, region.Height)
        : null);
}
#endif

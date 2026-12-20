// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tript.Desktop.Training;
using Tript.Desktop.ViewModels.Training;

namespace Tript.Desktop.Views.Training;

// Shared pointer plumbing for the two frame canvases: normalised points, capture, and redraw on change.
internal abstract class FrameCanvas<TViewModel> : Control where TViewModel : class, INotifyPropertyChanged
{
    private TViewModel? _viewModel;
    private bool _gesture;

    protected FrameCanvas()
    {
        ClipToBounds = false;
        Focusable = false;
    }

    protected TViewModel? ViewModel => _viewModel;

    protected abstract int ImageWidth { get; }

    protected abstract int ImageHeight { get; }

    protected Bitmap? Image { get; private set; }

    protected abstract string? ImageData { get; }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnChanged;
        _viewModel = DataContext as TViewModel;
        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnChanged;
        Image = TrainingImages.TryDecode(ImageData);
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        Image = TrainingImages.TryDecode(ImageData);
        InvalidateVisual();
    }

    protected double Aspect => ImageWidth > 0 && ImageHeight > 0 ? (double)ImageWidth / ImageHeight : 16.0 / 9;

    protected Rect Box(double x, double y, double width, double height) =>
        new(x * Bounds.Width, y * Bounds.Height, width * Bounds.Width, height * Bounds.Height);

    protected TrainingPoint Normalised(PointerEventArgs e)
    {
        var position = e.GetPosition(this);
        return new TrainingPoint(
            Bounds.Width > 0 ? Math.Clamp(position.X / Bounds.Width, 0, 1) : 0,
            Bounds.Height > 0 ? Math.Clamp(position.Y / Bounds.Height, 0, 1) : 0);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_viewModel is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (Begin(e.GetPosition(this), Normalised(e)))
        {
            _gesture = true;
            e.Pointer.Capture(this);
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_gesture)
            Update(Normalised(e));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_gesture)
            return;
        _gesture = false;
        e.Pointer.Capture(null);
        Finish();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_gesture)
            return;
        _gesture = false;
        Cancel();
    }

    // Starts a gesture; false when the press was handled without one (a caption click).
    protected abstract bool Begin(Point position, TrainingPoint point);

    protected abstract void Update(TrainingPoint point);

    protected abstract void Finish();

    protected abstract void Cancel();

    protected static bool Near(Point position, Point target, double radius) =>
        Math.Abs(position.X - target.X) <= radius && Math.Abs(position.Y - target.Y) <= radius;
}

// TrainingRegionEditor's .training-region-canvas: frame at its own aspect ratio, one box, eight handles.
internal sealed class RegionCanvas : FrameCanvas<TrainingRegionEditorViewModel>
{
    private const double HandleSize = 11;

    protected override int ImageWidth => ViewModel?.ImageWidth ?? 0;

    protected override int ImageHeight => ViewModel?.ImageHeight ?? 0;

    protected override string? ImageData => ViewModel?.BackgroundImage;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 880 : availableSize.Width;
        var height = width / Aspect;
        if (!double.IsInfinity(availableSize.Height) && height > availableSize.Height)
        {
            height = availableSize.Height;
            width = height * Aspect;
        }
        return new Size(width, height);
    }

    private Rect? RegionRect => ViewModel?.Region is { } region
        ? Box(region.CenterX - region.Width / 2, region.CenterY - region.Height / 2, region.Width, region.Height)
        : null;

    private static Point HandlePoint(Rect rect, string handle) => handle switch
    {
        "nw" => rect.TopLeft,
        "n" => new Point(rect.Center.X, rect.Top),
        "ne" => rect.TopRight,
        "e" => new Point(rect.Right, rect.Center.Y),
        "se" => rect.BottomRight,
        "s" => new Point(rect.Center.X, rect.Bottom),
        "sw" => rect.BottomLeft,
        _ => new Point(rect.Left, rect.Center.Y),
    };

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        // repeating-conic-gradient(#1a1d25 0 25%, #11131a 0 50%) at 16px.
        context.FillRectangle(new SolidColorBrush(Color.Parse("#11131a")), bounds);
        var light = new SolidColorBrush(Color.Parse("#1a1d25"));
        for (var y = 0.0; y < bounds.Height; y += 16)
        for (var x = 0.0; x < bounds.Width; x += 16)
        {
            context.FillRectangle(light, new Rect(x, y, 8, 8).Intersect(bounds));
            context.FillRectangle(light, new Rect(x + 8, y + 8, 8, 8).Intersect(bounds));
        }
        if (Image is { } image)
            context.DrawImage(image, Fit(image.Size, bounds));
        if (RegionRect is not { } rect)
            return;
        var accent = new SolidColorBrush(TrainingBrushes.Accent);
        context.DrawRectangle(TrainingBrushes.Fill(TrainingBrushes.Accent, 0x1F), new Pen(accent, 2), rect.Deflate(1));
        foreach (var handle in TrainingRegionEditorViewModel.Handles)
        {
            var point = HandlePoint(rect, handle);
            context.DrawRectangle(new SolidColorBrush(TrainingBrushes.Panel), new Pen(accent, 2),
                new Rect(point.X - HandleSize / 2, point.Y - HandleSize / 2, HandleSize, HandleSize));
        }
    }

    private static Rect Fit(Size image, Rect bounds)
    {
        var scale = Math.Min(bounds.Width / image.Width, bounds.Height / image.Height);
        var size = new Size(image.Width * scale, image.Height * scale);
        return new Rect(bounds.X + (bounds.Width - size.Width) / 2, bounds.Y + (bounds.Height - size.Height) / 2, size.Width, size.Height);
    }

    protected override bool Begin(Point position, TrainingPoint point)
    {
        if (ViewModel is not { } editor)
            return false;
        if (RegionRect is { } rect)
        {
            foreach (var handle in TrainingRegionEditorViewModel.Handles)
            {
                if (Near(position, HandlePoint(rect, handle), HandleSize / 2 + 2))
                {
                    editor.BeginResize(handle);
                    return true;
                }
            }
            if (rect.Contains(position))
            {
                editor.BeginMove(point);
                return true;
            }
        }
        editor.BeginDraw(point);
        return true;
    }

    protected override void Update(TrainingPoint point) => ViewModel?.UpdateGesture(point);

    protected override void Finish() => ViewModel?.FinishGesture();

    protected override void Cancel() => ViewModel?.CancelGesture();
}

// TrainingSampleEditor's .training-editor-canvas: the frame with its labels, OCR regions and the
// active event's effective region.
internal sealed class SampleCanvas : FrameCanvas<TrainingSampleEditorViewModel>
{
    private const double HandleRadius = 5;
    private const double CaptionHeight = 22;

    protected override int ImageWidth => ViewModel?.ImageWidth ?? 0;

    protected override int ImageHeight => ViewModel?.ImageHeight ?? 0;

    protected override string? ImageData => ViewModel?.ImageData;

    // Fits the frame inside the stage (useCanvasSize), never past the 70rem canvas cap.
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 1120 : Math.Min(availableSize.Width, 1120);
        var height = width / Aspect;
        if (!double.IsInfinity(availableSize.Height) && height > availableSize.Height)
        {
            height = availableSize.Height;
            width = height * Aspect;
        }
        return new Size(Math.Max(0, width), Math.Max(0, height));
    }

    private Rect LabelRect(TrainingLabel label) =>
        Box(label.CenterX - label.Width / 2, label.CenterY - label.Height / 2, label.Width, label.Height);

    private Rect OcrRect(TrainingOcrRegion region) => Box(region.X, region.Y, region.Width, region.Height);

    private static Rect CaptionRect(Rect box, FormattedText text) =>
        new(box.Left - 2, box.Top - CaptionHeight - 2, Math.Min(text.Width + 10, 352), CaptionHeight);

    private string LabelCaption(int index, TrainingLabel label)
    {
        var editor = ViewModel!;
        var name = editor.EventName(label.ClassId);
        return editor.SuggestionConfidence.TryGetValue(index, out var confidence)
            ? string.Create(CultureInfo.InvariantCulture, $"{name} ({Math.Round(confidence * 100, MidpointRounding.AwayFromZero)}%)")
            : name;
    }

    private static string OcrCaption(TrainingOcrRegion region) => region.Text.Length > 0 ? region.Text : "Add text";

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Black, bounds);
        if (ViewModel is not { } editor)
            return;
        if (Image is { } image)
            context.DrawImage(image, bounds);
        if (editor.ActiveRegion is { } active)
        {
            var dashed = new Pen(new SolidColorBrush(TrainingBrushes.Warning), 2, new DashStyle([3, 2], 0));
            context.DrawRectangle(TrainingBrushes.Fill(TrainingBrushes.Warning, 0x14), dashed,
                Box(active.X, active.Y, active.Width, active.Height).Deflate(1));
        }
        var invalid = editor.InvalidLabelIndexes;
        // Invalid boxes draw last (z-index 2), so they stay visible over valid ones.
        var order = Enumerable.Range(0, editor.Labels.Count).OrderBy(index => invalid.Contains(index) ? 1 : 0);
        foreach (var index in order)
        {
            var label = editor.Labels[index];
            var rect = LabelRect(label);
            var suggested = editor.SuggestionConfidence.ContainsKey(index);
            var color = invalid.Contains(index) ? TrainingBrushes.Error
                : suggested ? TrainingBrushes.Warning
                : index == editor.SelectedIndex ? TrainingBrushes.Success
                : TrainingBrushes.Accent;
            var pen = new Pen(new SolidColorBrush(color), 2, suggested && !invalid.Contains(index) ? new DashStyle([3, 2], 0) : null);
            if (invalid.Contains(index))
                context.DrawRectangle(null, new Pen(TrainingBrushes.Fill(TrainingBrushes.Error, 0x40), 2), rect.Inflate(1));
            context.DrawRectangle(null, pen, rect.Deflate(1));
            var caption = TrainingBrushes.Caption(LabelCaption(index, label));
            var captionRect = CaptionRect(rect, caption);
            context.FillRectangle(new SolidColorBrush(invalid.Contains(index) ? TrainingBrushes.Error : TrainingBrushes.Success), captionRect);
            using (context.PushClip(captionRect))
                context.DrawText(caption, new Point(captionRect.X + 4, captionRect.Y + (CaptionHeight - caption.Height) / 2));
            DrawHandle(context, rect.BottomRight, TrainingBrushes.Success);
        }
        foreach (var region in editor.OcrRegions)
        {
            var rect = OcrRect(region);
            var accent = new SolidColorBrush(TrainingBrushes.Accent);
            context.DrawRectangle(TrainingBrushes.Fill(TrainingBrushes.Accent, 0x1F), new Pen(accent, 2), rect.Deflate(1), 4, 4);
            var caption = TrainingBrushes.Caption(OcrCaption(region));
            var captionRect = CaptionRect(rect, caption);
            context.FillRectangle(accent, captionRect);
            using (context.PushClip(captionRect))
                context.DrawText(caption, new Point(captionRect.X + 5, captionRect.Y + (CaptionHeight - caption.Height) / 2));
            DrawHandle(context, rect.BottomRight, TrainingBrushes.Success);
        }
    }

    private static void DrawHandle(DrawingContext context, Point center, Color color) =>
        context.DrawEllipse(new SolidColorBrush(TrainingBrushes.Panel), new Pen(new SolidColorBrush(color), 2), center, HandleRadius, HandleRadius);

    protected override bool Begin(Point position, TrainingPoint point)
    {
        if (ViewModel is not { } editor)
            return false;
        // OCR regions sit above labels (z-index 2): captions, then handles, then bodies.
        for (var index = editor.OcrRegions.Count - 1; index >= 0; index--)
        {
            var rect = OcrRect(editor.OcrRegions[index]);
            if (CaptionRect(rect, TrainingBrushes.Caption(OcrCaption(editor.OcrRegions[index]))).Contains(position))
            {
                editor.OpenOcrRegionText(index);
                return false;
            }
            if (Near(position, rect.BottomRight, HandleRadius + 2))
            {
                editor.BeginResizeOcr(index);
                return true;
            }
            if (rect.Contains(position))
            {
                editor.BeginMoveOcr(index, point);
                return true;
            }
        }
        for (var index = editor.Labels.Count - 1; index >= 0; index--)
        {
            var rect = LabelRect(editor.Labels[index]);
            if (Near(position, rect.BottomRight, HandleRadius + 2))
            {
                editor.BeginResize(index);
                return true;
            }
            if (rect.Contains(position))
            {
                editor.BeginMove(index, point);
                return true;
            }
        }
        editor.BeginDraw(point);
        return true;
    }

    protected override void Update(TrainingPoint point) => ViewModel?.UpdateGesture(point);

    protected override void Finish() => ViewModel?.FinishGesture();

    protected override void Cancel() => ViewModel?.CancelGesture();
}
#endif

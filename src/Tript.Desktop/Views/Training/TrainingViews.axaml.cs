// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tript.Desktop.ViewModels.Training;

namespace Tript.Desktop.Views.Training;

internal sealed partial class TrainingStyles : Avalonia.Styling.Styles
{
    public TrainingStyles() => Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(this);
}

// TrainingView.tsx; Escape closes the top-most layer (confirm, prompt, region, event, then the sample editor).
internal sealed partial class TrainingView : UserControl
{
    private TopLevel? _topLevel;

    public TrainingView() => InitializeComponent();

    // Listens on the window, not the page: a button that disables itself while saving drops focus
    // to nothing, and Escape must still close the open layer (useModalKeyboard listens on document).
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _topLevel?.RemoveHandler(KeyDownEvent, OnKeyDown);
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is TrainingViewModel training && training.Escape())
            e.Handled = true;
    }
}

internal sealed partial class TrainingEventEditorView : UserControl
{
    public TrainingEventEditorView() => InitializeComponent();

    // autoFocus on the name field.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is TrainingEventEditorViewModel)
            Dispatcher.UIThread.Post(() => NameBox.Focus());
    }
}

internal sealed partial class TrainingRegionEditorView : UserControl
{
    public TrainingRegionEditorView() => InitializeComponent();
}

internal sealed partial class TrainingSampleEditorView : UserControl
{
    private TopLevel? _topLevel;

    // Escape reaches the editor from the window even when no control has focus (the player hosts
    // it too, where the page's handler does not exist).
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        _topLevel?.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _topLevel?.RemoveHandler(KeyDownEvent, OnWindowKeyDown);
        _topLevel = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not TrainingSampleEditorViewModel editor)
            return;
        e.Handled = true;
        editor.Escape();
    }

    public TrainingSampleEditorView()
    {
        InitializeComponent();
        OcrDialog.DataContextChanged += (_, _) =>
        {
            if (OcrDialog.DataContext is OcrTextDraftViewModel)
                Dispatcher.UIThread.Post(() => OcrTextBox.Focus());
        };
    }
}

internal sealed partial class PromptDialogView : UserControl
{
    public PromptDialogView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is PromptDialogViewModel)
            Dispatcher.UIThread.Post(() =>
            {
                ValueBox.Focus();
                ValueBox.SelectAll();
            });
    }
}

// LoadingOverlay.tsx: nothing shows for the first 250 ms, so quick work does not flash a dialog.
internal sealed partial class LoadingOverlayView : UserControl
{
    private IDisposable? _delay;
    private IInputElement? _opener;

    public LoadingOverlayView() => InitializeComponent();

    // useModalKeyboard: focus moves into the dialog, Tab stays inside it (TabNavigation="Cycle"), and the
    // control that had focus gets it back when the overlay goes away.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _opener = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        Dispatcher.UIThread.Post(() => Backdrop.Focus(), DispatcherPriority.Loaded);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _delay?.Dispose();
        if (_opener is Visual opener && TopLevel.GetTopLevel(opener) is not null && opener is IInputElement input)
            input.Focus();
        _opener = null;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _delay?.Dispose();
        Backdrop.Opacity = 0;
        if (DataContext is not LoadingOverlayViewModel)
            return;
        _delay = DispatcherTimer.RunOnce(() => Backdrop.Opacity = 1, TimeSpan.FromMilliseconds(LoadingOverlayViewModel.DelayMs));
    }
}

// TrainingEventTree.tsx's drag and drop: press an event row (not one of its buttons), move, and release
// over a folder.
internal sealed partial class TrainingEventTreeView : UserControl
{
    private const double DragThreshold = 4;
    private TrainingTreeEventViewModel? _pressed;
    private Point _pressedAt;
    private bool _dragging;

    public TrainingEventTreeView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Bubble);
    }

    private TrainingEventTreeViewModel? Tree => DataContext as TrainingEventTreeViewModel;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _pressed = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is not Visual source)
            return;
        if (source.FindAncestorOfType<Button>(includeSelf: true) is { } button && !button.Classes.Contains("tree-main"))
            return;
        if (FindTagged(source, "event")?.DataContext is not TrainingTreeEventViewModel row)
            return;
        _pressed = row;
        _pressedAt = e.GetPosition(this);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_pressed is null || Tree is not { } tree)
            return;
        var position = e.GetPosition(this);
        if (!_dragging)
        {
            if (Math.Abs(position.X - _pressedAt.X) < DragThreshold && Math.Abs(position.Y - _pressedAt.Y) < DragThreshold)
                return;
            _dragging = true;
            tree.BeginDrag(_pressed.Event.Id);
            e.Pointer.Capture(this);
        }
        tree.DragOver(FolderAt(position));
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging || Tree is not { } tree)
        {
            _pressed = null;
            return;
        }
        var folder = FolderAt(e.GetPosition(this));
        _dragging = false;
        _pressed = null;
        e.Pointer.Capture(null);
        if (folder is not null)
            tree.Drop(folder);
        else
            tree.EndDrag();
        e.Handled = true;
    }

    private void EndDrag()
    {
        if (!_dragging)
            return;
        _dragging = false;
        _pressed = null;
        Tree?.EndDrag();
    }

    private TrainingFolderViewModel? FolderAt(Point position)
    {
        foreach (var border in this.GetVisualDescendants().OfType<Border>())
        {
            if (!Equals(border.Tag, "folder") || border.DataContext is not TrainingFolderViewModel folder)
                continue;
            var origin = border.TranslatePoint(new Point(0, 0), this);
            if (origin is { } topLeft && new Rect(topLeft, border.Bounds.Size).Contains(position))
                return folder;
        }
        return null;
    }

    private static Control? FindTagged(Visual source, string tag)
    {
        for (Visual? visual = source; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Control control && Equals(control.Tag, tag))
                return control;
        }
        return null;
    }
}
#endif

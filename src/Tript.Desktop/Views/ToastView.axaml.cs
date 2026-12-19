// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Styling;
using Tript.Desktop.Toasts;

namespace Tript.Desktop.Views;

// ui/toast/Toast.tsx: hovering or focusing holds the toast; the ring drains over its lifetime.
internal sealed partial class ToastView : UserControl
{
    private CancellationTokenSource? _ring;

    public ToastView()
    {
        InitializeComponent();
        PointerEntered += (_, _) => (DataContext as ToastViewModel)?.Hover(true);
        PointerExited += (_, _) => (DataContext as ToastViewModel)?.Hover(false);
        GotFocus += (_, _) => (DataContext as ToastViewModel)?.Hover(true);
        LostFocus += (_, _) =>
        {
            if (!IsKeyboardFocusWithin)
                (DataContext as ToastViewModel)?.Hover(false);
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        StartRing();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _ring?.Cancel();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (VisualRoot is not null)
            StartRing();
    }

    private void StartRing()
    {
        _ring?.Cancel();
        if (DataContext is not ToastViewModel { HasTimer: true } toast)
            return;
        _ring = new CancellationTokenSource();
        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(toast.Duration),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Arc.SweepAngleProperty, 360d) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Arc.SweepAngleProperty, 0d) } },
            },
        };
        _ = animation.RunAsync(Ring, _ring.Token);
    }
}

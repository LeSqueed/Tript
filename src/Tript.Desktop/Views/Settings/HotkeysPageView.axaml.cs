// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tript.Desktop.Settings;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.Views.Settings;

// HotkeyCaptureField's window-wide keydown listener while a field is recording.
internal sealed partial class HotkeysPageView : UserControl
{
    private TopLevel? _topLevel;

    public HotkeysPageView()
    {
        InitializeComponent();
    }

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
        if (DataContext is not HotkeysPageViewModel page
            || page.Bindings.FirstOrDefault(binding => binding.Recording) is not { } recording
            || HotkeyFormat.Code(e.PhysicalKey) is not { } code)
            return;
        var modifiers = e.KeyModifiers;
        e.Handled = recording.Capture(code, modifiers.HasFlag(KeyModifiers.Control), modifiers.HasFlag(KeyModifiers.Shift),
            modifiers.HasFlag(KeyModifiers.Alt), modifiers.HasFlag(KeyModifiers.Meta));
    }
}

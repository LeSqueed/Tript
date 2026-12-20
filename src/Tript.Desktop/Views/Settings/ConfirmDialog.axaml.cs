// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.Views.Settings;

// useModalKeyboard: Cancel takes focus when the dialog opens and Escape cancels.
internal sealed partial class ConfirmDialog : UserControl
{
    public ConfirmDialog()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is ConfirmDialogViewModel)
            Dispatcher.UIThread.Post(() => CancelButton.Focus());
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not ConfirmDialogViewModel dialog)
            return;
        e.Handled = true;
        dialog.Cancel();
    }
}

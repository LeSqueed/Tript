// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tript.Desktop.Library;

namespace Tript.Desktop.Views;

// useModalKeyboard: Cancel takes focus when the dialog opens and Escape cancels.
internal sealed partial class ConfirmDeleteDialog : UserControl
{
    public ConfirmDeleteDialog()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is DeleteConfirmationViewModel)
            Dispatcher.UIThread.Post(() => CancelButton.Focus());
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not DeleteConfirmationViewModel confirmation)
            return;
        e.Handled = true;
        confirmation.CancelCommand.Execute(null);
    }
}

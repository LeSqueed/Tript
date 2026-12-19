// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;

namespace Tript.Desktop.Views;

internal sealed partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnClosed(EventArgs e)
    {
        // Detaching the page tree first frees the player's mpv render context before its handle.
        Content = null;
        base.OnClosed(e);
    }
}

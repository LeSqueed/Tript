// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.ComponentModel;
using Avalonia.Controls;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Views;

internal sealed partial class MainWindow : Window
{
    private WindowState _restoreState = WindowState.Normal;

    public MainWindow() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel main)
            main.PropertyChanged += OnMainChanged;
    }

    // The player's fullscreen is the window's: the video host stays where it is and the chrome
    // around it collapses, since moving it would tear down its render context.
    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsFullscreen) || sender is not MainViewModel main)
            return;
        if (main.IsFullscreen && WindowState != WindowState.FullScreen)
        {
            _restoreState = WindowState;
            WindowState = WindowState.FullScreen;
        }
        else if (!main.IsFullscreen && WindowState == WindowState.FullScreen)
        {
            WindowState = _restoreState;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // Detaching the page tree first frees the player's mpv render context before its handle.
        Content = null;
        base.OnClosed(e);
    }
}

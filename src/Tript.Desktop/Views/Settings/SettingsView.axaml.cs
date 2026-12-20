// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.Views.Settings;

internal sealed partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        TabList.AddHandler(KeyDownEvent, OnTabKeyDown, RoutingStrategies.Tunnel);
    }

    // The tab list's arrow keys move to the next tab and focus it.
    private void OnTabKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SettingsViewModel settings)
            return;
        var direction = e.Key switch
        {
            Key.Down or Key.Right => 1,
            Key.Up or Key.Left => -1,
            _ => 0,
        };
        if (direction == 0)
            return;
        e.Handled = true;
        settings.MoveTab(direction);
        Dispatcher.UIThread.Post(() =>
        {
            var index = settings.Tabs.ToList().FindIndex(tab => tab.IsActive);
            if (TabList.ContainerFromIndex(index) is ContentPresenter { Child: Button button })
                button.Focus(NavigationMethod.Directional);
        });
    }
}

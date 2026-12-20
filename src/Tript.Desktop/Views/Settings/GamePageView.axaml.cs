// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.Views.Settings;

internal sealed partial class GamePageView : UserControl
{
    private GamePageViewModel? _page;

    public GamePageView()
    {
        InitializeComponent();
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_page is not null)
            _page.FocusRequested -= OnFocusRequested;
        _page = DataContext as GamePageViewModel;
        if (_page is not null)
            _page.FocusRequested += OnFocusRequested;
    }

    // The search field searches on Enter.
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _page?.Draft is { } draft)
        {
            e.Handled = true;
            draft.Search();
        }
    }

    private void OnFocusRequested(GameRowViewModel row) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_page is null)
                return;
            var index = _page.Rows.IndexOf(row);
            RowList.ContainerFromIndex(index)?.BringIntoView();
        }, DispatcherPriority.Loaded);
}

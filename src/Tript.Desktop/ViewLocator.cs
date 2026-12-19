// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Tript.Desktop.ViewModels;
using Tript.Desktop.Views;

namespace Tript.Desktop;

// Pages are picked by view-model type; an explicit table, so nothing depends on reflection.
internal sealed class ViewLocator : IDataTemplate
{
    public Control? Build(object? param) => param switch
    {
        LibraryViewModel => new LibraryView(),
        SessionsViewModel => new SessionsView(),
        SessionClipsViewModel => new SessionClipsView(),
        PlayerViewModel player => new PlayerView(player),
        PlaceholderViewModel => new PlaceholderView(),
        _ => new TextBlock { Text = $"No view for {param?.GetType().Name}" },
    };

    public bool Match(object? data) =>
        data is LibraryViewModel or SessionsViewModel or SessionClipsViewModel or PlayerViewModel or PlaceholderViewModel;
}

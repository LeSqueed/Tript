// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using CommunityToolkit.Mvvm.Input;
using Tript.App;

namespace Tript.Desktop.ViewModels;

internal sealed partial class PlayerViewModel(ContentItem item, string? localPath, Action back) : ViewModelBase
{
    public ContentItem Item { get; } = item;

    public string Title { get; } = ContentPresentation.Label(item);

    // Null when the item's path does not resolve inside the recording folder.
    public string? LocalPath { get; } = localPath;

    [RelayCommand]
    private void Back() => back();
}

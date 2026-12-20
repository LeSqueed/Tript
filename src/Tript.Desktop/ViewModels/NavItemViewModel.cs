// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Tript.Desktop.ViewModels;

internal sealed partial class NavItemViewModel(string title, string glyph, Action<NavItemViewModel> select) : ViewModelBase
{
    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isVisible = true;

    public string Title { get; } = title;

    // Key of a StreamGeometry resource in Themes/Icons.axaml.
    public string Glyph { get; } = glyph;

    [RelayCommand]
    private void Select() => select(this);
}

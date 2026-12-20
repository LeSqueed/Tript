// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Tript.Desktop.ViewModels;
using Tript.Desktop.ViewModels.Settings;
using Tript.Desktop.Views;
using Tript.Desktop.Views.Settings;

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
        StreamerViewModel => new StreamerView(),
        SettingsViewModel => new SettingsView(),
        GeneralPageViewModel => new GeneralPageView(),
        RecordingPageViewModel => new RecordingPageView(),
        HighlightsPageViewModel => new HighlightsPageView(),
        StoragePageViewModel => new StoragePageView(),
        AudioPageViewModel => new AudioPageView(),
        CapturePageViewModel => new CapturePageView(),
        GamePageViewModel => new GamePageView(),
        HotkeysPageViewModel => new HotkeysPageView(),
        _ => new TextBlock { Text = $"No view for {param?.GetType().Name}" },
    };

    public bool Match(object? data) =>
        data is LibraryViewModel or SessionsViewModel or SessionClipsViewModel or PlayerViewModel or PlaceholderViewModel
            or StreamerViewModel
            or SettingsViewModel or SettingsPageViewModel;
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Tript.Desktop.ViewModels;
using Tript.Desktop.Views;

namespace Tript.Desktop;

internal sealed partial class App : Application
{
    // Set by Program before the lifetime starts; null in the designer.
    internal static Func<MainViewModel>? CreateMainViewModel { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && CreateMainViewModel is { } create)
        {
            var viewModel = create();
            desktop.MainWindow = new MainWindow { DataContext = viewModel };
            viewModel.Connect();
        }

        base.OnFrameworkInitializationCompleted();
    }
}

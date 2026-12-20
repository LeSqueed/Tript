// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Serilog;
using Tript.Desktop.ViewModels;
using Tript.Desktop.ViewModels.Settings;
using Tript.Desktop.Views;
#if TRIPT_TRAINING
using Tript.Desktop.ViewModels.Training;
using Tript.Desktop.Views.Training;
#endif

namespace Tript.Desktop;

internal sealed partial class App : Application
{
    // Set by Program before the lifetime starts; null in the designer.
    internal static Func<MainViewModel>? CreateMainViewModel { get; set; }

    // Set by Program to take over window visibility and shutdown (tray, close rules, single instance).
    internal static Action<IClassicDesktopStyleApplicationLifetime, MainWindow, MainViewModel>? AttachShell { get; set; }

    public override void Initialize()
    {
        SelectField.Defer = action =>
        {
            if (Dispatcher.UIThread.CheckAccess())
                Dispatcher.UIThread.Post(action);
        };
        AvaloniaXamlLoader.Load(this);
#if TRIPT_TRAINING
        Styles.Add(new TrainingStyles());
        TrainingSampleCardViewModel.Decode = TrainingImages.TryDecode;
#endif
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && CreateMainViewModel is { } create)
        {
            // Logged and swallowed: an escaping UI exception would end the process and any recording with it.
            Dispatcher.UIThread.UnhandledException += (_, e) =>
            {
                Log.Error(e.Exception, "Tript.Desktop: unhandled exception on the UI thread");
                e.Handled = true;
            };

            var viewModel = create();
            var window = new MainWindow { DataContext = viewModel };
            if (AttachShell is { } attach)
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                attach(desktop, window, viewModel);
            }
            else
            {
                desktop.MainWindow = window;
            }
            viewModel.Connect();
            Shell.DevLaunch.StartAutoPlay(viewModel);
        }

        base.OnFrameworkInitializationCompleted();
    }
}

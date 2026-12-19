// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Serilog;
using Tript.App;
using Tript.Desktop.Backend;
using Tript.Desktop.Shots;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop;

internal static class Program
{
    internal const string ShotsArgument = "--shots";

    [STAThread]
    private static int Main(string[] args)
    {
        var shotsIndex = Array.IndexOf(args, ShotsArgument);
        if (shotsIndex >= 0)
        {
            if (shotsIndex + 1 >= args.Length)
            {
                Console.Error.WriteLine("Tript.Desktop: --shots needs an output directory.");
                return 2;
            }
            var rest = args.Where((_, index) => index != shotsIndex && index != shotsIndex + 1).ToArray();
            return ShotRunner.Run(args[shotsIndex + 1], rest);
        }

        // The native UI replaces the web one; --web-ui brings the servers back so the React UI can run
        // against the same host side by side.
        var options = AppOptions.Parse(args, Console.Error, webUiByDefault: false);
        if (options is null)
            return 2;

        AppLog.InstallCrashHandlers();
        try
        {
            return Run(options);
        }
        finally
        {
            AppLog.Shutdown();
        }
    }

    private static int Run(AppOptions options)
    {
        BackendHost backend;
        try
        {
            backend = BackendHost.Start(options);
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Tript.Desktop: the app host could not be built");
            return 1;
        }

        var exitCode = 1;
        try
        {
            App.CreateMainViewModel = () => new MainViewModel(new BackendClient(backend));
            exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime([]);
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Tript.Desktop: the window failed");
        }
        finally
        {
            if (!backend.Stop())
            {
                // Environment.Exit skips the finally that flushes the log.
                AppLog.Shutdown();
                Environment.Exit(1);
            }
        }
        return exitCode;
    }

    // Also the entry point the Avalonia previewer looks for.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}

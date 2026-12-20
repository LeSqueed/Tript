// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Serilog;
using Tript.App;
using Tript.Desktop.Backend;
using Tript.Desktop.Shell;
using Tript.Desktop.Shots;
using Tript.Desktop.ViewModels;
using Tript.ShellServices;

namespace Tript.Desktop;

internal static class Program
{
    internal const string ShotsArgument = "--shots";
    internal const string ExitArgument = "--exit";

    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(90);

    private static string AssetRoot => Path.Combine(AppContext.BaseDirectory, "assets");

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

        if (args.Contains(ExitArgument, StringComparer.Ordinal))
            return SingleInstance.RequestExit(ExitWait) ? 0 : ShellExitCodes.ExitRequestTimedOut;

        var identity = ShellIdentity.ForExecutable(Environment.ProcessPath,
            args.Contains(ShellIdentity.DevelopmentIdentityArgument, StringComparer.Ordinal));
        args = args.Where(argument => argument != ShellIdentity.DevelopmentIdentityArgument).ToArray();

        // The native UI replaces the web one; --web-ui brings the servers back so the React UI can run
        // against the same host side by side.
        var options = AppOptions.Parse(args, Console.Error, webUiByDefault: false);
        if (options is null)
            return 2;

        AppLog.InstallCrashHandlers();
        try
        {
            return Run(options, identity);
        }
        finally
        {
            AppLog.Shutdown();
        }
    }

    private static int Run(AppOptions options, ShellIdentity identity)
    {
        // Scoped by the executable path, so a development build never reaches the installed app.
        using var singleInstance = SingleInstance.TryAcquire();
        if (singleInstance is null)
            return 0;

        if (identity.OwnsStartMenuShortcut)
            WindowsAppIdentity.ApplyToCurrentProcess();

        // The dispatcher belongs to the thread that first touches it. The bridge posts from its reader
        // thread as soon as the host broadcasts, which can be before Avalonia starts, so claim it here.
        _ = Dispatcher.UIThread;

        BackendHost backend;
        try
        {
            backend = BackendHost.Start(options);
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Tript.Desktop: the app host could not be built");
            StartupFailureDialog.Report("Tript could not start.", exception.Message);
            return 1;
        }

        DesktopShell? shell = null;
        var exitCode = 1;
        try
        {
            App.CreateMainViewModel = () => new MainViewModel(new BackendClient(backend));
            App.AttachShell = (lifetime, window, viewModel) =>
            {
                shell = new DesktopShell(backend.Host, singleInstance, identity, lifetime, window, viewModel,
                    AssetRoot);
                shell.Start();
            };
            exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Tript.Desktop: the window failed");
            StartupFailureDialog.Report("Tript stopped unexpectedly.", exception.Message);
            exitCode = 1;
        }
        finally
        {
            shell?.Dispose();
            if (!backend.Stop())
            {
                // Environment.Exit skips the finally that flushes the log.
                AppLog.Shutdown();
                Environment.Exit(exitCode == ShellExitCodes.Restart ? ShellExitCodes.Restart : 1);
            }
        }
        return exitCode;
    }

    // Also the entry point the Avalonia previewer looks for.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // Matches StartupWMClass in packaging/linux/tript.desktop.in, which ties the window to its launcher.
            .With(new X11PlatformOptions { WmClass = "Tript" })
            .LogToTrace();
}

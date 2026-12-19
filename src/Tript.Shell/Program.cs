// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Serilog;
using Tript.App;
using Tript.ShellServices;

namespace Tript.Shell;

internal static class Program
{
    internal const string NavigateSettingsMessage = "tript:navigate:settings";
    internal const string ExitArgument = "--exit";

    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(90);

    private static readonly string UiAddress = $"http://localhost:{LocalPorts.Ui}/";
    private static readonly HttpClient UiClient = new()
    {
        Timeout = TimeSpan.FromSeconds(2),
    };

    [STAThread]
    private static int Main(string[] args)
    {
        if (IsExitRequest(args))
            return RequestExitOfRunningInstance();

        var options = AppOptions.Parse(args);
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
        using var singleInstance = SingleInstance.TryAcquire();
        if (singleInstance is null)
            return 0;

        AppHost host;
        try
        {
            host = Tript.App.Program.BuildApp(options);
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Tript.Shell: the app host could not be built");
            StartupFailureDialog.Report("Tript could not start.", exception.Message);
            return 1;
        }

        using (host)
        {
            var startupRegistration = WindowsStartupRegistration.Create();
            startupRegistration.TryApply(host.SettingsStore.Load().General.StartWithWindows);
            host.SettingsChanged += settings =>
                startupRegistration.TryApply(settings.General.StartWithWindows);

            var hostThread = new Thread(() => RunHost(host))
            {
                IsBackground = true,
                Name = "Tript.Shell.Host",
            };
            hostThread.Start();

            var restart = false;
            try
            {
                if (!WaitForUi(host.UiUrl, TimeSpan.FromSeconds(15)))
                {
                    // host.UiUrl carries the session token, which must never reach a log file.
                    Log.Fatal("Tript.Shell: the app host did not come up in time (no reply on port {Port}); giving up",
                        LocalPorts.Ui);
                    StartupFailureDialog.Report("Tript could not start because its interface did not come up in time.", null);
                    return 1;
                }

                if (!WebviewAudioSink.IsPresent())
                {
                    Log.Fatal("Tript.Shell: {Message}", WebviewAudioSink.MissingSinkMessage);
                    StartupFailureDialog.Report("Tript could not start.", WebviewAudioSink.MissingSinkMessage);
                    return 1;
                }

                using var shell = new ShellWindow(host.UiUrl, host, singleInstance);
                restart = shell.Run();
            }
            catch (Exception exception)
            {
                Log.Fatal(exception, "Tript.Shell: the window failed");
                StartupFailureDialog.Report("Tript stopped unexpectedly.", exception.Message);
                return 1;
            }
            finally
            {
                host.Ipc.RequestShutdown();
                if (!hostThread.Join(TimeSpan.FromSeconds(5)))
                {
                    // Environment.Exit skips every finally and Dispose below, including the one that
                    // would flush the log, so flush first or the reason for the kill is lost too.
                    Log.Fatal("Tript.Shell: the app host did not stop; terminating the process");
                    AppLog.Shutdown();
                    Environment.Exit(restart ? ShellExitCodes.Restart : 1);
                }
            }
            return restart ? ShellExitCodes.Restart : 0;
        }
    }

    internal static bool IsExitRequest(string[] args) =>
        args.Any(argument => string.Equals(argument, ExitArgument, StringComparison.Ordinal));

    private static int RequestExitOfRunningInstance() =>
        SingleInstance.RequestExit(ExitWait) ? 0 : ShellExitCodes.ExitRequestTimedOut;

    private static void RunHost(AppHost host)
    {
        try
        {
            host.Run();
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Tript.Shell: the app host failed");
        }
    }

    private static bool WaitForUi(string url, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (UiReachable(url))
                return true;

            Thread.Sleep(200);
        }

        return false;
    }

    private static bool UiReachable(string url)
    {
        try
        {
            using var response = UiClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead)
                .GetAwaiter().GetResult();
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or ArgumentException)
        {
            return false;
        }
    }

    internal static string BuildLibraryUrl(string url) => $"{url}#library";
}

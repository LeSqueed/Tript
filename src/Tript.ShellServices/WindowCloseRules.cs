// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Serilog;

namespace Tript.ShellServices;

internal enum WindowCloseDecision
{
    Close,
    HideToTray,
    MinimizeToTaskbar,
    StopRecordingThenExit,
}

internal static class WindowCloseRules
{
    internal static WindowCloseDecision DecideWindowClose(
        bool exitRequested, bool hideToTray, Func<bool> trayReachable, bool recording)
    {
        if (exitRequested)
            return WindowCloseDecision.Close;
        if (hideToTray)
            return trayReachable() ? WindowCloseDecision.HideToTray : WindowCloseDecision.MinimizeToTaskbar;
        return recording ? WindowCloseDecision.StopRecordingThenExit : WindowCloseDecision.Close;
    }

    internal static void CloseShellOrRequestShutdown(
        Action closeShell, Action requestShutdown, Action forceExit)
    {
        try
        {
            closeShell();
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Tript.Shell: the window could not be closed; shutting the host down instead");
            requestShutdown();
            forceExit();
        }
    }
}

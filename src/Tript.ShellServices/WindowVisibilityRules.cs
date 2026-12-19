// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Settings;

namespace Tript.ShellServices;

internal enum StartupWindowState
{
    Shown,
    Minimized,
    HiddenInTray,
}

internal static class WindowVisibilityRules
{
    // A second launch during startup asks for the window, which beats the startup setting. Hiding is
    // only safe with a tray icon to bring the window back.
    internal static StartupWindowState DecideStartup(
        StartupVisibility setting, bool activationRequested, Func<bool> trayReachable)
    {
        if (activationRequested || setting == StartupVisibility.Window)
            return StartupWindowState.Shown;
        if (setting == StartupVisibility.Tray && trayReachable())
            return StartupWindowState.HiddenInTray;
        return StartupWindowState.Minimized;
    }

    internal static bool HideOnMinimize(MinimizeBehavior behavior, bool startupMinimize, Func<bool> trayReachable) =>
        !startupMinimize && behavior == MinimizeBehavior.Tray && trayReachable();

    internal static int ExitCode(bool restartRequested) => restartRequested ? ShellExitCodes.Restart : 0;
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Serilog;
using Tript.App;
using Tript.Settings;

namespace Tript.ShellServices;

internal static class WindowsNotifications
{
    internal static bool Supported =>
#if WINDOWS_TOAST
        OperatingSystem.IsWindows();
#else
        false;
#endif

    // assetRoot holds tript.png and sounds/. Nothing is shown while the window has the foreground.
    internal static void Show(NotificationSettings settings, NotificationKind kind, string title, string body,
        bool windowForeground, string assetRoot)
    {
        var plan = NotificationRules.Plan(settings, kind, windowForeground, canNotify: Supported,
            canPlaySound: Supported);
        try
        {
#if WINDOWS_TOAST
            if (plan.Notify)
                WindowsToastNotifications.Show(title, body, Path.Combine(assetRoot, "tript.png"));
            if (plan.PlaySound)
                NativeSound.Play(kind, assetRoot);
#else
            _ = plan;
#endif
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Tript.Shell: could not send notification");
        }
    }
}

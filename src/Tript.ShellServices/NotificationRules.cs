// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Settings;

namespace Tript.ShellServices;

internal readonly record struct NotificationPlan(bool Notify, bool PlaySound);

internal static class NotificationRules
{
    internal static NotificationPlan Plan(NotificationSettings settings, NotificationKind kind, bool windowFocused,
        bool canNotify, bool canPlaySound)
    {
        if (!settings.Enabled || windowFocused)
            return new NotificationPlan(false, false);

        return new NotificationPlan(canNotify && NotificationEnabled(settings, kind),
            canPlaySound && SoundEnabled(settings, kind));
    }

    internal static bool NotificationEnabled(NotificationSettings settings, NotificationKind kind) => kind switch
    {
        NotificationKind.RecordingStarted => settings.RecordingStarted,
        NotificationKind.RecordingStopped => settings.RecordingStopped,
        NotificationKind.Error => settings.Errors,
        NotificationKind.UpdateReady => true,
        _ => false,
    };

    internal static bool SoundEnabled(NotificationSettings settings, NotificationKind kind) => kind switch
    {
        NotificationKind.RecordingStarted => settings.RecordingStartedSound,
        NotificationKind.RecordingStopped => settings.RecordingStoppedSound,
        NotificationKind.Error => settings.ErrorsSound,
        NotificationKind.UpdateReady => false,
        _ => false,
    };
}

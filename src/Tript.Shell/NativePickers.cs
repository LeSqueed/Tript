// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Photino.NET;
using Tript.App;
using Tript.ShellServices;

namespace Tript.Shell;

internal static class NativePickers
{
    internal static string? PickRecordingFolder(PhotinoWindow window, AppHost host) =>
        PickFolder(window, PickerLocations.RecordingFolderTitle, PickerLocations.RecordingFolder(host));

    internal static string? PickTrainingFolder(PhotinoWindow window) =>
        PickFolder(window, PickerLocations.TrainingFolderTitle, PickerLocations.TrainingFolder());

    private static string? PickFolder(PhotinoWindow window, string title, string defaultPath)
    {
        string? result = null;
        using var completed = new ManualResetEventSlim(false);
        window.Invoke(() =>
        {
            try
            {
                var picked = window.ShowOpenFolder(title, defaultPath, multiSelect: false);
                if (picked.Length > 0)
                    result = picked[0];
            }
            finally
            {
                completed.Set();
            }
        });

        if (!completed.Wait(TimeSpan.FromMinutes(5)))
            throw new TimeoutException("The native folder picker did not return.");
        return result;
    }

    internal static string? PickExecutable(PhotinoWindow window)
    {
        string? result = null;
        using var completed = new ManualResetEventSlim(false);
        window.Invoke(() =>
        {
            try
            {
                var picked = window.ShowOpenFile(PickerLocations.ExecutableTitle, PickerLocations.Executable(),
                    multiSelect: false);
                if (picked.Length > 0)
                    result = picked[0];
            }
            finally
            {
                completed.Set();
            }
        });

        if (!completed.Wait(TimeSpan.FromMinutes(5)))
            throw new TimeoutException("The native executable picker did not return.");
        return result;
    }
}

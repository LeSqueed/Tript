// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Serilog;
using Tript.Desktop.ViewModels;

namespace Tript.Desktop.Shell;

// Development switches, read from the environment, for measuring a running build on a machine
// someone is using: no window may take their focus.
//   TRIPT_DESKTOP_NO_ACTIVATE=1   show the window at startup without activating it (a later tray
//                                 click or second launch still brings it forward)
//   TRIPT_DESKTOP_OFFSCREEN=1     also place it off every monitor at 1280x800 (still rendered, unlike
//                                 a minimized window, which pauses the player)
//   TRIPT_DESKTOP_DEV_PLAY=<text> open the first library item whose path contains <text>, no sooner
//   than TRIPT_DESKTOP_DEV_PLAY_AFTER=<n> seconds after startup, and with
//   TRIPT_DESKTOP_DEV_PLAY_SECONDS=<n> leave the player again after n seconds
internal static class DevLaunch
{
    public static bool NoActivate { get; } = Flag("TRIPT_DESKTOP_NO_ACTIVATE") || Flag("TRIPT_DESKTOP_OFFSCREEN");

    public static bool Offscreen { get; } = Flag("TRIPT_DESKTOP_OFFSCREEN");

    public static void PrepareFirstShow(Window window)
    {
        if (!NoActivate)
            return;
        window.ShowActivated = false;
        if (!Offscreen)
            return;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = 1280;
        window.Height = 800;
        window.Position = OffscreenPosition;
        // Something during the first show puts the window back on a monitor; move it off again.
        window.Opened += (_, _) =>
        {
            var shown = window.Position;
            window.Position = OffscreenPosition;
            Log.Information("Tript.Desktop dev: window shown at {Shown}, moved to {Position}", shown, window.Position);
        };
    }

    private static PixelPoint OffscreenPosition => new(-20000, -20000);

    public static void StartAutoPlay(MainViewModel viewModel)
    {
        if (Environment.GetEnvironmentVariable("TRIPT_DESKTOP_DEV_PLAY") is not { Length: > 0 } filter)
            return;
        int.TryParse(Environment.GetEnvironmentVariable("TRIPT_DESKTOP_DEV_PLAY_SECONDS"), out var seconds);
        int.TryParse(Environment.GetEnvironmentVariable("TRIPT_DESKTOP_DEV_PLAY_AFTER"), out var after);
        var notBefore = DateTime.UtcNow.AddSeconds(after);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow < notBefore)
                return;
            var item = viewModel.Library.Items.FirstOrDefault(candidate =>
                candidate.FilePath.Contains(filter, StringComparison.OrdinalIgnoreCase));
            if (item is null)
                return;
            timer.Stop();
            Log.Information("Tript.Desktop dev: playing {Path}", item.FilePath);
            viewModel.OpenInPlayer(item, [item], sessionOrigin: false, fromSessions: false, rebuild: null);
            if (seconds > 0)
                DispatcherTimer.RunOnce(() =>
                {
                    Log.Information("Tript.Desktop dev: leaving the player");
                    viewModel.LeavePlayer();
                }, TimeSpan.FromSeconds(seconds));
        };
        timer.Start();
    }

    private static bool Flag(string name) => Environment.GetEnvironmentVariable(name) == "1";
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Serilog;
using Tript.App;

namespace Tript.ShellServices.Linux;

internal sealed class LinuxShellNotifications : IDisposable
{
    private readonly AppHost _host;
    private readonly string _assetRoot;
    private readonly string? _iconPath;
    private volatile LinuxNotifications? _notifications;
    private volatile LinuxSoundPlayer? _sounds;
    private volatile bool _windowFocused;
    private volatile bool _disposed;

    // assetRoot holds tript.png and sounds/: the web root for Tript.Shell, the binary's assets for Tript.Desktop.
    internal LinuxShellNotifications(AppHost host, string assetRoot)
    {
        _host = host;
        _assetRoot = assetRoot;
        var icon = Path.GetFullPath(Path.Combine(assetRoot, "tript.png"));
        _iconPath = File.Exists(icon) ? icon : null;
        ThreadPool.QueueUserWorkItem(_ => Start());
    }

    internal void SetWindowFocused(bool focused) => _windowFocused = focused;

    internal void Show(NotificationKind kind, string title, string body)
    {
        var notifications = _notifications;
        var sounds = _sounds;
        var plan = NotificationRules.Plan(_host.SettingsStore.Load().General.Notifications, kind, _windowFocused,
            canNotify: notifications is not null, canPlaySound: sounds?.Available == true);

        try
        {
            if (plan.Notify)
                notifications!.Show(title, body, _iconPath);
            if (plan.PlaySound && NotificationSoundFiles.PathFor(kind, _assetRoot) is { } sound)
                sounds!.Play(sound);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Tript.Shell: could not send notification");
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _notifications?.Dispose();
    }

    private void Start()
    {
        var sounds = LinuxSoundPlayer.ForThisSystem();
        var notifications = LinuxNotifications.TryOpen();
        if (_disposed)
        {
            notifications?.Dispose();
            return;
        }

        _sounds = sounds;
        _notifications = notifications;
        _host.ReportNotifications(notifications is not null, sounds.Available);
    }
}

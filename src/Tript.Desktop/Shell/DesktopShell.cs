// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Microsoft.Win32;
using Serilog;
using Tript.App;
using Tript.Desktop.ViewModels;
using Tript.Desktop.Views;
using Tript.Settings;
using Tript.ShellServices;
using Tript.ShellServices.Linux;

namespace Tript.Desktop.Shell;

// The desktop duties of the Avalonia window: tray, single-instance activation, close and
// minimize rules, notifications, hotkeys, start with Windows, pickers, placement and visibility.
// Constructed, started and disposed on the UI thread.
internal sealed class DesktopShell : IDisposable
{
    private static readonly TimeSpan VisibilityPollInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PickerTimeout = TimeSpan.FromMinutes(5);

    private readonly AppHost _host;
    private readonly SingleInstance _singleInstance;
    private readonly ShellIdentity _identity;
    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private readonly MainWindow _window;
    private readonly MainViewModel _viewModel;
    private readonly string _assetRoot;
    private readonly WindowPlacementStore _placementStore;
    private readonly WindowsStartupRegistration _startupRegistration;
    private readonly DispatcherTimer _visibilityWatch;
    private WindowsTrayPresence? _tray;
    private IGlobalHotkeys? _hotkeys;
    private LinuxShellNotifications? _linuxNotifications;
    private TerminationSignals? _terminationSignals;
    private WindowPlacement? _savedPlacement;
    private WindowPlacement? _lastSeenPlacement;
    private bool _placementTracked;
    private bool _everShown;
    private bool _startupMinimizePending;
    private bool _shutdownStarted;
    private volatile bool _activationPending;
    private volatile bool _restartPending;
    private volatile bool _disposed;
    private int _exitRequested;

    internal DesktopShell(AppHost host, SingleInstance singleInstance, ShellIdentity identity,
        IClassicDesktopStyleApplicationLifetime lifetime, MainWindow window, MainViewModel viewModel, string assetRoot)
    {
        _host = host;
        _singleInstance = singleInstance;
        _identity = identity;
        _lifetime = lifetime;
        _window = window;
        _viewModel = viewModel;
        _assetRoot = assetRoot;
        _placementStore = new WindowPlacementStore(
            new SettingsFileProvider(identity.WindowStatePath(host.Options.SettingsPath)));
        _startupRegistration = WindowsStartupRegistration.Create(identity.StartupEntryName);
        _visibilityWatch = new DispatcherTimer(VisibilityPollInterval, DispatcherPriority.Background,
            (_, _) => OnVisibilityTick());
    }

    internal bool RestartRequested => _restartPending;

    internal void Start()
    {
        var settings = _host.SettingsStore.Load();
        _startupRegistration.TryApply(settings.General.StartWithWindows);

        var trayIcon = Path.Combine(_assetRoot, "tript.ico");
        if (OperatingSystem.IsWindows() && File.Exists(trayIcon))
        {
            _tray = new WindowsTrayPresence(trayIcon, () => _window.IsVisible, () => _host.IsRecording,
                HandleTrayCommand, _identity.TrayIconGuid);
            if (!_tray.Start())
            {
                Log.Warning(
                    "Tript.Desktop: the tray icon could not be registered; Tript will minimize to the taskbar instead of hiding");
            }
        }

        if (OperatingSystem.IsWindows())
        {
            SystemEvents.SessionEnding += OnSessionEnding;
            if (_identity.OwnsStartMenuShortcut)
            {
                WindowsAppIdentity.EnsureStartMenuShortcut(WindowsAppIdentity.ResolveLauncherExecutablePath(),
                    File.Exists(trayIcon) ? trayIcon : null);
            }
        }
        _terminationSignals = TerminationSignals.Register(() => StopRecordingThenExit("a termination signal"));

        _hotkeys = CreateHotkeys();
        _hotkeys?.ApplyBindings(SettingsResolver.ResolveEffectiveHotkeys(settings));
        if (OperatingSystem.IsLinux())
        {
            _linuxNotifications = new LinuxShellNotifications(_host, _assetRoot);
            _window.Activated += OnWindowActivated;
            _window.Deactivated += OnWindowDeactivated;
        }

        _host.SettingsChanged += OnSettingsChanged;
        _host.StatusChanged += OnStatusChanged;
        _host.RestartRequested += Restart;
        _host.NotificationRequested += OnNotificationRequested;
        _host.FolderPicker = PickRecordingFolder;
#if TRIPT_TRAINING
        _host.TrainingFolderPicker = PickTrainingFolder;
#endif
        _host.GameExecutablePicker = PickExecutable;

        _window.Closing += OnClosing;
        _window.Closed += OnClosed;
        _window.PropertyChanged += OnWindowPropertyChanged;

        _savedPlacement = OperatingSystem.IsWindows() ? WindowPlacement.Sanitize(_placementStore.Load()) : null;
        _singleInstance.ActivationRequested += OnActivationRequested;
        _singleInstance.ExitRequested += RequestExit;

        switch (WindowVisibilityRules.DecideStartup(settings.General.StartupVisibility, _activationPending, TrayReachable))
        {
            case StartupWindowState.Shown:
                ShowFirstTime();
                break;
            case StartupWindowState.Minimized:
                ShowFirstTime();
                _startupMinimizePending = true;
                _window.WindowState = WindowState.Minimized;
                break;
            case StartupWindowState.HiddenInTray:
                break;
        }

        _tray?.SetStatus(_host.CurrentTrayStatus());
        _visibilityWatch.Start();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _visibilityWatch.Stop();
        _singleInstance.ActivationRequested -= OnActivationRequested;
        _singleInstance.ExitRequested -= RequestExit;
        _host.SettingsChanged -= OnSettingsChanged;
        _host.StatusChanged -= OnStatusChanged;
        _host.RestartRequested -= Restart;
        _host.NotificationRequested -= OnNotificationRequested;
        _host.FolderPicker = null;
#if TRIPT_TRAINING
        _host.TrainingFolderPicker = null;
#endif
        _host.GameExecutablePicker = null;
        if (OperatingSystem.IsWindows())
            SystemEvents.SessionEnding -= OnSessionEnding;

        _terminationSignals?.Dispose();
        _hotkeys?.Dispose();
        _linuxNotifications?.Dispose();
        _tray?.Dispose();
    }

    private nint Handle => _window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    // Hiding removes the taskbar button, so only hide once an icon is confirmed in the tray.
    private bool TrayReachable() => _tray is not null && _tray.EnsureIconPresent();

    private IGlobalHotkeys? CreateHotkeys()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsHotkeys(HandleHotkey, _host.PushError);

        if (OperatingSystem.IsLinux())
        {
            var hotkeys = new LinuxHotkeys(HandleHotkey, _host.PushError,
                availability => _host.ReportGlobalHotkeys(availability.Available, availability.Note,
                    availability.ManagedByDesktop, availability.Configurable),
                _host.ReportDesktopHotkeyTriggers);
            _host.GlobalHotkeyConfigurator = hotkeys.ConfigureInDesktop;
            return hotkeys;
        }

        return null;
    }

    private void HandleHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.ToggleRecording:
                RunInBackground(_host.ToggleRecording, "toggle recording");
                break;
            case HotkeyAction.ManualBookmark:
                RunInBackground(_host.AddLiveBookmark, "add a bookmark");
                break;
            case HotkeyAction.QuickClip:
                RunInBackground(_host.CreateQuickClipFromBuffer, "save a quick clip");
                break;
        }
    }

    private void OnSettingsChanged(Tript.Settings.Settings settings)
    {
        _startupRegistration.TryApply(settings.General.StartWithWindows);
        Post(() => _hotkeys?.ApplyBindings(SettingsResolver.ResolveEffectiveHotkeys(settings)));
    }

    private void OnStatusChanged(TrayStatus status) => Post(() => _tray?.SetStatus(status));

    private void OnNotificationRequested(NotificationKind kind, string title, string body)
    {
        if (_linuxNotifications is { } linux)
        {
            linux.Show(kind, title, body);
            return;
        }

        if (!OperatingSystem.IsWindows())
            return;

        var settings = _host.SettingsStore.Load().General.Notifications;
        Post(() => WindowsNotifications.Show(settings, kind, title, body,
            windowForeground: Handle is var handle && handle != IntPtr.Zero && Win32Window.IsForeground(handle),
            _assetRoot));
    }

    private void OnWindowActivated(object? sender, EventArgs e) => _linuxNotifications?.SetWindowFocused(true);

    private void OnWindowDeactivated(object? sender, EventArgs e) => _linuxNotifications?.SetWindowFocused(false);

    // The only warning before a Windows restart or log off kills the process. Stop synchronously so the
    // recording is finalized; returning tells Windows we are ready.
    [SupportedOSPlatform("windows")]
    private void OnSessionEnding(object? sender, SessionEndingEventArgs e) =>
        StopRecordingThenExit(e.Reason.ToString());

    private void StopRecordingThenExit(string reason)
    {
        try
        {
            if (_host.IsRecording)
                _host.StopRecordingOrReport();
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Tript.Desktop: the recording could not be stopped for {Reason}", reason);
        }

        RequestExit();
    }

    private void OnActivationRequested()
    {
        _activationPending = true;
        Post(ShowMainWindow);
    }

    private void RequestExit()
    {
        if (Interlocked.Exchange(ref _exitRequested, 1) != 0)
            return;

        // Off the UI thread: stopping flushes the session metadata and can take seconds.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (_host.IsRecording)
                    _host.StopRecordingOrReport();
            }
            catch (Exception exception)
            {
                Log.Error(exception, "Tript.Desktop: the recording could not be stopped before exit");
            }

            WindowCloseRules.CloseShellOrRequestShutdown(
                () => Dispatcher.UIThread.Post(Shutdown),
                _host.Ipc.RequestShutdown,
                () => Environment.Exit(1));
        });
    }

    private void Restart()
    {
        Interlocked.Exchange(ref _exitRequested, 1);
        _restartPending = true;
        WindowCloseRules.CloseShellOrRequestShutdown(
            () => Dispatcher.UIThread.Post(Shutdown),
            _host.Ipc.RequestShutdown,
            () => Environment.Exit(ShellExitCodes.Restart));
    }

    private void Shutdown()
    {
        if (_shutdownStarted)
            return;
        _shutdownStarted = true;
        SavePlacement();
        _lifetime.Shutdown(WindowVisibilityRules.ExitCode(_restartPending));
    }

    private void HandleTrayCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.Exit:
                RequestExit();
                break;
            case TrayCommand.Show:
                ShowMainWindow();
                break;
            case TrayCommand.Hide:
                SavePlacement();
                _window.Hide();
                break;
            case TrayCommand.StartRecording:
                RunInBackground(() => _host.StartRecordingOrReport(null), "start recording");
                break;
            case TrayCommand.StopRecording:
                RunInBackground(_host.StopRecordingOrReport, "stop recording");
                break;
            case TrayCommand.OpenSettings:
                ShowMainWindow();
                _viewModel.ShowSettings();
                break;
        }
    }

    private void ShowFirstTime()
    {
        _everShown = true;
        DevLaunch.PrepareFirstShow(_window);
        _window.Show();
        if (!OperatingSystem.IsWindows() || DevLaunch.Offscreen)
            return;

        if (_savedPlacement is { } saved && Handle is var handle && handle != IntPtr.Zero)
            Win32Window.ApplyPlacement(handle, saved);
        _placementTracked = true;
    }

    private void ShowMainWindow()
    {
        if (_disposed || _shutdownStarted)
            return;

        if (!_everShown)
            ShowFirstTime();
        else if (!_window.IsVisible)
            _window.Show();

        // SW_RESTORE un-arranges as well as un-minimizes; Win32Window only restores an iconic window.
        if (OperatingSystem.IsWindows() && Handle is var handle && handle != IntPtr.Zero)
            Win32Window.ShowWindow(handle, showContentWindows: false);
        else if (_window.WindowState == WindowState.Minimized)
            _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        SavePlacement();
        var exiting = Volatile.Read(ref _exitRequested) != 0
            || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        var decision = WindowCloseRules.DecideWindowClose(
            exitRequested: exiting,
            hideToTray: _tray is not null
                && _host.SettingsStore.Load().General.CloseBehavior == CloseBehavior.HideToTray,
            trayReachable: TrayReachable,
            recording: _host.IsRecording);

        switch (decision)
        {
            case WindowCloseDecision.HideToTray:
                e.Cancel = true;
                _window.Hide();
                break;
            case WindowCloseDecision.MinimizeToTaskbar:
                e.Cancel = true;
                _window.WindowState = WindowState.Minimized;
                break;
            case WindowCloseDecision.StopRecordingThenExit:
                e.Cancel = true;
                RequestExit();
                break;
            default:
                Interlocked.Exchange(ref _exitRequested, 1);
                break;
        }
    }

    private void OnClosed(object? sender, EventArgs e) => Shutdown();

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != Window.WindowStateProperty || e.GetNewValue<WindowState>() != WindowState.Minimized)
            return;

        var startup = _startupMinimizePending;
        _startupMinimizePending = false;
        if (!startup)
            SavePlacement();

        if (WindowVisibilityRules.HideOnMinimize(
                _host.SettingsStore.Load().General.MinimizeBehavior, startup, TrayReachable))
        {
            _window.Hide();
        }
    }

    private void OnVisibilityTick()
    {
        if (_disposed)
            return;

        try
        {
            _host.SetWindowVisible(IsSeenByTheUser());
        }
        catch (Exception exception)
        {
            Log.Debug(exception, "Tript.Desktop: could not read the window visibility");
        }

        SaveSettledPlacement();
    }

    private bool IsSeenByTheUser()
    {
        if (!_window.IsVisible || _window.WindowState == WindowState.Minimized)
            return false;
        if (!OperatingSystem.IsWindows())
            return true;

        var handle = Handle;
        return handle == IntPtr.Zero || !Win32Window.IsCoveredByFullscreenWindow(handle);
    }

    private void SaveSettledPlacement()
    {
        if (!_placementTracked || Volatile.Read(ref _exitRequested) != 0)
            return;

        var current = Win32Window.TryGetPlacement(Handle);
        if (current is null)
            return;

        var settled = current == _lastSeenPlacement;
        _lastSeenPlacement = current;
        if (settled)
            SavePlacementIfChanged(current);
    }

    private void SavePlacement()
    {
        if (!_placementTracked)
            return;

        if (Win32Window.TryGetPlacement(Handle) is { } current)
            SavePlacementIfChanged(current);
    }

    private void SavePlacementIfChanged(WindowPlacement current)
    {
        if (current == _savedPlacement)
            return;

        _placementStore.Save(current);
        _savedPlacement = current;
    }

    private string? PickRecordingFolder()
    {
        var start = PickerLocations.RecordingFolder(_host);
        return Pick(provider => PickFolderAsync(provider, PickerLocations.RecordingFolderTitle, start));
    }

#if TRIPT_TRAINING
    private string? PickTrainingFolder()
    {
        var start = PickerLocations.TrainingFolder();
        return Pick(provider => PickFolderAsync(provider, PickerLocations.TrainingFolderTitle, start));
    }
#endif

    private string? PickExecutable()
    {
        var start = PickerLocations.Executable();
        return Pick(async provider =>
        {
            var options = new FilePickerOpenOptions
            {
                Title = PickerLocations.ExecutableTitle,
                AllowMultiple = false,
                SuggestedStartLocation = await provider.TryGetFolderFromPathAsync(start),
                FileTypeFilter = OperatingSystem.IsWindows()
                    ? [new FilePickerFileType("Programs") { Patterns = ["*.exe"] }, FilePickerFileTypes.All]
                    : null,
            };
            var files = await provider.OpenFilePickerAsync(options);
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        });
    }

    private static async Task<string?> PickFolderAsync(IStorageProvider provider, string title, string start)
    {
        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await provider.TryGetFolderFromPathAsync(start),
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    // The host asks synchronously from its own threads; waiting here on the UI thread would deadlock.
    private string? Pick(Func<IStorageProvider, Task<string?>> pick)
    {
        if (Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("A picker cannot be awaited on the UI thread.");

        var picked = Dispatcher.UIThread.InvokeAsync(() =>
        {
            ShowMainWindow();
            return pick(_window.StorageProvider);
        });
        if (!picked.Wait(PickerTimeout))
            throw new TimeoutException("The picker did not return.");
        return picked.Result;
    }

    private void Post(Action action)
    {
        if (_disposed)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
                action();
        });
    }

    // An exception escaping a pool thread kills the process and the recording with it.
    private static void RunInBackground(Action action, string what)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Log.Error(exception, "Tript.Desktop: could not {What}", what);
            }
        });
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Xunit;

namespace Tript.App.Tests;

public sealed class WindowsStartupRegistrationTests
{
    [Fact]
    public void BuildCommandLine_QuotesTheExecutableAndMarksStartupLaunch()
    {
        Assert.Equal("\"C:\\Program Files\\Tript\\Tript.Shell.exe\" --startup",
            Tript.ShellServices.WindowsStartupRegistration.BuildCommandLine(
                "C:\\Program Files\\Tript\\Tript.Shell.exe"));
    }

    [Fact]
    public void EnablingStartup_WritesThePerUserEntry()
    {
        var store = new FakeStartupEntryStore();
        var registration = new Tript.ShellServices.WindowsStartupRegistration(store, isWindows: true);

        registration.Apply(true, "C:\\Tript\\Tript.Shell.exe");

        Assert.Equal("\"C:\\Tript\\Tript.Shell.exe\" --startup", store.Values[Tript.ShellServices.WindowsStartupRegistration.EntryName]);
    }

    [Fact]
    public void DisablingStartup_RemovesThePerUserEntry()
    {
        var store = new FakeStartupEntryStore();
        store.Values[Tript.ShellServices.WindowsStartupRegistration.EntryName] = "old";
        var registration = new Tript.ShellServices.WindowsStartupRegistration(store, isWindows: true);

        registration.Apply(false, "C:\\Tript\\Tript.Shell.exe");

        Assert.Empty(store.Values);
    }

    [Fact]
    public void NonWindows_IsANoop()
    {
        var store = new FakeStartupEntryStore();
        var registration = new Tript.ShellServices.WindowsStartupRegistration(store, isWindows: false);

        registration.Apply(true, "/opt/tript/Tript.Shell");

        Assert.Empty(store.Values);
    }

    [Fact]
    public void BuildLibraryUrl_AlwaysStartsInTheLibraryWithoutChangingTheLaunchToken()
    {
        Assert.Equal("http://localhost:8892/?k=token#library",
            Tript.Shell.Program.BuildLibraryUrl("http://localhost:8892/?k=token"));
    }

    [Fact]
    public void NavigateSettingsMessage_UsesTheShellToWebContract()
    {
        Assert.Equal("tript:navigate:settings", Tript.Shell.Program.NavigateSettingsMessage);
    }

    [Fact]
    public void CloseShellOrRequestShutdown_ClosesBeforeFallingBackToHostShutdown()
    {
        var events = new List<string>();

        Tript.ShellServices.WindowCloseRules.CloseShellOrRequestShutdown(
            () => events.Add("close"),
            () => events.Add("shutdown"),
            () => events.Add("force-exit"));

        Assert.Equal(["close"], events);

        events.Clear();
        Tript.ShellServices.WindowCloseRules.CloseShellOrRequestShutdown(
            () => throw new ApplicationException("webview gone"),
            () => events.Add("shutdown"),
            () => events.Add("force-exit"));

        Assert.Equal(["shutdown", "force-exit"], events);
    }

    [Theory]
    [InlineData(typeof(DllNotFoundException))]
    [InlineData(typeof(EntryPointNotFoundException))]
    [InlineData(typeof(InvalidOperationException))]
    public void CloseShellOrRequestShutdown_FallsBackWhateverTheCloseThrows(Type failure)
    {
        var events = new List<string>();

        Tript.ShellServices.WindowCloseRules.CloseShellOrRequestShutdown(
            () => throw (Exception)Activator.CreateInstance(failure, "close failed")!,
            () => events.Add("shutdown"),
            () => events.Add("force-exit"));

        Assert.Equal(["shutdown", "force-exit"], events);
    }

    [Fact]
    public void RequestShutdown_IsLatchedForAHostThatHasNotStartedWaitingYet()
    {
        using var server = new Tript.App.Ipc.IpcServer(null!, new Tript.App.SessionToken());

        server.RequestShutdown();

        Assert.True(server.ShutdownWasRequested);
    }

    [Theory]
    [InlineData(true, Tript.App.NotificationKind.RecordingStarted)]
    [InlineData(true, Tript.App.NotificationKind.RecordingStopped)]
    [InlineData(true, Tript.App.NotificationKind.Error)]
    public void EnabledNotificationKinds_AreAccepted(bool enabled, Tript.App.NotificationKind kind)
    {
        var settings = new Tript.Settings.NotificationSettings
        {
            Enabled = enabled,
            RecordingStarted = true,
            RecordingStartedSound = true,
            RecordingStopped = true,
            RecordingStoppedSound = true,
            Errors = true,
            ErrorsSound = true,
        };

        Assert.True(Tript.ShellServices.NotificationRules.NotificationEnabled(settings, kind));
        Assert.True(Tript.ShellServices.NotificationRules.SoundEnabled(settings, kind));
    }

    [Fact]
    public void TrayVisibilityMenu_MapsToShowOrHide()
    {
        Assert.Equal(Tript.ShellServices.TrayCommand.Hide,
            Tript.ShellServices.WindowsTrayPresence.MenuVisibilityCommand(visible: true));
        Assert.Equal(Tript.ShellServices.TrayCommand.Show,
            Tript.ShellServices.WindowsTrayPresence.MenuVisibilityCommand(visible: false));
    }

    private sealed class FakeStartupEntryStore : Tript.ShellServices.IStartupEntryStore
    {
        internal Dictionary<string, string> Values { get; } = new();

        public void Set(string name, string commandLine) => Values[name] = commandLine;

        public void Delete(string name) => Values.Remove(name);
    }
}

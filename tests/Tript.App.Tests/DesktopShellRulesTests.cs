// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Settings;
using Tript.ShellServices;
using Xunit;

namespace Tript.App.Tests;

public sealed class DesktopShellRulesTests
{
    [Theory]
    [InlineData(StartupVisibility.Window, false, true, nameof(StartupWindowState.Shown))]
    [InlineData(StartupVisibility.Minimized, false, true, nameof(StartupWindowState.Minimized))]
    [InlineData(StartupVisibility.Tray, false, true, nameof(StartupWindowState.HiddenInTray))]
    [InlineData(StartupVisibility.Tray, false, false, nameof(StartupWindowState.Minimized))]
    [InlineData(StartupVisibility.Tray, true, true, nameof(StartupWindowState.Shown))]
    [InlineData(StartupVisibility.Minimized, true, true, nameof(StartupWindowState.Shown))]
    public void StartupVisibility_FollowsTheSettingUnlessAnotherLaunchAskedForTheWindow(
        StartupVisibility setting, bool activationRequested, bool trayReachable, string expected)
    {
        Assert.Equal(Enum.Parse<StartupWindowState>(expected),
            WindowVisibilityRules.DecideStartup(setting, activationRequested, () => trayReachable));
    }

    [Fact]
    public void StartupVisibility_DoesNotProbeTheTrayUnlessItWouldHide()
    {
        var probed = false;
        WindowVisibilityRules.DecideStartup(StartupVisibility.Minimized, false, () => probed = true);
        Assert.False(probed);
    }

    [Theory]
    [InlineData(MinimizeBehavior.Tray, false, true, true)]
    [InlineData(MinimizeBehavior.Tray, false, false, false)]
    [InlineData(MinimizeBehavior.Tray, true, true, false)]
    [InlineData(MinimizeBehavior.Taskbar, false, true, false)]
    public void Minimizing_HidesToTheTrayOnlyWhenAskedAndReachable_AndNeverForTheStartupMinimize(
        MinimizeBehavior behavior, bool startupMinimize, bool trayReachable, bool expected)
    {
        Assert.Equal(expected, WindowVisibilityRules.HideOnMinimize(behavior, startupMinimize, () => trayReachable));
    }

    [Fact]
    public void ARestartExitsWithTheCodeTheLauncherRelaunchesOn()
    {
        Assert.Equal(ShellExitCodes.Restart, WindowVisibilityRules.ExitCode(restartRequested: true));
        Assert.Equal(0, WindowVisibilityRules.ExitCode(restartRequested: false));
    }

    [Fact]
    public void TheDevelopmentIdentity_SharesNoRegistrationWithTheInstalledApp()
    {
        var tript = ShellIdentity.Tript;
        var preview = ShellIdentity.Development;

        Assert.Equal(WindowsStartupRegistration.EntryName, tript.StartupEntryName);
        Assert.Equal(WindowsTrayPresence.DefaultIconGuid, tript.TrayIconGuid);
        Assert.Equal(SettingsFilePaths.WindowStateFileName, tript.WindowStateFileName);
        Assert.True(tript.OwnsStartMenuShortcut);

        Assert.NotEqual(tript.StartupEntryName, preview.StartupEntryName);
        Assert.NotEqual(tript.TrayIconGuid, preview.TrayIconGuid);
        Assert.NotEqual(tript.WindowStateFileName, preview.WindowStateFileName);
        Assert.False(preview.OwnsStartMenuShortcut);
    }

    [Theory]
    [InlineData("C:\\Tript\\App\\Tript.Shell.exe", false, true)]
    [InlineData("C:\\Tript\\App\\tript.shell.exe", false, true)]
    [InlineData("/home/me/.local/opt/tript/app/Tript.Shell", false, true)]
    [InlineData("C:\\Tript\\App\\Tript.Shell.exe", true, false)]
    [InlineData("C:\\src\\Tript.Desktop\\bin\\Debug\\Tript.Desktop.exe", false, false)]
    [InlineData(null, false, false)]
    public void OnlyTheShippedExecutable_TakesTriptsRegistrations(string? path, bool development, bool isTript)
    {
        var identity = ShellIdentity.ForExecutable(path, development);

        Assert.Same(isTript ? ShellIdentity.Tript : ShellIdentity.Development, identity);
    }

    [Fact]
    public void ThePlacementFile_LivesBesideTheSettingsFile()
    {
        var settings = Path.Combine(Path.GetTempPath(), "scratch", "settings.json");

        Assert.Equal(Path.Combine(Path.GetTempPath(), "scratch", "window.json"),
            ShellIdentity.Tript.WindowStatePath(settings));
    }

    [Fact]
    public void StartupRegistration_UsesTheIdentitysEntryName()
    {
        var store = new RecordingStore();
        var registration = new WindowsStartupRegistration(store, isWindows: true,
            ShellIdentity.Development.StartupEntryName);

        registration.Apply(true, "C:\\dev\\Tript.Desktop.exe");
        registration.Apply(false, "C:\\dev\\Tript.Desktop.exe");

        Assert.Equal([ShellIdentity.Development.StartupEntryName, ShellIdentity.Development.StartupEntryName],
            store.Touched);
        Assert.DoesNotContain(WindowsStartupRegistration.EntryName, store.Touched);
    }

    [Fact]
    public void PickerStart_FallsBackToTheNearestExistingParent()
    {
        var root = Directory.CreateTempSubdirectory("tript-picker-").FullName;
        try
        {
            Assert.Equal(root, PickerLocations.ExistingFolderOrParent(Path.Combine(root, "missing", "deeper")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void StartupFailureText_TrimsLongDetailAndPointsAtTheLog()
    {
        var text = StartupFailureDialog.BuildText("Tript could not start.", new string('x', 500), "C:\\logs\\tript.log");

        Assert.StartsWith("Tript could not start.", text, StringComparison.Ordinal);
        Assert.Contains(new string('x', 400) + "...", text, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 401), text, StringComparison.Ordinal);
        Assert.EndsWith("C:\\logs\\tript.log", text, StringComparison.Ordinal);
    }

    private sealed class RecordingStore : IStartupEntryStore
    {
        internal List<string> Touched { get; } = [];

        public void Set(string name, string commandLine) => Touched.Add(name);

        public void Delete(string name) => Touched.Add(name);
    }
}

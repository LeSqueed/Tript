// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.ShellServices;

// The per-user registrations a shell owns. Two shells with the same identity fight over the same
// Run entry, Start Menu shortcut, tray icon and saved placement.
internal sealed record ShellIdentity(
    string StartupEntryName,
    Guid TrayIconGuid,
    string WindowStateFileName,
    bool OwnsStartMenuShortcut)
{
    internal static readonly ShellIdentity Tript = new(
        WindowsStartupRegistration.EntryName,
        WindowsTrayPresence.DefaultIconGuid,
        Settings.SettingsFilePaths.WindowStateFileName,
        OwnsStartMenuShortcut: true);

    // The native UI while it is developed beside the installed app: nothing it registers may
    // replace or remove the installed Tript's. M8 (the cutover) switches Tript.Desktop to Tript.
    internal static readonly ShellIdentity DesktopPreview = new(
        "Tript Desktop (preview)",
        new Guid("3b0f5d1e-6c2a-4f7e-9a51-2d8c7e4b9f10"),
        "window-desktop-preview.json",
        OwnsStartMenuShortcut: false);

    // Beside the settings file, so a scratch --settings-path keeps the placement out of the user's.
    internal string WindowStatePath(string settingsPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? ".", WindowStateFileName);
}

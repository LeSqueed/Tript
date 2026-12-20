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
    // The shipped executable keeps the Photino shell's name: installed launchers (an update never
    // replaces them) start App\Tript.Shell.exe, installed updaters only stage a package holding it, and
    // Windows binds the tray icon GUID to the path that first registered it.
    internal const string ShippedExecutableName = "Tript.Shell";

    // Runs a shipped bundle without touching the installed Tript's registrations (scratch checks).
    internal const string DevelopmentIdentityArgument = "--development-identity";

    internal static readonly ShellIdentity Tript = new(
        WindowsStartupRegistration.EntryName,
        WindowsTrayPresence.DefaultIconGuid,
        Settings.SettingsFilePaths.WindowStateFileName,
        OwnsStartMenuShortcut: true);

    // A development build (Tript.Desktop.exe) runs beside the installed app: nothing it registers may
    // replace or remove the installed Tript's.
    internal static readonly ShellIdentity Development = new(
        "Tript (development build)",
        new Guid("3b0f5d1e-6c2a-4f7e-9a51-2d8c7e4b9f10"),
        "window-development.json",
        OwnsStartMenuShortcut: false);

    internal static ShellIdentity ForExecutable(string? executablePath, bool developmentRequested) =>
        !developmentRequested && IsShippedExecutable(executablePath) ? Tript : Development;

    // Not Path.GetFileNameWithoutExtension: the Linux binary has no extension, so ".Shell" would go.
    private static bool IsShippedExecutable(string? executablePath)
    {
        if (string.IsNullOrEmpty(executablePath))
            return false;

        var name = executablePath[(executablePath.LastIndexOfAny(['/', '\\']) + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return string.Equals(name, ShippedExecutableName, StringComparison.OrdinalIgnoreCase);
    }

    // Beside the settings file, so a scratch --settings-path keeps the placement out of the user's.
    internal string WindowStatePath(string settingsPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath)) ?? ".", WindowStateFileName);
}

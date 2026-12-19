// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Microsoft.Win32;
using Serilog;

namespace Tript.ShellServices;

internal interface IStartupEntryStore
{
    void Set(string name, string commandLine);

    void Delete(string name);
}

internal sealed class RegistryStartupEntryStore : IStartupEntryStore
{
    private const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

    public void Set(string name, string commandLine)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            ?? throw new InvalidOperationException("Windows could not open the per-user startup key.");
        key.SetValue(name, commandLine, RegistryValueKind.String);
    }

    public void Delete(string name)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

internal sealed class WindowsStartupRegistration
{
    internal const string EntryName = "Tript";
    internal const int MaximumCommandLineLength = 260;

    private readonly IStartupEntryStore _store;
    private readonly bool _isWindows;
    private readonly string _entryName;

    internal WindowsStartupRegistration(IStartupEntryStore store, bool isWindows, string entryName = EntryName)
    {
        _store = store;
        _isWindows = isWindows;
        _entryName = entryName;
    }

    internal static WindowsStartupRegistration Create(string entryName = EntryName)
        => new(new RegistryStartupEntryStore(), OperatingSystem.IsWindows(), entryName);

    // Never throws: a registry failure must not stop the shell from starting or saving settings.
    internal void TryApply(bool enabled)
    {
        try
        {
            Apply(enabled, Environment.ProcessPath
                ?? throw new InvalidOperationException("The shell executable path is unavailable."));
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Tript.Shell: could not update Windows startup registration");
        }
    }

    internal void Apply(bool enabled, string executablePath)
    {
        if (!_isWindows)
            return;

        if (!enabled)
        {
            _store.Delete(_entryName);
            return;
        }

        var commandLine = BuildCommandLine(executablePath);
        if (commandLine.Length > MaximumCommandLineLength)
        {
            throw new InvalidOperationException(
                "The Tript executable path is too long for Windows per-user startup registration.");
        }

        _store.Set(_entryName, commandLine);
    }

    internal static string BuildCommandLine(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("An executable path is required.", nameof(executablePath));

        return $"\"{executablePath}\" --startup";
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;

namespace Tript.ShellServices;

// Where the folder and executable pickers open.
internal static class PickerLocations
{
    internal const string RecordingFolderTitle = "Select recordings folder";
    internal const string TrainingFolderTitle = "Select training data folder";
    internal const string ExecutableTitle = "Select game executable";

    internal static string RecordingFolder(AppHost host)
    {
        var configured = host.SettingsStore.Load().Recording.OutputDirectory;
        var defaultPath = string.IsNullOrWhiteSpace(configured)
            ? Tript.Settings.RecordingLocations.DefaultDirectory()
            : configured;
        return ExistingFolderOrParent(defaultPath);
    }

    internal static string TrainingFolder()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
            documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return ExistingFolderOrParent(Path.Combine(documents, "Tript", "training"));
    }

    internal static string Executable() =>
        ExistingFolderOrParent(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    internal static string ExistingFolderOrParent(string path)
    {
        var candidate = Path.GetFullPath(path);
        while (!Directory.Exists(candidate))
        {
            var parent = Directory.GetParent(candidate)?.FullName;
            if (parent is null || string.Equals(parent, candidate, StringComparison.OrdinalIgnoreCase))
                return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            candidate = parent;
        }
        return candidate;
    }
}

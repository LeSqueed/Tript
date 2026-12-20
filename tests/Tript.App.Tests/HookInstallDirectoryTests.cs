// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Obs;
using Tript.TestSupport;
using Xunit;

namespace Tript.App.Tests;

public sealed class HookInstallDirectoryTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tript-hook-layout"));

    private static ObsRuntimeLocations Bundle(string moduleData) => new(
        Path.Combine(Root, "bin", "64bit"),
        Path.Combine(Root, "obs-plugins", "64bit"),
        moduleData,
        Path.Combine(Root, "data", "obs-studio"));

    [WindowsFact]
    public void TheBundleLayout_LoadsModulesFromTheRuntimeDirectory() =>
        Assert.Equal(Path.Combine(Root, "bin", "64bit"),
            Program.HookInstallWorkingDirectory(Bundle(Path.Combine(Root, "data", "obs-plugins"))));

    [WindowsFact]
    public void AnotherDataLayout_LeavesTheWorkingDirectoryAlone() =>
        Assert.Null(Program.HookInstallWorkingDirectory(Bundle(Path.Combine(Root, "plugins-data"))));

    [Fact]
    public void LoadingModules_RunsInTheGivenDirectoryAndRestoresTheOldOne()
    {
        var before = Environment.CurrentDirectory;
        var target = Directory.CreateTempSubdirectory("tript-hook-cwd").FullName;
        try
        {
            var seen = Program.LoadModulesFrom(target, () => Environment.CurrentDirectory);

            Assert.Equal(Path.TrimEndingDirectorySeparator(target), Path.TrimEndingDirectorySeparator(seen),
                ignoreCase: OperatingSystem.IsWindows());
            Assert.Equal(before, Environment.CurrentDirectory);
        }
        finally
        {
            Directory.Delete(target);
        }
    }

    [Fact]
    public void LoadingModulesWithoutADirectory_KeepsTheCurrentOne()
    {
        var before = Environment.CurrentDirectory;

        Assert.Equal(before, Program.LoadModulesFrom(null, () => Environment.CurrentDirectory));
    }
}

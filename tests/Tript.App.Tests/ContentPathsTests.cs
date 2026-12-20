// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App.Content;
using Xunit;

namespace Tript.App.Tests;

public sealed class ContentPathsTests : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), "tript-app-tests", nameof(ContentPathsTests),
        Guid.NewGuid().ToString("N"));
    private readonly string _root;

    public ContentPathsTests()
    {
        _root = Path.Combine(_parent, "recordings");
        Directory.CreateDirectory(Path.Combine(_root, "sessions"));
        Directory.CreateDirectory(Path.Combine(_parent, "recordings-private"));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_parent, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData("sessions/clip.mp4")]
    [InlineData("sessions/my clip.mp4")]
    [InlineData("sessions/my#clip.mp4")]
    [InlineData("sessions/100% real.mp4")]
    [InlineData("sessions/clé.mp4")]
    [InlineData("sessions/my..clip.mp4")]
    public void APathInsideTheRoot_Resolves(string wirePath)
    {
        var expected = Path.GetFullPath(Path.Combine(_root, wirePath.Replace('/', Path.DirectorySeparatorChar)));

        Assert.Equal(expected, ContentPaths.ResolveWithinRoot(_root, wirePath));
    }

    [Theory]
    [InlineData("../sentinel/secret.txt")]
    [InlineData("..\\sentinel\\secret.txt")]
    [InlineData("sessions/../../sentinel/secret.txt")]
    [InlineData("sessions/../../../sentinel/secret.txt")]
    [InlineData("sessions/..")]
    [InlineData("..")]
    public void ATraversal_NeverResolves(string wirePath)
    {
        Assert.Null(ContentPaths.ResolveWithinRoot(_root, wirePath));
    }

    [Fact]
    public void ASiblingFolderSharingTheRootsPrefix_IsNotInsideIt()
    {
        var sibling = Path.Combine(_parent, "recordings-private", "secret.txt");

        Assert.False(Tript.Core.FilePaths.IsUnder(sibling, _root));
        Assert.Null(ContentPaths.ResolveWithinRoot(_root, "../recordings-private/secret.txt"));
    }

    [Fact]
    public void AnAbsolutePathOutsideTheRoot_DoesNotResolve()
    {
        var outside = Path.Combine(_parent, "recordings-private", "secret.txt");

        Assert.Null(ContentPaths.ResolveWithinRoot(_root, outside));
        Assert.Null(ContentPaths.ResolveWithinRoot(_root, outside.Replace(Path.DirectorySeparatorChar, '/')));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ABlankPath_DoesNotResolve(string wirePath)
    {
        Assert.Null(ContentPaths.ResolveWithinRoot(_root, wirePath));
    }
}

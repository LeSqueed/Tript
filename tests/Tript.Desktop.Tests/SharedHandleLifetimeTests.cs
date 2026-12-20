// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Player;
using Xunit;

namespace Tript.Desktop.Tests;

public sealed class SharedHandleLifetimeTests
{
    private readonly List<nint> _closed = [];

    private SharedHandleLifetime Handle(nint value = 42) => new(value, handle =>
    {
        lock (_closed)
            _closed.Add(handle);
    });

    [Fact]
    public void AnImportGetsTheOpenHandleAndClosesItAfterwards()
    {
        var handle = Handle();
        nint seen = 0;

        Assert.True(handle.TryImport(value =>
        {
            seen = value;
            Assert.Empty(_closed);
        }));

        Assert.Equal(42, seen);
        Assert.Equal([(nint)42], _closed);
        handle.Release();
        Assert.Equal([(nint)42], _closed);
    }

    [Fact]
    public void AReleasedHandleIsNeverImported()
    {
        var handle = Handle();
        handle.Release();

        Assert.False(handle.TryImport(_ => Assert.Fail("imported a closed handle")));
        Assert.Equal([(nint)42], _closed);
    }

    [Fact]
    public async Task AReleaseDuringTheImportWaitsForItAndClosesOnce()
    {
        var handle = Handle();
        using var importing = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        var import = Task.Run(() => handle.TryImport(_ =>
        {
            importing.Set();
            finish.Wait();
        }));
        importing.Wait();

        var release = Task.Run(handle.Release);
        Assert.NotSame(release, await Task.WhenAny(release, Task.Delay(100)));
        Assert.Empty(_closed);

        finish.Set();
        Assert.True(await import);
        await release;
        Assert.Equal([(nint)42], _closed);
    }

    [Fact]
    public void AFailedImportStillClosesTheHandle()
    {
        var handle = Handle();

        Assert.Throws<InvalidOperationException>(() =>
            handle.TryImport(_ => throw new InvalidOperationException("OpenSharedResource1 failed")));

        Assert.True(handle.IsClosed);
        Assert.Equal([(nint)42], _closed);
    }
}

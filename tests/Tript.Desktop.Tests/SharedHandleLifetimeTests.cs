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
    public void AReleaseWhileTheImportIsPendingKeepsTheHandleOpen()
    {
        var import = new TaskCompletionSource();
        var handle = Handle();
        handle.Imported(import.Task);

        handle.Release();

        Assert.False(handle.IsClosed);
        Assert.Empty(_closed);

        import.SetResult();

        Assert.True(handle.IsClosed);
        Assert.Equal([(nint)42], _closed);
    }

    [Fact]
    public void TheHandleClosesOnceTheImportCompletesEvenBeforeRelease()
    {
        var import = new TaskCompletionSource();
        var handle = Handle();
        handle.Imported(import.Task);

        import.SetResult();
        handle.Release();

        Assert.Equal([(nint)42], _closed);
    }

    [Fact]
    public void WithoutAnImportReleaseClosesTheHandle()
    {
        var handle = Handle();

        handle.Release();
        handle.Release();

        Assert.Equal([(nint)42], _closed);
    }

    [Fact]
    public void AFailedImportIsReportedAndClosesTheHandle()
    {
        Exception? reported = null;
        var import = new TaskCompletionSource();
        var handle = Handle();
        handle.Imported(import.Task, exception => reported = exception);
        handle.Release();

        import.SetException(new InvalidOperationException("OpenSharedResource1 failed"));

        Assert.IsType<InvalidOperationException>(reported);
        Assert.Equal([(nint)42], _closed);
    }
}

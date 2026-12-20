// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.Player;

// Owns the NT handle a ring texture is shared through. The compositor opens that handle on its own
// thread some time after ImportImage returns, so closing it on release, before the import ran,
// made the open fail (OpenSharedResource1, E_INVALIDARG) in an unobserved task. Once the import has
// settled the compositor holds its own reference, so the handle is closed then, and only once.
internal sealed class SharedHandleLifetime(nint handle, Action<nint> close)
{
    private Task? _import;
    private int _closed;

    public nint Handle { get; } = handle;

    public bool IsClosed => Volatile.Read(ref _closed) == 1;

    // Called with the import's ImportCompleted task. Its fault is observed here and reported, so it
    // never reaches the unobserved-task handler.
    public void Imported(Task import, Action<Exception>? failed = null)
    {
        _import = import;
        import.ContinueWith(task =>
        {
            if (task.Exception is { } exception)
                failed?.Invoke(exception.GetBaseException());
            Close();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // The texture is no longer wanted. Without an import the handle goes now; with one, when it settles.
    public void Release()
    {
        if (_import is null || _import.IsCompleted)
            Close();
    }

    private void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
            close(Handle);
    }
}

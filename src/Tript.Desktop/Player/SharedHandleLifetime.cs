// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.Player;

// Owns the NT handle a ring texture is shared through. The compositor opens it on its own thread,
// some time after the texture was made, and the texture may be released before that. Closing the
// handle first made the open fail (OpenSharedResource1, E_INVALIDARG), so the open and the release
// are serialised: a released handle is never opened, and an opened one is closed right after,
// because the import then holds its own reference to the texture.
internal sealed class SharedHandleLifetime(nint handle, Action<nint> close)
{
    private readonly object _gate = new();
    private bool _closed;

    public nint Handle { get; } = handle;

    public bool IsClosed
    {
        get
        {
            lock (_gate)
                return _closed;
        }
    }

    // Runs import with the handle unless it was released already; false when it was. The handle is
    // closed afterwards, also when import throws.
    public bool TryImport(Action<nint> import)
    {
        lock (_gate)
        {
            if (_closed)
                return false;
            _closed = true;
            try
            {
                import(Handle);
            }
            finally
            {
                close(Handle);
            }
            return true;
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            if (_closed)
                return;
            _closed = true;
        }
        close(Handle);
    }
}

// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.Player;

// A control that shows an MpvPlayer's video. Each platform has its own: D3D11 on Windows, OpenGL
// elsewhere.
internal interface IVideoOutput
{
    // Raised once the render context exists. vo=libmpv cannot open a file's video before then, so
    // nothing should be loaded until this fires.
    event Action? Ready;

    event Action<string>? Log;
}

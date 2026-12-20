// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Player.Model;

namespace Tript.Desktop.Player;

// What the player view model drives. Implemented over mpv; faked in tests.
internal interface IPlaybackEngine
{
    void Load(string path, bool play);

    // exact: land on the asked-for frame (bookmarks, clip points, keyboard steps); otherwise the
    // nearest keyframe, which keeps up while scrubbing.
    void Seek(double seconds, bool exact);

    void SetPaused(bool paused);

    void SetVolume(double volume);

    void SetMuted(bool muted);

    void SetSpeed(double speed);

    void SetLoop(IReadOnlyList<TimelineRegion> regions, string? selectedRegionId);

    // One track (mpv aid), every track mixed by mixGraph (lavfi-complex), or neither for the file's
    // default. Load goes back to the default.
    void SelectAudio(int? trackId, string? mixGraph);
}

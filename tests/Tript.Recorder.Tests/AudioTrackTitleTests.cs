// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Recorder;
using Xunit;

namespace Tript.Recorder.Tests;

// The audio encoder's name is what OBS writes into the file as the track title.
public sealed class AudioTrackTitleTests
{
    [Theory]
    [InlineData("Game", 0, "Game")]
    [InlineData("  Discord + Mic ", 1, "Discord + Mic")]
    [InlineData("", 2, "Track 3")]
    [InlineData("   ", 0, "Track 1")]
    public void TheTitleIsTheTracksNameFromSettings(string name, int mixerIndex, string title) =>
        Assert.Equal(title, ObsAudioRoutingSink.TrackTitle(name, mixerIndex));
}

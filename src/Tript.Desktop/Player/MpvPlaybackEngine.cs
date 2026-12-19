// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Tript.Desktop.Player.Model;
using Tript.Desktop.Player.Mpv;

namespace Tript.Desktop.Player;

// IPlaybackEngine over one MpvPlayer. Loops the selected segment on mpv's event thread.
internal sealed class MpvPlaybackEngine : IPlaybackEngine
{
    private readonly MpvPlayer _player;
    private readonly RegionLooper _looper = new();
    private volatile bool _paused = true;
    private volatile bool _ended;

    public MpvPlaybackEngine(MpvPlayer player)
    {
        _player = player;
        _player.PausedChanged += paused => _paused = paused;
        _player.EndReachedChanged += ended => _ended = ended;
        _player.PositionChanged += OnPosition;
    }

    public void Load(string path, bool play)
    {
        _looper.Reset();
        _ended = false;
        _player.SetProperty("pause", play ? "no" : "yes");
        _player.Load(path);
    }

    public void Seek(double seconds, bool exact)
    {
        _looper.Reset();
        _player.Seek(seconds, exact);
    }

    public void SetPaused(bool paused)
    {
        // keep-open parks a finished file on its last frame; playing again starts over, as a
        // <video> element does.
        if (!paused && _ended)
            _player.Seek(0, exact: true);
        _player.SetProperty("pause", paused ? "yes" : "no");
    }

    public void SetVolume(double volume) =>
        _player.SetProperty("volume", (Math.Clamp(volume, 0, 1) * 100).ToString("0.##", CultureInfo.InvariantCulture));

    public void SetMuted(bool muted) => _player.SetProperty("mute", muted ? "yes" : "no");

    public void SetSpeed(double speed) =>
        _player.SetProperty("speed", speed.ToString(CultureInfo.InvariantCulture));

    public void SetLoop(IReadOnlyList<TimelineRegion> regions, string? selectedRegionId) =>
        _looper.SetRegions(regions, selectedRegionId);

    private void OnPosition(double position)
    {
        if (_looper.Observe(position, !_paused) is { } target)
            _player.Seek(target, exact: true);
    }
}

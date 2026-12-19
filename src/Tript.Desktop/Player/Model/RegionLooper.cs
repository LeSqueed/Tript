// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Desktop.Player.Model;

// useRegionLooping's loop-back, run against every position the player reports rather than the
// throttled UI copy, so the selected segment loops on the frame it ends. Fed from the player's
// event thread; the segments are swapped in whole from the UI thread.
internal sealed class RegionLooper
{
    private volatile Snapshot _snapshot = new([], null);
    private double? _previous;

    public void SetRegions(IReadOnlyList<TimelineRegion> regions, string? selectedRegionId) =>
        _snapshot = new Snapshot(regions, selectedRegionId);

    // Forget the last sample: a new file or an explicit seek is not playback crossing an end.
    public void Reset() => _previous = null;

    // The time to seek back to, or null to keep playing.
    public double? Observe(double time, bool playing)
    {
        var previous = _previous;
        _previous = time;
        if (previous is not { } before)
            return null;
        var snapshot = _snapshot;
        var (region, loopBack) = ClipLoop.Decide(time, before, playing, snapshot.Regions, snapshot.SelectedId);
        if (!loopBack || region is null)
            return null;
        _previous = region.Start;
        return region.Start;
    }

    private sealed record Snapshot(IReadOnlyList<TimelineRegion> Regions, string? SelectedId);
}

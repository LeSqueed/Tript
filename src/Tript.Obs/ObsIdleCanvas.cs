// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

namespace Tript.Obs;

// libobs renders the canvas at its configured size and rate for as long as video is initialised,
// whether or not anything is on it: an idle 1440p60 canvas costs a render thread and GPU time all
// day. Between recordings the canvas shrinks to a token size and rate, and the canvas it replaced
// comes back before anything is captured. Only size and rate move; the colour format stays with
// RecorderColourPolicy, which sets it per session.
// Not thread-safe: the caller serialises Shrink and Restore.
public sealed class ObsIdleCanvas
{
    public const uint Width = 320;
    public const uint Height = 180;

    // Not lower: obs_reset_video waits for the render thread to wake for its next frame, so the idle
    // frame interval is added to every recording start (measured: ~0.5 s on average at 1 fps).
    public const uint FramesPerSecond = 10;

    private readonly ObsRuntime _runtime;
    private ObsVideoSettings? _replaced;

    public ObsIdleCanvas(ObsRuntime runtime)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        _runtime = runtime;
    }

    public bool IsIdle => _replaced is not null;

    // CurrentlyActive while an output or a raw frame callback is attached; the canvas is unchanged then.
    public ObsVideoResetResult Shrink()
    {
        if (_replaced is not null)
            return ObsVideoResetResult.Success;

        if (!_runtime.TryGetVideoInfo(out var current) || current is null)
            return ObsVideoResetResult.Failed;

        var result = _runtime.ResetVideo(Idle(current));
        if (result == ObsVideoResetResult.Success)
            _replaced = current;
        return result;
    }

    public ObsVideoResetResult Restore()
    {
        if (_replaced is not { } replaced)
            return ObsVideoResetResult.Success;

        if (!_runtime.TryGetVideoInfo(out var current) || current is null)
            return ObsVideoResetResult.Failed;

        var result = _runtime.ResetVideo(Restored(current, replaced));
        if (result == ObsVideoResetResult.Success)
            _replaced = null;
        return result;
    }

    internal static ObsVideoSettings Idle(ObsVideoSettings current) => current with
    {
        BaseWidth = Width,
        BaseHeight = Height,
        OutputWidth = Width,
        OutputHeight = Height,
        FpsNumerator = FramesPerSecond,
        FpsDenominator = 1
    };

    internal static ObsVideoSettings Restored(ObsVideoSettings current, ObsVideoSettings replaced) => current with
    {
        BaseWidth = replaced.BaseWidth,
        BaseHeight = replaced.BaseHeight,
        OutputWidth = replaced.OutputWidth,
        OutputHeight = replaced.OutputHeight,
        FpsNumerator = replaced.FpsNumerator,
        FpsDenominator = replaced.FpsDenominator
    };
}

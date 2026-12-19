// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Serilog;
using Tript.Obs;
using Tript.Recorder;

namespace Tript.App;

// The canvas runs at the recording size and rate only while something uses it: a recording from the
// moment it claims the canvas (before the hook wait, since libobs ticks capture sources once per
// canvas frame) until it is finalised, or the capture held open for sharing, which publishes a frame
// per canvas render. Otherwise it idles at ObsIdleCanvas's token size and rate.
// Each method takes _recorderGate itself because FinishStartRecording runs outside it on the
// no-hook-wait path; the gate is re-entrant, so calls from inside it are fine.
internal sealed partial class AppHost
{
    private ObsIdleCanvas? _idleCanvas;
    private bool _recordingClaimsCanvas;

    private ObsIdleCanvas? IdleCanvas => _runtime is null ? null : _idleCanvas ??= new ObsIdleCanvas(_runtime);

    // False only when the recording canvas could not be restored; recording on the idle canvas
    // would produce a 320x180, 1 fps file, so the caller refuses to start instead.
    private bool ClaimCanvasForRecording()
    {
        lock (_recorderGate)
        {
            _recordingClaimsCanvas = true;
            if (RestoreRecordingCanvas())
                return true;

            _recordingClaimsCanvas = false;
            return false;
        }
    }

    private void ReleaseCanvasClaim()
    {
        lock (_recorderGate)
        {
            _recordingClaimsCanvas = false;
            IdleCanvasIfUnused();
        }
    }

    private void IdleCanvasIfUnused()
    {
        lock (_recorderGate)
        {
            if (IdleCanvas is not { IsIdle: false } canvas)
                return;

            if (_recordingClaimsCanvas || _captureHeldForSharing || _shuttingDown || _disposed || GraphicsDeviceLost)
                return;

            if (_recorder is not null && _recorder.Snapshot.State != RecorderState.Idle)
                return;

            try
            {
                var result = canvas.Shrink();
                if (result == ObsVideoResetResult.Success)
                    Log.Debug("AppHost: the canvas idles at {Width}x{Height}, {Fps} fps",
                        ObsIdleCanvas.Width, ObsIdleCanvas.Height, ObsIdleCanvas.FramesPerSecond);
                else
                    Log.Information("AppHost: the canvas stays at the recording size: obs_reset_video reported {Result}",
                        result);
            }
            catch (Exception exception) when (exception is ObsException or ObjectDisposedException)
            {
                Log.Warning(exception, "AppHost: the canvas could not be shrunk; it stays at the recording size");
            }
        }
    }

    private bool RestoreRecordingCanvas()
    {
        lock (_recorderGate)
        {
            if (IdleCanvas is not { IsIdle: true } canvas)
                return true;

            try
            {
                var result = canvas.Restore();
                if (result == ObsVideoResetResult.Success)
                    return true;

                Log.Error("AppHost: the recording canvas could not be restored: obs_reset_video reported {Result}",
                    result);
            }
            catch (Exception exception) when (exception is ObsException or ObjectDisposedException)
            {
                Log.Error(exception, "AppHost: the recording canvas could not be restored");
            }

            return false;
        }
    }
}

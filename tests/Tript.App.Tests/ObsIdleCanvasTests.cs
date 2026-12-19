// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Obs;
using Xunit;

namespace Tript.App.Tests;

public sealed class ObsIdleCanvasTests
{
    private static readonly ObsVideoSettings Recording = new()
    {
        BaseWidth = 2560,
        BaseHeight = 1440,
        OutputWidth = 2560,
        OutputHeight = 1440,
        FpsNumerator = 60000,
        FpsDenominator = 1001,
        OutputFormat = ObsVideoFormat.P010,
        ColorSpace = ObsColorSpace.Rec2100Pq,
        Range = ObsVideoRange.Full,
        Adapter = 1,
        ScaleType = ObsScaleType.Lanczos
    };

    [Fact]
    public void Idle_ShrinksSizeAndRate()
    {
        var idle = ObsIdleCanvas.Idle(Recording);

        Assert.Equal(ObsIdleCanvas.Width, idle.BaseWidth);
        Assert.Equal(ObsIdleCanvas.Height, idle.BaseHeight);
        Assert.Equal(ObsIdleCanvas.Width, idle.OutputWidth);
        Assert.Equal(ObsIdleCanvas.Height, idle.OutputHeight);
        Assert.Equal(ObsIdleCanvas.FramesPerSecond, idle.FpsNumerator);
        Assert.Equal(1u, idle.FpsDenominator);
    }

    // The graphics module and adapter cannot change on a reset, and the colour belongs to the session.
    [Fact]
    public void Idle_KeepsEverythingButSizeAndRate()
    {
        var idle = ObsIdleCanvas.Idle(Recording);

        Assert.Equal(Recording.GraphicsModule, idle.GraphicsModule);
        Assert.Equal(Recording.Adapter, idle.Adapter);
        Assert.Equal(Recording.OutputFormat, idle.OutputFormat);
        Assert.Equal(Recording.ColorSpace, idle.ColorSpace);
        Assert.Equal(Recording.Range, idle.Range);
        Assert.Equal(Recording.GpuConversion, idle.GpuConversion);
        Assert.Equal(Recording.ScaleType, idle.ScaleType);
    }

    // libobs rounds the output down (1366 becomes 1364); the size read back must survive the round trip.
    [Fact]
    public void Restored_ReturnsTheReplacedSizeAndRateExactly()
    {
        var replaced = Recording with { OutputWidth = 1364, OutputHeight = 768, BaseWidth = 1366, BaseHeight = 768 };

        var restored = ObsIdleCanvas.Restored(ObsIdleCanvas.Idle(replaced), replaced);

        Assert.Equal(replaced, restored);
    }

    [Fact]
    public void Restored_KeepsTheColourTheCanvasHasNow()
    {
        var sdrNow = ObsIdleCanvas.Idle(Recording) with
        {
            OutputFormat = ObsVideoFormat.Nv12,
            ColorSpace = ObsColorSpace.Rec709,
            Range = ObsVideoRange.Partial
        };

        var restored = ObsIdleCanvas.Restored(sdrNow, Recording);

        Assert.Equal(Recording.BaseWidth, restored.BaseWidth);
        Assert.Equal(Recording.FpsNumerator, restored.FpsNumerator);
        Assert.Equal(Recording.FpsDenominator, restored.FpsDenominator);
        Assert.Equal(ObsVideoFormat.Nv12, restored.OutputFormat);
        Assert.Equal(ObsColorSpace.Rec709, restored.ColorSpace);
        Assert.Equal(ObsVideoRange.Partial, restored.Range);
    }
}

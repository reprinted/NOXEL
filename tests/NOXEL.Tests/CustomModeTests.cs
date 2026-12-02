// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Display;
using Xunit;

namespace Noxel.Tests;

public class CustomModeTests
{
    // Synthetic monitor: native 1920x1080, range 48-165 Hz, 600 MHz max pixel clock, plus a 120 Hz CTA timing (297 MHz).
    private static CustomModeRules.Limits Limits() =>
        CustomModeRules.FromEdid(EdidParser.Parse(EdidBuilder.Join(EdidBuilder.Base(1), EdidBuilder.Cta())))!;

    [Fact]
    public void Limits_ComeFromTheEdid()
    {
        var l = Limits();
        Assert.Equal((1920, 1080), (l.NativeWidth, l.NativeHeight));
        Assert.Equal(48, l.MinRefreshHz);
        Assert.Equal(165, l.MaxRefreshHz);
        Assert.Equal(600, l.MaxPixelClockMHz, 1);
    }

    [Theory]
    [InlineData(1440, 1080, 144, true)]
    [InlineData(1280, 960, 165, true)]
    [InlineData(1920, 1080, 166, false)]   // above declared range
    [InlineData(1440, 1080, 30, false)]    // below declared range
    [InlineData(2560, 1440, 60, true)]     // larger than native: GPU-scaled, monitor still gets 1920x1080
    [InlineData(3841, 2160, 60, false)]    // more than twice native
    [InlineData(600, 400, 60, false)]      // too small
    public void WhyNot_StaysInsideDeclaredLimits(int w, int h, int hz, bool allowed)
    {
        Assert.Equal(allowed, CustomModeRules.WhyNot(w, h, hz, Limits(), rotated: false) is null);
    }

    [Fact]
    public void NoEdid_OrRotated_IsRefused()
    {
        Assert.NotNull(CustomModeRules.WhyNot(1440, 1080, 60, null, rotated: false));
        Assert.Null(CustomModeRules.FromEdid(null));
        Assert.Contains("landscape", CustomModeRules.WhyNot(1440, 1080, 60, Limits(), rotated: true));
    }

    [Fact]
    public void TimingSize_IsNeverLargerThanNative()
    {
        Assert.Equal((1920, 1080, true), CustomModeRules.TimingSize(1600, 1080, Limits()));
        Assert.Equal((1920, 1080, false), CustomModeRules.TimingSize(1920, 1080, Limits()));
        Assert.Equal((1920, 1080, true), CustomModeRules.TimingSize(2160, 1620, Limits()));
        Assert.Equal((1920, 1080, true), CustomModeRules.TimingSize(2000, 1000, Limits()));
    }

    [Fact]
    public void PixelClock_IsCheckedAgainstTheDeclaredMaximum()
    {
        Assert.Null(CustomModeRules.WhyNotClock(400, Limits()));
        Assert.NotNull(CustomModeRules.WhyNotClock(650, Limits()));
        Assert.NotNull(CustomModeRules.WhyNotClock(0, Limits()));
    }
}

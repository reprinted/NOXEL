// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Infrastructure;
using Xunit;

namespace Noxel.Tests;

/// <summary>The smooth scrolling setting: on glides, off (or reduced motion) jumps at once.</summary>
public class WheelScrollingTests
{
    private const double Notch = 114; // 3 lines × 38 px

    [Fact]
    public void Off_JumpsAtOnce_OneNotchPerStep()
    {
        var s = WheelScrolling.Next(smooth: false, wheelDelta: -120, offset: 0, scrollable: 1000, pixelsPerNotch: Notch);
        Assert.False(s.Animate);
        Assert.Equal(114, s.Target);
        Assert.Equal(0, s.Direction);
    }

    [Fact]
    public void Off_IgnoresAPendingGlide()
    {
        var s = WheelScrolling.Next(false, -120, offset: 100, scrollable: 1000, Notch, pendingTarget: 500, pendingDirection: 1);
        Assert.False(s.Animate);
        Assert.Equal(214, s.Target);
    }

    [Fact]
    public void On_Glides_AndExtendsAGlideInTheSameDirection()
    {
        var first = WheelScrolling.Next(true, -120, offset: 0, scrollable: 1000, Notch);
        Assert.True(first.Animate);
        Assert.Equal(114, first.Target);
        Assert.Equal(1, first.Direction);
        var second = WheelScrolling.Next(true, -120, offset: 40, scrollable: 1000, Notch, first.Target, first.Direction);
        Assert.True(second.Animate);
        Assert.Equal(228, second.Target);
    }

    [Fact]
    public void On_ReversingStartsFromWhereThePageIs()
    {
        var s = WheelScrolling.Next(true, 120, offset: 300, scrollable: 1000, Notch, pendingTarget: 500, pendingDirection: 1);
        Assert.True(s.Animate);
        Assert.Equal(186, s.Target);
        Assert.Equal(-1, s.Direction);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HighResolutionSteps_FollowAtOnce(bool smooth)
    {
        var s = WheelScrolling.Next(smooth, -30, offset: 100, scrollable: 1000, Notch);
        Assert.False(s.Animate);
        Assert.Equal(128.5, s.Target, 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StaysWithinThePage(bool smooth)
    {
        Assert.Equal(0, WheelScrolling.Next(smooth, 360, offset: 50, scrollable: 1000, Notch).Target);
        Assert.Equal(1000, WheelScrolling.Next(smooth, -360, offset: 950, scrollable: 1000, Notch).Target);
    }

    [Fact]
    public void NothingToScroll_StaysPut()
    {
        var s = WheelScrolling.Next(true, -120, offset: 0, scrollable: 0, Notch);
        Assert.Equal(0, s.Target);
        Assert.False(s.Animate);
    }
}

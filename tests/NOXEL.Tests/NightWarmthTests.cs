// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Color;
using Xunit;

namespace Noxel.Tests;

public class NightWarmthTests
{
    private static readonly NightWarmthSettings Fixed = new() { Enabled = true, Start = new(21, 0, 0), End = new(7, 0, 0), Warmth = 40, FadeMinutes = 30 };

    [Theory]
    [InlineData(12, 0, 0.0)]
    [InlineData(21, 0, 0.0)]     // fade starts
    [InlineData(21, 15, 0.5)]    // halfway through the fade-in
    [InlineData(23, 0, 1.0)]
    [InlineData(3, 0, 1.0)]      // after midnight, yesterday's window
    [InlineData(6, 45, 0.5)]     // fading out
    [InlineData(7, 0, 0.0)]
    public void FixedTimes_FadeInAndOut(int h, int m, double expected)
    {
        Assert.Equal(expected, NightWarmth.Factor(Fixed, new DateTime(2026, 6, 10, h, m, 0), TimeSpan.Zero), 3);
    }

    [Fact]
    public void Disabled_OrZeroWarmth_IsOff()
    {
        Assert.Equal(0, NightWarmth.Factor(Fixed with { Enabled = false }, new DateTime(2026, 6, 10, 23, 0, 0), TimeSpan.Zero));
        Assert.Equal(0, NightWarmth.Factor(Fixed with { Warmth = 0 }, new DateTime(2026, 6, 10, 23, 0, 0), TimeSpan.Zero));
    }

    [Fact]
    public void SunTimes_MatchKnownValues()
    {
        // London, 21 June 2026 (UTC+1): sunrise ~04:43, sunset ~21:21.
        var off = TimeSpan.FromHours(1);
        var rise = NightWarmth.SunTime(new DateTime(2026, 6, 21), 51.5074, -0.1278, off, rising: true)!.Value;
        var set = NightWarmth.SunTime(new DateTime(2026, 6, 21), 51.5074, -0.1278, off, rising: false)!.Value;
        Assert.InRange(rise.TotalMinutes, 4 * 60 + 38, 4 * 60 + 48);
        Assert.InRange(set.TotalMinutes, 21 * 60 + 16, 21 * 60 + 26);
        // Tromsø in June: midnight sun, no sunset.
        Assert.Null(NightWarmth.SunTime(new DateTime(2026, 6, 21), 69.6496, 18.956, TimeSpan.FromHours(2), rising: false));
    }

    [Fact]
    public void NextCheck_IsShortDuringFades_AndJumpsOtherwise()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), NightWarmth.NextCheck(Fixed, new DateTime(2026, 6, 10, 21, 10, 0), TimeSpan.Zero));
        Assert.True(NightWarmth.NextCheck(Fixed, new DateTime(2026, 6, 10, 12, 0, 0), TimeSpan.Zero) >= TimeSpan.FromHours(8));
    }
}

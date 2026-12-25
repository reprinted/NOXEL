// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Infrastructure;
using Xunit;

namespace Noxel.Tests;

/// <summary>A slow native host right after Windows starts puts startup steps off instead of stopping NOXEL.</summary>
public class StartupStepsTests
{
    [Fact]
    public void AStepThatTimesOut_IsPutOff_NotFatal()
    {
        bool ok = StartupSteps.TryRun("hotkeys", () => throw new TimeoutException("Native host did not respond."));
        Assert.False(ok);
    }

    [Fact]
    public void AStepThatFinishes_Counts()
    {
        int runs = 0;
        Assert.True(StartupSteps.TryRun("hotkeys", () => runs++));
        Assert.Equal(1, runs);
    }

    [Fact]
    public void OtherErrors_StillFail()
    {
        Assert.Throws<InvalidOperationException>(() => StartupSteps.TryRun("tray", () => throw new InvalidOperationException("broken")));
    }

    [Fact]
    public void AValueStepThatTimesOut_ReturnsTheFallback()
    {
        var r = StartupSteps.TryRun<(bool, string)>("color effect probe",
            () => throw new TimeoutException("Native host did not respond."), (false, StartupSteps.ColorEffectBusy), out bool timedOut);
        Assert.True(timedOut);
        Assert.False(r.Item1);
        Assert.Equal(StartupSteps.ColorEffectBusy, r.Item2);
    }

    [Fact]
    public void AValueStepThatFinishes_ReturnsItsValue()
    {
        var r = StartupSteps.TryRun("probe", () => (true, ""), (false, "busy"), out bool timedOut);
        Assert.False(timedOut);
        Assert.True(r.Item1);
    }

    [Fact]
    public void Retries_StartQuick_AndLastAFewMinutes()
    {
        var d = StartupSteps.RetryDelays;
        Assert.True(d[0] <= TimeSpan.FromSeconds(2));
        Assert.All(d, x => Assert.InRange(x, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10)));
        var total = TimeSpan.FromTicks(d.Sum(x => x.Ticks));
        Assert.InRange(total, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5));
    }
}

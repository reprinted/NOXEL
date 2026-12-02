// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Display;
using Xunit;

namespace Noxel.Tests;

public class DisplayLayoutTests
{
    private static MonitorInfo M(string id, bool active = true, bool primary = false, int x = 0, int y = 0) => new()
    {
        DeviceName = active ? @"\.\" + id : "", StableId = id, EdidKey = "TST0001", FriendlyName = id,
        IsActive = active, IsPrimary = primary, PositionX = x, PositionY = y,
    };

    [Fact]
    public void Shift_MovesTheChosenDisplayToOrigin_AndKeepsRelativeLayout()
    {
        // Primary 1920x1080 at 0,0; portrait 1080x1920 to its right, top aligned.
        var before = new List<(int X, int Y)> { (0, 0), (1920, 0) };
        var after = DisplayLayout.Shift(before, 1920, 0);
        Assert.Equal(new[] { (-1920, 0), (0, 0) }, after);
        // Relative offsets are unchanged.
        Assert.Equal(before[1].X - before[0].X, after[1].X - after[0].X);
        Assert.Equal(before[1].Y - before[0].Y, after[1].Y - after[0].Y);
    }

    [Fact]
    public void Shift_HandlesNegativePositions()
    {
        var after = DisplayLayout.Shift(new List<(int X, int Y)> { (0, 0), (-1080, -420) }, -1080, -420);
        Assert.Equal(new[] { (1080, 420), (0, 0) }, after);
    }

    [Fact]
    public void WhyNotPrimary_Rules()
    {
        var a = M("A", primary: true); var b = M("B", x: 1920); var off = M("C", active: false);
        var all = new[] { a, b, off };
        Assert.Null(DisplayLayout.WhyNotPrimary(b, all));
        Assert.Null(DisplayLayout.WhyNotPrimary(a, all));                 // already primary: nothing to block
        Assert.NotNull(DisplayLayout.WhyNotPrimary(off, all));            // not on the desktop
        var solo = M("solo");
        Assert.NotNull(DisplayLayout.WhyNotPrimary(solo, new[] { solo, off }));  // only one display on the desktop
    }
}

public class ArrangementTests
{
    private static LayoutRect R(string n, int x, int y, int w, int h) => new(n, n, x, y, w, h);

    [Fact]
    public void Snap_ToRightEdge_AndAlignsTops()
    {
        var rects = new List<LayoutRect> { R("A", 0, 0, 1920, 1080), R("B", 3000, 500, 1080, 1920) };
        var (x, y) = DisplayLayout.Snap(rects, 1, 1950, 25, snap: 40);
        Assert.Equal((1920, 0), (x, y));     // touching A's right edge, top aligned (25 is within 40)
    }

    [Fact]
    public void Snap_NeverOverlaps_AndKeepsEdgeContact()
    {
        var rects = new List<LayoutRect> { R("A", 0, 0, 1920, 1080), R("B", 1920, 0, 1080, 1920) };
        // Dragged into the middle of A: must end beside it, not on top of it.
        var (x, y) = DisplayLayout.Snap(rects, 1, 400, 100, snap: 10);
        var moved = rects[1] with { X = x, Y = y };
        Assert.False(DisplayLayout.Overlaps(moved, rects[0]));
        Assert.True(DisplayLayout.Touches(moved, rects[0]));
    }

    [Fact]
    public void Snap_FarBelow_StaysAttached()
    {
        var rects = new List<LayoutRect> { R("A", 0, 0, 1920, 1080), R("B", 1920, 0, 1920, 1080) };
        var (x, y) = DisplayLayout.Snap(rects, 1, 5000, 9000, snap: 10);
        Assert.True(DisplayLayout.Touches(rects[1] with { X = x, Y = y }, rects[0]));
    }

    [Fact]
    public void WhyInvalid_FindsOverlapAndGaps()
    {
        Assert.Null(DisplayLayout.WhyInvalid(new[] { R("A", 0, 0, 1920, 1080), R("B", 1920, -200, 1080, 1920) }));
        Assert.Contains("overlap", DisplayLayout.WhyInvalid(new[] { R("A", 0, 0, 1920, 1080), R("B", 1900, 0, 1080, 1920) }));
        Assert.Contains("doesn't touch", DisplayLayout.WhyInvalid(new[] { R("A", 0, 0, 1920, 1080), R("B", 1930, 0, 1080, 1920) }));
        // Corner contact only isn't enough.
        Assert.Contains("doesn't touch", DisplayLayout.WhyInvalid(new[] { R("A", 0, 0, 1920, 1080), R("B", 1920, 1080, 1080, 1920) }));
    }

    [Fact]
    public void Normalize_PutsPrimaryAtOrigin()
    {
        var n = DisplayLayout.Normalize(new[] { R("A", 300, -200, 1920, 1080), R("B", 2220, -200, 1080, 1920) }, 0);
        Assert.Equal((0, 0), (n[0].X, n[0].Y));
        Assert.Equal((1920, 0), (n[1].X, n[1].Y));
    }
}

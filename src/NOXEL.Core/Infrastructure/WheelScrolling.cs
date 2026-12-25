// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Infrastructure;

/// <summary>
/// Where one mouse-wheel step takes a page, and whether it glides there. Kept here (not in the app) so it can be tested.
/// Smooth scrolling on: a full notch glides, notches during a glide extend it, reversing starts from where the page is.
/// Smooth scrolling off (or reduced motion): every step jumps at once. WinUI's own wheel handling always glides
/// (~150 ms), so "off" has to be done by NOXEL rather than by leaving the scroller native.
/// High-resolution steps (precision touchpads, free-spinning wheels) always follow 1:1 at once.
/// </summary>
public static class WheelScrolling
{
    /// <summary>The new scroll position, whether to animate to it, and the glide direction to remember (0 = none).</summary>
    public readonly record struct Step(double Target, bool Animate, int Direction);

    public const int NotchDelta = 120;

    public static Step Next(bool smooth, int wheelDelta, double offset, double scrollable, double pixelsPerNotch,
        double pendingTarget = double.NaN, int pendingDirection = 0)
    {
        if (wheelDelta == 0 || scrollable <= 0) return new Step(offset, false, 0);
        int dir = wheelDelta > 0 ? -1 : 1;
        double pixels = pixelsPerNotch * Math.Abs(wheelDelta) / NotchDelta;
        bool fullNotch = Math.Abs(wheelDelta) % NotchDelta == 0;
        if (!smooth || !fullNotch)
            return new Step(Math.Clamp(offset + dir * pixels, 0, scrollable), false, 0);
        double from = double.IsNaN(pendingTarget) || pendingDirection != dir ? offset : pendingTarget;
        return new Step(Math.Clamp(from + dir * pixels, 0, scrollable), true, dir);
    }
}

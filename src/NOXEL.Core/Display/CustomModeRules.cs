// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Display;

/// <summary>
/// Limits for creating a custom resolution / refresh rate. What the monitor receives is always bounded by what it
/// declares in its EDID: a timing no larger than its native resolution, inside its refresh range, at no higher pixel
/// clock. A desktop larger than native (up to twice native per side) is allowed the way NVIDIA Control Panel does it:
/// the monitor gets its native timing and the GPU scales the desktop. Without an EDID nothing is allowed.
/// </summary>
public static class CustomModeRules
{
    public const int MinWidth = 640, MinHeight = 480, MinRefresh = 24;

    /// <summary>The monitor's declared limits, from its EDID.</summary>
    public sealed record Limits(int NativeWidth, int NativeHeight, int MinRefreshHz, int MaxRefreshHz, double MaxPixelClockMHz);

    public static Limits? FromEdid(EdidInfo? e)
    {
        if (e?.Preferred is not { } p) return null;
        int nativeW = e.Timings.Where(t => !t.Interlaced).Select(t => t.Width).DefaultIfEmpty(p.Width).Max();
        int nativeH = e.Timings.Where(t => !t.Interlaced && t.Width == nativeW).Select(t => t.Height).DefaultIfEmpty(p.Height).Max();
        int maxTiming = (int)Math.Floor(e.MaxTimingRefresh + 0.01);
        int minV = e.Range?.MinV ?? MinRefresh;
        int maxV = e.Range?.MaxV is int rv && rv > 0 ? rv : maxTiming;
        double declaredClock = e.Timings.Where(t => t.PixelClockMHz > 0).Select(t => t.PixelClockMHz).DefaultIfEmpty(0).Max();
        double maxClock = e.Range?.MaxPixelClockMHz is int rc && rc > 0 ? Math.Max(rc, declaredClock) : declaredClock;
        if (maxV <= 0 || maxClock <= 0) return null;
        return new Limits(nativeW, nativeH, Math.Max(MinRefresh, minV), maxV, maxClock);
    }

    /// <summary>Why this custom mode can't be created, or null if it is within the monitor's declared limits.</summary>
    public static string? WhyNot(int width, int height, int refreshHz, Limits? limits, bool rotated)
    {
        if (rotated) return "Custom resolutions can only be created while this display is in landscape orientation.";
        if (limits is null) return "NOXEL can't read this monitor's declared limits (EDID), so it won't create a custom resolution for it.";
        if (width < MinWidth || height < MinHeight) return $"Custom resolutions start at {MinWidth}×{MinHeight}.";
        if (width > limits.NativeWidth * 2 || height > limits.NativeHeight * 2)
            return $"That's more than twice this monitor's native {limits.NativeWidth}×{limits.NativeHeight}.";
        if (refreshHz < limits.MinRefreshHz || refreshHz > limits.MaxRefreshHz)
            return $"This monitor declares {limits.MinRefreshHz}–{limits.MaxRefreshHz} Hz. NOXEL won't go outside that range.";
        return null;
    }

    /// <summary>
    /// The timing the monitor actually receives: always its own native resolution, so it only ever gets a signal
    /// shape it declares. The graphics card scales the custom desktop to it (as NVIDIA Control Panel does). Sending
    /// generic timings at other sizes was tried first: high-refresh panels showed static.
    /// </summary>
    public static (int Width, int Height, bool GpuScaled) TimingSize(int width, int height, Limits limits) =>
        (limits.NativeWidth, limits.NativeHeight, width != limits.NativeWidth || height != limits.NativeHeight);

    /// <summary>Checked again once the driver has calculated the timing: its pixel clock must be within the declared maximum.</summary>
    public static string? WhyNotClock(double pixelClockMHz, Limits limits) =>
        pixelClockMHz <= 0 ? "The graphics driver couldn't calculate a timing for this mode."
        : pixelClockMHz > limits.MaxPixelClockMHz + 0.5
            ? $"This mode needs a {pixelClockMHz:0.#} MHz pixel clock, more than the {limits.MaxPixelClockMHz:0.#} MHz the monitor declares. Try a lower refresh rate."
            : null;
}

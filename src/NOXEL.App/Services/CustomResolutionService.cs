// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Display;
using Noxel.Core.Infrastructure;
using Noxel.Windows.DeviceApi;
using Noxel.Windows.DisplayApi;

namespace Noxel.App.Services;

/// <summary>
/// Custom resolutions and refresh rates (NVIDIA). Limits come from the monitor's own EDID (CustomModeRules), the
/// timing from the driver's standard formula, and the mode is tried before it is saved: Keep saves it for this
/// monitor model; Revert, a timeout, a crash (watchdog) or an emergency reset go back to the saved mode.
/// </summary>
public static class CustomResolutionService
{
    public const int ConfirmSeconds = 15;

    public sealed record Plan(MonitorInfo Monitor, uint DisplayId, int Width, int Height, int RefreshHz, NvidiaCustomDisplay.NV_TIMING Timing, bool GpuScaled)
    {
        public double PixelClockMHz => Timing.pclk / 100.0;
        public DisplayMode Mode => new(Width, Height, RefreshHz);
    }

    /// <summary>Checks the request against the monitor's declared limits and asks the driver for the timing.</summary>
    public static (Plan? Plan, string? Why) Check(MonitorInfo m, IReadOnlyList<MonitorInfo> allDisplays, int width, int height, int refreshHz)
    {
        if (!m.IsActive || m.DeviceName.Length == 0) return (null, "This display isn't on the desktop.");
        bool rotated = m.Orientation is not DisplayOrientation.Landscape;
        var limits = CustomModeRules.FromEdid(ReadEdid(m, allDisplays));
        // No refresh rate given: keep the current one, within the monitor's declared range.
        if (refreshHz <= 0 && limits is not null) refreshHz = Math.Clamp(m.Current.RefreshHz, limits.MinRefreshHz, limits.MaxRefreshHz);
        if (CustomModeRules.WhyNot(width, height, refreshHz, limits, rotated) is { } why) return (null, why);
        var id = NvidiaCustomDisplay.DisplayId(m.DeviceName, out var err);
        if (id is null) return (null, err);
        var (tw, th, scaled) = CustomModeRules.TimingSize(width, height, limits!);
        // The EDID's highest native refresh is the baseline for refresh rates the EDID doesn't list.
        var timing = NvidiaCustomDisplay.EdidTiming(id.Value, tw, th, refreshHz, limits!.MaxRefreshHz, out err);
        if (timing is null) return (null, err);
        if (CustomModeRules.WhyNotClock(timing.Value.pclk / 100.0, limits!) is { } clock) return (null, clock);
        return (new Plan(m, id.Value, width, height, refreshHz, timing.Value, scaled), null);
    }

    public sealed class Pending
    {
        internal Plan P { get; init; } = null!;
        public MonitorControlResult Keep()
        {
            var err = NvidiaCustomDisplay.Save(P.DisplayId);
            Clear();
            if (err is not null) { Revert(); return MonitorControlResult.Fail(err + " The previous mode was restored."); }
            // Make the new mode the saved Windows mode too, so it is still there after a restart.
            new DisplayService().Persist(P.Monitor.DeviceName, P.Mode, GpuScaling.DontChange);
            return MonitorControlResult.Ok($"{P.Width}×{P.Height} at {P.RefreshHz} Hz was created for {P.Monitor.FriendlyName}.");
        }
        public MonitorControlResult Revert()
        {
            var err = NvidiaCustomDisplay.Revert(P.DisplayId);
            // Belt and braces: the saved Windows mode is the last confirmed one.
            new DisplayService().RestoreRegistryMode(P.Monitor.DeviceName);
            Clear();
            return err is null ? MonitorControlResult.Ok("The previous mode is back.") : MonitorControlResult.Ok("The previous mode was restored.");
        }
    }

    /// <summary>Custom resolutions saved in the NVIDIA driver for this display (made by NOXEL or NVIDIA Control Panel).</summary>
    public static IReadOnlyList<NvidiaCustomDisplay.Saved> ListSaved(MonitorInfo m, out string? error)
    {
        var id = NvidiaCustomDisplay.DisplayId(m.DeviceName, out error);
        return id is null ? Array.Empty<NvidiaCustomDisplay.Saved>() : NvidiaCustomDisplay.List(id.Value, out error);
    }

    /// <summary>Removes a saved custom resolution. The one in use can't be removed (switch away from it first).</summary>
    public static MonitorControlResult Remove(MonitorInfo m, NvidiaCustomDisplay.Saved saved)
    {
        if (m.Current.Width == saved.Width && m.Current.Height == saved.Height && Math.Abs(m.Current.RefreshHz - saved.RefreshHz) < 1)
            return MonitorControlResult.Fail("That resolution is in use. Switch to another one first, then remove it.");
        var id = NvidiaCustomDisplay.DisplayId(m.DeviceName, out var err);
        if (id is null) return MonitorControlResult.Fail(err ?? "The NVIDIA driver doesn't drive this display.");
        err = NvidiaCustomDisplay.Delete(id.Value, saved);
        return err is null ? MonitorControlResult.Ok($"{saved.Width}x{saved.Height} at {saved.RefreshHz:0.##} Hz was removed.") : MonitorControlResult.Fail(err);
    }

    /// <summary>Applies the plan as a trial. A crash or hang during the countdown restores the saved mode (watchdog).</summary>
    public static (MonitorControlResult Result, Pending? Pending) Try(Plan p)
    {
        try { JsonFile.Save(DisplayChangeManager.JournalPath, new DisplayJournal { DeviceName = p.Monitor.DeviceName, MonitorId = p.Monitor.StableId }); }
        catch (Exception ex) { return (MonitorControlResult.Fail("NOXEL couldn't save a recovery note, so it changed nothing: " + ex.Message), null); }
        DisplayChangeManager.StartWatchdog(ConfirmSeconds + DisplayChangeManager.WatchdogGraceSeconds);
        var err = NvidiaCustomDisplay.Try(p.DisplayId, p.Width, p.Height, p.Timing);
        if (err is not null)
        {
            new DisplayService().RestoreRegistryMode(p.Monitor.DeviceName);
            Clear();
            return (MonitorControlResult.Fail(err), null);
        }
        return (MonitorControlResult.Ok("Trying the new mode."), new Pending { P = p });
    }

    private static void Clear()
    {
        try { File.Delete(DisplayChangeManager.JournalPath); } catch { }
    }

    /// <summary>The EDID of the monitor device that belongs to this display (never guessed from the model name).</summary>
    private static EdidInfo? ReadEdid(MonitorInfo m, IReadOnlyList<MonitorInfo> allDisplays)
    {
        try
        {
            foreach (var dev in MonitorDeviceService.Enumerate())
                if (MonitorControl.MatchDisplay(dev, allDisplays) is { } d && d.TargetId == m.TargetId && d.TargetAdapter == m.TargetAdapter)
                    return EdidParser.Parse(EdidReader.Read(dev.InstanceId));
        }
        catch (Exception ex) { Log.Warn("EDID for custom resolution: " + ex.Message); }
        return null;
    }
}

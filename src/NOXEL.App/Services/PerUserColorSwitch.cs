// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Infrastructure;
using Noxel.Windows.ColorApi;

namespace Noxel.App.Services;

/// <summary>
/// Windows' "Use my settings for this device" per monitor. NOXEL's per-user color profiles (LUT Approximation in SDR,
/// the HDR look) only count while it is on. Both features share this switch, so NOXEL records which monitors it turned
/// on (journal, survives a crash) and turns one back off only when neither feature still has a profile there.
/// </summary>
public static class PerUserColorSwitch
{
    private static string JournalPath => Path.Combine(AppPaths.Root, "recovery-peruser.json");
    private static readonly object Gate = new();

    /// <summary>Makes sure per-user settings are on for the monitor. Null on success, or a reason.</summary>
    public static string? Ensure(string monitorDevice, string monitorName)
    {
        if (monitorDevice.Length == 0) return $"{monitorName}: NOXEL couldn't identify the monitor device, so Windows won't use the profile.";
        lock (Gate)
        {
            if (DisplayColorProfiles.GetUsePerUser(monitorDevice) == true) return null;
            // Record first: if NOXEL dies right after switching, the next start switches it back.
            var list = Read();
            if (!list.Contains(monitorDevice, StringComparer.OrdinalIgnoreCase)) { list.Add(monitorDevice); JsonFile.Save(JournalPath, list); }
            if (DisplayColorProfiles.SetUsePerUser(monitorDevice, true) && DisplayColorProfiles.GetUsePerUser(monitorDevice) == true) return null;
            return $"{monitorName}: Windows didn't allow per-user color settings for this monitor, so NOXEL's profile isn't used there.";
        }
    }

    /// <summary>Turns per-user settings back off where NOXEL turned them on and no NOXEL profile needs them any more.</summary>
    public static void ReleaseUnused()
    {
        lock (Gate)
        {
            if (!File.Exists(JournalPath)) return;
            var keep = new List<string>();
            foreach (var dev in Read())
            {
                if (LutService.UsesMonitor(dev) || HdrColorService.UsesMonitor(dev)) { keep.Add(dev); continue; }
                if (!DisplayColorProfiles.SetUsePerUser(dev, false)) Log.Warn($"Couldn't turn per-user color settings back off for {dev}.");
            }
            if (keep.Count == 0) { try { File.Delete(JournalPath); } catch { } }
            else JsonFile.Save(JournalPath, keep);
        }
    }

    private static List<string> Read() => JsonFile.LoadOrDefault(JournalPath, () => new List<string>());
}

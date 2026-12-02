// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Infrastructure;
using Noxel.Windows.ColorApi;
using Noxel.Windows.DisplayApi;
using Noxel.Windows.SystemIntegration;

namespace Noxel.App.Services;

/// <summary>
/// Emergency reset: color effects off (original vibrance, gamma and matrix), any unconfirmed display change reverted,
/// every display back to its saved mode, and a pending Monitor Control disconnect undone. It never changes a saved
/// setting to something new; it only returns to the last confirmed state.
/// Triggered by the hotkey (Ctrl + Alt + Shift + R by default), a desktop shortcut or "NOXEL.exe --emergency-reset".
/// </summary>
public static class EmergencyReset
{
    public const string Switch = "--emergency-reset";

    /// <summary>
    /// "NOXEL.exe --emergency-reset": asks the running NOXEL to reset (it does so off its UI thread). If no NOXEL is
    /// running, restores what can outlive it: saved display modes, a pending disconnect and the color journal.
    /// </summary>
    public static int RunFromCommandLine(string scope)
    {
        if (SingleInstance.SignalEmergencyReset(scope)) return 0;
        RestoreWithoutApp();
        return 0;
    }

    public static void RestoreWithoutApp()
    {
        var display = new DisplayService();
        try { DisplayChangeManager.RecoverFromCrash(display); } catch (Exception ex) { Log.Error("Emergency: display journal", ex); }
        RestoreSavedModes(display);
        try { MonitorControlService.RecoverPendingLayout(); } catch (Exception ex) { Log.Error("Emergency: layout", ex); }
        try { HdrService.RecoverPending(); } catch (Exception ex) { Log.Error("Emergency: HDR", ex); }
        try { LutService.RecoverFromJournal(); } catch (Exception ex) { Log.Error("Emergency: LUT profile", ex); }
        try { HdrColorService.RecoverFromJournal(); } catch (Exception ex) { Log.Error("Emergency: HDR profile", ex); }
        try { ColorService.RecoverJournalStandalone(); } catch (Exception ex) { Log.Error("Emergency: colors", ex); }
        ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.EmergencyReset, Summary = "Emergency reset (NOXEL wasn't running): saved display modes and original colors restored." });
    }

    /// <summary>Every active display back to the mode saved in Windows (undoes anything applied but not kept).</summary>
    public static int RestoreSavedModes(DisplayService display)
    {
        int n = 0;
        try
        {
            foreach (var m in display.Enumerate().Where(m => m.IsActive && m.DeviceName.Length > 0))
            {
                var saved = display.GetRegistryMode(m.DeviceName);
                if (saved is not null && saved != m.Current) { display.RestoreRegistryMode(m.DeviceName); n++; }
            }
        }
        catch (Exception ex) { Log.Error("Emergency: saved modes", ex); }
        return n;
    }
}

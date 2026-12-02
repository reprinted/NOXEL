// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Infrastructure;
using Noxel.Windows.NativeInterop;

namespace Noxel.Windows.DisplayApi;

/// <summary>Windows HDR state of one display target (the documented advanced-color API, the same switch as Settings).</summary>
public readonly record struct HdrState(bool Supported, bool Enabled, bool ForceDisabled);

/// <summary>
/// Reads and switches HDR ("Use HDR" in Windows Settings) for one display, identified by adapter LUID and target id.
/// Windows remembers the switch itself, so callers journal the previous state and undo it unless the user keeps it.
/// </summary>
public static class HdrSwitch
{
    public static unsafe HdrState? Get(long adapter, uint targetId)
    {
        var req = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
        req.header.type = DisplayConfigApi.GET_ADVANCED_COLOR_INFO;
        req.header.size = (uint)sizeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO);
        req.header.adapterId = Unpack(adapter);
        req.header.id = targetId;
        if (DisplayConfigApi.Get(ref req) != 0) return null;
        return new HdrState((req.value & 0x1) != 0, (req.value & 0x2) != 0, (req.value & 0x8) != 0);
    }

    /// <summary>Switches HDR and reads the state back. Returns null on success, otherwise a user-facing reason.</summary>
    public static unsafe string? Set(long adapter, uint targetId, bool on)
    {
        if (Get(adapter, targetId) is not { } before) return "Windows couldn't read this display's HDR state.";
        if (!before.Supported) return "Windows reports that this display doesn't support HDR.";
        if (on && before.ForceDisabled) return "HDR is turned off for this display by Windows or the graphics driver.";
        if (before.Enabled == on) return null;
        var req = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE { value = on ? 1u : 0u };
        req.header.type = DisplayConfigApi.SET_ADVANCED_COLOR_STATE;
        req.header.size = (uint)sizeof(DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE);
        req.header.adapterId = Unpack(adapter);
        req.header.id = targetId;
        int r = DisplayConfigApi.Set(ref req);
        Log.Info($"HDR {(on ? "on" : "off")} target {targetId} -> {r}");
        if (r != 0) return r == 5 ? "Windows denied the HDR change." : $"Windows couldn't switch HDR (error {r}).";
        // The switch can take a moment to report back.
        for (int i = 0; i < 20; i++)
        {
            if (Get(adapter, targetId) is { } s && s.Enabled == on) return null;
            Thread.Sleep(100);
        }
        return "Windows accepted the HDR change but still reports the old state.";
    }

    private static LUID Unpack(long packed) => new() { LowPart = (uint)(packed & 0xFFFFFFFF), HighPart = (int)(packed >> 32) };
}

// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.Win32;
using Noxel.Core.Display;
using Noxel.Core.Infrastructure;

namespace Noxel.Windows.DeviceApi;

/// <summary>
/// Reads a monitor's EDID as Windows stored it for that monitor device (read-only, no administrator rights).
/// It is read from the present device's own registry key, never by model name: the registry keeps stale copies
/// from earlier connections, and some of those are truncated or come from another port.
/// </summary>
public static class EdidReader
{
    public static byte[]? Read(string instanceId)
    {
        if (!MonitorControl.IsValidInstanceId(instanceId)) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{instanceId}\Device Parameters");
            return key?.GetValue("EDID") is byte[] { Length: >= 128 and <= 32768 } b ? b : null;
        }
        catch (Exception ex) { Log.Warn($"EDID read {instanceId}: {ex.Message}"); return null; }
    }
}

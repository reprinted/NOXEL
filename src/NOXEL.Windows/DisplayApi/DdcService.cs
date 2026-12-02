// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Runtime.InteropServices;
using Noxel.Core.Infrastructure;

namespace Noxel.Windows.DisplayApi;

/// <summary>A DDC/CI value read from the monitor: current and the monitor's own maximum.</summary>
public readonly record struct DdcValue(uint Current, uint Max);

/// <summary>
/// Hardware brightness, contrast and sharpness over DDC/CI, through Windows' documented Monitor Configuration API (dxva2).
/// Only three VCP codes can ever be sent: 0x10 (brightness), 0x12 (contrast) and 0x87 (sharpness). Nothing else (no
/// factory reset, input switching, power or firmware codes) is reachable from this class. Calls are slow (tens of milliseconds) and can
/// block, so callers run them off the UI thread; writes are debounced by the caller to spare the monitor's memory.
/// </summary>
public static class DdcService
{
    public const byte Brightness = 0x10;
    public const byte Contrast = 0x12;
    public const byte Sharpness = 0x87;

    private static bool Allowed(byte code) => code is Brightness or Contrast or Sharpness;

    /// <summary>Reads a value, or null when the monitor doesn't answer (no DDC/CI, turned off in its menu, a dock, a TV...).</summary>
    public static DdcValue? Read(string gdiDeviceName, byte code)
    {
        if (!Allowed(code)) return null;
        DdcValue? result = null;
        WithPhysicalMonitors(gdiDeviceName, monitors =>
        {
            foreach (var m in monitors)
                for (int attempt = 0; attempt < 3 && result is null; attempt++)
                {
                    if (GetVCPFeatureAndVCPFeatureReply(m.hPhysicalMonitor, code, out _, out var cur, out var max) && max > 0)
                        result = new DdcValue(Math.Min(cur, max), max);
                    else Thread.Sleep(40);
                }
        });
        return result;
    }

    /// <summary>Writes a value (clamped to the monitor's maximum). Returns null on success, or a user-facing reason.</summary>
    public static string? Write(string gdiDeviceName, byte code, uint value)
    {
        if (!Allowed(code)) return "Not an allowed DDC/CI setting.";
        string? error = "The monitor didn't answer over DDC/CI.";
        WithPhysicalMonitors(gdiDeviceName, monitors =>
        {
            foreach (var m in monitors)
            {
                if (!GetVCPFeatureAndVCPFeatureReply(m.hPhysicalMonitor, code, out _, out _, out var max) || max == 0) continue;
                var v = Math.Min(value, max);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    if (SetVCPFeature(m.hPhysicalMonitor, code, v)) { error = null; break; }
                    Thread.Sleep(50);
                }
            }
        });
        if (error is null) Log.Info($"DDC/CI 0x{code:X2} = {value} on {gdiDeviceName}");
        return error;
    }

    private static void WithPhysicalMonitors(string gdiDeviceName, Action<PHYSICAL_MONITOR[]> use)
    {
        var hmon = FindMonitor(gdiDeviceName);
        if (hmon == IntPtr.Zero) return;
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, out var n) || n == 0 || n > 8) return;
        var arr = new PHYSICAL_MONITOR[n];
        if (!GetPhysicalMonitorsFromHMONITOR(hmon, n, arr)) return;
        try { use(arr); }
        catch (Exception ex) { Log.Warn("DDC/CI: " + ex.Message); }
        finally { DestroyPhysicalMonitors(n, arr); }
    }

    private static IntPtr FindMonitor(string gdiDeviceName)
    {
        IntPtr found = IntPtr.Zero;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
        {
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(h, ref mi) && string.Equals(mi.szDevice, gdiDeviceName, StringComparison.OrdinalIgnoreCase)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szPhysicalMonitorDescription;
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, out uint type, out uint current, out uint max);
    [DllImport("dxva2.dll", SetLastError = true)] private static extern bool SetVCPFeature(IntPtr monitor, byte code, uint value);
}

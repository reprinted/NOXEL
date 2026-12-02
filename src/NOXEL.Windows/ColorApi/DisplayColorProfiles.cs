// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Runtime.InteropServices;
using Noxel.Core.Infrastructure;
using Noxel.Windows.NativeInterop;

namespace Noxel.Windows.ColorApi;

/// <summary>
/// Windows color profile management for displays (mscms.dll, documented; Windows 10 2004+). Used by LUT Approximation
/// to install an MHC2 profile, make it a display's default, and put the original default back. Only NOXEL's own
/// profiles are ever added or removed; the user's other profiles are left alone.
/// </summary>
public static class DisplayColorProfiles
{
    public enum Scope { SystemWide = 0, CurrentUser = 1 }

    private const int CPT_ICC = 0;
    private const int CPST_STANDARD_DISPLAY_COLOR_MODE = 7;
    /// <summary>Association list used while HDR (advanced color) is on.</summary>
    private const int CPST_EXTENDED_DISPLAY_COLOR_MODE = 8;
    private static int SubType(bool hdr) => hdr ? CPST_EXTENDED_DISPLAY_COLOR_MODE : CPST_STANDARD_DISPLAY_COLOR_MODE;

    /// <summary>The display's default profile file name (SDR list, or the HDR list when <paramref name="hdr"/>) in the given scope, or null.</summary>
    public static string? GetDefault(long adapter, uint sourceId, Scope scope, bool hdr = false)
    {
        try
        {
            int hr = ColorProfileGetDisplayDefault((int)scope, Unpack(adapter), sourceId, CPT_ICC, SubType(hdr), out var p);
            if (hr != 0 || p == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(p); } finally { LocalFree(p); }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return null; }
    }

    /// <summary>Whether this user has their own color settings for the display ("Use my settings for this device").</summary>
    public static Scope? GetUserScope(long adapter, uint sourceId)
    {
        try { return ColorProfileGetDisplayUserScope(Unpack(adapter), sourceId, out int s) == 0 ? (Scope)s : null; }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return null; }
    }

    /// <summary>Copies a profile into Windows' color folder. Returns null on success, or a reason.</summary>
    public static string? Install(string path)
    {
        if (InstallColorProfileW(null, path)) return null;
        int err = Marshal.GetLastWin32Error();
        return err == 5 ? "Windows needs administrator approval to install a color profile." : $"Windows couldn't install the color profile (error {err}).";
    }

    /// <summary>Removes a NOXEL profile from Windows' color folder (best effort).</summary>
    public static void Uninstall(string fileName)
    {
        try { UninstallColorProfileW(null, fileName, true); } catch { }
    }

    /// <summary>Associates an installed profile with the display and makes it the default. Null on success.</summary>
    public static string? SetDefault(string fileName, long adapter, uint sourceId, Scope scope, bool hdr = false)
    {
        try
        {
            int hr = ColorProfileAddDisplayAssociation((int)scope, fileName, Unpack(adapter), sourceId, true, hdr);
            if (hr == 0) hr = ColorProfileSetDisplayDefaultAssociation((int)scope, fileName, CPT_ICC, SubType(hdr), Unpack(adapter), sourceId);
            Log.Info($"Color profile {fileName} -> source {sourceId} ({scope}, {(hdr ? "HDR" : "SDR")}): 0x{hr:X8}");
            return hr == 0 ? null : $"Windows couldn't set the color profile (0x{hr:X8}).";
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return "This version of Windows doesn't have the display color profile API (Windows 10 2004 or later is needed).";
        }
    }

    /// <summary>Puts the original default back (or none) and removes NOXEL's association. Null on success.</summary>
    public static string? Restore(string noxelFileName, string? originalDefault, long adapter, uint sourceId, Scope scope, bool hdr = false)
    {
        try
        {
            int hr = 0;
            if (!string.IsNullOrEmpty(originalDefault))
                hr = ColorProfileSetDisplayDefaultAssociation((int)scope, originalDefault, CPT_ICC, SubType(hdr), Unpack(adapter), sourceId);
            int hr2 = ColorProfileRemoveDisplayAssociation((int)scope, noxelFileName, Unpack(adapter), sourceId, hdr);
            Log.Info($"Color profile restore {originalDefault ?? "(none)"} / remove {noxelFileName}: 0x{hr:X8} 0x{hr2:X8}");
            return hr == 0 ? null : $"Windows couldn't restore the original color profile (0x{hr:X8}).";
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return "The display color profile API isn't available."; }
    }

    /// <summary>The bytes of an installed profile (by file name, from Windows' color folder), or null.</summary>
    public static byte[]? ReadInstalled(string fileName)
    {
        try
        {
            uint size = 520;
            var buf = new char[size / 2];
            if (!GetColorDirectoryW(null, buf, ref size)) return null;
            var dir = new string(buf).TrimEnd('\0');
            var path = Path.Combine(dir, Path.GetFileName(fileName));
            var info = new FileInfo(path);
            return info.Exists && info.Length < 4 * 1024 * 1024 ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) { Log.Warn($"Reading color profile {fileName}: {ex.Message}"); return null; }
    }

    private const uint CLASS_MONITOR = 0x6D6E7472;   // 'mntr'

    /// <summary>The monitor device under a GDI display, identified the way the per-user switch needs it.</summary>
    public static string? MonitorDeviceName(string gdiName)
    {
        var dd = DISPLAY_DEVICE.Create();
        // The device ID (MONITOR\XEC2450\{4d36e96e-...}\0009) is the form the per-user switch accepts; the
        // \\.\DISPLAY1\Monitor0 name is rejected by Windows with error 2 (checked on a real PC).
        return User32.EnumDisplayDevices(gdiName, 0, ref dd, 0) && !string.IsNullOrEmpty(dd.DeviceID) ? dd.DeviceID : null;
    }

    /// <summary>"Use my settings for this device" (per-user color profiles). Null when it can't be read.</summary>
    public static bool? GetUsePerUser(string monitorDevice)
    {
        try { return WcsGetUsePerUserProfiles(monitorDevice, CLASS_MONITOR, out var on) ? on : null; }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return null; }
    }

    public static bool SetUsePerUser(string monitorDevice, bool on)
    {
        try { return WcsSetUsePerUserProfiles(monitorDevice, CLASS_MONITOR, on); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException) { return false; }
    }

    private static LUID Unpack(long packed) => new() { LowPart = (uint)(packed & 0xFFFFFFFF), HighPart = (int)(packed >> 32) };

    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool InstallColorProfileW(string? machine, string profileName);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool UninstallColorProfileW(string? machine, string profileName, bool delete);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileAddDisplayAssociation(int scope, string profileName, LUID adapter, uint sourceId, bool setAsDefault, bool associateAsAdvancedColor);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileRemoveDisplayAssociation(int scope, string profileName, LUID adapter, uint sourceId, bool dissociateAdvancedColor);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileSetDisplayDefaultAssociation(int scope, string profileName, int profileType, int profileSubType, LUID adapter, uint sourceId);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode)] private static extern int ColorProfileGetDisplayDefault(int scope, LUID adapter, uint sourceId, int profileType, int profileSubType, out IntPtr profileName);
    [DllImport("mscms.dll")] private static extern int ColorProfileGetDisplayUserScope(LUID adapter, uint sourceId, out int scope);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr mem);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetColorDirectoryW(string? machine, [Out] char[] buffer, ref uint size);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool WcsGetUsePerUserProfiles(string deviceName, uint deviceClass, out bool usePerUser);
    [DllImport("mscms.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool WcsSetUsePerUserProfiles(string deviceName, uint deviceClass, bool usePerUser);
}

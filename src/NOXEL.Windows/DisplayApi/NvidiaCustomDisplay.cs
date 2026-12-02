// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Runtime.InteropServices;
using System.Text;
using Noxel.Core.Infrastructure;

namespace Noxel.Windows.DisplayApi;

/// <summary>
/// NVIDIA custom resolutions through the public NVAPI (nvapi.h, MIT): NvAPI_DISP_GetTiming computes a standard timing,
/// NvAPI_DISP_TryCustomDisplay applies it as a trial (nothing saved), NvAPI_DISP_SaveCustomDisplay keeps it and
/// NvAPI_DISP_RevertCustomDisplayTrial undoes it. Structures mirror nvapi.h (#pragma pack 8 region). Callers check the
/// monitor's declared limits before and after the timing is calculated (CustomModeRules).
/// </summary>
public static unsafe class NvidiaCustomDisplay
{
    // Interface ids from nvapi_interface.h.
    private const uint ID_Initialize = 0x0150E828;
    private const uint ID_GetDisplayIdByDisplayName = 0xAE457190;
    private const uint ID_GetTiming = 0x175167E9;
    private const uint ID_TryCustomDisplay = 0x1F7DB630;
    private const uint ID_SaveCustomDisplay = 0x49882876;
    private const uint ID_RevertCustomDisplayTrial = 0xCBBD40F0;
    private const uint ID_EnumCustomDisplay = 0xA2072D59;
    private const uint ID_DeleteCustomDisplay = 0x552E5B9B;
    private const int StatusEndEnumeration = -7;   // NVAPI_END_ENUMERATION

    private const int TimingTypeEdid = 2;                  // NV_TIMING_OVERRIDE_EDID

    [StructLayout(LayoutKind.Sequential)]
    private struct NV_TIMINGEXT
    {
        public uint flag; public ushort rr; public uint rrx1k; public uint aspect; public ushort rep; public uint status;
        public fixed byte name[40];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NV_TIMING
    {
        public ushort HVisible, HBorder, HFrontPorch, HSyncWidth, HTotal; public byte HSyncPol;
        public ushort VVisible, VBorder, VFrontPorch, VSyncWidth, VTotal; public byte VSyncPol;
        public ushort interlaced; public uint pclk;
        private NV_TIMINGEXT etc;
        public uint RefreshMilliHz => etc.rrx1k;

        /// <summary>
        /// The same signal shape (active area, porches, sync, totals) at another refresh rate: only the pixel clock
        /// changes. This is how fixed-blanking panels are run below their maximum (they accept their own blanking).
        /// </summary>
        public NV_TIMING AtRefresh(int refreshHz)
        {
            var t = this;
            double total = (double)HTotal * VTotal;
            t.pclk = (uint)Math.Round(refreshHz * total / 10_000.0);
            t.etc.rr = (ushort)refreshHz;
            t.etc.rrx1k = (uint)Math.Round(t.pclk * 10_000.0 / total * 1000);
            return t;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NV_TIMING_INPUT
    {
        public uint version; public uint width; public uint height; public float rr;
        // NV_TIMING_FLAG: {isInterlaced:4, reserved0:12} | anonymous union of 8-bit fields | {scaling:8}. MSVC gives the
        // union its own 32-bit unit, so the flag is three NvU32s (12 bytes) and NV_TIMING_INPUT is 32 bytes.
        public uint flagBits; public uint flagUnion; public uint flagScaling;
        public int type;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NV_CUSTOM_DISPLAY
    {
        public uint version, width, height, depth; public int colorFormat;
        public float srcX, srcY, srcW, srcH;
        public float xRatio, yRatio;
        public NV_TIMING timing;
        public uint hwModeSetOnly;
    }

    private static readonly uint TimingInputVer = (uint)sizeof(NV_TIMING_INPUT) | (1u << 16);
    private static readonly uint CustomDisplayVer = (uint)sizeof(NV_CUSTOM_DISPLAY) | (1u << 16);

    private static bool _loaded;
    private static delegate* unmanaged[Cdecl]<uint, IntPtr> _query;

    /// <summary>Struct sizes, checked by a self-test before anything is sent (must match nvapi.h: 32, 144 and 96 bytes).</summary>
    public static (int TimingInput, int CustomDisplay, int Timing) Sizes => (sizeof(NV_TIMING_INPUT), sizeof(NV_CUSTOM_DISPLAY), sizeof(NV_TIMING));

    private static bool Load(out string? error)
    {
        error = null;
        if (_loaded) return true;
        if (Sizes != (32, 144, 96)) { error = "NOXEL's NVIDIA structures don't match the driver API layout."; return false; }
        if (!NativeLibrary.TryLoad("nvapi64.dll", out var lib) || !NativeLibrary.TryGetExport(lib, "nvapi_QueryInterface", out var q))
        { error = "Custom resolutions need an NVIDIA GPU and driver."; return false; }
        _query = (delegate* unmanaged[Cdecl]<uint, IntPtr>)q;
        var init = (delegate* unmanaged[Cdecl]<int>)_query(ID_Initialize);
        if (init == null || init() != 0) { error = "The NVIDIA driver API failed to start."; return false; }
        _loaded = true;
        return true;
    }

    /// <summary>NVIDIA's display id for a Windows display name such as \\.\DISPLAY1.</summary>
    public static uint? DisplayId(string gdiName, out string? error)
    {
        if (!Load(out error)) return null;
        var fn = (delegate* unmanaged[Cdecl]<byte*, uint*, int>)_query(ID_GetDisplayIdByDisplayName);
        if (fn == null) { error = "This NVIDIA driver doesn't support custom resolutions."; return null; }
        var name = Encoding.ASCII.GetBytes(gdiName + "\0");
        uint id = 0;
        int st;
        fixed (byte* n = name) st = fn(n, &id);
        if (st != 0 || id == 0) { error = "The NVIDIA driver doesn't drive this display."; return null; }
        return id;
    }

    /// <summary>
    /// The monitor's own timing from its EDID at this refresh rate (what NVIDIA Control Panel uses). For a refresh rate
    /// the EDID doesn't list, the EDID timing at <paramref name="edidRefreshHz"/> is reused with only the pixel clock
    /// lowered, keeping the monitor's own blanking.
    /// </summary>
    public static NV_TIMING? EdidTiming(uint displayId, int nativeWidth, int nativeHeight, int refreshHz, int edidRefreshHz, out string? error)
    {
        error = null;
        if (!Load(out error)) return null;
        var fn = (delegate* unmanaged[Cdecl]<uint, NV_TIMING_INPUT*, NV_TIMING*, int>)_query(ID_GetTiming);
        if (fn == null) { error = "This NVIDIA driver can't read timings."; return null; }
        NV_TIMING? Get(int hz)
        {
            var input = new NV_TIMING_INPUT { version = TimingInputVer, width = (uint)nativeWidth, height = (uint)nativeHeight, rr = hz, type = TimingTypeEdid };
            var t = new NV_TIMING();
            int st = fn(displayId, &input, &t);
            Log.Info($"NvAPI_DISP_GetTiming EDID {nativeWidth}x{nativeHeight}@{hz} -> {st} pclk {t.pclk} rr {t.RefreshMilliHz}");
            bool exact = st == 0 && t.pclk > 0 && t.HVisible == nativeWidth && t.VVisible == nativeHeight && Math.Abs(t.RefreshMilliHz / 1000.0 - hz) < 1.0;
            return exact ? t : null;
        }
        if (Get(refreshHz) is { } direct) return direct;
        if (edidRefreshHz > refreshHz && Get(edidRefreshHz) is { } baseline && baseline.HTotal > 0 && baseline.VTotal > 0)
            return baseline.AtRefresh(refreshHz);
        error = "The monitor's EDID has no native timing NOXEL can build this refresh rate from.";
        return null;
    }

    /// <summary>
    /// Applies the mode as a trial (not saved). The desktop is width x height; the monitor receives the timing
    /// (smaller than the desktop when the GPU scales). Returns null on success, or a reason.
    /// </summary>
    public static string? Try(uint displayId, int width, int height, NV_TIMING timing)
    {
        if (!Load(out var error)) return error;
        var fn = (delegate* unmanaged[Cdecl]<uint*, uint, NV_CUSTOM_DISPLAY*, int>)_query(ID_TryCustomDisplay);
        if (fn == null) return "This NVIDIA driver doesn't support custom resolutions.";
        var cd = new NV_CUSTOM_DISPLAY
        {
            version = CustomDisplayVer, width = (uint)width, height = (uint)height, depth = 32, colorFormat = 21,   // NV_FORMAT_A8R8G8B8, as NVIDIA Control Panel saves it
           
            srcX = 0, srcY = 0, srcW = 1, srcH = 1, xRatio = 1, yRatio = 1, timing = timing, hwModeSetOnly = 0,
        };
        uint id = displayId;
        int st = fn(&id, 1, &cd);
        Log.Info($"NvAPI_DISP_TryCustomDisplay {width}x{height} pclk {timing.pclk * 10} kHz -> {st}");
        return st == 0 ? null : $"The NVIDIA driver refused this mode (status {st}).";
    }

    /// <summary>Keeps the trial mode as a custom resolution for this monitor model.</summary>
    public static string? Save(uint displayId)
    {
        if (!Load(out var error)) return error;
        var fn = (delegate* unmanaged[Cdecl]<uint*, uint, uint, uint, int>)_query(ID_SaveCustomDisplay);
        if (fn == null) return "This NVIDIA driver can't save custom resolutions.";
        uint id = displayId;
        int st = fn(&id, 1, 0, 1);   // isThisMonitorIdOnly: only for this monitor model (same EDID)
        Log.Info($"NvAPI_DISP_SaveCustomDisplay -> {st}");
        return st == 0 ? null : $"The NVIDIA driver couldn't save the custom resolution (status {st}).";
    }

    /// <summary>A saved custom resolution, as the driver lists it. <see cref="Raw"/> is passed back to delete it.</summary>
    public sealed record Saved(int Width, int Height, double RefreshHz, NV_CUSTOM_DISPLAY Raw);

    /// <summary>The custom resolutions saved for this display (by NOXEL or NVIDIA Control Panel).</summary>
    public static IReadOnlyList<Saved> List(uint displayId, out string? error)
    {
        var list = new List<Saved>();
        if (!Load(out error)) return list;
        var fn = (delegate* unmanaged[Cdecl]<uint, uint, NV_CUSTOM_DISPLAY*, int>)_query(ID_EnumCustomDisplay);
        if (fn == null) { error = "This NVIDIA driver can't list custom resolutions."; return list; }
        for (uint i = 0; i < 64; i++)
        {
            var cd = new NV_CUSTOM_DISPLAY { version = CustomDisplayVer };
            int st = fn(displayId, i, &cd);
            if (st == StatusEndEnumeration) break;
            if (st != 0) { if (i == 0) error = $"The NVIDIA driver couldn't list custom resolutions (status {st})."; break; }
            double hz = cd.timing.RefreshMilliHz > 0 ? cd.timing.RefreshMilliHz / 1000.0
                : cd.timing.HTotal > 0 && cd.timing.VTotal > 0 ? cd.timing.pclk * 10_000.0 / (cd.timing.HTotal * (double)cd.timing.VTotal) : 0;
            list.Add(new Saved((int)cd.width, (int)cd.height, Math.Round(hz, 2), cd));
        }
        return list;
    }

    /// <summary>Deletes a saved custom resolution (the driver's own list).</summary>
    public static string? Delete(uint displayId, Saved saved)
    {
        if (!Load(out var error)) return error;
        var fn = (delegate* unmanaged[Cdecl]<uint*, uint, NV_CUSTOM_DISPLAY*, int>)_query(ID_DeleteCustomDisplay);
        if (fn == null) return "This NVIDIA driver can't remove custom resolutions.";
        uint id = displayId;
        var cd = saved.Raw;
        int st = fn(&id, 1, &cd);
        Log.Info($"NvAPI_DISP_DeleteCustomDisplay {saved.Width}x{saved.Height} -> {st}");
        return st == 0 ? null : $"The NVIDIA driver couldn't remove it (status {st}).";
    }

    /// <summary>Undoes a trial started by <see cref="Try"/>.</summary>
    public static string? Revert(uint displayId)
    {
        if (!Load(out var error)) return error;
        var fn = (delegate* unmanaged[Cdecl]<uint*, uint, int>)_query(ID_RevertCustomDisplayTrial);
        if (fn == null) return "This NVIDIA driver can't undo the trial.";
        uint id = displayId;
        int st = fn(&id, 1);
        Log.Info($"NvAPI_DISP_RevertCustomDisplayTrial -> {st}");
        return st == 0 ? null : $"The NVIDIA driver couldn't undo the trial (status {st}).";
    }
}

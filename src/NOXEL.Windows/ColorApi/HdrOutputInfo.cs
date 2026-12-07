// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Runtime.InteropServices;
using Noxel.Core.Color;
using Noxel.Core.Infrastructure;
using Noxel.Windows.NativeInterop;

namespace Noxel.Windows.ColorApi;

/// <summary>
/// Read-only: what Windows uses for an HDR display. Luminance and primaries from DXGI (<c>IDXGIOutput6::GetDesc1</c>,
/// meaningful while HDR is on), the SDR white level from <c>DisplayConfigGetDeviceInfo</c>
/// (DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL). Nothing here changes any setting.
/// </summary>
public static unsafe class HdrOutputInfo
{
    /// <summary>Info for the display (GDI name, adapter, target id), or null with the reason.</summary>
    public static HdrDisplayInfo? Read(string gdiName, long adapter, uint targetId, out string? reason)
    {
        reason = null;
        try
        {
            var desc = Outputs().GetValueOrDefault(gdiName);
            if (desc is null) { reason = "Windows didn't report the display's HDR luminance."; return null; }
            var req = new SDR_WHITE_LEVEL
            {
                header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = 11, size = (uint)sizeof(SDR_WHITE_LEVEL),
                    adapterId = new LUID { LowPart = (uint)(adapter & 0xFFFFFFFF), HighPart = (int)(adapter >> 32) }, id = targetId,
                },
            };
            int r = DisplayConfigApi.Get(ref req);
            if (r != 0) { reason = $"Windows didn't report the SDR content brightness (error {r})."; return null; }
            var info = desc with { SdrWhiteNits = req.level / 1000.0 * 80 };
            if (!info.IsUsable) { reason = "Windows reported HDR values NOXEL can't use safely, so it leaves this display alone."; return null; }
            return info;
        }
        catch (Exception ex) { Log.Error("HDR output info", ex); reason = "NOXEL couldn't read the display's HDR values."; return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SDR_WHITE_LEVEL { public DISPLAYCONFIG_DEVICE_INFO_HEADER header; public uint level; }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(Guid* riid, IntPtr* factory);
    private static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidOutput6 = new("068346e8-aaec-4b84-add7-137f513f77a1");
    private static void** V(IntPtr o) => *(void***)o;
    private static void Release(IntPtr o) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)V(o)[2])(o);

    /// <summary>DXGI_OUTPUT_DESC1 per GDI device name (vtable: IDXGIFactory1::EnumAdapters1 = 12, IDXGIAdapter::EnumOutputs = 7, IDXGIOutput6::GetDesc1 = 27).</summary>
    private static Dictionary<string, HdrDisplayInfo> Outputs()
    {
        var res = new Dictionary<string, HdrDisplayInfo>(StringComparer.OrdinalIgnoreCase);
        IntPtr f;
        var iid = IidFactory1;
        if (CreateDXGIFactory1(&iid, &f) != 0) return res;
        // DXGI_OUTPUT_DESC1 buffer, reused for every output (allocated once, not inside the loops).
        byte* b = stackalloc byte[160];
        try
        {
            for (uint a = 0; a < 16; a++)
            {
                IntPtr ad;
                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(f)[12])(f, a, &ad) != 0) break;
                try
                {
                    for (uint o = 0; o < 16; o++)
                    {
                        IntPtr op;
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)V(ad)[7])(ad, o, &op) != 0) break;
                        try
                        {
                            IntPtr o6;
                            var g = IidOutput6;
                            if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)V(op)[0])(op, &g, &o6) != 0) continue;
                            try
                            {
                                // DXGI_OUTPUT_DESC1: DeviceName[32] @0, BitsPerColor @96, ColorSpace @100, primaries @104 (8 floats), Min @136, Max @140, MaxFullFrame @144.
                                new Span<byte>(b, 160).Clear();
                                if (((delegate* unmanaged[Stdcall]<IntPtr, byte*, int>)V(o6)[27])(o6, b) != 0) continue;
                                var name = new string((char*)b);
                                var prim = new double[8];
                                for (int i = 0; i < 8; i++) prim[i] = *(float*)(b + 104 + 4 * i);
                                res[name] = new HdrDisplayInfo
                                {
                                    MinNits = *(float*)(b + 136), PeakNits = *(float*)(b + 140), FullFrameNits = *(float*)(b + 144),
                                    SdrWhiteNits = 80, Primaries = prim,
                                };
                            }
                            finally { Release(o6); }
                        }
                        finally { Release(op); }
                    }
                }
                finally { Release(ad); }
            }
        }
        finally { Release(f); }
        return res;
    }
}

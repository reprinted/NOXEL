// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Color.Lut;

namespace Noxel.Core.Color;

/// <summary>
/// What Windows reports for an HDR display (read while HDR is on). NOXEL copies these into its HDR profile and never
/// invents them: an MHC2 profile's luminance and primaries override EDID and change Windows' HDR tone mapping.
/// </summary>
public sealed record HdrDisplayInfo
{
    public required double MinNits { get; init; }
    public required double PeakNits { get; init; }
    public required double FullFrameNits { get; init; }
    /// <summary>Windows' "SDR content brightness" (where SDR white sits in the HDR signal).</summary>
    public required double SdrWhiteNits { get; init; }
    /// <summary>Chromaticities (CIE xy) of the red, green, blue primaries and the white point.</summary>
    public required double[] Primaries { get; init; }   // Rx Ry Gx Gy Bx By Wx Wy

    public bool IsUsable =>
        double.IsFinite(MinNits) && MinNits >= 0 && MinNits < PeakNits
        && double.IsFinite(PeakNits) && PeakNits is >= 80 and <= 10000
        && double.IsFinite(FullFrameNits) && FullFrameNits > 0 && FullFrameNits <= 10000
        && double.IsFinite(SdrWhiteNits) && SdrWhiteNits is >= 40 and <= 10000
        && Primaries is { Length: 8 } && Primaries.All(v => double.IsFinite(v) && v is > 0 and < 1);
}

/// <summary>
/// The look for HDR displays, through the Windows MHC2 pipeline (learn.microsoft.com/windows/win32/wcs/display-calibration-mhc):
/// a matrix in linear light (saturation, temperature, a LUT's matrix), then the PQ (ST.2084) wire encoding, then a
/// per-channel 1D LUT on the PQ signal. The SDR-style tone controls (contrast, brightness, gamma, Dark Boost, Highlights,
/// curves, a LUT's curves) are applied to the SDR range, up to Windows' SDR white level; above it the change fades out so
/// HDR highlights keep their brightness. The result is always rising (no tones swap places).
/// </summary>
public static class HdrColor
{
    public const int LutSize = 1024;

    // SMPTE ST.2084 (PQ) constants.
    private const double M1 = 2610.0 / 16384, M2 = 2523.0 / 4096 * 128, C1 = 3424.0 / 4096, C2 = 2413.0 / 4096 * 32, C3 = 2392.0 / 4096 * 32;

    /// <summary>PQ signal (0..1) to absolute luminance in nits (0..10000).</summary>
    public static double PqToNits(double e)
    {
        e = Math.Clamp(e, 0, 1);
        double p = Math.Pow(e, 1 / M2);
        return 10000 * Math.Pow(Math.Max(p - C1, 0) / (C2 - C3 * p), 1 / M1);
    }

    /// <summary>Absolute luminance in nits to the PQ signal (0..1).</summary>
    public static double NitsToPq(double nits)
    {
        if (!(nits > 0)) return 0;   // exact black (the formula gives 7e-7)
        double y = Math.Pow(Math.Clamp(nits / 10000, 0, 1), M1);
        return Math.Pow((C1 + C2 * y) / (1 + C3 * y), M2);
    }

    /// <summary>True when the look changes nothing on an HDR display (no profile needed).</summary>
    public static bool IsNeutral(ColorSettings s, LutApproximation? lut)
    {
        s = s.Clamped();
        return lut is null && Math.Abs(s.Saturation - 100) < 0.01 && Math.Abs(s.Temperature) < 0.01
            && Math.Abs(s.Contrast - 100) < 0.01 && Math.Abs(s.Brightness) < 0.01 && s.RampIsDefault;
    }

    /// <summary>
    /// Linear-light 3x3 (row-major, column vectors, BT.709 RGB): the look's saturation and temperature, then a LUT's
    /// matrix. Contrast and brightness are not here: they work on encoded values, so they go in the 1D LUT.
    /// </summary>
    public static double[] Matrix(ColorSettings s, LutApproximation? lut)
    {
        s = s.Clamped();
        double sat = s.Saturation / 100.0;
        double[] lum = { ColorMath.LumR, ColorMath.LumG, ColorMath.LumB };
        var (gr, gg, gb) = ColorMath.TemperatureGains(s.Temperature);
        double[] gain = { gr, gg, gb };
        var look = new double[3, 3];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                look[r, c] = gain[r] * ((1 - sat) * lum[c] + (r == c ? sat : 0));
        if (lut is not null)
        {
            var lm = new double[3, 3];
            for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) lm[r, c] = lut.Matrix[r * 3 + c];
            look = ColorScience.Multiply(lm, look);
        }
        var m = new double[9];
        for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) m[r * 3 + c] = look[r, c];
        return m;
    }

    /// <summary>
    /// The SDR tone chain for one channel on an sRGB-encoded value (0..1 = black..SDR white): contrast and brightness,
    /// curves, Dark Boost / Highlights, gamma, then a LUT's curve. Same controls and order as the SDR engines.
    /// </summary>
    public static double SdrTone(ColorSettings s, LutApproximation? lut, int channel, double e)
    {
        double c = s.Contrast / 100.0;
        double y = Math.Clamp(e * c + 0.5 * (1 - c) + s.Brightness / 100.0, 0, 1);
        y = Math.Pow(ColorMath.Tone(s.Curves.Apply(channel, y), s.DarkBoost, s.Highlights), 1.0 / s.Gamma);
        if (lut is not null) y = lut.Curve(channel, y);
        return Math.Clamp(y, 0, 1);
    }

    /// <summary>
    /// The three 1D LUTs (PQ in, PQ out), <see cref="LutSize"/> entries each. Below SDR white the SDR chain is used
    /// (decoded with sRGB, as Windows maps SDR content); above it the gain at SDR white fades to none, in log space, by
    /// <paramref name="info"/>'s peak (at least 1.5× SDR white).
    /// </summary>
    public static double[][] Curves(ColorSettings s, LutApproximation? lut, HdrDisplayInfo info)
    {
        s = s.Clamped();
        double white = info.SdrWhiteNits;
        double range = Math.Max(info.PeakNits / white, 1.5);
        double logRange = Math.Log(range);
        var curves = new double[3][];
        for (int ch = 0; ch < 3; ch++)
        {
            var c = curves[ch] = new double[LutSize];
            // Gain at SDR white, limited so the fade above it stays rising.
            double g1 = Math.Max(ColorScience.Decode(SdrTone(s, lut, ch, 1)), 1e-4);
            double logG = Math.Clamp(Math.Log(g1), -0.9 * logRange, 0.9 * logRange);
            double prev = 0;
            for (int i = 0; i < LutSize; i++)
            {
                double pq = i / (double)(LutSize - 1);
                double nits = PqToNits(pq);
                double rel = nits / white, outRel;
                if (rel <= 1) outRel = ColorScience.Decode(SdrTone(s, lut, ch, ColorScience.Encode(rel)));
                else
                {
                    double t = Math.Clamp(Math.Log(rel) / logRange, 0, 1);
                    outRel = Math.Exp(Math.Log(rel) + (1 - t) * logG);
                }
                double v = Math.Clamp(NitsToPq(outRel * white), 0, 1);
                c[i] = prev = Math.Max(v, prev);   // never falling
            }
        }
        return curves;
    }
}

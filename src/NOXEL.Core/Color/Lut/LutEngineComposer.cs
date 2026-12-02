// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Color.Lut;

/// <summary>
/// Combines a LUT approximation (engines backend) with the user's other color settings for NOXEL's own engines:
/// final = gamma(lutCurves(lutMatrix · (lookMatrix · input))). The look feeds into the LUT, as with a grading LUT
/// placed after basic adjustments.
/// </summary>
public static class LutEngineComposer
{
    /// <summary>
    /// 5x5 row-vector matrix (Magnifier convention: out_j = Σ v_i·m[i*5+j], offsets in row 4) = look, then the LUT's
    /// affine part (y_r = Σ M[r,c]·x_c + b_r).
    /// </summary>
    public static float[] ComposeMatrix(float[] look, LutApproximation lut)
    {
        if (lut.Backend != LutBackend.NoxelEngines) throw new ArgumentException("Not an engines approximation.");
        var m = lut.Matrix;
        var c = new float[25];
        for (int i = 0; i < 5; i++)
        {
            if (i == 3) continue;
            for (int r = 0; r < 3; r++)
            {
                double sum = 0;
                for (int j = 0; j < 3; j++) sum += look[i * 5 + j] * m[r * 3 + j];
                if (i == 4) sum += lut.Offset[r];
                c[i * 5 + r] = (float)sum;
            }
        }
        c[3 * 5 + 3] = 1;
        c[4 * 5 + 4] = 1;
        return c;
    }

    /// <summary>768-word gamma ramp: the LUT's curve per channel, then the user's gamma.</summary>
    public static ushort[] ComposeRamp(double gamma, LutApproximation lut) => ComposeRamp(ColorSettings.Default with { Gamma = gamma }, lut);

    /// <summary>768-word gamma ramp: the LUT's curve per channel, then the look's tone curve and gamma.</summary>
    public static ushort[] ComposeRamp(ColorSettings look, LutApproximation lut)
    {
        look = look.Clamped();
        double gamma = look.Gamma;
        var ramp = new ushort[768];
        for (int ch = 0; ch < 3; ch++)
            for (int i = 0; i < 256; i++)
            {
                double v = Math.Pow(ColorMath.Tone(look.Curves.Apply(ch, Math.Clamp(lut.Curve(ch, i / 255.0), 0, 1)), look.DarkBoost, look.Highlights), 1.0 / gamma);
                ramp[ch * 256 + i] = (ushort)Math.Round(v * 65535);
            }
        return ramp;
    }
}

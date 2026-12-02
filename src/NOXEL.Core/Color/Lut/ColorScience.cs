// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Color.Lut;

/// <summary>sRGB / BT.709 (D65) transfer functions, XYZ, CIELAB and CIEDE2000, for measuring approximation error.</summary>
public static class ColorScience
{
    public static double Decode(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((Math.Max(v, 0) + 0.055) / 1.055, 2.4);
    public static double Encode(double v) => v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(Math.Max(v, 0), 1 / 2.4) - 0.055;

    /// <summary>Linear BT.709 RGB → XYZ (D65), and its inverse.</summary>
    public static readonly double[,] RgbToXyz =
    {
        { 0.4123907992659595, 0.3575843393838780, 0.1804807884018343 },
        { 0.2126390058715104, 0.7151686787677559, 0.0721923153607337 },
        { 0.0193308187155918, 0.1191947797946259, 0.9505321522496608 },
    };
    public static readonly double[,] XyzToRgb = Invert(RgbToXyz);

    private const double Xn = 0.95047, Yn = 1.0, Zn = 1.08883;

    /// <summary>Encoded sRGB (0..1) → CIELAB (D65).</summary>
    public static (double L, double A, double B) Lab(double r, double g, double b)
    {
        double lr = Decode(Math.Clamp(r, 0, 1)), lg = Decode(Math.Clamp(g, 0, 1)), lb = Decode(Math.Clamp(b, 0, 1));
        double x = RgbToXyz[0, 0] * lr + RgbToXyz[0, 1] * lg + RgbToXyz[0, 2] * lb;
        double y = RgbToXyz[1, 0] * lr + RgbToXyz[1, 1] * lg + RgbToXyz[1, 2] * lb;
        double z = RgbToXyz[2, 0] * lr + RgbToXyz[2, 1] * lg + RgbToXyz[2, 2] * lb;
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        double fx = F(x / Xn), fy = F(y / Yn), fz = F(z / Zn);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    /// <summary>CIEDE2000 colour difference. About 1 is the smallest difference most people can see side by side.</summary>
    public static double DeltaE2000((double L, double A, double B) x, (double L, double A, double B) y)
    {
        double c1 = Math.Sqrt(x.A * x.A + x.B * x.B), c2 = Math.Sqrt(y.A * y.A + y.B * y.B);
        double cm = (c1 + c2) / 2, cm7 = Math.Pow(cm, 7);
        double g = 0.5 * (1 - Math.Sqrt(cm7 / (cm7 + Math.Pow(25, 7))));
        double a1 = (1 + g) * x.A, a2 = (1 + g) * y.A;
        double c1p = Math.Sqrt(a1 * a1 + x.B * x.B), c2p = Math.Sqrt(a2 * a2 + y.B * y.B);
        double h1 = Hue(x.B, a1), h2 = Hue(y.B, a2);
        double dL = y.L - x.L, dC = c2p - c1p;
        double dh = c1p * c2p == 0 ? 0 : Math.Abs(h2 - h1) <= 180 ? h2 - h1 : h2 - h1 > 180 ? h2 - h1 - 360 : h2 - h1 + 360;
        double dH = 2 * Math.Sqrt(c1p * c2p) * Math.Sin(Rad(dh / 2));
        double lm = (x.L + y.L) / 2, cpm = (c1p + c2p) / 2;
        double hm = c1p * c2p == 0 ? h1 + h2 : Math.Abs(h1 - h2) <= 180 ? (h1 + h2) / 2 : h1 + h2 < 360 ? (h1 + h2 + 360) / 2 : (h1 + h2 - 360) / 2;
        double t = 1 - 0.17 * Math.Cos(Rad(hm - 30)) + 0.24 * Math.Cos(Rad(2 * hm)) + 0.32 * Math.Cos(Rad(3 * hm + 6)) - 0.20 * Math.Cos(Rad(4 * hm - 63));
        double sl = 1 + 0.015 * (lm - 50) * (lm - 50) / Math.Sqrt(20 + (lm - 50) * (lm - 50));
        double sc = 1 + 0.045 * cpm, sh = 1 + 0.015 * cpm * t;
        double cpm7 = Math.Pow(cpm, 7);
        double rt = -2 * Math.Sqrt(cpm7 / (cpm7 + Math.Pow(25, 7))) * Math.Sin(Rad(60 * Math.Exp(-Math.Pow((hm - 275) / 25, 2))));
        return Math.Sqrt(Math.Pow(dL / sl, 2) + Math.Pow(dC / sc, 2) + Math.Pow(dH / sh, 2) + rt * (dC / sc) * (dH / sh));

        static double Hue(double b, double a) { if (a == 0 && b == 0) return 0; double h = Math.Atan2(b, a) * 180 / Math.PI; return h < 0 ? h + 360 : h; }
        static double Rad(double d) => d * Math.PI / 180;
    }

    public static double[,] Multiply(double[,] a, double[,] b)
    {
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) r[i, j] += a[i, k] * b[k, j];
        return r;
    }

    public static double[,] Invert(double[,] m)
    {
        double a = m[0, 0], b = m[0, 1], c = m[0, 2], d = m[1, 0], e = m[1, 1], f = m[1, 2], g = m[2, 0], h = m[2, 1], i = m[2, 2];
        double det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        if (Math.Abs(det) < 1e-12) throw new ArgumentException("Matrix is not invertible.");
        return new double[,]
        {
            { (e * i - f * h) / det, (c * h - b * i) / det, (b * f - c * e) / det },
            { (f * g - d * i) / det, (a * i - c * g) / det, (c * d - a * f) / det },
            { (d * h - e * g) / det, (b * g - a * h) / det, (a * e - b * d) / det },
        };
    }
}

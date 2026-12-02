// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Globalization;

namespace Noxel.Core.Color.Lut;

/// <summary>
/// A parsed .cube LUT (Adobe/Resolve format): a 3D grid (LUT_3D_SIZE, red changing fastest) or a 1D LUT (LUT_1D_SIZE).
/// Validated strictly: size limits, finite values, the exact number of entries, domain 0..1 only. Never throws on bad
/// input from <see cref="TryParse"/>; the reason is returned instead.
/// </summary>
public sealed class CubeLut
{
    public const int MaxSize3D = 65, MaxSize1D = 65536, MaxFileBytes = 16 * 1024 * 1024;

    public string Title { get; private init; } = "";
    /// <summary>Grid points per axis for a 3D LUT, or entries for a 1D LUT.</summary>
    public int Size { get; private init; }
    public bool Is3D { get; private init; }
    /// <summary>R, G, B triplets; for 3D the index is r + g*N + b*N*N.</summary>
    public float[] Data { get; private init; } = Array.Empty<float>();

    public static bool TryParse(string text, out CubeLut? lut, out string error)
    {
        lut = null;
        error = "";
        if (text.Length > MaxFileBytes) { error = "The file is too large to be a .cube LUT."; return false; }
        int size3 = 0, size1 = 0;
        string title = "";
        var values = new List<float>();
        int lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash].Trim();
            if (line.Length == 0) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var key = parts[0].ToUpperInvariant();
            if (key == "TITLE") { title = line[5..].Trim().Trim('"'); if (title.Length > 120) title = title[..120]; continue; }
            if (key == "LUT_3D_SIZE")
            {
                if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out size3) || size3 is < 2 or > MaxSize3D)
                { error = $"LUT_3D_SIZE must be between 2 and {MaxSize3D}."; return false; }
                continue;
            }
            if (key == "LUT_1D_SIZE")
            {
                if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out size1) || size1 is < 2 or > MaxSize1D)
                { error = $"LUT_1D_SIZE must be between 2 and {MaxSize1D}."; return false; }
                continue;
            }
            if (key is "DOMAIN_MIN" or "DOMAIN_MAX" or "LUT_3D_INPUT_RANGE" or "LUT_1D_INPUT_RANGE")
            {
                bool isMin = key == "DOMAIN_MIN";
                var nums = parts.Skip(1).Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN).ToArray();
                bool ok = key.EndsWith("INPUT_RANGE")
                    ? nums.Length == 2 && nums[0] == 0 && nums[1] == 1
                    : nums.Length == 3 && nums.All(v => v == (isMin ? 0f : 1f));
                if (!ok) { error = "Only LUTs with an input range of 0 to 1 are supported."; return false; }
                continue;
            }
            if (char.IsLetter(parts[0][0])) continue;   // other keywords (e.g. LUT_IN_VIDEO_RANGE) are ignored
            if (parts.Length != 3) { error = $"Line {lineNo} should have three numbers."; return false; }
            foreach (var p in parts)
            {
                // Grading tools may write values slightly outside 0..1 (wide gamut); the display clips them.
                if (!float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !float.IsFinite(v) || v < -16f || v > 16f)
                { error = $"Line {lineNo} has a value that isn't a valid number."; return false; }
                values.Add(v);
            }
        }
        if ((size3 == 0) == (size1 == 0)) { error = "The file must declare exactly one of LUT_3D_SIZE or LUT_1D_SIZE."; return false; }
        bool is3D = size3 > 0;
        int expected = is3D ? size3 * size3 * size3 * 3 : size1 * 3;
        if (values.Count != expected) { error = $"Expected {expected / 3} entries but found {values.Count / 3}."; return false; }
        lut = new CubeLut { Title = title, Size = is3D ? size3 : size1, Is3D = is3D, Data = values.ToArray() };
        return true;
    }

    /// <summary>Looks up an input colour (encoded 0..1) with trilinear (3D) or linear (1D) interpolation.</summary>
    public (double R, double G, double B) Sample(double r, double g, double b)
    {
        if (!Is3D) return (Curve(r, 0), Curve(g, 1), Curve(b, 2));
        int n = Size;
        double fr = Math.Clamp(r, 0, 1) * (n - 1), fg = Math.Clamp(g, 0, 1) * (n - 1), fb = Math.Clamp(b, 0, 1) * (n - 1);
        int r0 = Math.Min((int)fr, n - 2), g0 = Math.Min((int)fg, n - 2), b0 = Math.Min((int)fb, n - 2);
        double dr = fr - r0, dg = fg - g0, db = fb - b0;
        double R = 0, G = 0, B = 0;
        for (int k = 0; k < 8; k++)
        {
            int ir = r0 + (k & 1), ig = g0 + ((k >> 1) & 1), ib = b0 + ((k >> 2) & 1);
            double w = ((k & 1) != 0 ? dr : 1 - dr) * (((k >> 1) & 1) != 0 ? dg : 1 - dg) * (((k >> 2) & 1) != 0 ? db : 1 - db);
            int i = (ir + ig * n + ib * n * n) * 3;
            R += w * Data[i]; G += w * Data[i + 1]; B += w * Data[i + 2];
        }
        return (Math.Clamp(R, 0, 1), Math.Clamp(G, 0, 1), Math.Clamp(B, 0, 1));   // what a display can show
    }

    private double Curve(double x, int channel)
    {
        int n = Size;
        double f = Math.Clamp(x, 0, 1) * (n - 1);
        int i0 = Math.Min((int)f, n - 2);
        double t = f - i0;
        return Math.Clamp(Data[i0 * 3 + channel] * (1 - t) + Data[(i0 + 1) * 3 + channel] * t, 0, 1);
    }
}

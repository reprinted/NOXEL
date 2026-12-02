// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Color.Lut;

/// <summary>Where the approximation is applied. Each backend has its own processing order, so each gets its own fit.</summary>
public enum LutBackend
{
    /// <summary>Windows MHC2 calibration pipeline: out = curves(encode(M · decode(in))), M in linear light.</summary>
    WindowsMhc2,
    /// <summary>NOXEL's existing engines: out = ramp(M · in + offset) on encoded values (Magnifier matrix, then gamma ramp).</summary>
    NoxelEngines,
}

public enum LutGrade { Excellent, Good, Approximate, Rejected }

/// <summary>How close the approximation is to the real LUT, in CIEDE2000 over the whole LUT grid.</summary>
public sealed record LutAccuracy(double MeanDeltaE, double P95DeltaE, double MaxDeltaE, LutGrade Grade)
{
    /// <summary>Grading. Thresholds are deliberately strict: a LUT that can't be reproduced is refused, not "close enough".</summary>
    public static LutGrade GradeOf(double mean, double p95) =>
        mean <= 1.0 && p95 <= 2.0 ? LutGrade.Excellent
        : mean <= 2.0 && p95 <= 4.0 ? LutGrade.Good
        : mean <= 3.5 && p95 <= 7.0 ? LutGrade.Approximate
        : LutGrade.Rejected;

    public string Describe() => Grade switch
    {
        LutGrade.Excellent => $"Excellent match (average difference {MeanDeltaE:0.0}, hard to see side by side).",
        LutGrade.Good => $"Good match (average difference {MeanDeltaE:0.0}; small differences in some colors).",
        LutGrade.Approximate => $"Approximate (average difference {MeanDeltaE:0.0}, up to {P95DeltaE:0.0} in some colors). Some colors will look noticeably different from the real LUT.",
        _ => $"Can't be reproduced accurately (average difference {MeanDeltaE:0.0}, up to {P95DeltaE:0.0}). This LUT changes colors in ways a matrix and curves can't follow, so NOXEL won't apply it.",
    };
}

/// <summary>
/// A matrix-plus-curves approximation of a LUT (NOXEL "LUT Approximation"; not true 3D LUT processing).
/// Matrix is row-major 3x3 (+ offset for the engines backend); curves are per channel, uniformly sampled over 0..1.
/// </summary>
public sealed record LutApproximation
{
    public required LutBackend Backend { get; init; }
    public required double[] Matrix { get; init; }        // 9 values, row-major
    public double[] Offset { get; init; } = new double[3]; // engines backend only
    public required double[][] Curves { get; init; }       // [3][n]
    public required LutAccuracy Accuracy { get; init; }
    public double Intensity { get; init; } = 1;

    /// <summary>The model's output for one encoded input colour.</summary>
    public (double R, double G, double B) Apply(double r, double g, double b)
    {
        var m = Matrix;
        if (Backend == LutBackend.WindowsMhc2)
        {
            double lr = ColorScience.Decode(r), lg = ColorScience.Decode(g), lb = ColorScience.Decode(b);
            return (Curve(0, ColorScience.Encode(Math.Clamp(m[0] * lr + m[1] * lg + m[2] * lb, 0, 1))),
                    Curve(1, ColorScience.Encode(Math.Clamp(m[3] * lr + m[4] * lg + m[5] * lb, 0, 1))),
                    Curve(2, ColorScience.Encode(Math.Clamp(m[6] * lr + m[7] * lg + m[8] * lb, 0, 1))));
        }
        return (Curve(0, Math.Clamp(m[0] * r + m[1] * g + m[2] * b + Offset[0], 0, 1)),
                Curve(1, Math.Clamp(m[3] * r + m[4] * g + m[5] * b + Offset[1], 0, 1)),
                Curve(2, Math.Clamp(m[6] * r + m[7] * g + m[8] * b + Offset[2], 0, 1)));
    }

    public double Curve(int channel, double x)
    {
        var c = Curves[channel];
        double f = Math.Clamp(x, 0, 1) * (c.Length - 1);
        int i = Math.Min((int)f, c.Length - 2);
        double t = f - i;
        return c[i] * (1 - t) + c[i + 1] * t;
    }
}

/// <summary>
/// Fits matrix + per-channel curves to a LUT by alternating least squares (matrix) and monotone regression (curves),
/// then measures the error against the LUT itself on its full grid. Intensity blends the LUT with "no change" first.
/// </summary>
public static class LutFitter
{
    /// <param name="curves">False when only a matrix can be applied (e.g. Windows blocks gamma ramps): curves stay identity.</param>
    public static LutApproximation Fit(CubeLut lut, LutBackend backend, double intensity = 1.0, int curvePoints = 0, bool curves = true)
    {
        intensity = Math.Clamp(intensity, 0, 1);
        int n = curvePoints > 0 ? curvePoints : backend == LutBackend.WindowsMhc2 ? 1024 : 256;

        // Samples: the LUT grid (capped at 33 per axis for speed), blended with identity by the intensity.
        int s = lut.Is3D ? Math.Min(lut.Size, 33) : 17;
        var input = new List<(double R, double G, double B)>(s * s * s);
        var target = new List<(double R, double G, double B)>(s * s * s);
        for (int bi = 0; bi < s; bi++)
            for (int gi = 0; gi < s; gi++)
                for (int ri = 0; ri < s; ri++)
                {
                    double r = ri / (double)(s - 1), g = gi / (double)(s - 1), b = bi / (double)(s - 1);
                    var t = lut.Sample(r, g, b);
                    input.Add((r, g, b));
                    target.Add((r + intensity * (t.R - r), g + intensity * (t.G - g), b + intensity * (t.B - b)));
                }

        bool linear = backend == LutBackend.WindowsMhc2;
        double Pre(double v) => linear ? ColorScience.Decode(v) : v;      // matrix input domain
        double Post(double v) => linear ? ColorScience.Encode(Math.Clamp(v, 0, 1)) : Math.Clamp(v, 0, 1);   // curve input domain
        double PostInv(double v) => linear ? ColorScience.Decode(Math.Clamp(v, 0, 1)) : v;

        bool fitCurves = curves;
        var curveSet = new double[3][];
        for (int c = 0; c < 3; c++) curveSet[c] = Enumerable.Range(0, n).Select(i => i / (double)(n - 1)).ToArray();
        var matrix = new double[9];
        var offset = new double[3];
        int count = input.Count;
        var x = new double[count, 4];
        for (int i = 0; i < count; i++) { x[i, 0] = Pre(input[i].R); x[i, 1] = Pre(input[i].G); x[i, 2] = Pre(input[i].B); x[i, 3] = 1; }

        for (int iter = 0; iter < 6; iter++)
        {
            for (int c = 0; c < 3; c++)
            {
                // 1) The value the matrix should produce = inverse curve of the target.
                var y = new double[count];
                var w = new double[count];
                for (int i = 0; i < count; i++)
                {
                    double t = Channel(target[i], c);
                    y[i] = PostInv(InverseCurve(curveSet[c], t));
                    // Clipped targets (0 or 1) say only "at least / at most"; the pipeline clips by itself.
                    w[i] = t <= 1e-4 || t >= 1 - 1e-4 ? 0.02 : 1;
                }
                // 2) Weighted least squares for this matrix row (with offset only for the engines backend).
                var row = SolveRow(x, y, w, withOffset: !linear);
                matrix[c * 3] = row[0]; matrix[c * 3 + 1] = row[1]; matrix[c * 3 + 2] = row[2];
                offset[c] = linear ? 0 : row[3];
            }
            // 3) Curves: monotone regression of the target against what the matrix produces.
            if (!fitCurves) break;
            for (int c = 0; c < 3; c++)
            {
                var pre = new double[count];
                for (int i = 0; i < count; i++)
                    pre[i] = Post(matrix[c * 3] * x[i, 0] + matrix[c * 3 + 1] * x[i, 1] + matrix[c * 3 + 2] * x[i, 2] + offset[c]);
                curveSet[c] = FitCurve(pre, target.Select(t => Channel(t, c)).ToArray(), n);
            }
        }

        var draft = new LutApproximation
        {
            Backend = backend, Matrix = matrix, Offset = offset, Curves = curveSet, Intensity = intensity,
            Accuracy = new LutAccuracy(0, 0, 0, LutGrade.Excellent),
        };
        return draft with { Accuracy = Measure(lut, draft, intensity) };
    }

    /// <summary>CIEDE2000 between the (intensity-blended) LUT and the approximation, on the LUT's full grid.</summary>
    public static LutAccuracy Measure(CubeLut lut, LutApproximation approx, double intensity)
    {
        int s = lut.Is3D ? lut.Size : 17;
        var errors = new List<double>(s * s * s);
        for (int bi = 0; bi < s; bi++)
            for (int gi = 0; gi < s; gi++)
                for (int ri = 0; ri < s; ri++)
                {
                    double r = ri / (double)(s - 1), g = gi / (double)(s - 1), b = bi / (double)(s - 1);
                    var t = lut.Sample(r, g, b);
                    var want = (r + intensity * (t.R - r), g + intensity * (t.G - g), b + intensity * (t.B - b));
                    var got = approx.Apply(r, g, b);
                    errors.Add(ColorScience.DeltaE2000(ColorScience.Lab(want.Item1, want.Item2, want.Item3), ColorScience.Lab(got.R, got.G, got.B)));
                }
        errors.Sort();
        double mean = errors.Average(), p95 = errors[(int)Math.Floor(0.95 * (errors.Count - 1))], max = errors[^1];
        return new LutAccuracy(mean, p95, max, LutAccuracy.GradeOf(mean, p95));
    }

    private static double Channel((double R, double G, double B) v, int c) => c == 0 ? v.R : c == 1 ? v.G : v.B;

    private static double InverseCurve(double[] curve, double y)
    {
        // Curves are monotone non-decreasing; find x with curve(x) = y by binary search + interpolation.
        int n = curve.Length;
        if (y <= curve[0]) return 0;
        if (y >= curve[n - 1]) return 1;
        int lo = 0, hi = n - 1;
        while (hi - lo > 1) { int mid = (lo + hi) / 2; if (curve[mid] < y) lo = mid; else hi = mid; }
        double span = curve[hi] - curve[lo];
        double t = span <= 1e-12 ? 0 : (y - curve[lo]) / span;
        return (lo + t) / (n - 1);
    }

    /// <summary>Weighted least squares y ≈ a·x0 + b·x1 + c·x2 (+ d) via the 3x3 / 4x4 normal equations.</summary>
    private static double[] SolveRow(double[,] x, double[] y, double[] w, bool withOffset)
    {
        int k = withOffset ? 4 : 3, count = y.Length;
        var ata = new double[k, k];
        var aty = new double[k];
        for (int i = 0; i < count; i++)
            for (int p = 0; p < k; p++)
            {
                aty[p] += w[i] * x[i, p] * y[i];
                for (int q = 0; q < k; q++) ata[p, q] += w[i] * x[i, p] * x[i, q];
            }
        for (int p = 0; p < k; p++) ata[p, p] += 1e-9;   // ridge: keeps a degenerate LUT solvable
        return Solve(ata, aty, k);
    }

    private static double[] Solve(double[,] a, double[] b, int n)
    {
        var m = (double[,])a.Clone();
        var v = (double[])b.Clone();
        for (int col = 0; col < n; col++)
        {
            int piv = col;
            for (int r = col + 1; r < n; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[piv, col])) piv = r;
            if (piv != col)
            {
                for (int c = 0; c < n; c++) (m[col, c], m[piv, c]) = (m[piv, c], m[col, c]);
                (v[col], v[piv]) = (v[piv], v[col]);
            }
            for (int r = col + 1; r < n; r++)
            {
                double f = m[r, col] / m[col, col];
                for (int c = col; c < n; c++) m[r, c] -= f * m[col, c];
                v[r] -= f * v[col];
            }
        }
        var res = new double[n];
        for (int r = n - 1; r >= 0; r--)
        {
            double sum = v[r];
            for (int c = r + 1; c < n; c++) sum -= m[r, c] * res[c];
            res[r] = sum / m[r, r];
        }
        return res;
    }

    /// <summary>Bins (x, y) pairs into n points, averages, enforces monotonicity (pool adjacent violators), fills gaps.</summary>
    private static double[] FitCurve(double[] xs, double[] ys, int n)
    {
        var sum = new double[n];
        var cnt = new double[n];
        for (int i = 0; i < xs.Length; i++)
        {
            double f = Math.Clamp(xs[i], 0, 1) * (n - 1);
            int i0 = Math.Min((int)f, n - 2);
            double t = f - i0;
            sum[i0] += (1 - t) * ys[i]; cnt[i0] += 1 - t;
            sum[i0 + 1] += t * ys[i]; cnt[i0 + 1] += t;
        }
        // Monotone regression over the bins that have data.
        var vals = new List<(int Start, int End, double Sum, double W)>();
        for (int i = 0; i < n; i++)
        {
            if (cnt[i] <= 1e-9) continue;
            vals.Add((i, i, sum[i], cnt[i]));
            while (vals.Count > 1 && vals[^2].Sum / vals[^2].W > vals[^1].Sum / vals[^1].W)
            {
                var a = vals[^2]; var b = vals[^1];
                vals.RemoveRange(vals.Count - 2, 2);
                vals.Add((a.Start, b.End, a.Sum + b.Sum, a.W + b.W));
            }
        }
        var curve = new double[n];
        if (vals.Count == 0) { for (int i = 0; i < n; i++) curve[i] = i / (double)(n - 1); return curve; }
        // Anchor points at the middle of each pooled block; linear interpolation between, flat at the ends.
        var px = vals.Select(v => (v.Start + v.End) / 2.0).ToArray();
        var py = vals.Select(v => Math.Clamp(v.Sum / v.W, 0, 1)).ToArray();
        for (int i = 0; i < n; i++)
        {
            if (i <= px[0]) { curve[i] = py[0]; continue; }
            if (i >= px[^1]) { curve[i] = py[^1]; continue; }
            int k = Array.FindLastIndex(px, p => p <= i);
            double t = (i - px[k]) / (px[k + 1] - px[k]);
            curve[i] = py[k] + t * (py[k + 1] - py[k]);
        }
        return curve;
    }
}

// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Globalization;
using System.Text;

namespace Noxel.Core.Color;

/// <summary>A control point of a curve, both coordinates 0..1.</summary>
public readonly record struct CurvePoint(double X, double Y);

/// <summary>
/// One editable curve: sorted control points (2..16), interpolated with a monotone cubic (Fritsch–Carlson) so the curve
/// never overshoots between points. Identity = the straight line from (0,0) to (1,1).
/// </summary>
public sealed record Curve
{
    public const int MaxPoints = 16;
    public static Curve Identity { get; } = new(new[] { new CurvePoint(0, 0), new CurvePoint(1, 1) });

    public IReadOnlyList<CurvePoint> Points { get; }

    public Curve(IReadOnlyList<CurvePoint> points)
    {
        points ??= Array.Empty<CurvePoint>();
        var p = points.Where(q => double.IsFinite(q.X) && double.IsFinite(q.Y))
                      .Select(q => new CurvePoint(Math.Clamp(q.X, 0, 1), Math.Clamp(q.Y, 0, 1)))
                      .OrderBy(q => q.X).ToList();
        // Points closer than 1/255 on the X axis would make a vertical step; keep the first of each cluster.
        var clean = new List<CurvePoint>();
        foreach (var q in p) if (clean.Count == 0 || q.X - clean[^1].X >= 1 / 255.0) clean.Add(q);
        if (clean.Count > MaxPoints) clean = clean.Take(MaxPoints).ToList();
        if (clean.Count == 0) clean.Add(new CurvePoint(0, 0));
        if (clean.Count == 1) clean.Add(clean[0].X < 1 ? new CurvePoint(1, 1) : new CurvePoint(0, 0));
        Points = clean.OrderBy(q => q.X).ToArray();
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsIdentity => Points.Count == 2 && Points[0] == new CurvePoint(0, 0) && Points[1] == new CurvePoint(1, 1)
        || Enumerable.Range(0, 33).All(i => Math.Abs(Evaluate(i / 32.0) - i / 32.0) < 1e-4);

    /// <summary>The curve's value at x (flat beyond the first and last points).</summary>
    public double Evaluate(double x)
    {
        var p = Points;
        if (x <= p[0].X) return p[0].Y;
        if (x >= p[^1].X) return p[^1].Y;
        int k = 0;
        while (k < p.Count - 2 && x > p[k + 1].X) k++;
        var m = Tangents();
        double h = p[k + 1].X - p[k].X, t = (x - p[k].X) / h;
        double t2 = t * t, t3 = t2 * t;
        double y = (2 * t3 - 3 * t2 + 1) * p[k].Y + (t3 - 2 * t2 + t) * h * m[k] + (-2 * t3 + 3 * t2) * p[k + 1].Y + (t3 - t2) * h * m[k + 1];
        return Math.Clamp(y, 0, 1);
    }

    private double[]? _tangents;
    /// <summary>Fritsch–Carlson tangents: monotone where the data is monotone, no overshoot.</summary>
    private double[] Tangents()
    {
        if (_tangents is not null) return _tangents;
        var p = Points;
        int n = p.Count;
        var d = new double[n - 1];
        for (int i = 0; i < n - 1; i++) d[i] = (p[i + 1].Y - p[i].Y) / (p[i + 1].X - p[i].X);
        var m = new double[n];
        m[0] = d[0]; m[n - 1] = d[n - 2];
        for (int i = 1; i < n - 1; i++) m[i] = d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2;
        for (int i = 0; i < n - 1; i++)
        {
            if (d[i] == 0) { m[i] = 0; m[i + 1] = 0; continue; }
            double a = m[i] / d[i], b = m[i + 1] / d[i], s = a * a + b * b;
            if (s > 9) { double tau = 3 / Math.Sqrt(s); m[i] = tau * a * d[i]; m[i + 1] = tau * b * d[i]; }
        }
        return _tangents = m;
    }

    public bool Equals(Curve? other) => other is not null && Points.SequenceEqual(other.Points);
    public override int GetHashCode() => Points.Aggregate(17, (h, q) => HashCode.Combine(h, q));

    /// <summary>Compact text: "x:y/x:y/..." with 0..255 integers (used in look codes, so no spaces or commas).</summary>
    public string Encode() => string.Join("/", Points.Select(q => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(q.X * 255)}:{Math.Round(q.Y * 255)}")));

    public static Curve? Decode(string text)
    {
        var pts = new List<CurvePoint>();
        foreach (var pair in text.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var xy = pair.Split(':');
            if (xy.Length != 2 || !int.TryParse(xy[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) ||
                !int.TryParse(xy[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)) return null;
            pts.Add(new CurvePoint(Math.Clamp(x, 0, 255) / 255.0, Math.Clamp(y, 0, 255) / 255.0));
            if (pts.Count > MaxPoints) return null;
        }
        return pts.Count >= 2 ? new Curve(pts) : null;
    }
}

/// <summary>Master curve, then a curve per channel (applied in the gamma ramp). Sensitive feature.</summary>
public sealed record ToneCurves
{
    public static ToneCurves Identity { get; } = new();

    public Curve Master { get; init; } = Curve.Identity;
    public Curve Red { get; init; } = Curve.Identity;
    public Curve Green { get; init; } = Curve.Identity;
    public Curve Blue { get; init; } = Curve.Identity;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsIdentity => Master.IsIdentity && Red.IsIdentity && Green.IsIdentity && Blue.IsIdentity;

    /// <summary>Missing curves (older files, hand-edited JSON) become identity.</summary>
    public ToneCurves Sanitized() => this with
    {
        Master = Master ?? Curve.Identity, Red = Red ?? Curve.Identity, Green = Green ?? Curve.Identity, Blue = Blue ?? Curve.Identity,
    };

    /// <summary>Channel 0..2 (R, G, B): master first, then the channel's curve.</summary>
    public double Apply(int channel, double x)
    {
        double m = Master.Evaluate(x);
        return channel switch { 0 => Red.Evaluate(m), 1 => Green.Evaluate(m), _ => Blue.Evaluate(m) };
    }
}

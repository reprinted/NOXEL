// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Globalization;
using System.Text;
using Noxel.Core.Color.Lut;
using Xunit;

namespace Noxel.Tests;

public class LutTests
{
    /// <summary>Writes a .cube text from a function over encoded RGB (red changing fastest).</summary>
    private static string Cube(int n, Func<double, double, double, (double, double, double)> f)
    {
        var sb = new StringBuilder("TITLE \"test\"\n# comment\nLUT_3D_SIZE ").Append(n).Append('\n');
        for (int b = 0; b < n; b++)
            for (int g = 0; g < n; g++)
                for (int r = 0; r < n; r++)
                {
                    var (x, y, z) = f(r / (double)(n - 1), g / (double)(n - 1), b / (double)(n - 1));
                    sb.Append(string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(x, 0, 1):0.000000} {Math.Clamp(y, 0, 1):0.000000} {Math.Clamp(z, 0, 1):0.000000}\n"));
                }
        return sb.ToString();
    }

    private static CubeLut Parse(string text)
    {
        Assert.True(CubeLut.TryParse(text, out var lut, out var err), err);
        return lut!;
    }

    [Fact]
    public void DeltaE2000_MatchesSharmaReferenceData()
    {
        // Sharma, Wu & Dalal (2005) test pairs 1 and 7.
        Assert.Equal(2.0425, ColorScience.DeltaE2000((50, 2.6772, -79.7751), (50, 0, -82.7485)), 3);
        Assert.Equal(2.3669, ColorScience.DeltaE2000((50, 0, 0), (50, -1, 2)), 3);
        Assert.Equal(0, ColorScience.DeltaE2000((60, 10, -5), (60, 10, -5)), 6);
    }

    [Theory]
    [InlineData("LUT_3D_SIZE 1\n0 0 0\n")]                          // size too small
    [InlineData("LUT_3D_SIZE 2\n0 0 0\n1 1 1\n")]                   // wrong count
    [InlineData("LUT_3D_SIZE 2\n0 0 0\n0 0 nan\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n")]
    [InlineData("DOMAIN_MAX 2 2 2\nLUT_3D_SIZE 2\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n")]
    [InlineData("0 0 0\n")]                                         // no size
    [InlineData("LUT_3D_SIZE 99\n")]                                // too large
    public void BadCubeFiles_AreRejectedWithAReason(string text)
    {
        Assert.False(CubeLut.TryParse(text, out var lut, out var err));
        Assert.Null(lut);
        Assert.False(string.IsNullOrWhiteSpace(err));
    }

    [Fact]
    public void OneDimensionalLut_IsParsedAndSampled()
    {
        var lut = Parse("LUT_1D_SIZE 3\n0 0 0\n0.25 0.5 0.75\n1 1 1\n");
        Assert.False(lut.Is3D);
        var (r, g, b) = lut.Sample(0.5, 0.5, 0.5);
        Assert.Equal((0.25, 0.5, 0.75), (r, g, b));
    }

    [Theory]
    [InlineData(LutBackend.NoxelEngines)]
    [InlineData(LutBackend.WindowsMhc2)]
    public void Identity_IsAnExcellentMatch(LutBackend backend)
    {
        var a = LutFitter.Fit(Parse(Cube(17, (r, g, b) => (r, g, b))), backend);
        Assert.Equal(LutGrade.Excellent, a.Accuracy.Grade);
        Assert.True(a.Accuracy.MeanDeltaE < 0.3, a.Accuracy.Describe());
    }

    [Theory]
    [InlineData(LutBackend.NoxelEngines)]
    [InlineData(LutBackend.WindowsMhc2)]
    public void PerChannelCurves_AreReproduced(LutBackend backend)
    {
        // A warm "film" curve: separate tone curves per channel (exactly representable by curves).
        var lut = Parse(Cube(17, (r, g, b) => (Math.Pow(r, 0.9), Math.Pow(g, 1.0), Math.Pow(b, 1.15))));
        var a = LutFitter.Fit(lut, backend);
        Assert.True(a.Accuracy.Grade <= LutGrade.Good, a.Accuracy.Describe());
    }

    [Fact]
    public void LinearMatrixLut_IsReproducedByTheWindowsPipeline()
    {
        // Saturation boost in linear light: exactly the MHC2 model (matrix in linear, then encode).
        double s = 1.25, lr = 0.2126, lg = 0.7152, lb = 0.0722;
        (double, double, double) F(double r, double g, double b)
        {
            double R = ColorScience.Decode(r), G = ColorScience.Decode(g), B = ColorScience.Decode(b);
            double y = lr * R + lg * G + lb * B;
            return (ColorScience.Encode(Math.Clamp(y + s * (R - y), 0, 1)), ColorScience.Encode(Math.Clamp(y + s * (G - y), 0, 1)), ColorScience.Encode(Math.Clamp(y + s * (B - y), 0, 1)));
        }
        var a = LutFitter.Fit(Parse(Cube(17, F)), LutBackend.WindowsMhc2);
        Assert.True(a.Accuracy.Grade <= LutGrade.Good, a.Accuracy.Describe());
    }

    [Fact]
    public void SlightlyOutOfRangeValues_AreAcceptedAndClipped()
    {
        var lut = Parse("LUT_3D_SIZE 2\n-0.2 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1.3 1 1\n");
        Assert.Equal((0.0, 0.0, 0.0), lut.Sample(0, 0, 0));
        Assert.Equal(1.0, lut.Sample(1, 1, 1).R);
        Assert.False(CubeLut.TryParse("LUT_3D_SIZE 2\n0 0 0\n0 0 99\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n0 0 0\n", out _, out _));
    }

    [Fact]
    public void LinearLightBlackAndWhite_IsExactForTheWindowsPipeline()
    {
        // Luminance in linear light, encoded again: the matrix (all rows equal) + encode model.
        var lut = Parse(Cube(17, (r, g, b) =>
        {
            double y = ColorScience.Encode(0.2126 * ColorScience.Decode(r) + 0.7152 * ColorScience.Decode(g) + 0.0722 * ColorScience.Decode(b));
            return (y, y, y);
        }));
        var a = LutFitter.Fit(lut, LutBackend.WindowsMhc2);
        Assert.True(a.Accuracy.Grade <= LutGrade.Good, a.Accuracy.Describe());
    }

    [Fact]
    public void HueSelectiveLut_IsRejected()
    {
        // Swaps green and blue only for reddish colours: no matrix + curves can do that.
        var lut = Parse(Cube(17, (r, g, b) => r > g && r > b ? (r, b, g) : (r, g, b)));
        foreach (var backend in new[] { LutBackend.NoxelEngines, LutBackend.WindowsMhc2 })
            Assert.Equal(LutGrade.Rejected, LutFitter.Fit(lut, backend).Accuracy.Grade);
    }

    [Fact]
    public void Intensity_BlendsTowardsNoChange()
    {
        var lut = Parse(Cube(17, (r, g, b) => (1 - r, 1 - g, 1 - b)));   // full inversion
        var zero = LutFitter.Fit(lut, LutBackend.NoxelEngines, intensity: 0);
        var (r, g, b) = zero.Apply(0.3, 0.6, 0.9);
        Assert.Equal(0.3, r, 2); Assert.Equal(0.6, g, 2); Assert.Equal(0.9, b, 2);
        var full = LutFitter.Fit(lut, LutBackend.NoxelEngines, intensity: 1);
        Assert.Equal(0.7, full.Apply(0.3, 0.6, 0.9).R, 1);   // inversion is a matrix + offset: exact
    }

    private static uint U32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    private static double S15(byte[] b, int o) => (int)U32(b, o) / 65536.0;
    private static string Sig(byte[] b, int o) => Encoding.ASCII.GetString(b, o, 4);

    [Fact]
    public void Mhc2Profile_HasAValidIccLayout_AndTheDocumentedMhc2Tag()
    {
        var approx = LutFitter.Fit(Parse(Cube(9, (r, g, b) => (Math.Pow(r, 0.9), g, Math.Pow(b, 1.1)))), LutBackend.WindowsMhc2);
        var p = Mhc2Profile.Build(approx, "NOXEL test", new Mhc2Profile.Luminance(0.05, 400, 300));

        Assert.Equal((uint)p.Length, U32(p, 0));
        Assert.Equal(0x02400000u, U32(p, 8));
        Assert.Equal(("mntr", "RGB ", "XYZ ", "acsp"), (Sig(p, 12), Sig(p, 16), Sig(p, 20), Sig(p, 36)));
        int count = (int)U32(p, 128);
        var tags = Enumerable.Range(0, count).ToDictionary(i => Sig(p, 132 + 12 * i), i => ((int)U32(p, 136 + 12 * i), (int)U32(p, 140 + 12 * i)));
        foreach (var t in new[] { "desc", "cprt", "wtpt", "rXYZ", "gXYZ", "bXYZ", "lumi", "rTRC", "gTRC", "bTRC", "MHC2" }) Assert.Contains(t, tags.Keys);
        foreach (var (off, size) in tags.Values) { Assert.Equal(0, off % 4); Assert.True(off + size <= p.Length); }
        Assert.Equal(300, S15(p, tags["lumi"].Item1 + 12), 2);

        int m = tags["MHC2"].Item1;
        Assert.Equal("MHC2", Sig(p, m));
        Assert.Equal(1024u, U32(p, m + 8));                       // LUT entries
        Assert.Equal(0.05, S15(p, m + 12), 3);                     // min nits
        Assert.Equal(400, S15(p, m + 16), 2);                      // peak nits
        int matrix = m + (int)U32(p, m + 20);
        int lut0 = m + (int)U32(p, m + 24), lut1 = m + (int)U32(p, m + 28), lut2 = m + (int)U32(p, m + 32);
        Assert.Equal(0, S15(p, matrix + 12));                      // column 4 is zero
        Assert.Equal(("sf32", "sf32", "sf32"), (Sig(p, lut0), Sig(p, lut1), Sig(p, lut2)));
        Assert.Equal(8 + 4 * 1024, lut1 - lut0);
        Assert.Equal(1.0, S15(p, lut1 + 8 + 4 * 1023), 2);          // green curve ends at 1
    }

    [Fact]
    public void Mhc2Matrix_IsIdentityForAnIdentityFit()
    {
        var adj = Mhc2Profile.XyzAdjust(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 });
        for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) Assert.Equal(r == c ? 1 : 0, adj[r, c], 6);
    }

    [Fact]
    public void ComposedMatrixAndRamp_ReproduceTheModel()
    {
        // Engines pipeline: Magnifier matrix (look, then LUT affine), then the gamma ramp (LUT curve, then gamma).
        var lut = Parse(Cube(9, (r, g, b) => (Math.Pow(0.9 * r + 0.1 * g, 0.95), g, Math.Pow(b, 1.05))));
        var a = LutFitter.Fit(lut, LutBackend.NoxelEngines);
        var look = Noxel.Core.Color.ColorMath.IdentityMatrix();
        var m = LutEngineComposer.ComposeMatrix(look, a);
        var ramp = LutEngineComposer.ComposeRamp(1.0, a);
        foreach (var (r, g, b) in new[] { (0.2, 0.5, 0.8), (0.9, 0.1, 0.4), (0.5, 0.5, 0.5) })
        {
            var (mr, mg, mb) = Noxel.Core.Color.ColorMath.Apply(m, (float)r, (float)g, (float)b);
            double R = ramp[(int)Math.Round(Math.Clamp(mr, 0, 1) * 255)] / 65535.0;
            double B = ramp[512 + (int)Math.Round(Math.Clamp(mb, 0, 1) * 255)] / 65535.0;
            var want = a.Apply(r, g, b);
            Assert.Equal(want.R, R, 1);
            Assert.Equal(want.B, B, 1);
        }
    }

    [Fact]
    public void MatrixOnlyFit_KeepsIdentityCurves()
    {
        var a = LutFitter.Fit(Parse(Cube(9, (r, g, b) => (Math.Pow(r, 0.8), g, b))), LutBackend.NoxelEngines, curves: false);
        Assert.All(a.Curves, c => Assert.Equal(0.5, c[c.Length / 2], 1));
    }

    [Fact]
    public void Grading_IsStrict()
    {
        Assert.Equal(LutGrade.Excellent, LutAccuracy.GradeOf(0.5, 1.5));
        Assert.Equal(LutGrade.Good, LutAccuracy.GradeOf(1.5, 3));
        Assert.Equal(LutGrade.Approximate, LutAccuracy.GradeOf(3, 6));
        Assert.Equal(LutGrade.Rejected, LutAccuracy.GradeOf(3, 9));
        Assert.Equal(LutGrade.Rejected, LutAccuracy.GradeOf(5, 6));
    }

    [Fact]
    public void ForRecordings_UsesTheMatrixOnly_AndRoundTrips()
    {
        var sel = new LutSelection { Id = new string('a', 40), Name = "x", ForRecordings = true };
        Assert.Equal(LutBackend.NoxelEngines, sel.BackendFor(windowsPipelineWorks: true));
        Assert.Equal(LutBackend.WindowsMhc2, (sel with { ForRecordings = false }).BackendFor(true));
        Assert.Equal(LutBackend.NoxelEngines, (sel with { ForRecordings = false }).BackendFor(false));
        var back = System.Text.Json.JsonSerializer.Deserialize<LutSelection>(System.Text.Json.JsonSerializer.Serialize(sel))!;
        Assert.True(back.ForRecordings);

        // A warm, slightly contrasty grade: the matrix-only fit keeps its curves straight.
        var lut = Parse(Cube(9, (r, g, b) => (r * 1.05, g * 0.98, b * 0.85)));
        var fit = LutFitter.Fit(lut, LutBackend.NoxelEngines, 1, curves: false);
        foreach (var c in fit.Curves)
            for (int i = 0; i < c.Length; i++) Assert.Equal(i / (double)(c.Length - 1), c[i], 6);
        Assert.NotEqual(LutGrade.Rejected, fit.Accuracy.Grade);
    }
}

// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Color;
using Noxel.Core.Color.Lut;
using Xunit;

namespace Noxel.Tests;

public class HdrColorTests
{
    private static readonly HdrDisplayInfo Info = new()
    {
        MinNits = 0.2, PeakNits = 400, FullFrameNits = 300, SdrWhiteNits = 200,
        Primaries = new[] { 0.68, 0.32, 0.265, 0.69, 0.15, 0.06, 0.3127, 0.3290 },
    };

    private static void Near(double expected, double actual, double tol) =>
        Assert.True(Math.Abs(expected - actual) <= tol, $"expected {expected}, got {actual} (tolerance {tol})");

    [Theory]
    [InlineData(0.5)]
    [InlineData(80)]
    [InlineData(203)]
    [InlineData(1000)]
    [InlineData(10000)]
    public void Pq_RoundTrips(double nits) => Assert.Equal(nits, HdrColor.PqToNits(HdrColor.NitsToPq(nits)), nits * 1e-9 + 1e-9);

    [Fact]
    public void Pq_KnownPoints()
    {
        Assert.Equal(1, HdrColor.NitsToPq(10000), 9);
        Assert.Equal(0.508, HdrColor.NitsToPq(100), 3);    // ST.2084: 100 nits ≈ 0.508
        Assert.True(HdrColor.NitsToPq(0) < 1e-5);
    }

    [Fact]
    public void NeutralLook_IsIdentity()
    {
        Assert.True(HdrColor.IsNeutral(ColorSettings.Default, null));
        var curves = HdrColor.Curves(ColorSettings.Default, null, Info);
        for (int ch = 0; ch < 3; ch++)
            for (int i = 0; i < HdrColor.LutSize; i++)
                Near(i / (double)(HdrColor.LutSize - 1), curves[ch][i], 1e-9);
        var m = HdrColor.Matrix(ColorSettings.Default, null);
        Assert.Equal(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, m.Select(v => Math.Round(v, 9)));
    }

    [Theory]
    [InlineData(200, 50, 0.5, 100, 50)]
    [InlineData(50, -50, 2.0, 0, -50)]
    [InlineData(120, 10, 1.2, 60, 20)]
    public void Curves_AlwaysRising_AndLeaveTopUntouched(double contrast, double brightness, double gamma, double dark, double hi)
    {
        var look = ColorSettings.Default with
        {
            Contrast = contrast, Brightness = brightness, Gamma = gamma, DarkBoost = dark, Highlights = hi,
            Curves = ToneCurves.Identity with { Red = new Curve(new[] { new CurvePoint(0, 0), new CurvePoint(0.5, 0.8), new CurvePoint(1, 1) }) },
        };
        Assert.False(HdrColor.IsNeutral(look, null));
        var curves = HdrColor.Curves(look, null, Info);
        double top = HdrColor.NitsToPq(Info.PeakNits * 1.01);
        for (int ch = 0; ch < 3; ch++)
        {
            for (int i = 1; i < HdrColor.LutSize; i++) Assert.True(curves[ch][i] >= curves[ch][i - 1], $"falls at {i} ch {ch}");
            for (int i = 0; i < HdrColor.LutSize; i++)
            {
                double x = i / (double)(HdrColor.LutSize - 1);
                if (x > top) Assert.Equal(x, curves[ch][i], 6);   // above the display's peak: unchanged
            }
        }
    }

    [Fact]
    public void Curves_FollowTheSdrChainBelowSdrWhite()
    {
        var look = ColorSettings.Default with { Gamma = 1.5 };
        var curves = HdrColor.Curves(look, null, Info);
        // Input: SDR mid-grey (sRGB 0.5) at Windows' SDR white level.
        double nitsIn = ColorScience.Decode(0.5) * Info.SdrWhiteNits;
        int i = (int)Math.Round(HdrColor.NitsToPq(nitsIn) * (HdrColor.LutSize - 1));
        double xIn = HdrColor.PqToNits(i / (double)(HdrColor.LutSize - 1)) / Info.SdrWhiteNits;
        double expected = ColorScience.Decode(Math.Pow(ColorScience.Encode(xIn), 1 / 1.5)) * Info.SdrWhiteNits;
        Assert.Equal(expected, HdrColor.PqToNits(curves[1][i]), 0.5);
        Assert.True(HdrColor.PqToNits(curves[1][i]) > nitsIn * 1.2);   // brighter midtones
    }

    [Fact]
    public void Matrix_SaturationAndTemperature_InLinearLight()
    {
        var grey = HdrColor.Matrix(ColorSettings.Default with { Saturation = 0 }, null);
        for (int r = 0; r < 3; r++)
        {
            Assert.Equal(ColorMath.LumR, grey[r * 3], 6);
            Assert.Equal(ColorMath.LumG, grey[r * 3 + 1], 6);
            Assert.Equal(ColorMath.LumB, grey[r * 3 + 2], 6);
        }
        var warm = HdrColor.Matrix(ColorSettings.Default with { Temperature = 100 }, null);
        Assert.Equal(1, warm[0], 9);
        Assert.True(warm[8] < 0.7);   // blue reduced
        var vivid = HdrColor.Matrix(ColorSettings.Default with { Saturation = 300 }, null);
        Assert.Equal(3 + (1 - 3) * ColorMath.LumR, vivid[0], 5);   // above 200 % reaches the matrix too
    }

    [Fact]
    public void DisplayInfo_RejectsJunk()
    {
        Assert.True(Info.IsUsable);
        Assert.False((Info with { PeakNits = 0 }).IsUsable);
        Assert.False((Info with { SdrWhiteNits = double.NaN }).IsUsable);
        Assert.False((Info with { MinNits = 500 }).IsUsable);
        Assert.False((Info with { Primaries = new double[] { 0, 0, 0, 0, 0, 0, 0, 0 } }).IsUsable);
    }

    [Fact]
    public void Colorants_Bt709_MatchWindowsSrgbProfile()
    {
        var (w, r, g, b) = Mhc2Profile.Colorants(new[] { 0.64, 0.33, 0.30, 0.60, 0.15, 0.06, 0.3127, 0.3290 });
        Assert.Equal((0.9505, 1.0, 1.0891), (Math.Round(w.X, 4), w.Y, Math.Round(w.Z, 4)));
        Assert.Equal(0.4361, r.X, 3); Assert.Equal(0.2225, r.Y, 3); Assert.Equal(0.0139, r.Z, 3);
        Assert.Equal(0.3851, g.X, 3); Assert.Equal(0.7169, g.Y, 3); Assert.Equal(0.0971, g.Z, 3);
        Assert.Equal(0.1431, b.X, 3); Assert.Equal(0.0606, b.Y, 3); Assert.Equal(0.7141, b.Z, 3);
    }

    [Fact]
    public void Profile_RoundTrips_ThroughTheReader()
    {
        var look = ColorSettings.Default with { Saturation = 130, Contrast = 110 };
        var adj = Mhc2Profile.XyzAdjust(HdrColor.Matrix(look, null));
        var curves = HdrColor.Curves(look, null, Info);
        var bytes = Mhc2Profile.Build(adj, curves, "test", new Mhc2Profile.Luminance(Info.MinNits, Info.PeakNits, Info.FullFrameNits), Info.Primaries);
        var read = Mhc2Profile.TryRead(bytes)!;
        Assert.NotNull(read);
        Assert.Equal(Info.PeakNits, read.Lum.PeakNits, 3);
        Assert.Equal(Info.MinNits, read.Lum.MinNits, 3);
        Assert.Equal(Info.FullFrameNits, read.Lum.FullFrameNits, 3);
        for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) Near(adj[r, c], read.Adjust[r, c], 2e-5);
        for (int ch = 0; ch < 3; ch++) for (int i = 0; i < curves[ch].Length; i += 37) Near(curves[ch][i], read.Curves[ch][i], 2e-5);
        Assert.Null(Mhc2Profile.TryRead(new byte[200]));
    }

    [Fact]
    public void Compose_WithIdentityCalibration_KeepsOurs_AndCalibrationTags()
    {
        var idCurves = Enumerable.Range(0, 3).Select(_ => Enumerable.Range(0, 64).Select(i => i / 63.0).ToArray()).ToArray();
        var id = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        var calBytes = Mhc2Profile.Build(id, idCurves, "calibration", new Mhc2Profile.Luminance(0.05, 600, 450), Info.Primaries);
        var cal = Mhc2Profile.TryRead(calBytes)!;
        var look = ColorSettings.Default with { Saturation = 150, Gamma = 1.3 };
        var ours = Mhc2Profile.XyzAdjust(HdrColor.Matrix(look, null));
        var ourCurves = HdrColor.Curves(look, null, Info);
        var (adj, curves) = Mhc2Profile.ComposeAfter(ours, ourCurves, cal);
        for (int r = 0; r < 3; r++) { for (int c = 0; c < 3; c++) Near(ours[r, c], adj[r, c], 1e-4); Near(0, adj[r, 3], 1e-6); }
        for (int ch = 0; ch < 3; ch++) for (int i = 0; i < curves[ch].Length; i++) Near(ourCurves[ch][i], curves[ch][i], 1e-4);
        var built = Mhc2Profile.TryRead(Mhc2Profile.Build(adj, curves, "x", cal.Lum, Info.Primaries, cal.Tags))!;
        Assert.Equal(600, built.Lum.PeakNits, 3);
        Assert.Equal(450, built.Lum.FullFrameNits, 3);
    }
}

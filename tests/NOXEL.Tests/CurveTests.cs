// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Text.Json;
using Noxel.Core.Color;
using Noxel.Core.Safety;
using Xunit;

namespace Noxel.Tests;

public class CurveTests
{
    private static Curve C(params double[] xy) =>
        new(Enumerable.Range(0, xy.Length / 2).Select(i => new CurvePoint(xy[2 * i], xy[2 * i + 1])).ToList());

    [Fact]
    public void Identity_IsStraight()
    {
        Assert.True(Curve.Identity.IsIdentity);
        Assert.True(C(0, 0, 0.5, 0.5, 1, 1).IsIdentity);
        Assert.False(C(0, 0, 0.5, 0.6, 1, 1).IsIdentity);
        for (int i = 0; i <= 100; i++) Assert.Equal(i / 100.0, Curve.Identity.Evaluate(i / 100.0), 9);
    }

    [Fact]
    public void Curve_PassesThroughPoints_AndNeverOvershoots()
    {
        var c = C(0, 0, 0.25, 0.1, 0.3, 0.8, 0.7, 0.85, 1, 1);
        foreach (var p in c.Points) Assert.Equal(p.Y, c.Evaluate(p.X), 9);
        double prev = -1;
        for (int i = 0; i <= 1000; i++)
        {
            double y = c.Evaluate(i / 1000.0);
            Assert.True(y >= prev - 1e-12, $"not rising at {i / 1000.0}");
            Assert.InRange(y, 0, 1);
            prev = y;
        }
    }

    [Fact]
    public void Curve_IsFlatBeyondEndPoints_AndSanitisesInput()
    {
        var c = C(0.2, 0.1, 0.8, 0.9);
        Assert.Equal(0.1, c.Evaluate(0), 9);
        Assert.Equal(0.9, c.Evaluate(1), 9);
        var messy = C(1.5, 2, -1, -3, 0.5, double.NaN, 0.5, 0.4, 0.501, 0.9);
        Assert.Equal(new[] { new CurvePoint(0, 0), new CurvePoint(0.5, 0.4), new CurvePoint(1, 1) }, messy.Points);
        var many = new Curve(Enumerable.Range(0, 40).Select(i => new CurvePoint(i / 39.0, i / 39.0)).ToList());
        Assert.Equal(Curve.MaxPoints, many.Points.Count);
    }

    [Fact]
    public void Encode_RoundTrips_AndRejectsJunk()
    {
        var c = C(0, 0, 64 / 255.0, 40 / 255.0, 1, 1);
        Assert.Equal("0:0/64:40/255:255", c.Encode());
        Assert.Equal(c, Curve.Decode(c.Encode()));
        Assert.Null(Curve.Decode("12"));
        Assert.Null(Curve.Decode("a:b/1:1"));
        Assert.Null(Curve.Decode(string.Join("/", Enumerable.Range(0, 17).Select(i => $"{i * 10}:{i * 10}"))));
    }

    [Fact]
    public void Ramp_AppliesMasterThenChannel()
    {
        var curves = ToneCurves.Identity with { Master = C(0, 0, 0.5, 0.25, 1, 1), Red = C(0, 0.2, 1, 1) };
        var look = ColorSettings.Default with { Curves = curves };
        Assert.False(look.RampIsDefault);
        var ramp = ColorMath.BuildRamp(look);
        Assert.InRange(ramp[256 + 128] / 65535.0, 0.24, 0.27);   // green: master only
        Assert.True(ramp[128] > ramp[256 + 128]);                 // red lifted
        Assert.Equal(ramp[256 + 128], ramp[512 + 128]);           // blue = green
        Assert.Equal(ColorMath.IdentityRamp(), ColorMath.BuildRamp(ColorSettings.Default with { Curves = ToneCurves.Identity }));
    }

    [Fact]
    public void LookCode_CarriesCurvesOnlyWhenBent()
    {
        Assert.DoesNotContain("km=", LookCode.Encode(ColorSettings.Default with { Saturation = 120 }));
        var curves = ToneCurves.Identity with { Master = C(0, 0, 0.5, 0.6, 1, 1), Blue = C(0, 0, 1, 0.8) };
        var code = LookCode.Encode(ColorSettings.Default with { Curves = curves });
        Assert.Contains(" km=", code);
        Assert.Contains(" kb=", code);
        Assert.DoesNotContain(" kr=", code);
        var parsed = LookCode.Parse(code).Settings!;
        Assert.Equal(Curve.Decode(curves.Master.Encode()), parsed.Curves.Master);
        Assert.Equal(Curve.Decode(curves.Blue.Encode()), parsed.Curves.Blue);
        Assert.True(parsed.Curves.Red.IsIdentity);
        Assert.Null(LookCode.Parse(code.Replace("km=", "km=zz")).Settings);
    }

    [Fact]
    public void Restrict_StraightensCurves_WhenNotAllowed()
    {
        var look = ColorSettings.Default with { Curves = ToneCurves.Identity with { Green = C(0, 0, 0.5, 0.7, 1, 1) } };
        Assert.True(ColorSafety.Restrict(look, _ => false).Curves.IsIdentity);
        Assert.False(ColorSafety.Restrict(look, id => id == SafetyRegistry.RgbCurves).Curves.IsIdentity);
        Assert.Equal(SafetyLevel.Sensitive, SafetyRegistry.Find(SafetyRegistry.RgbCurves)!.Level);
    }

    [Fact]
    public void Json_RoundTrips_AndOldFilesGetIdentity()
    {
        var look = ColorSettings.Default with { Curves = ToneCurves.Identity with { Red = C(0, 0, 0.4, 0.6, 1, 1) } };
        var back = JsonSerializer.Deserialize<ColorSettings>(JsonSerializer.Serialize(look))!;
        Assert.Equal(look.Curves, back.Curves);
        var old = JsonSerializer.Deserialize<ColorSettings>("{\"Saturation\":120}")!;
        Assert.True(old.Clamped().Curves.IsIdentity);
        var partial = JsonSerializer.Deserialize<ColorSettings>("{\"Curves\":{\"Red\":null}}")!.Clamped();
        Assert.True(partial.Curves.IsIdentity);
    }
}

// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Color;
using Noxel.Core.Safety;
using Xunit;

namespace Noxel.Tests;

public class ToneTests
{
    [Theory]
    [InlineData(100, 50)]
    [InlineData(100, -50)]
    [InlineData(0, 50)]
    [InlineData(60, -20)]
    public void ToneCurve_KeepsEndpoints_AndNeverReversesTones(double dark, double hi)
    {
        Assert.Equal(0, ColorMath.Tone(0, dark, hi), 9);
        Assert.Equal(1, ColorMath.Tone(1, dark, hi), 9);
        double prev = -1;
        for (int i = 0; i <= 1000; i++)
        {
            double y = ColorMath.Tone(i / 1000.0, dark, hi);
            Assert.True(y >= prev - 1e-12, $"not rising at {i / 1000.0}");
            prev = y;
        }
    }

    [Fact]
    public void DarkBoost_LiftsShadows_MoreThanHighlights()
    {
        double shadow = ColorMath.Tone(0.2, 100, 0) - 0.2, light = ColorMath.Tone(0.9, 100, 0) - 0.9;
        Assert.True(shadow > 0.15 && light < 0.05, $"{shadow} / {light}");
        Assert.True(ColorMath.Tone(0.8, 0, -50) < 0.8);
        Assert.True(ColorMath.Tone(0.8, 0, 50) > 0.8);
    }

    [Fact]
    public void NeutralLook_RampIsIdentity()
    {
        Assert.Equal(ColorMath.IdentityRamp(), ColorMath.BuildRamp(ColorSettings.Default));
        Assert.True(ColorSettings.Default.RampIsDefault);
        Assert.False((ColorSettings.Default with { DarkBoost = 10 }).RampIsDefault);
    }

    [Fact]
    public void LookCodes_AddNewKeysOnlyWhenUsed()
    {
        var plain = LookCode.Encode(ColorSettings.Default with { Saturation = 130 });
        Assert.DoesNotContain(" d=", plain);
        Assert.DoesNotContain(" h=", plain);
        var withTone = ColorSettings.Default with { Saturation = 250, DarkBoost = 40, Highlights = -15 };
        var parsed = LookCode.Parse(LookCode.Encode(withTone)).Settings!;
        Assert.Equal((250.0, 40.0, -15.0), (parsed.Saturation, parsed.DarkBoost, parsed.Highlights));
    }

    [Fact]
    public void Saturation_ClampsAt300()
    {
        Assert.Equal(300, (ColorSettings.Default with { Saturation = 999 }).Clamped().Saturation);
    }

    [Fact]
    public void Restrict_NeutralisesOnlyTheSensitiveParts()
    {
        var look = ColorSettings.Default with { Saturation = 260, DarkBoost = 50, Highlights = 20, Contrast = 120 };
        var none = ColorSafety.Restrict(look, _ => false);
        Assert.Equal((200.0, 0.0, 0.0, 120.0), (none.Saturation, none.DarkBoost, none.Highlights, none.Contrast));
        var all = ColorSafety.Restrict(look, _ => true);
        Assert.Equal(look, all);
        Assert.Equal(SafetyRegistry.ExtendedSaturation, ColorSafety.FeatureFor(ColorControl.Saturation, 201));
        Assert.Null(ColorSafety.FeatureFor(ColorControl.Saturation, 200));
        Assert.Equal(SafetyRegistry.DarkBoost, ColorSafety.FeatureFor(ColorControl.DarkBoost, 1));
        Assert.All(new[] { SafetyRegistry.ExtendedSaturation, SafetyRegistry.DarkBoost, SafetyRegistry.Highlights },
            id => Assert.Equal(SafetyLevel.Sensitive, SafetyRegistry.Find(id)!.Level));
    }
}

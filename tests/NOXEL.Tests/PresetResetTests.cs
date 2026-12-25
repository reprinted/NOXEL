// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Color;
using Noxel.Core.Presets;
using Xunit;

namespace Noxel.Tests;

/// <summary>A reset in Color Studio goes back to the active preset's value, not NOXEL's neutral default.</summary>
public class PresetResetTests
{
    private static Preset BuiltIn(Guid id) => BuiltInPresets.All.Single(p => p.Id == id);

    [Fact]
    public void Cinema_ResetsToItsOwnValues()
    {
        var cinema = BuiltIn(BuiltInPresets.CinemaId);
        Assert.Equal(110, PresetReset.Value(cinema, ColorControl.Contrast));
        Assert.Equal(18, PresetReset.Value(cinema, ColorControl.Temperature));
        Assert.Equal(106, PresetReset.Value(cinema, ColorControl.Saturation));
        Assert.Equal(-3, PresetReset.Value(cinema, ColorControl.Brightness));
        // Controls Cinema doesn't change still go back to the neutral value it carries.
        Assert.Equal(50, PresetReset.Value(cinema, ColorControl.Vibrance));
        Assert.Equal(1.0, PresetReset.Value(cinema, ColorControl.Gamma));
        Assert.Equal("Cinema", PresetReset.Label(cinema));
    }

    public static IEnumerable<object[]> EveryBuiltInPresetAndControl() =>
        from p in BuiltInPresets.All
        from c in Enum.GetValues<ColorControl>()
        select new object[] { p.Name, c };

    [Theory]
    [MemberData(nameof(EveryBuiltInPresetAndControl))]
    public void EveryBuiltInPreset_ResetsEachControlToThePresetValue(string name, ColorControl control)
    {
        var preset = BuiltInPresets.All.Single(p => p.Name == name);
        Assert.Equal(preset.Color!.ValueOf(control), PresetReset.Value(preset, control));
    }

    [Fact]
    public void UserPreset_ResetsToItsSavedValues_IncludingCurves()
    {
        var curves = ToneCurves.Identity with { Red = new Curve(new[] { new CurvePoint(0, 0.05), new CurvePoint(1, 0.95) }) };
        var mine = new Preset { Name = "Mine", Color = new ColorSettings { Vibrance = 70, Gamma = 1.1, DarkBoost = 20, Highlights = -10, Curves = curves } };
        Assert.Equal(70, PresetReset.Value(mine, ColorControl.Vibrance));
        Assert.Equal(1.1, PresetReset.Value(mine, ColorControl.Gamma));
        Assert.Equal(20, PresetReset.Value(mine, ColorControl.DarkBoost));
        Assert.Equal(-10, PresetReset.Value(mine, ColorControl.Highlights));
        Assert.Same(curves, PresetReset.Target(mine).Curves);
        Assert.Equal("Mine", PresetReset.Label(mine));
    }

    [Fact]
    public void NoPreset_OrDisplayOnlyPreset_ResetsToDefaults()
    {
        foreach (var c in Enum.GetValues<ColorControl>())
            Assert.Equal(ColorSettings.Default.ValueOf(c), PresetReset.Value(null, c));
        var displayOnly = new Preset { Name = "Display only", Display = new PresetDisplay { Width = 1920, Height = 1080 } };
        Assert.Same(ColorSettings.Default, PresetReset.Target(displayOnly));
        Assert.Equal("default", PresetReset.Label(null));
        Assert.Equal("default", PresetReset.Label(displayOnly));
    }

    [Fact]
    public void ValueOf_ReadsEveryControl()
    {
        var s = new ColorSettings { Vibrance = 1, Saturation = 2, Brightness = 3, Contrast = 4, Gamma = 5, Temperature = 6, DarkBoost = 7, Highlights = 8 };
        Assert.Equal(new double[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            new[] { ColorControl.Vibrance, ColorControl.Saturation, ColorControl.Brightness, ColorControl.Contrast,
                    ColorControl.Gamma, ColorControl.Temperature, ColorControl.DarkBoost, ColorControl.Highlights }.Select(s.ValueOf));
    }
}

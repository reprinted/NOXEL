// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Safety;

namespace Noxel.Core.Color;

/// <summary>Which color values are Sensitive features, and the look with every not-allowed one made neutral.</summary>
public static class ColorSafety
{
    /// <summary>The Sensitive feature this value belongs to, or null for a standard adjustment.</summary>
    public static string? FeatureFor(ColorControl control, double value) => control switch
    {
        ColorControl.Saturation when value > ColorSettings.StandardSaturationMax + 1e-9 => SafetyRegistry.ExtendedSaturation,
        ColorControl.DarkBoost when Math.Abs(value) > 0.01 => SafetyRegistry.DarkBoost,
        ColorControl.Highlights when Math.Abs(value) > 0.01 => SafetyRegistry.Highlights,
        _ => null,
    };

    /// <summary>The nearest value outside the Sensitive range (used when a feature isn't allowed).</summary>
    public static double SafeValue(ColorControl control, double value) => control switch
    {
        ColorControl.Saturation => Math.Min(value, ColorSettings.StandardSaturationMax),
        ColorControl.DarkBoost or ColorControl.Highlights => 0,
        _ => value,
    };

    /// <summary>The look as it may be applied: every Sensitive part that isn't allowed is made neutral.</summary>
    public static ColorSettings Restrict(ColorSettings s, Func<string, bool> allowed) => s with
    {
        Saturation = allowed(SafetyRegistry.ExtendedSaturation) ? s.Saturation : Math.Min(s.Saturation, ColorSettings.StandardSaturationMax),
        DarkBoost = allowed(SafetyRegistry.DarkBoost) ? s.DarkBoost : 0,
        Highlights = allowed(SafetyRegistry.Highlights) ? s.Highlights : 0,
        Curves = allowed(SafetyRegistry.RgbCurves) ? s.Curves : ToneCurves.Identity,
    };
}

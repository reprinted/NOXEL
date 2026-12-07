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

    /// <summary>
    /// The range a control's slider may use when its Sensitive part is blocked (Gaming Safety Mode): saturation stops
    /// at 200 %, Dark Boost and Highlights can't leave 0. Controls without a blocked part keep their full range.
    /// </summary>
    public static (double Min, double Max) AllowedRange(ColorControl control, ColorRange range, Func<string, bool> blocked) => control switch
    {
        ColorControl.Saturation when blocked(SafetyRegistry.ExtendedSaturation) => (range.Min, Math.Min(range.Max, ColorSettings.StandardSaturationMax)),
        ColorControl.DarkBoost when blocked(SafetyRegistry.DarkBoost) => (0, 0),
        ColorControl.Highlights when blocked(SafetyRegistry.Highlights) => (0, 0),
        _ => (range.Min, range.Max),
    };

    /// <summary>The Sensitive feature that limits this control's range right now, or null.</summary>
    public static string? LimitingFeature(ColorControl control, Func<string, bool> blocked) => control switch
    {
        ColorControl.Saturation when blocked(SafetyRegistry.ExtendedSaturation) => SafetyRegistry.ExtendedSaturation,
        ColorControl.DarkBoost when blocked(SafetyRegistry.DarkBoost) => SafetyRegistry.DarkBoost,
        ColorControl.Highlights when blocked(SafetyRegistry.Highlights) => SafetyRegistry.Highlights,
        _ => null,
    };

    /// <summary>
    /// The saved look when Gaming Safety Mode is turned on: slider values that are blocked come to their limit, so the
    /// sliders show what is really applied. Curves are kept (their editor shows they are off; <see cref="Restrict"/>
    /// keeps them off the screen). Turning the mode off again never brings the old values back.
    /// </summary>
    public static ColorSettings WithoutBlocked(ColorSettings s, Func<string, bool> blocked) => s with
    {
        Saturation = blocked(SafetyRegistry.ExtendedSaturation) ? Math.Min(s.Saturation, ColorSettings.StandardSaturationMax) : s.Saturation,
        DarkBoost = blocked(SafetyRegistry.DarkBoost) ? 0 : s.DarkBoost,
        Highlights = blocked(SafetyRegistry.Highlights) ? 0 : s.Highlights,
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

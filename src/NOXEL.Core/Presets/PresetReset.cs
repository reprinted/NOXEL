// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Color;

namespace Noxel.Core.Presets;

/// <summary>
/// Where a reset in Color Studio goes back to: the active preset's saved colors when it has them (Cinema's 110 %
/// contrast, not 100 %), otherwise NOXEL's neutral defaults. Used by a control's reset button, a double-click on its
/// slider, "Reset all sliders" and the curve resets.
/// </summary>
public static class PresetReset
{
    /// <summary>The look a reset returns to.</summary>
    public static ColorSettings Target(Preset? active) => active?.Color ?? ColorSettings.Default;

    /// <summary>The value one control returns to.</summary>
    public static double Value(Preset? active, ColorControl control) => Target(active).ValueOf(control);

    /// <summary>What the reset buttons say they go back to: the preset's name, or "default".</summary>
    public static string Label(Preset? active) => active?.Color is null ? "default" : active.Name;
}

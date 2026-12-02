// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Text.RegularExpressions;

namespace Noxel.Core.Color.Lut;

/// <summary>A LUT chosen for the look: the imported file (by content hash), its name and the intensity (0..1).</summary>
public sealed record LutSelection
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public double Intensity { get; init; } = 1.0;
    /// <summary>Off keeps the LUT in the look (file, intensity) without applying it.</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>
    /// Show in recordings and screen shares: the LUT goes through NOXEL's color matrix only (applied while Windows
    /// composes the screen, so captures include it) instead of a Windows color profile (applied after capture). Less accurate.
    /// </summary>
    public bool ForRecordings { get; init; }

    /// <summary>Where this selection is applied, given whether the Windows profile pipeline was confirmed on this PC.</summary>
    public LutBackend BackendFor(bool windowsPipelineWorks) => !ForRecordings && windowsPipelineWorks ? LutBackend.WindowsMhc2 : LutBackend.NoxelEngines;

    private static readonly Regex IdPattern = new("^[0-9a-f]{40}$", RegexOptions.CultureInvariant);

    /// <summary>A clean copy, or null when the data isn't a valid selection (presets come from files and codes).</summary>
    public LutSelection? Sanitized()
    {
        if (Id is null || !IdPattern.IsMatch(Id)) return null;
        var name = new string((Name ?? "").Where(c => !char.IsControl(c)).Take(80).ToArray()).Trim();
        return this with { Name = name.Length == 0 ? "LUT" : name, Intensity = double.IsFinite(Intensity) ? Math.Clamp(Intensity, 0, 1) : 1 };
    }
}

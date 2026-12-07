// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Safety;

/// <summary>How much care a feature needs around games. Never "safe": NOXEL doesn't claim anti-cheat safety.</summary>
public enum SafetyLevel
{
    /// <summary>Ordinary Windows or driver settings (display modes, HDR, layout, monitor controls).</summary>
    None = 0,
    /// <summary>Changes what is shown on screen in a way some competitive rules restrict. Icon + explanation; off in Gaming Safety Mode.</summary>
    Info = 1,
    /// <summary>Overlays and similar: off by default, warning and acknowledgment before first use, off in Gaming Safety Mode.</summary>
    Sensitive = 2,
}

/// <summary>Mechanisms NOXEL never implements. A feature declaring any of these can't be registered at all.</summary>
[Flags]
public enum ForbiddenMechanism
{
    None = 0,
    ProcessInjection = 1,        // DLL injection, remote threads, hooking another process
    GameMemoryAccess = 2,        // reading or writing another process's memory
    AntiCheatInterference = 4,   // hiding from, disabling or working around anti-cheat
    HardwareLimitBypass = 8,     // firmware, voltage or declared-limit changes
}

/// <summary>A fact shown in the warning, true of the actual implementation. Positive = verified property, otherwise a caution.</summary>
public sealed record SafetyFact(bool Positive, string Text);

/// <summary>
/// One feature's safety declaration. <see cref="Revision"/> must be raised whenever the implementation or the risk
/// classification changes: saved acknowledgments for older revisions no longer count.
/// </summary>
public sealed record FeatureSafety
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required SafetyLevel Level { get; init; }
    public required int Revision { get; init; }
    /// <summary>How it works, in one plain sentence (shown in tooltips and Settings).</summary>
    public required string Mechanism { get; init; }
    public IReadOnlyList<SafetyFact> Facts { get; init; } = Array.Empty<SafetyFact>();
    /// <summary>Must stay None: anything else is rejected by the registry.</summary>
    public ForbiddenMechanism Uses { get; init; }
    /// <summary>
    /// Games (process file names, lower case) whose published rules are verified to forbid this feature. Only filled
    /// from a verified source; never guessed. The feature is kept off while one of them is in the foreground.
    /// </summary>
    public IReadOnlyList<string> RestrictedIn { get; init; } = Array.Empty<string>();
}

/// <summary>Every feature with a safety declaration. Features not listed are SafetyLevel.None.</summary>
public static class SafetyRegistry
{
    public const string ColorEffects = "color-effects";
    public const string LutApproximation = "lut-approximation";
    public const string ExtendedSaturation = "extended-saturation";
    public const string DarkBoost = "dark-boost";
    public const string Highlights = "highlights";
    public const string MonitorSharpness = "monitor-sharpness";
    public const string RgbCurves = "rgb-curves";

    public static IReadOnlyList<FeatureSafety> All { get; } = Validate(new[]
    {
        // Standard color adjustments within their usual ranges (owner policy 2026-12-02: standard display and native
        // GPU color adjustments aren't restricted). Extended ranges and new processing are declared separately.
        new FeatureSafety
        {
            Id = ColorEffects,
            Name = "Color effects",
            Level = SafetyLevel.None,
            Revision = 2,
            Mechanism = "Changes the colors of the whole screen through Windows' color filter and gamma, and NVIDIA's own digital vibrance setting. It never touches a game.",
            Facts = new[]
            {
                new SafetyFact(true, "No external process injection"),
                new SafetyFact(true, "No game memory modification"),
                new SafetyFact(false, "Some competitive rules restrict screen color tools"),
                // Measured 2026-12 (RTX 4060 Ti, 320 Hz): Windows' full-screen color filter adds about one refresh of
                // display latency in games; FPS is unchanged. Gamma-ramp controls measured none; vibrance not measured.
                new SafetyFact(false, "Saturation, brightness, contrast, temperature and LUTs use Windows' color filter, which added about one frame of display latency in games in our tests (one PC, presentation latency, not input latency). Gamma and curves (gamma ramp) showed no measurable added latency; vibrance wasn't measured"),
            },
        },
        new FeatureSafety
        {
            Id = ExtendedSaturation,
            Name = "Extended saturation (above 200 %)",
            Level = SafetyLevel.Sensitive,
            Revision = 1,
            Mechanism = "Pushes saturation past 200 % with the same Windows color matrix as the standard range, on the whole screen. It never touches a game.",
            Facts = new[]
            {
                new SafetyFact(true, "No external process injection"),
                new SafetyFact(true, "No game memory modification"),
                new SafetyFact(false, "Strong saturation can work as a visibility aid; some competitive rules restrict that"),
                new SafetyFact(false, "Game compatibility is not guaranteed"),
            },
        },
        new FeatureSafety
        {
            Id = DarkBoost,
            Name = "Dark Boost",
            Level = SafetyLevel.Sensitive,
            Revision = 1,
            Mechanism = "Lifts dark tones with a curve in the graphics card's gamma ramp, on the whole screen. It never touches a game.",
            Facts = new[]
            {
                new SafetyFact(true, "No external process injection"),
                new SafetyFact(true, "No game memory modification"),
                new SafetyFact(false, "Brighter shadows can work as a visibility aid; some competitive rules restrict that"),
                new SafetyFact(false, "Game compatibility is not guaranteed"),
            },
        },
        new FeatureSafety
        {
            Id = Highlights,
            Name = "Highlights",
            Level = SafetyLevel.Sensitive,
            Revision = 1,
            Mechanism = "Lowers or raises bright tones with a curve in the graphics card's gamma ramp, on the whole screen. It never touches a game.",
            Facts = new[]
            {
                new SafetyFact(true, "No external process injection"),
                new SafetyFact(true, "No game memory modification"),
                new SafetyFact(false, "Recovering detail in bright areas can work as a visibility aid; some competitive rules restrict that"),
                new SafetyFact(false, "Game compatibility is not guaranteed"),
            },
        },
        new FeatureSafety
        {
            Id = RgbCurves,
            Name = "RGB curves",
            Level = SafetyLevel.Sensitive,
            Revision = 1,
            Mechanism = "Reshapes tones per color channel with curves in the graphics card's gamma ramp, on the whole screen. It never touches a game.",
            Facts = new[]
            {
                new SafetyFact(true, "No external process injection"),
                new SafetyFact(true, "No game memory modification"),
                new SafetyFact(false, "Curves can work as a visibility aid; some competitive rules restrict that"),
                new SafetyFact(false, "Game compatibility is not guaranteed"),
            },
        },
        new FeatureSafety
        {
            Id = MonitorSharpness,
            Name = "Monitor sharpness",
            Level = SafetyLevel.Sensitive,
            Revision = 1,
            Mechanism = "Changes the monitor's own sharpness setting over DDC/CI, the same setting as in its on-screen menu. The monitor keeps it. It never touches a game.",
            Facts = new[]
            {
                new SafetyFact(true, "No external process injection"),
                new SafetyFact(true, "No game memory modification"),
                new SafetyFact(false, "Extra sharpening can work as a visibility aid; some competitive rules restrict that"),
                new SafetyFact(false, "Game compatibility is not guaranteed"),
            },
        },
        new FeatureSafety
        {
            Id = LutApproximation,
            Name = "LUT Approximation (Beta)",
            Level = SafetyLevel.Sensitive,
            Revision = 1,
            Mechanism = "Approximates a .cube LUT with a color matrix and per-channel curves, applied to the whole screen through a Windows color profile (MHC2) or NOXEL's own color engines. It never touches a game.",
            Facts = new[]
            {
                new SafetyFact(true, "No external process injection"),
                new SafetyFact(true, "No game memory modification"),
                new SafetyFact(true, "No compositor hooks or screen capture"),
                new SafetyFact(false, "Not true 3D LUT processing: some LUTs are only approximated or refused"),
                new SafetyFact(false, "Game compatibility is not guaranteed"),
            },
        },
    });

    public static FeatureSafety? Find(string id) => All.FirstOrDefault(f => f.Id == id);

    /// <summary>Enforces the zero-injection policy: a forbidden mechanism can't be registered, so it can't ship.</summary>
    public static IReadOnlyList<FeatureSafety> Validate(IReadOnlyList<FeatureSafety> features)
    {
        foreach (var f in features)
        {
            if (f.Uses != ForbiddenMechanism.None)
                throw new InvalidOperationException($"{f.Name} declares {f.Uses}. NOXEL never implements this; a warning is not a substitute for a safe design.");
            if (f.Revision < 1) throw new InvalidOperationException($"{f.Name} needs a revision of 1 or more.");
            if (f.Facts.Any(x => x.Text.Contains("anti-cheat safe", StringComparison.OrdinalIgnoreCase) || x.Text.Contains("guaranteed", StringComparison.OrdinalIgnoreCase) && x.Positive))
                throw new InvalidOperationException($"{f.Name}: NOXEL never describes a feature as guaranteed or anti-cheat safe.");
        }
        if (features.Select(f => f.Id).Distinct().Count() != features.Count) throw new InvalidOperationException("Duplicate feature ids.");
        return features;
    }
}

/// <summary>
/// Decides whether a feature may run, and whether the user must acknowledge it first. Pure logic over the saved
/// state (acknowledged revisions, Gaming Safety Mode) so it can be tested; the app keeps one instance.
/// </summary>
public sealed class SafetyGate
{
    private readonly Func<IDictionary<string, int>> _saved;
    private readonly Func<bool> _gamingSafetyMode;
    private readonly HashSet<string> _sessionAcks = new();
    private readonly IReadOnlyList<FeatureSafety> _features;

    public SafetyGate(Func<IDictionary<string, int>> savedAcks, Func<bool> gamingSafetyMode, IReadOnlyList<FeatureSafety>? features = null)
    {
        _saved = savedAcks; _gamingSafetyMode = gamingSafetyMode;
        _features = features is null ? SafetyRegistry.All : SafetyRegistry.Validate(features);
    }

    private FeatureSafety? Find(string id) => _features.FirstOrDefault(f => f.Id == id);

    /// <summary>Why the feature can't run now, or null. Gaming Safety Mode blocks every feature above None.</summary>
    public string? WhyBlocked(string featureId, string? foregroundProcess = null)
    {
        if (Find(featureId) is not { } f || f.Level == SafetyLevel.None) return null;
        if (_gamingSafetyMode()) return $"{f.Name} is off because Gaming Safety Mode is on. To use it, go to Settings › Safety and compatibility and turn Gaming Safety Mode off.";
        if (foregroundProcess is { Length: > 0 } p && f.RestrictedIn.Contains(p.ToLowerInvariant()))
            return $"{f.Name} is off while {p} is running: its rules don't allow it.";
        return null;
    }

    /// <summary>Sensitive features need an acknowledgment of their current revision (saved, or for this session).</summary>
    public bool NeedsAcknowledgment(string featureId)
    {
        if (Find(featureId) is not { Level: SafetyLevel.Sensitive } f) return false;
        if (_sessionAcks.Contains(Key(f))) return false;
        return !(_saved().TryGetValue(f.Id, out var rev) && rev == f.Revision);
    }

    /// <summary>Records the acknowledgment of the current revision; <paramref name="remember"/> saves it.</summary>
    public void Acknowledge(string featureId, bool remember)
    {
        if (Find(featureId) is not { } f) return;
        _sessionAcks.Add(Key(f));
        if (remember) _saved()[f.Id] = f.Revision;
    }

    /// <summary>Forgets every acknowledgment (saved and this session's).</summary>
    public int ResetAll()
    {
        int n = _saved().Count;
        _saved().Clear();
        _sessionAcks.Clear();
        return n;
    }

    private static string Key(FeatureSafety f) => $"{f.Id}@{f.Revision}";
}

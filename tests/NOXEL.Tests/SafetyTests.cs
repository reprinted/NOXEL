// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Safety;
using Xunit;

namespace Noxel.Tests;

public class SafetyTests
{
    private static FeatureSafety F(string id, SafetyLevel level, int rev = 1, ForbiddenMechanism uses = ForbiddenMechanism.None, params SafetyFact[] facts) => new()
    {
        Id = id, Name = id, Level = level, Revision = rev, Mechanism = "test", Uses = uses, Facts = facts,
    };

    [Theory]
    [InlineData(ForbiddenMechanism.ProcessInjection)]
    [InlineData(ForbiddenMechanism.GameMemoryAccess)]
    [InlineData(ForbiddenMechanism.AntiCheatInterference)]
    [InlineData(ForbiddenMechanism.HardwareLimitBypass)]
    public void ForbiddenMechanisms_CantBeRegistered(ForbiddenMechanism m)
    {
        Assert.Throws<InvalidOperationException>(() => SafetyRegistry.Validate(new[] { F("x", SafetyLevel.Sensitive, uses: m) }));
    }

    [Fact]
    public void GuaranteedSafetyClaims_AreRejected()
    {
        Assert.Throws<InvalidOperationException>(() => SafetyRegistry.Validate(new[] { F("x", SafetyLevel.Info, facts: new SafetyFact(true, "Anti-cheat safe")) }));
        Assert.Throws<InvalidOperationException>(() => SafetyRegistry.Validate(new[] { F("x", SafetyLevel.Info, facts: new SafetyFact(true, "Guaranteed to work in every game")) }));
    }

    [Fact]
    public void RealRegistry_IsValid_AndStandardColorIsUnrestricted()
    {
        var c = SafetyRegistry.Find(SafetyRegistry.ColorEffects)!;
        Assert.Equal(SafetyLevel.None, c.Level);
        Assert.Null(new SafetyGate(() => new Dictionary<string, int>(), () => true).WhyBlocked(SafetyRegistry.ColorEffects));
        Assert.Equal(ForbiddenMechanism.None, c.Uses);
        Assert.All(SafetyRegistry.All, f => Assert.Equal(ForbiddenMechanism.None, f.Uses));
    }

    [Fact]
    public void BlockedMessage_SaysWhereToTurnItOn()
    {
        var why = new SafetyGate(() => new Dictionary<string, int>(), () => true).WhyBlocked(SafetyRegistry.ExtendedSaturation);
        Assert.NotNull(why);
        Assert.Contains("Settings › Safety and compatibility", why);
        Assert.Contains("turn Gaming Safety Mode off", why);
        Assert.Null(new SafetyGate(() => new Dictionary<string, int>(), () => false).WhyBlocked(SafetyRegistry.ExtendedSaturation));
    }

    [Fact]
    public void GamingSafetyMode_IsOnByDefault()
    {
        Assert.True(new Noxel.Core.Settings.AppSettings().GamingSafetyMode);
    }

    [Fact]
    public void GamingSafetyMode_BlocksEverythingAboveNone()
    {
        bool mode = false;
        var gate = new SafetyGate(() => new Dictionary<string, int>(), () => mode,
            new[] { F("info", SafetyLevel.Info), F("sens", SafetyLevel.Sensitive), F("plain", SafetyLevel.None) });
        Assert.Null(gate.WhyBlocked("info"));
        mode = true;
        Assert.NotNull(gate.WhyBlocked("info"));
        Assert.NotNull(gate.WhyBlocked("sens"));
        Assert.Null(gate.WhyBlocked("plain"));
        Assert.Null(gate.WhyBlocked("not-registered"));
    }

    [Fact]
    public void RestrictedGames_KeepTheFeatureOff()
    {
        var gate = new SafetyGate(() => new Dictionary<string, int>(), () => false,
            new[] { new FeatureSafety { Id = "o", Name = "Overlay", Level = SafetyLevel.Sensitive, Revision = 1, Mechanism = "m", RestrictedIn = new[] { "game.exe" } } });
        Assert.NotNull(gate.WhyBlocked("o", "Game.exe"));
        Assert.Null(gate.WhyBlocked("o", "other.exe"));
    }

    [Fact]
    public void Acknowledgment_IsPerFeature_RememberedOrSession_AndResetByNewRevision()
    {
        var saved = new Dictionary<string, int>();
        var v1 = new SafetyGate(() => saved, () => false, new[] { F("a", SafetyLevel.Sensitive, 1), F("b", SafetyLevel.Sensitive, 1), F("i", SafetyLevel.Info) });
        Assert.False(v1.NeedsAcknowledgment("i"));          // Info features never ask
        Assert.True(v1.NeedsAcknowledgment("a"));
        v1.Acknowledge("a", remember: true);
        v1.Acknowledge("b", remember: false);
        Assert.False(v1.NeedsAcknowledgment("a"));
        Assert.False(v1.NeedsAcknowledgment("b"));          // this session only
        Assert.Equal(1, saved["a"]);
        Assert.False(saved.ContainsKey("b"));

        // Next start: only the remembered one counts.
        var restart = new SafetyGate(() => saved, () => false, new[] { F("a", SafetyLevel.Sensitive, 1), F("b", SafetyLevel.Sensitive, 1) });
        Assert.False(restart.NeedsAcknowledgment("a"));
        Assert.True(restart.NeedsAcknowledgment("b"));

        // The implementation changed (revision 2): ask again.
        var v2 = new SafetyGate(() => saved, () => false, new[] { F("a", SafetyLevel.Sensitive, 2) });
        Assert.True(v2.NeedsAcknowledgment("a"));

        Assert.Equal(1, v1.ResetAll());
        Assert.Empty(saved);
        Assert.True(v1.NeedsAcknowledgment("a"));
    }
}

/// <summary>RC2 review: every path that applies a look goes through Restrict; enabling the mode clamps the saved look.</summary>
public class ColorSafetyEnforcementTests
{
    private static readonly Noxel.Core.Color.ColorSettings Strong = Noxel.Core.Color.ColorSettings.Default with
    {
        Saturation = 300, DarkBoost = 40, Highlights = -30, Brightness = 5,
        Curves = Noxel.Core.Color.ToneCurves.Identity with { Master = new Noxel.Core.Color.Curve(new[] { new Noxel.Core.Color.CurvePoint(0, 0), new Noxel.Core.Color.CurvePoint(0.5, 0.6), new Noxel.Core.Color.CurvePoint(1, 1) }) },
    };

    [Fact]
    public void Restrict_NothingAllowed_AppliesOnlyStandardValues()
    {
        var a = Noxel.Core.Color.ColorSafety.Restrict(Strong, _ => false);
        Assert.Equal(Noxel.Core.Color.ColorSettings.StandardSaturationMax, a.Saturation);
        Assert.Equal(0, a.DarkBoost);
        Assert.Equal(0, a.Highlights);
        Assert.True(a.Curves.IsIdentity);
        Assert.Equal(5, a.Brightness);   // standard adjustments untouched
    }

    [Fact]
    public void Restrict_AllAllowed_ChangesNothing() =>
        Assert.Equal(Strong, Noxel.Core.Color.ColorSafety.Restrict(Strong, _ => true));

    [Fact]
    public void WithoutBlocked_ClampsSliders_KeepsCurves_AndIsStableWhenRepeated()
    {
        var c = Noxel.Core.Color.ColorSafety.WithoutBlocked(Strong, _ => true);
        Assert.Equal(200, c.Saturation);
        Assert.Equal(0, c.DarkBoost);
        Assert.Equal(0, c.Highlights);
        Assert.False(c.Curves.IsIdentity);
        Assert.Equal(c, Noxel.Core.Color.ColorSafety.WithoutBlocked(c, _ => true));
        Assert.Equal(Strong, Noxel.Core.Color.ColorSafety.WithoutBlocked(Strong, _ => false));   // mode off: nothing changes
    }
}

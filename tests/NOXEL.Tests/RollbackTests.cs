// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Text.Json;
using Noxel.Core.Hotkeys;
using Noxel.Core.Infrastructure;
using Noxel.Core.Settings;
using Xunit;

namespace Noxel.Tests;

/// <summary>A settings file written by 1.1.0 must still load in 1.0.x (rollback) and come back intact.</summary>
public class RollbackTests
{
    // What NOXEL 1.0.3's settings reader knows about hotkeys.
    private enum Action10 { ToggleNativeStretched, ToggleColor, Favorite1, Favorite2, ShowWindow }
    private sealed class Settings10
    {
        public int Version { get; set; }
        public Dictionary<Action10, HotkeyBinding> Hotkeys { get; set; } = new();
    }

    [Fact]
    public void Settings_written_now_are_readable_by_1_0_x()
    {
        var json = JsonSerializer.Serialize(new AppSettings().Sanitized(), NoxelJson.Options);
        var old = JsonSerializer.Deserialize<Settings10>(json, NoxelJson.Options);   // threw before: "EmergencyReset" key
        Assert.NotNull(old);
        Assert.Equal(5, old!.Hotkeys.Count);
    }

    [Fact]
    public void Emergency_reset_hotkey_round_trips()
    {
        var s = new AppSettings().Sanitized();
        s.Hotkeys[HotkeyAction.EmergencyReset] = new HotkeyBinding { Gesture = "Ctrl + Alt + F9", Enabled = false };
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s, NoxelJson.Options), NoxelJson.Options)!.Sanitized();
        Assert.Equal("Ctrl + Alt + F9", back.Hotkeys[HotkeyAction.EmergencyReset].Gesture);
        Assert.False(back.Hotkeys[HotkeyAction.EmergencyReset].Enabled);
        Assert.Equal(6, back.Hotkeys.Count);
    }

    [Fact]
    public void Release_candidate_files_with_emergency_reset_in_the_map_still_load()
    {
        const string rc = """{"version":3,"hotkeys":{"EmergencyReset":{"gesture":"Ctrl + Alt + F8","enabled":true}}}""";
        var s = JsonSerializer.Deserialize<AppSettings>(rc, NoxelJson.Options)!.Sanitized();
        Assert.Equal("Ctrl + Alt + F8", s.Hotkeys[HotkeyAction.EmergencyReset].Gesture);
        Assert.Equal(6, s.Hotkeys.Count);
    }
}

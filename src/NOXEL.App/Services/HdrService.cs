// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Display;
using Noxel.Core.Infrastructure;
using Noxel.Windows.DisplayApi;

namespace Noxel.App.Services;

/// <summary>
/// HDR quick toggle. Windows saves the HDR switch immediately, so NOXEL journals the previous state first and puts it
/// back unless the user keeps the change: on Undo, on timeout, if NOXEL closes or hangs (watchdog), on the next start
/// and on an emergency reset.
/// </summary>
public static class HdrService
{
    public const int ConfirmSeconds = 15;
    internal static string JournalPath => Path.Combine(AppPaths.Root, "recovery-hdr.json");

    internal sealed class Journal
    {
        public long Adapter { get; set; }
        public uint TargetId { get; set; }
        public bool WasEnabled { get; set; }
        public string Monitor { get; set; } = "";
        public string MonitorId { get; set; } = "";
    }

    /// <summary>Why HDR can't be switched for this display now, or null.</summary>
    public static string? WhyNot(MonitorInfo d) =>
        !d.IsActive ? "Reconnect this display first."
        : !d.HdrSupported ? "Windows reports that this display doesn't support HDR."
        : null;

    public sealed class PendingHdr
    {
        internal Journal J { get; init; } = null!;
        public bool TurnedOn => !J.WasEnabled;
        public MonitorControlResult Keep()
        {
            Clear();
            return MonitorControlResult.Ok($"HDR is {(TurnedOn ? "on" : "off")} for {J.Monitor}.");
        }
        public MonitorControlResult Revert()
        {
            var err = HdrSwitch.Set(J.Adapter, J.TargetId, J.WasEnabled);
            if (err is null) Clear();
            return err is null ? MonitorControlResult.Ok($"HDR is back {(J.WasEnabled ? "on" : "off")} for {J.Monitor}.") : MonitorControlResult.Fail(err);
        }
    }

    public static (MonitorControlResult Result, PendingHdr? Pending) Switch(MonitorInfo d, bool on)
    {
        if (WhyNot(d) is { } why) return (MonitorControlResult.Fail(why), null);
        if (HdrSwitch.Get(d.TargetAdapter, d.TargetId) is not { } now) return (MonitorControlResult.Fail("Windows couldn't read this display's HDR state."), null);
        if (now.Enabled == on) return (MonitorControlResult.Ok($"HDR is already {(on ? "on" : "off")}."), null);
        var j = new Journal { Adapter = d.TargetAdapter, TargetId = d.TargetId, WasEnabled = now.Enabled, Monitor = d.FriendlyName, MonitorId = d.StableId };
        try { JsonFile.Save(JournalPath, j); }
        catch (Exception ex) { return (MonitorControlResult.Fail("NOXEL couldn't save a recovery note, so it changed nothing: " + ex.Message), null); }
        DisplayChangeManager.StartWatchdog(ConfirmSeconds + DisplayChangeManager.WatchdogGraceSeconds, journal: "hdr");
        var err = HdrSwitch.Set(d.TargetAdapter, d.TargetId, on);
        if (err is not null)
        {
            // Make sure nothing is left half-changed, then drop the journal.
            if (HdrSwitch.Get(d.TargetAdapter, d.TargetId) is { } after && after.Enabled != now.Enabled) HdrSwitch.Set(d.TargetAdapter, d.TargetId, now.Enabled);
            Clear();
            return (MonitorControlResult.Fail(err), null);
        }
        return (MonitorControlResult.Ok($"HDR {(on ? "on" : "off")}."), new PendingHdr { J = j });
    }

    /// <summary>Puts back an HDR change that was never kept (crash, hang, emergency reset). Null when nothing was pending.</summary>
    public static MonitorControlResult? RecoverPending()
    {
        if (!File.Exists(JournalPath)) return null;
        var j = JsonFile.LoadOrDefault(JournalPath, () => new Journal());
        Clear();
        if (j.Monitor.Length == 0) return null;   // unreadable journal: nothing known to put back
        var err = HdrSwitch.Set(j.Adapter, j.TargetId, j.WasEnabled);
        return err is null ? MonitorControlResult.Ok($"HDR was put back {(j.WasEnabled ? "on" : "off")} for {j.Monitor}.") : MonitorControlResult.Fail(err);
    }

    private static void Clear()
    {
        try { File.Delete(JournalPath); File.Delete(JournalPath + ".bak"); } catch { }
    }
}

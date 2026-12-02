// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Security.Cryptography;
using Noxel.Core.Color;
using Noxel.Core.Color.Lut;
using Noxel.Core.Display;
using Noxel.Core.Infrastructure;
using Noxel.Windows.ColorApi;

namespace Noxel.App.Services;

/// <summary>
/// The look on HDR displays (Beta): an MHC2 color profile on Windows' HDR association list, per display, per user
/// (documented Windows pipeline, no injection or hooks). Luminance and primaries are copied from what Windows reports
/// (or from the user's own HDR calibration profile, which stays in effect underneath NOXEL's change). Journaled and put
/// back on removal, exit, emergency reset and the next start after a crash.
/// </summary>
public static class HdrColorService
{
    private static string ProfileDir => Path.Combine(LutService.LibraryDir, "hdr-profiles");
    private static string JournalPath => Path.Combine(AppPaths.Root, "recovery-hdr-color.json");
    private static readonly object Gate = new();

    internal sealed class JournalEntry
    {
        public long Adapter { get; set; }
        public uint SourceId { get; set; }
        public string GdiName { get; set; } = "";
        public string Monitor { get; set; } = "";
        public string MonitorDevice { get; set; } = "";
        public string ProfileFile { get; set; } = "";
        /// <summary>The user's own HDR default before NOXEL (put back on restore). Null when Windows used the system list or none.</summary>
        public string? OriginalDefault { get; set; }
    }

    private static List<JournalEntry> ReadJournal() => JsonFile.LoadOrDefault(JournalPath, () => new List<JournalEntry>());

    public static bool Active => File.Exists(JournalPath);

    public static bool UsesMonitor(string monitorDevice) =>
        File.Exists(JournalPath) && ReadJournal().Any(e => string.Equals(e.MonitorDevice, monitorDevice, StringComparison.OrdinalIgnoreCase));

    /// <summary>Result per HDR display: what NOXEL did there, for the UI.</summary>
    public sealed record DisplayResult(string Monitor, bool Applied, string Message);

    /// <summary>
    /// Sets the look as the HDR profile of every display with HDR on (neutral look = NOXEL's profiles removed).
    /// Displays without HDR, or that lost it, get their original HDR profile back. Safe to call repeatedly: a display
    /// whose profile wouldn't change is left alone.
    /// </summary>
    public static List<DisplayResult> Apply(ColorSettings look, LutApproximation? lut, IReadOnlyList<MonitorInfo> displays, Func<bool>? stillWanted = null)
    {
        var results = new List<DisplayResult>();
        if (lut is { Backend: not LutBackend.WindowsMhc2 }) lut = null;
        lock (Gate)
        {
            // Checked under the lock: a RemoveAll that started meanwhile wins.
            if (stillWanted is not null && !stillWanted()) return results;
            var old = ReadJournal();
            var journal = new List<JournalEntry>();
            var hdr = displays.Where(d => d.IsActive && d.HdrEnabled && d.DeviceName.Length > 0).ToList();
            bool neutral = HdrColor.IsNeutral(look, lut);
            foreach (var d in hdr)
            {
                var prev = old.FirstOrDefault(e => e.Adapter == d.TargetAdapter && e.SourceId == d.SourceId);
                if (neutral) continue;
                if (HdrOutputInfo.Read(d.DeviceName, d.TargetAdapter, d.TargetId, out var why) is not { } info)
                {
                    results.Add(new(d.FriendlyName, false, why ?? "Windows didn't report the HDR values."));
                    continue;
                }
                var monitorDevice = DisplayColorProfiles.MonitorDeviceName(d.DeviceName) ?? "";
                // The user's own HDR default before NOXEL (kept from the first time, so a re-apply never "originals" NOXEL's own).
                var (current, fromUser) = CurrentHdrDefault(d);
                string? original = prev is not null ? prev.OriginalDefault : fromUser ? current : null;
                if (original is not null && IsNoxel(original)) original = null;
                // The calibration Windows applies today (user or system list) stays in effect underneath the look.
                string? calibrationFile = prev is not null ? prev.OriginalDefault ?? SystemHdrDefault(d) : current;
                Mhc2Profile.Contents? calibration = null;
                if (calibrationFile is not null && !IsNoxel(calibrationFile) && DisplayColorProfiles.ReadInstalled(calibrationFile) is { } bytes)
                    calibration = Mhc2Profile.TryRead(bytes);

                byte[] profile;
                try { profile = BuildProfile(look, lut, info, calibration, d.FriendlyName); }
                catch (Exception ex) { Log.Error("HDR profile build", ex); results.Add(new(d.FriendlyName, false, "NOXEL couldn't build the HDR profile.")); continue; }
                var file = $"NOXEL HDR {Convert.ToHexString(SHA1.HashData(profile)).ToLowerInvariant()[..10]} {d.SourceId}.icm";
                var entry = new JournalEntry
                {
                    Adapter = d.TargetAdapter, SourceId = d.SourceId, GdiName = d.DeviceName, Monitor = d.FriendlyName,
                    MonitorDevice = monitorDevice, ProfileFile = file, OriginalDefault = original,
                };
                if (prev is not null && prev.ProfileFile == file)
                {
                    journal.Add(prev);   // unchanged
                    results.Add(new(d.FriendlyName, true, Describe(calibration)));
                    continue;
                }
                Directory.CreateDirectory(ProfileDir);
                var path = Path.Combine(ProfileDir, file);
                try { File.WriteAllBytes(path, profile); }
                catch (Exception ex) { results.Add(new(d.FriendlyName, false, $"Couldn't write the HDR profile ({ex.Message}).")); if (prev is not null) journal.Add(prev); continue; }
                if (DisplayColorProfiles.Install(path) is { } installErr) { results.Add(new(d.FriendlyName, false, installErr)); if (prev is not null) journal.Add(prev); continue; }
                // Journal before touching the display (everything NOXEL may have set, old and new; restoring is idempotent).
                journal.Add(entry);
                JsonFile.Save(JournalPath, old.Concat(journal).DistinctBy(j => j.ProfileFile).ToList());
                if (PerUserColorSwitch.Ensure(monitorDevice, d.FriendlyName) is { } perUserErr) { results.Add(new(d.FriendlyName, false, perUserErr)); continue; }
                if (DisplayColorProfiles.SetDefault(file, d.TargetAdapter, d.SourceId, DisplayColorProfiles.Scope.CurrentUser, hdr: true) is { } setErr)
                { results.Add(new(d.FriendlyName, false, setErr)); continue; }
                // New profile in place: retire the previous one (no moment without a profile).
                if (prev is not null)
                {
                    DisplayColorProfiles.Restore(prev.ProfileFile, null, prev.Adapter, prev.SourceId, DisplayColorProfiles.Scope.CurrentUser, hdr: true);
                    DisplayColorProfiles.Uninstall(prev.ProfileFile);
                    TryDelete(Path.Combine(ProfileDir, prev.ProfileFile));
                }
                results.Add(new(d.FriendlyName, true, Describe(calibration)));
            }
            // Everything NOXEL set that is no longer wanted goes back (HDR turned off there, neutral look, display gone).
            foreach (var e in old.Where(o => !journal.Any(j => j.ProfileFile == o.ProfileFile)))
                RestoreEntry(e);
            if (journal.Count == 0) TryDelete(JournalPath); else JsonFile.Save(JournalPath, journal);
        }
        PerUserColorSwitch.ReleaseUnused();
        return results;
    }

    private static string Describe(Mhc2Profile.Contents? calibration) => calibration is null
        ? "Applied through Windows' HDR color pipeline."
        : "Applied on top of your HDR calibration profile (it stays in effect).";

    private static bool IsNoxel(string file) => file.StartsWith("NOXEL ", StringComparison.OrdinalIgnoreCase);

    /// <summary>The HDR profile Windows uses now, and whether it comes from the user's own list ("Use my settings" on).</summary>
    private static (string? File, bool FromUser) CurrentHdrDefault(MonitorInfo d)
    {
        bool user = DisplayColorProfiles.GetUserScope(d.TargetAdapter, d.SourceId) == DisplayColorProfiles.Scope.CurrentUser;
        return (DisplayColorProfiles.GetDefault(d.TargetAdapter, d.SourceId, user ? DisplayColorProfiles.Scope.CurrentUser : DisplayColorProfiles.Scope.SystemWide, hdr: true), user);
    }

    private static string? SystemHdrDefault(MonitorInfo d) =>
        DisplayColorProfiles.GetDefault(d.TargetAdapter, d.SourceId, DisplayColorProfiles.Scope.SystemWide, hdr: true);

    internal static byte[] BuildProfile(ColorSettings look, LutApproximation? lut, HdrDisplayInfo info, Mhc2Profile.Contents? calibration, string monitor)
    {
        var adj = Mhc2Profile.XyzAdjust(HdrColor.Matrix(look, lut));
        var curves = HdrColor.Curves(look, lut, info);
        var lum = new Mhc2Profile.Luminance(info.MinNits, info.PeakNits, info.FullFrameNits);
        if (calibration is not null)
        {
            (adj, curves) = Mhc2Profile.ComposeAfter(adj, curves, calibration);
            lum = calibration.Lum;
        }
        return Mhc2Profile.Build(adj, curves, $"NOXEL HDR look: {monitor}", lum, info.Primaries, calibration?.Tags);
    }

    /// <summary>Puts every display's original HDR profile back and removes NOXEL's. Safe to call any time.</summary>
    public static void RemoveAll()
    {
        lock (Gate)
        {
            if (!File.Exists(JournalPath)) return;
            foreach (var e in ReadJournal()) RestoreEntry(e);
            TryDelete(JournalPath);
        }
        PerUserColorSwitch.ReleaseUnused();
    }

    private static void RestoreEntry(JournalEntry e)
    {
        if (DisplayColorProfiles.Restore(e.ProfileFile, e.OriginalDefault, e.Adapter, e.SourceId, DisplayColorProfiles.Scope.CurrentUser, hdr: true) is { } err)
            Log.Warn($"HDR profile restore on {e.Monitor}: {err}");
        DisplayColorProfiles.Uninstall(e.ProfileFile);
        TryDelete(Path.Combine(ProfileDir, e.ProfileFile));
    }

    /// <summary>Startup / emergency reset / crash: undo whatever a previous NOXEL left. True when something was restored.</summary>
    public static bool RecoverFromJournal()
    {
        if (!File.Exists(JournalPath)) return false;
        try { RemoveAll(); return true; }
        catch (Exception ex) { Log.Error("HDR profile recovery", ex); return false; }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }
}

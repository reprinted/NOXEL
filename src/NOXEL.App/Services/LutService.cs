// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Security.Cryptography;
using System.Text;
using Noxel.Core.Color.Lut;
using Noxel.Core.Display;
using Noxel.Core.Infrastructure;
using Noxel.Windows.ColorApi;

namespace Noxel.App.Services;

/// <summary>
/// LUT Approximation (Beta): imported .cube files, fitting, and applying the approximation either through a Windows MHC2
/// color profile per display or through NOXEL's own engines. Never injection, compositor hooks or screen capture.
/// Windows profiles are journaled and put back on removal, exit, emergency reset and the next start after a crash.
/// SDR only: displays with HDR on are skipped (an SDR LUT would be wrong on an HDR signal).
/// </summary>
public static class LutService
{
    public static string LibraryDir => Path.Combine(AppPaths.Root, "luts");
    private static string ProfileDir => Path.Combine(LibraryDir, "profiles");
    internal static string JournalPath => Path.Combine(AppPaths.Root, "recovery-lut.json");
    private static readonly object Gate = new();

    // ------------------------------------------------------------------ library

    /// <summary>Validates and copies a .cube into NOXEL's data folder (by content hash). Returns the selection or a reason.</summary>
    public static (LutSelection? Selection, string? Error) Import(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return (null, "The file doesn't exist.");
            if (info.Length > CubeLut.MaxFileBytes) return (null, "The file is too large to be a .cube LUT.");
            var text = File.ReadAllText(path);
            if (!CubeLut.TryParse(text, out var lut, out var err)) return (null, err);
            var id = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
            Directory.CreateDirectory(LibraryDir);
            var dest = Path.Combine(LibraryDir, id + ".cube");
            if (!File.Exists(dest)) File.WriteAllText(dest, text);
            var name = !string.IsNullOrWhiteSpace(lut!.Title) ? lut.Title : Path.GetFileNameWithoutExtension(path);
            return (new LutSelection { Id = id, Name = name }.Sanitized(), null);
        }
        catch (Exception ex) { Log.Error("LUT import", ex); return (null, "NOXEL couldn't read this file: " + ex.Message); }
    }

    private static readonly Dictionary<string, CubeLut> Cache = new();

    public static CubeLut? Load(string id)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(id, out var c)) return c;
            var path = Path.Combine(LibraryDir, id + ".cube");
            if (!File.Exists(path) || !CubeLut.TryParse(File.ReadAllText(path), out var lut, out _)) return null;
            return Cache[id] = lut!;
        }
    }

    private static readonly Dictionary<(string, int, LutBackend, bool), LutApproximation> Fits = new();

    /// <summary>The approximation for a selection (cached by LUT, intensity in 1 % steps, backend and curve availability).</summary>
    public static LutApproximation? Fit(LutSelection sel, LutBackend backend, bool curvesAvailable = true)
    {
        var key = (sel.Id, (int)Math.Round(sel.Intensity * 100), backend, curvesAvailable);
        lock (Gate) { if (Fits.TryGetValue(key, out var hit)) return hit; }
        if (Load(sel.Id) is not { } lut) return null;
        var fit = LutFitter.Fit(lut, backend, key.Item2 / 100.0, curves: curvesAvailable);
        lock (Gate) { Fits[key] = fit; }
        return fit;
    }

    // ------------------------------------------------------------------ Windows MHC2 profiles

    internal sealed class JournalEntry
    {
        public long Adapter { get; set; }
        public uint SourceId { get; set; }
        public string Monitor { get; set; } = "";
        public string MonitorDevice { get; set; } = "";
        public string ProfileFile { get; set; } = "";
        public string? OriginalDefault { get; set; }
        public bool TurnedOnPerUser { get; set; }
    }

    private static List<JournalEntry> ReadJournal() => JsonFile.LoadOrDefault(JournalPath, () => new List<JournalEntry>());

    /// <summary>True while NOXEL has an MHC2 profile set as a display default.</summary>
    public static bool Mhc2Active => File.Exists(JournalPath);

    /// <summary>
    /// Makes an MHC2 profile with this approximation the default of each SDR display (per-user scope, so no administrator
    /// rights). Anything NOXEL set before is removed first. Returns problems (empty = all applied).
    /// </summary>
    public static List<string> ApplyMhc2(LutApproximation approx, string name, IReadOnlyList<MonitorInfo> displays)
    {
        var problems = new List<string>();
        lock (Gate)
        {
            RemoveMhc2Locked();
            var journal = new List<JournalEntry>();
            Directory.CreateDirectory(ProfileDir);
            foreach (var d in displays.Where(x => x.IsActive && x.DeviceName.Length > 0))
            {
                if (d.HdrEnabled) continue;   // HDR displays: the LUT goes in the HDR look (HdrColorService), when that is on.
                var file = $"NOXEL LUT {Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(name + approx.Intensity + string.Join(',', approx.Matrix)))).ToLowerInvariant()[..10]} {d.SourceId}.icm";
                var path = Path.Combine(ProfileDir, file);
                try { File.WriteAllBytes(path, Mhc2Profile.Build(approx, $"NOXEL LUT Approximation: {name}", new Mhc2Profile.Luminance(0.2, 250, 250))); }
                catch (Exception ex) { problems.Add($"{d.FriendlyName}: couldn't write the profile ({ex.Message})."); continue; }
                if (DisplayColorProfiles.Install(path) is { } installErr) { problems.Add($"{d.FriendlyName}: {installErr}"); continue; }

                var monitorDevice = DisplayColorProfiles.MonitorDeviceName(d.DeviceName) ?? "";
                var entry = new JournalEntry
                {
                    Adapter = d.TargetAdapter, SourceId = d.SourceId, Monitor = d.FriendlyName, MonitorDevice = monitorDevice, ProfileFile = file,
                    OriginalDefault = DisplayColorProfiles.GetDefault(d.TargetAdapter, d.SourceId, DisplayColorProfiles.Scope.CurrentUser),
                };
                // Journal first: if NOXEL dies after this point, the next start or an emergency reset puts things back.
                journal.Add(entry);
                JsonFile.Save(JournalPath, journal);
                // The per-user default only counts while "Use my settings for this device" is on (shared with the HDR look).
                if (PerUserColorSwitch.Ensure(monitorDevice, d.FriendlyName) is { } perUserErr) { problems.Add(perUserErr); continue; }
                if (DisplayColorProfiles.SetDefault(file, d.TargetAdapter, d.SourceId, DisplayColorProfiles.Scope.CurrentUser) is { } setErr)
                    problems.Add($"{d.FriendlyName}: {setErr}");
            }
            if (journal.Count == 0) TryDelete(JournalPath);
        }
        PerUserColorSwitch.ReleaseUnused();
        return problems;
    }

    /// <summary>True while a NOXEL LUT profile is set on this monitor device (read from the journal).</summary>
    public static bool UsesMonitor(string monitorDevice) =>
        File.Exists(JournalPath) && ReadJournal().Any(e => string.Equals(e.MonitorDevice, monitorDevice, StringComparison.OrdinalIgnoreCase));

    /// <summary>Puts every display's original profile back and removes NOXEL's profiles. Safe to call any time.</summary>
    public static void RemoveMhc2() { lock (Gate) RemoveMhc2Locked(); PerUserColorSwitch.ReleaseUnused(); }

    private static void RemoveMhc2Locked()
    {
        if (!File.Exists(JournalPath)) return;
        var journal = ReadJournal();
        foreach (var e in journal)
        {
            if (DisplayColorProfiles.Restore(e.ProfileFile, e.OriginalDefault, e.Adapter, e.SourceId, DisplayColorProfiles.Scope.CurrentUser) is { } err)
                Log.Warn($"LUT profile restore on {e.Monitor}: {err}");
            // Journals from before the shared switch: honour them unless the HDR look still needs the switch.
            if (e.TurnedOnPerUser && e.MonitorDevice.Length > 0 && !HdrColorService.UsesMonitor(e.MonitorDevice)) DisplayColorProfiles.SetUsePerUser(e.MonitorDevice, false);
            DisplayColorProfiles.Uninstall(e.ProfileFile);
            TryDelete(Path.Combine(ProfileDir, e.ProfileFile));
        }
        TryDelete(JournalPath);
    }

    /// <summary>Startup / emergency reset / crash: undo whatever a previous NOXEL left. Returns true when something was restored.</summary>
    public static bool RecoverFromJournal()
    {
        if (!File.Exists(JournalPath)) return false;
        try { RemoveMhc2(); return true; }
        catch (Exception ex) { Log.Error("LUT profile recovery", ex); return false; }
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch { } }
}

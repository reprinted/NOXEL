// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Text.Json;
using System.Text.Json.Serialization;
using Noxel.Core.Color;
using Noxel.Core.Display;
using Noxel.Core.Hotkeys;
using Noxel.Core.Infrastructure;

namespace Noxel.Core.Settings;

public enum ThemePreference { Dark, Light, System }

/// <summary>Notify only (default) · download automatically · check only when asked.</summary>
public enum UpdateMode { NotifyOnly, AutoDownload, Manual }

/// <summary>Window backdrop when transparency is on: Mica (tinted from the wallpaper) or Translucent (Acrylic:
/// the desktop and windows behind NOXEL, blurred).</summary>
public enum WindowMaterial { Mica, Translucent }

public sealed class StoredMode
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int RefreshHz { get; set; }
    public DisplayMode ToMode() => new(Width, Height, RefreshHz);
    public static StoredMode From(DisplayMode m) => new() { Width = m.Width, Height = m.Height, RefreshHz = m.RefreshHz };
    public override string ToString() => RefreshHz > 0 ? $"{Width}×{Height} @ {RefreshHz} Hz" : $"{Width}×{Height} @ max Hz";
}

public sealed class WindowPlacement
{
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
    public bool HasPosition => X != int.MinValue && Y != int.MinValue;
}

public sealed class AppSettings
{
    /// <summary>
    /// Settings schema version. 1–2: v1.0.x. 3: Phase 0 (emergency reset hotkey, history, portable mode).
    /// Older files are backed up, then migrated step by step in <see cref="Sanitized"/>; a file written by a newer NOXEL
    /// keeps its version and every field this build doesn't know (<see cref="Extra"/>), so nothing is lost either way.
    /// </summary>
    public const int CurrentVersion = 3;
    public int Version { get; set; } = CurrentVersion;
    /// <summary>Fields this build doesn't know (from a newer or older NOXEL). Written back unchanged.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    // Appearance
    public ThemePreference Theme { get; set; } = ThemePreference.Dark;
    public string AccentHex { get; set; } = "#9B7BFF";
    public bool TransparencyEnabled { get; set; } = true;
    public double GlassIntensity { get; set; } = 75;
    public WindowMaterial WindowMaterial { get; set; } = WindowMaterial.Translucent;
    public bool AnimationsEnabled { get; set; } = true;
    /// <summary>NOXEL's own reduced-motion switch: stops all motion including the intro and smooth scrolling.</summary>
    public bool ReducedMotion { get; set; }
    /// <summary>
    /// Opt-in: also obey Windows "Animation effects" (Settings > Accessibility > Visual effects). Off by default, because
    /// many people turn that Windows option off for speed rather than accessibility; NOXEL's own "Reduced motion" always works.
    /// </summary>
    public bool RespectSystemReducedMotion { get; set; }
    /// <summary>Compositor motion trail on page transitions. Off by default; inactive when animations are off.</summary>
    public bool MotionBlur { get; set; }
    /// <summary>Eased mouse-wheel scrolling. Touchpad/touch always stay native.</summary>
    public bool SmoothScrolling { get; set; } = true;
    /// <summary>The Dashboard's Telegram card was closed. Settings › About brings it back.</summary>
    public bool CommunityCardDismissed { get; set; }

    // Startup & window
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool CloseToTray { get; set; }
    public bool PlayIntro { get; set; } = true;
    /// <summary>Legacy (1.0 builds): migrated to <see cref="RespectSystemReducedMotion"/> = false.</summary>
    public bool IntroIgnoresSystemMotion { get; set; }
    public bool SkipIntroOnRestore { get; set; } = true;
    public bool StartupOpensCompact { get; set; }
    public bool ReapplyLookOnStartup { get; set; } = true;
    public bool TrayHintShown { get; set; }

    // Hotkeys
    public bool HotkeysEnabled { get; set; }
    [JsonIgnore] public Dictionary<HotkeyAction, HotkeyBinding> Hotkeys { get; set; } = HotkeyDefaults.Create();

    /// <summary>
    /// Actions NOXEL 1.0.x knows. Its settings reader fails on an unknown key in the "hotkeys" map (and would then start
    /// from defaults), so newer actions are written as separate fields, which older versions simply ignore.
    /// </summary>
    private static bool KnownTo10(HotkeyAction a) => a <= HotkeyAction.ShowWindow;

    /// <summary>The "hotkeys" map on disk: only the actions 1.0.x can read. Reading still accepts any action.</summary>
    [JsonPropertyName("hotkeys")]
    public Dictionary<HotkeyAction, HotkeyBinding>? StoredHotkeys
    {
        get => Hotkeys?.Where(kv => KnownTo10(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        set { if (value is null) return; Hotkeys ??= HotkeyDefaults.Create(); foreach (var (k, v) in value) Hotkeys[k] = v; }
    }

    /// <summary>The emergency reset hotkey (added in 1.1.0), stored outside the "hotkeys" map for 1.0.x rollback.</summary>
    public HotkeyBinding? EmergencyResetHotkey
    {
        get => Hotkeys is not null && Hotkeys.TryGetValue(HotkeyAction.EmergencyReset, out var b) ? b : null;
        set { if (value is null) return; Hotkeys ??= HotkeyDefaults.Create(); Hotkeys[HotkeyAction.EmergencyReset] = value; }
    }

    // Display
    public string? PreferredMonitorId { get; set; }
    public StoredMode? NativeMode { get; set; }
    public StoredMode? StretchedMode { get; set; }
    public GpuScaling StretchedScaling { get; set; } = GpuScaling.DontChange;
    public int ConfirmSeconds { get; set; } = 15;
    public Guid? DefaultPresetId { get; set; }
    /// <summary>"monitorId|w|h|hz" entries the user confirmed with "Keep". These may be applied by hotkeys without a prompt.</summary>
    public List<string> KnownGoodModes { get; set; } = new();
    /// <summary>"monitorId|w|h" favorites shown first in the resolution picker.</summary>
    public List<string> FavoriteResolutions { get; set; } = new();

    // Color
    public ColorSettings WorkingColor { get; set; } = ColorSettings.Default;
    /// <summary>LUT Approximation in the working look (applied while color effects are on), or null.</summary>
    public Noxel.Core.Color.Lut.LutSelection? WorkingLut { get; set; }
    /// <summary>Automatic blue-light filter (extra warmth on a schedule, applied while color effects are on).</summary>
    public Noxel.Core.Color.NightWarmthSettings NightWarmth { get; set; } = new();
    /// <summary>Result of the Windows LUT pipeline check: true = the MHC2 profile visibly worked, false = it didn't, null = not checked.</summary>
    public bool? WindowsLutPipelineWorks { get; set; }
    /// <summary>Apply the look on HDR displays too, through a Windows HDR color profile (Beta). Off by default.</summary>
    public bool HdrColor { get; set; }
    public bool ColorEnabled { get; set; }
    public Guid? ActivePresetId { get; set; }
    public bool LivePreview { get; set; } = true;

    // Compact
    public bool CompactAlwaysOnTop { get; set; } = true;
    public WindowPlacement CompactPlacement { get; set; } = new();
    public WindowPlacement MainPlacement { get; set; } = new();

    // Updates
    public UpdateMode UpdateMode { get; set; } = UpdateMode.NotifyOnly;
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string? LatestKnownVersion { get; set; }

    // Diagnostics
    public bool DiagnosticLogging { get; set; }
    /// <summary>Monitor Control: moving one monitor's hardware (DDC/CI) brightness moves the others by the same amount.</summary>
    public bool LinkMonitorBrightness { get; set; }
    /// <summary>Safety and compatibility: acknowledged warnings, by feature id → the revision that was acknowledged.</summary>
    public Dictionary<string, int> SafetyAcks { get; set; } = new();
    /// <summary>Gaming Safety Mode (on by default): every feature with a safety level above None stays off.</summary>
    public bool GamingSafetyMode { get; set; } = true;

    public static string ModeKey(string monitorId, DisplayMode m) => $"{monitorId}|{m.Width}|{m.Height}|{m.RefreshHz}";
    public static string ResolutionKey(string monitorId, int w, int h) => $"{monitorId}|{w}|{h}";

    public AppSettings Sanitized()
    {
        ConfirmSeconds = Math.Clamp(ConfirmSeconds, 5, 60);
        if (IntroIgnoresSystemMotion) { RespectSystemReducedMotion = false; IntroIgnoresSystemMotion = false; }
        if (Version < 2)
        {
            // 1.0/1.1 defaulted to obeying Windows' animation setting, which silently disabled the intro, animations and
            // smooth scrolling on PCs where that Windows option is off. From 2 on it is an explicit opt-in.
            RespectSystemReducedMotion = false;
            Version = 2;
        }
        if (Version < 3)
        {
            // 3: the emergency reset hotkey is added by the hotkey defaults below; nothing else changes meaning.
            Version = 3;
        }
        GlassIntensity = Math.Clamp(double.IsFinite(GlassIntensity) ? GlassIntensity : 70, 0, 100);
        WorkingColor = (WorkingColor ?? ColorSettings.Default).Clamped();
        if (!IsHex(AccentHex)) AccentHex = "#9B7BFF";
        Hotkeys ??= HotkeyDefaults.Create();
        foreach (var (k, v) in HotkeyDefaults.Create())
            if (!Hotkeys.ContainsKey(k) || Hotkeys[k] is null) Hotkeys[k] = v;
        foreach (var b in Hotkeys.Values) b.Gesture = HotkeyGesture.Normalize(b.Gesture);
        KnownGoodModes ??= new();
        if (KnownGoodModes.Count > 200) KnownGoodModes = KnownGoodModes.TakeLast(200).ToList();
        FavoriteResolutions ??= new();
        CompactPlacement ??= new();
        MainPlacement ??= new();
        SafetyAcks ??= new();
        NightWarmth = (NightWarmth ?? new()).Sanitized();
        foreach (var k in SafetyAcks.Where(kv => kv.Value < 1 || kv.Key.Length > 64).Select(kv => kv.Key).ToList()) SafetyAcks.Remove(k);
        if (NativeMode is { Width: <= 0 } || NativeMode is { Height: <= 0 }) NativeMode = null;
        if (StretchedMode is { Width: <= 0 } || StretchedMode is { Height: <= 0 }) StretchedMode = null;
        return this;
    }

    public static bool IsHex(string? s) =>
        s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);
}

public sealed class SettingsStore
{
    private readonly string _path;
    public AppSettings Current { get; private set; } = new();
    public string? LoadWarning { get; private set; }
    public event EventHandler? Saved;

    /// <summary>Set when this load upgraded an older settings file (its version before migration).</summary>
    public int? MigratedFrom { get; private set; }
    /// <summary>The file was written by a newer NOXEL; it is read as-is and its unknown fields are preserved.</summary>
    public bool FromNewerVersion { get; private set; }

    public SettingsStore(string path) { _path = path; }

    public void Load()
    {
        var loaded = JsonFile.LoadOrDefault(_path, () => new AppSettings(), w => LoadWarning = w);
        int from = loaded.Version;
        FromNewerVersion = from > AppSettings.CurrentVersion;
        if (from < AppSettings.CurrentVersion && File.Exists(_path))
        {
            BackupBeforeMigration(_path, from);
            MigratedFrom = from;
        }
        Current = loaded.Sanitized();
        // Write the upgraded file now (the old one is backed up), so the upgrade happens and is recorded only once.
        if (MigratedFrom is not null)
        {
            try { JsonFile.Save(_path, Current); } catch (Exception ex) { Log.Error("Saving upgraded settings", ex); }
        }
    }

    /// <summary>Keeps a copy of the settings file as it was before an upgrade (the newest five are kept).</summary>
    private static void BackupBeforeMigration(string path, int from)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Backups);
            File.Copy(path, Path.Combine(AppPaths.Backups, $"settings-v{from}-{DateTime.Now:yyyyMMdd-HHmmss}.json"), overwrite: true);
            foreach (var old in new DirectoryInfo(AppPaths.Backups).GetFiles("settings-v*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(5))
                old.Delete();
        }
        catch (Exception ex) { Log.Error("Settings backup before upgrade", ex); }
    }

    /// <summary>
    /// Set while a backup restore or a data-folder move hands over to a restarted NOXEL: the files on disk are the
    /// new truth, so this instance must not overwrite them with its in-memory settings while exiting.
    /// </summary>
    public bool Frozen { get; set; }

    public void Save()
    {
        if (Frozen) return;
        try
        {
            JsonFile.Save(_path, Current);
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Log.Error("Saving settings failed", ex);
            throw;
        }
    }

    public void Update(Action<AppSettings> change)
    {
        change(Current);
        Save();
    }
}

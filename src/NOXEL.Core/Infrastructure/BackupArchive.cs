// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.IO.Compression;
using System.Text.Json;
using Noxel.Core.Presets;
using Noxel.Core.Settings;

namespace Noxel.Core.Infrastructure;

/// <summary>
/// Complete settings backup: a .noxelbackup file (zip) with a manifest, settings.json, presets.json and the change
/// history. Restoring validates everything before writing anything: the manifest, entry names and sizes, and that
/// settings and presets parse as NOXEL data. Backups contain data only; nothing in them is ever executed.
/// </summary>
public static class BackupArchive
{
    public const string Extension = ".noxelbackup";
    public const string FormatId = "noxel-backup";
    private const long MaxEntryBytes = JsonFile.MaxFileBytes, MaxArchiveBytes = 16 * 1024 * 1024;
    private static readonly string[] Allowed = { "manifest.json", "settings.json", "presets.json", "history.jsonl" };

    public sealed class Manifest
    {
        public string Format { get; set; } = FormatId;
        public int FormatVersion { get; set; } = 1;
        public string AppVersion { get; set; } = "";
        public int SettingsVersion { get; set; }
        public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
        public bool Portable { get; set; }
    }

    /// <summary>Writes a backup of the current data folder. Returns the file written.</summary>
    public static string Create(string destination, string appVersion)
    {
        var tmp = destination + ".tmp";
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            var settingsVersion = AppSettings.CurrentVersion;
            try { using var s = File.OpenRead(AppPaths.Settings); settingsVersion = JsonDocument.Parse(s).RootElement.TryGetProperty("version", out var v) ? v.GetInt32() : settingsVersion; } catch { }
            var m = new Manifest { AppVersion = appVersion, SettingsVersion = settingsVersion, Portable = AppPaths.IsPortable };
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open())) w.Write(JsonSerializer.Serialize(m, NoxelJson.Options));
            foreach (var (name, path) in new[] { ("settings.json", AppPaths.Settings), ("presets.json", AppPaths.Presets), ("history.jsonl", AppPaths.History) })
                if (File.Exists(path)) zip.CreateEntryFromFile(path, name, CompressionLevel.Optimal);
        }
        File.Move(tmp, destination, overwrite: true);
        return destination;
    }

    /// <summary>Checks a backup without touching anything. Returns its manifest, or throws InvalidDataException with a reason.</summary>
    public static Manifest Validate(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists) throw new InvalidDataException("The file doesn't exist.");
        if (info.Length > MaxArchiveBytes) throw new InvalidDataException("The file is too large to be a NOXEL backup.");
        using var zip = ZipFile.OpenRead(file);
        foreach (var e in zip.Entries)
        {
            if (!Allowed.Contains(e.FullName)) throw new InvalidDataException($"Unexpected file in the backup: {e.FullName}");
            if (e.Length > MaxEntryBytes) throw new InvalidDataException($"{e.FullName} is too large.");
        }
        var me = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("This isn't a NOXEL backup (no manifest).");
        Manifest m;
        using (var s = me.Open()) m = JsonSerializer.Deserialize<Manifest>(s, NoxelJson.Options) ?? throw new InvalidDataException("The manifest is empty.");
        if (m.Format != FormatId) throw new InvalidDataException("This isn't a NOXEL backup.");
        if (m.FormatVersion > 1) throw new InvalidDataException("This backup was made by a newer NOXEL. Update NOXEL to restore it.");
        if (zip.GetEntry("settings.json") is { } se) { using var s = se.Open(); _ = JsonSerializer.Deserialize<AppSettings>(s, NoxelJson.Options) ?? throw new InvalidDataException("settings.json is empty."); }
        if (zip.GetEntry("presets.json") is { } pe) { using var s = pe.Open(); _ = JsonSerializer.Deserialize<PresetFileModel>(s, NoxelJson.Options) ?? throw new InvalidDataException("presets.json is empty."); }
        return m;
    }

    /// <summary>
    /// Restores a validated backup into the data folder. The current data is backed up first (to backups\), and each
    /// file is written atomically. NOXEL restarts afterwards so every part reloads from the restored files.
    /// </summary>
    public static string Restore(string file, string appVersion)
    {
        Validate(file);
        Directory.CreateDirectory(AppPaths.Backups);
        var safety = Create(Path.Combine(AppPaths.Backups, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}{Extension}"), appVersion);
        using var zip = ZipFile.OpenRead(file);
        foreach (var (name, path) in new[] { ("settings.json", AppPaths.Settings), ("presets.json", AppPaths.Presets), ("history.jsonl", AppPaths.History) })
        {
            if (zip.GetEntry(name) is not { } e) continue;
            var tmp = path + ".restore";
            e.ExtractToFile(tmp, overwrite: true);
            File.Move(tmp, path, overwrite: true);
        }
        return safety;
    }
}

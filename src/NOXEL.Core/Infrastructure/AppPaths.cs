// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Infrastructure;

public static class AppPaths
{
    private static string? _root;

    /// <summary>%LOCALAPPDATA%\NOXEL. Overridable for tests.</summary>
    public static string Root
    {
        get => _root ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOXEL");
        set => _root = value;
    }

    public static string Settings => Path.Combine(Root, "settings.json");
    public static string Presets => Path.Combine(Root, "presets.json");
    public static string Logs => Path.Combine(Root, "logs");
    /// <summary>Recovery journal: original colors/display state to restore after a crash.</summary>
    public static string RecoveryJournal => Path.Combine(Root, "recovery.json");
    /// <summary>Append-only log of display, color and preset changes (newest last).</summary>
    public static string History => Path.Combine(Root, "history.jsonl");
    /// <summary>Automatic backups (before upgrades and restores).</summary>
    public static string Backups => Path.Combine(Root, "backups");
    /// <summary>Present while NOXEL runs; left behind by a crash (see SessionGuard).</summary>
    public static string SessionMarker => Path.Combine(Root, "session.json");

    // ---- portable edition ----
    /// <summary>Folder next to NOXEL.exe that holds settings in portable mode.</summary>
    public const string PortableFolderName = "NOXEL-data";
    public static bool IsPortable { get; private set; }

    /// <summary>
    /// Portable mode: when a "NOXEL-data" folder exists next to NOXEL.exe, settings, presets and logs live there
    /// instead of %LOCALAPPDATA%\NOXEL. Called once at startup, before anything reads a path.
    /// </summary>
    public static void UsePortableDataIfPresent(string exeDirectory)
    {
        var dir = Path.Combine(exeDirectory, PortableFolderName);
        if (!Directory.Exists(dir) || File.Exists(Path.Combine(dir, PortableOffMarker))) return;
        _root = dir;
        IsPortable = true;
    }
    public static string PortableDataFor(string exeDirectory) => Path.Combine(exeDirectory, PortableFolderName);

    /// <summary>Left in the portable folder when portable mode is turned off; that folder is then ignored and retired.</summary>
    public const string PortableOffMarker = "portable-off.txt";

    /// <summary>
    /// After portable mode was turned off: rename the old folder (now that the previous NOXEL has exited) so it is
    /// clearly no longer used. Nothing is deleted. Best effort: if it fails, the marker keeps the folder ignored.
    /// </summary>
    public static void RetireDisabledPortableFolder(string exeDirectory)
    {
        var dir = PortableDataFor(exeDirectory);
        if (!File.Exists(Path.Combine(dir, PortableOffMarker))) return;
        try { Directory.Move(dir, dir + $".disabled-{DateTime.Now:yyyyMMdd-HHmmss}"); }
        catch (Exception ex) { Log.Warn("Couldn't rename the old portable data folder: " + ex.Message); }
    }
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOXEL");
}

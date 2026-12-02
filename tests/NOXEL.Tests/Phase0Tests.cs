// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.IO.Compression;
using System.Text.Json;
using Noxel.Core.Infrastructure;
using Noxel.Core.Presets;
using Noxel.Core.Settings;
using Xunit;

namespace Noxel.Tests;

/// <summary>These tests point AppPaths.Root at a temp folder, so they never run in parallel with each other.</summary>
[CollectionDefinition("AppPaths", DisableParallelization = true)]
public class AppPathsCollection { }

/// <summary>A throwaway data folder used as AppPaths.Root for one test.</summary>
public sealed class TempDataDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "noxel-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldRoot = AppPaths.Root;
    public TempDataDir() { Directory.CreateDirectory(Path); AppPaths.Root = Path; }
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        AppPaths.Root = _oldRoot;
        try { Directory.Delete(Path, recursive: true); } catch { }
    }
}

[Collection("AppPaths")]
public class VersionedSettingsTests
{
    [Fact]
    public void OldSettings_AreUpgraded_BackedUp_AndKeepUnknownFields()
    {
        using var d = new TempDataDir();
        System.IO.File.WriteAllText(d.File("settings.json"),
            """{ "version": 2, "theme": "Dark", "futureFeature": { "level": 7 } }""");

        var store = new SettingsStore(AppPaths.Settings);
        store.Load();

        Assert.Equal(AppSettings.CurrentVersion, store.Current.Version);
        Assert.Equal(2, store.MigratedFrom);
        Assert.False(store.FromNewerVersion);
        Assert.Single(Directory.GetFiles(AppPaths.Backups, "settings-v2-*.json"));

        var again = new SettingsStore(AppPaths.Settings);   // upgraded file was written at once: no second upgrade
        again.Load();
        Assert.Null(again.MigratedFrom);

        store.Save();
        using var saved = JsonDocument.Parse(System.IO.File.ReadAllText(AppPaths.Settings));
        Assert.Equal(7, saved.RootElement.GetProperty("futureFeature").GetProperty("level").GetInt32());
        Assert.Equal(AppSettings.CurrentVersion, saved.RootElement.GetProperty("version").GetInt32());
    }

    [Fact]
    public void CurrentSettings_AreNotBackedUp()
    {
        using var d = new TempDataDir();
        var first = new SettingsStore(AppPaths.Settings);
        first.Load();
        first.Save();

        var second = new SettingsStore(AppPaths.Settings);
        second.Load();
        Assert.Null(second.MigratedFrom);
        Assert.False(Directory.Exists(AppPaths.Backups) && Directory.GetFiles(AppPaths.Backups).Length > 0);
    }

    [Fact]
    public void NewerSettings_AreReadAsIs_AndFlagged()
    {
        using var d = new TempDataDir();
        System.IO.File.WriteAllText(d.File("settings.json"), """{ "version": 99, "something": true }""");
        var store = new SettingsStore(AppPaths.Settings);
        store.Load();
        Assert.True(store.FromNewerVersion);
        Assert.Null(store.MigratedFrom);
        store.Save();
        Assert.Contains("\"something\"", System.IO.File.ReadAllText(AppPaths.Settings));
    }

    [Fact]
    public void BackupsBeforeUpgrade_KeepOnlyFive()
    {
        using var d = new TempDataDir();
        Directory.CreateDirectory(AppPaths.Backups);
        for (int i = 0; i < 7; i++)
        {
            var f = System.IO.Path.Combine(AppPaths.Backups, $"settings-v1-old{i}.json");
            System.IO.File.WriteAllText(f, "{}");
            System.IO.File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-10 + i));
        }
        System.IO.File.WriteAllText(d.File("settings.json"), """{ "version": 1 }""");
        new SettingsStore(AppPaths.Settings).Load();
        Assert.Equal(5, Directory.GetFiles(AppPaths.Backups, "settings-v*.json").Length);
    }

    [Fact]
    public void PresetFile_KeepsUnknownFields_OnFileAndPresets()
    {
        using var d = new TempDataDir();
        var id = Guid.NewGuid();
        System.IO.File.WriteAllText(d.File("presets.json"), $$"""
            { "version": 1, "fileExtra": "keep-me",
              "presets": [ { "id": "{{id}}", "name": "Mine", "color": { "saturation": 120 }, "presetExtra": 42 } ] }
            """);
        var store = new PresetStore(AppPaths.Presets);
        store.Load();
        Assert.Contains(store.All, p => p.Id == id);
        store.Save();
        var text = System.IO.File.ReadAllText(AppPaths.Presets);
        Assert.Contains("keep-me", text);
        Assert.Contains("\"presetExtra\"", text);
    }
}

[Collection("AppPaths")]
public class PortableModeTests
{
    [Fact]
    public void NoDataFolder_KeepsProfileLocation()
    {
        using var d = new TempDataDir();
        var exeDir = System.IO.Path.Combine(d.Path, "app");
        Directory.CreateDirectory(exeDir);
        AppPaths.UsePortableDataIfPresent(exeDir);
        Assert.Equal(d.Path, AppPaths.Root);   // unchanged
    }

    [Fact]
    public void DataFolderNextToExe_IsUsed()
    {
        using var d = new TempDataDir();
        var exeDir = System.IO.Path.Combine(d.Path, "usb");
        Directory.CreateDirectory(AppPaths.PortableDataFor(exeDir));
        AppPaths.UsePortableDataIfPresent(exeDir);
        Assert.Equal(System.IO.Path.Combine(exeDir, AppPaths.PortableFolderName), AppPaths.Root);
        Assert.True(AppPaths.IsPortable);
        Assert.StartsWith(AppPaths.Root, AppPaths.Settings);
        Assert.StartsWith(AppPaths.Root, AppPaths.History);
    }

    [Fact]
    public void TurnedOffFolder_IsIgnored_ThenRetiredNotDeleted()
    {
        using var d = new TempDataDir();
        var exeDir = System.IO.Path.Combine(d.Path, "usb");
        var data = AppPaths.PortableDataFor(exeDir);
        Directory.CreateDirectory(data);
        System.IO.File.WriteAllText(System.IO.Path.Combine(data, "settings.json"), "{}");
        System.IO.File.WriteAllText(System.IO.Path.Combine(data, AppPaths.PortableOffMarker), "off");

        AppPaths.UsePortableDataIfPresent(exeDir);
        Assert.Equal(d.Path, AppPaths.Root);   // marked folder not used

        AppPaths.RetireDisabledPortableFolder(exeDir);
        Assert.False(Directory.Exists(data));
        var retired = Assert.Single(Directory.GetDirectories(exeDir, AppPaths.PortableFolderName + ".disabled-*"));
        Assert.True(System.IO.File.Exists(System.IO.Path.Combine(retired, "settings.json")));
    }

    [Fact]
    public void FrozenStores_DoNotOverwriteRestoredFiles()
    {
        using var d = new TempDataDir();
        var settings = new SettingsStore(AppPaths.Settings); settings.Load(); settings.Save();
        var presets = new PresetStore(AppPaths.Presets); presets.Load(); presets.Save();
        System.IO.File.WriteAllText(AppPaths.Settings, "RESTORED");
        System.IO.File.WriteAllText(AppPaths.Presets, "RESTORED");

        settings.Frozen = true; presets.Frozen = true;
        settings.Save(); presets.Save();

        Assert.Equal("RESTORED", System.IO.File.ReadAllText(AppPaths.Settings));
        Assert.Equal("RESTORED", System.IO.File.ReadAllText(AppPaths.Presets));
    }
}

public class ConfigHistoryTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "noxel-history-" + Guid.NewGuid().ToString("N") + ".jsonl");

    [Fact]
    public void Recent_IsNewestFirst_AndRoundTrips()
    {
        var path = TempFile();
        try
        {
            var h = new ConfigHistory(path);
            int changed = 0;
            h.Changed += () => changed++;
            h.Add(new HistoryEntry { Kind = HistoryKind.ColorOn, Summary = "first" });
            h.Add(new HistoryEntry { Kind = HistoryKind.DisplayKept, Summary = "second\r\nline", MonitorId = "m1", Before = "1920×1080 @ 60 Hz", After = "1280×960 @ 144 Hz" });

            var r = h.Recent(10);
            Assert.Equal(2, r.Count);
            Assert.Equal(2, changed);
            Assert.Equal(HistoryKind.DisplayKept, r[0].Kind);
            Assert.Equal("1920×1080 @ 60 Hz", r[0].Before);
            Assert.Equal("first", r[1].Summary);
            Assert.Equal(2, File.ReadAllLines(path).Length);   // newlines in text never split an entry
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Recent_SkipsCorruptLines_AndHonoursCount()
    {
        var path = TempFile();
        try
        {
            var h = new ConfigHistory(path);
            h.Add(new HistoryEntry { Summary = "a" });
            File.AppendAllText(path, "{ this is not json\n\n");
            h.Add(new HistoryEntry { Summary = "b" });
            h.Add(new HistoryEntry { Summary = "c" });
            Assert.Equal(new[] { "c", "b", "a" }, h.Recent(10).Select(e => e.Summary));
            Assert.Equal(new[] { "c", "b" }, h.Recent(2).Select(e => e.Summary));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingFile_GivesEmptyList()
    {
        Assert.Empty(new ConfigHistory(TempFile()).Recent(5));
    }

    [Fact]
    public void LongHistory_IsTrimmedToNewest500()
    {
        var path = TempFile();
        try
        {
            var h = new ConfigHistory(path);
            var filler = new string('x', 120);   // pass the 64 KB size check well before 1000 lines
            for (int i = 0; i < 1001; i++) h.Add(new HistoryEntry { Summary = $"{i} {filler}" });
            var lines = File.ReadAllLines(path);
            Assert.True(lines.Length <= 1000);
            Assert.StartsWith("1000 ", h.Recent(1)[0].Summary);
            h.Add(new HistoryEntry { Summary = "after" });
            Assert.Equal("after", h.Recent(1)[0].Summary);
        }
        finally { File.Delete(path); }
    }
}

public class SessionGuardTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), "noxel-session-" + Guid.NewGuid().ToString("N") + ".json");

    [Fact]
    public void CleanExits_NeverTriggerSafeMode()
    {
        var path = TempFile();
        for (int i = 0; i < 3; i++)
        {
            var g = new SessionGuard(path);
            g.Begin(false);
            Assert.False(g.PreviousEndedUnclean);
            Assert.False(g.SafeMode);
            g.End();
        }
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void TwoQuickCrashes_StartSafeMode_ThenNormalAgain()
    {
        var path = TempFile();
        try
        {
            new SessionGuard(path).Begin(false);            // session 1 crashes (no End)
            var s2 = new SessionGuard(path); s2.Begin(false);  // session 2 sees one crash and also crashes
            Assert.True(s2.PreviousEndedUnclean);
            Assert.False(s2.SafeMode);

            var s3 = new SessionGuard(path); s3.Begin(false);  // two crashes within 10 minutes
            Assert.True(s3.SafeMode);
            s3.End();

            var s4 = new SessionGuard(path); s4.Begin(false);  // clean exit after safe mode resets the count
            Assert.False(s4.PreviousEndedUnclean);
            Assert.False(s4.SafeMode);
            s4.End();
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }

    [Fact]
    public void SafeModeSwitch_ForcesSafeMode()
    {
        var path = TempFile();
        var g = new SessionGuard(path);
        g.Begin(true);
        Assert.True(g.SafeMode);
        g.End();
    }
}

[Collection("AppPaths")]
public class BackupArchiveTests
{
    private static void WriteData(TempDataDir d, string theme)
    {
        System.IO.File.WriteAllText(d.File("settings.json"), $$"""{ "version": {{AppSettings.CurrentVersion}}, "theme": "{{theme}}" }""");
        System.IO.File.WriteAllText(d.File("presets.json"), """{ "version": 1, "presets": [] }""");
        System.IO.File.WriteAllText(d.File("history.jsonl"), "{\"summary\":\"" + theme + "\"}\n");
    }

    [Fact]
    public void Backup_ValidatesAndRestores_WithSafetyCopy()
    {
        using var d = new TempDataDir();
        WriteData(d, "Dark");
        var backup = System.IO.Path.Combine(d.Path, "test" + BackupArchive.Extension);
        BackupArchive.Create(backup, "9.9.9");

        var m = BackupArchive.Validate(backup);
        Assert.Equal(BackupArchive.FormatId, m.Format);
        Assert.Equal("9.9.9", m.AppVersion);
        Assert.Equal(AppSettings.CurrentVersion, m.SettingsVersion);

        WriteData(d, "Light");
        var safety = BackupArchive.Restore(backup, "9.9.9");

        Assert.Contains("Dark", System.IO.File.ReadAllText(AppPaths.Settings));
        Assert.Contains("Dark", System.IO.File.ReadAllText(AppPaths.History));
        Assert.True(System.IO.File.Exists(safety));
        using var z = ZipFile.OpenRead(safety);   // the safety copy holds what was there before the restore
        using var r = new StreamReader(z.GetEntry("settings.json")!.Open());
        Assert.Contains("Light", r.ReadToEnd());
    }

    private static string Zip(TempDataDir d, params (string name, string content)[] entries)
    {
        var p = System.IO.Path.Combine(d.Path, Guid.NewGuid().ToString("N") + BackupArchive.Extension);
        using var z = ZipFile.Open(p, ZipArchiveMode.Create);
        foreach (var (n, c) in entries) using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write(c);
        return p;
    }

    private const string GoodManifest = """{ "format": "noxel-backup", "formatVersion": 1, "appVersion": "1.0.3" }""";

    [Fact]
    public void Validate_RejectsBadArchives()
    {
        using var d = new TempDataDir();
        Assert.Throws<InvalidDataException>(() => BackupArchive.Validate(System.IO.Path.Combine(d.Path, "missing.noxelbackup")));
        Assert.Throws<InvalidDataException>(() => BackupArchive.Validate(Zip(d, ("settings.json", "{}"))));                                   // no manifest
        Assert.Throws<InvalidDataException>(() => BackupArchive.Validate(Zip(d, ("manifest.json", GoodManifest), ("..\\evil.dll", "x"))));    // unexpected entry
        Assert.Throws<InvalidDataException>(() => BackupArchive.Validate(Zip(d, ("manifest.json", """{ "format": "other" }"""))));          // wrong format
        Assert.Throws<InvalidDataException>(() => BackupArchive.Validate(Zip(d, ("manifest.json", """{ "format": "noxel-backup", "formatVersion": 2 }"""))));
        Assert.ThrowsAny<Exception>(() => BackupArchive.Validate(Zip(d, ("manifest.json", GoodManifest), ("settings.json", "{ broken"))));

        var notZip = System.IO.Path.Combine(d.Path, "plain.noxelbackup");
        System.IO.File.WriteAllText(notZip, "hello");
        Assert.ThrowsAny<Exception>(() => BackupArchive.Validate(notZip));
    }

    [Fact]
    public void FailedValidation_ChangesNothing()
    {
        using var d = new TempDataDir();
        WriteData(d, "Dark");
        var bad = Zip(d, ("manifest.json", GoodManifest), ("settings.json", "{ broken"));
        Assert.ThrowsAny<Exception>(() => BackupArchive.Restore(bad, "1.0.3"));
        Assert.Contains("Dark", System.IO.File.ReadAllText(AppPaths.Settings));
        Assert.False(Directory.Exists(AppPaths.Backups));
    }
}

// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Noxel.App.Infrastructure;
using Noxel.App.Services;
using Noxel.Core.Display;
using Noxel.Core.Infrastructure;
using Noxel.Windows.SystemIntegration;
using Windows.Storage.Pickers;

namespace Noxel.App.Views;

/// <summary>Settings › Recovery and backup: emergency reset, backup/restore, portable storage, recent changes.</summary>
public sealed partial class SettingsPage
{
    private static string ExeDir => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    /// <summary>The installer leaves its uninstaller next to NOXEL.exe; the portable download doesn't.</summary>
    private static bool IsInstalledEdition => File.Exists(Path.Combine(ExeDir, "unins000.exe"));
    private static bool IsIsolatedCopy =>
#if NOXEL_LIVE_PREVIEW
        true;
#else
        Environment.GetEnvironmentVariable("NOXEL_TEST_DATA_DIR") is { Length: > 0 };
#endif

    private void LoadRecovery()
    {
        var hk = S.Hotkeys.TryGetValue(Noxel.Core.Hotkeys.HotkeyAction.EmergencyReset, out var b) && b.Enabled && !string.IsNullOrEmpty(b.Gesture) ? b.Gesture : null;
        EmergencyRow.Description = "Turns color effects off and puts every display back to its saved mode (undoing anything applied but not kept). "
            + (hk is null ? "Its shortcut is off; set one under Shortcuts." : $"Shortcut: {hk}. It works even if the NOXEL window stops responding.");
        EditionRow.Description = AppPaths.IsPortable
            ? $"Portable edition. Settings are kept next to NOXEL.exe in {AppPaths.PortableFolderName}."
            : IsInstalledEdition ? $"Installed edition. Settings are kept in {AppPaths.Root}."
            : $"Portable NOXEL.exe. Settings are kept in {AppPaths.Root}.";
        PortableSwitch.Visibility = !IsInstalledEdition && !IsIsolatedCopy ? Visibility.Visible : Visibility.Collapsed;
        PortableSwitch.IsOn = AppPaths.IsPortable;
        RefreshHistory();
    }

    // ---------------- emergency reset ----------------

    private void OnEmergencyResetNow(object sender, RoutedEventArgs e) =>
        ThreadPool.QueueUserWorkItem(_ => _c.EmergencyResetNow("Settings"));

    private void OnCreateEmergencyShortcut(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return;
        var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "NOXEL emergency reset.lnk");
        var err = ShellShortcut.Create(link, exe, EmergencyReset.Switch,
            "NOXEL: turn color effects off and put every display back to its saved mode", WindowHelper.IconPath);
        _c.Raise("Emergency reset", err ?? "A \"NOXEL emergency reset\" shortcut is on your desktop.", err is null ? NoticeKind.Success : NoticeKind.Error);
    }

    // ---------------- backup ----------------

    private async void OnBackup(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = $"NOXEL backup {DateTime.Now:yyyy-MM-dd}" };
        picker.FileTypeChoices.Add("NOXEL backup", new List<string> { BackupArchive.Extension });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(App.Main!));
        var file = await picker.PickSaveFileAsync();
        if (file is null) return;
        try
        {
            BackupArchive.Create(file.Path, UpdateService.CurrentVersion().ToString());
            _c.Raise("Backup saved", $"Settings, presets and history were saved to {file.Name}.", NoticeKind.Success);
        }
        catch (Exception ex) { Log.Error("Backup", ex); _c.Raise("Backup failed", ex.Message, NoticeKind.Error); }
    }

    private async void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(BackupArchive.Extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WindowHelper.Hwnd(App.Main!));
        var file = await picker.PickSingleFileAsync();
        if (file is null) return;
        BackupArchive.Manifest m;
        try { m = BackupArchive.Validate(file.Path); }
        catch (Exception ex) { _c.Raise("Can't restore", "This backup can't be used: " + ex.Message, NoticeKind.Error); return; }
        if (!await Dialogs.ConfirmDestructiveAsync(XamlRoot, ActualTheme, "Restore this backup?",
                $"Settings, presets and history from {m.Created.LocalDateTime:g} (NOXEL {m.AppVersion}) replace the current ones. "
                + "Your current settings are backed up first, and NOXEL restarts to load the restored ones.", "Restore and restart"))
            return;
        try
        {
            FreezeData();   // from here on the restored files are the truth; don't save over them while exiting
            var safety = BackupArchive.Restore(file.Path, UpdateService.CurrentVersion().ToString());
            ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.SettingsRestored, Summary = $"Restored settings from {file.Name}. The previous settings were saved to {Path.GetFileName(safety)}." });
            App.Current.RestartApp();
        }
        catch (Exception ex)
        {
            UnfreezeData();
            Log.Error("Restore", ex); _c.Raise("Restore failed", ex.Message + " Nothing was changed.", NoticeKind.Error);
        }
    }

    private void FreezeData() { _c.SettingsStore.Frozen = true; _c.Presets.Frozen = true; }
    private void UnfreezeData() { _c.SettingsStore.Frozen = false; _c.Presets.Frozen = false; }

    // ---------------- portable storage ----------------

    private async void OnPortableToggled(object sender, RoutedEventArgs e)
    {
        if (_updating || PortableSwitch.IsOn == AppPaths.IsPortable) return;
        bool toPortable = PortableSwitch.IsOn;
        var target = toPortable ? AppPaths.PortableDataFor(ExeDir) : AppPaths.DefaultRoot;
        bool ok = await Dialogs.ConfirmDestructiveAsync(XamlRoot, ActualTheme,
            toPortable ? "Keep settings next to NOXEL.exe?" : "Keep settings in your user profile?",
            toPortable ? $"Your settings, presets and history are copied to {target} and NOXEL uses them from there (good for a USB stick). NOXEL restarts."
                       : $"Your settings, presets and history are copied back to {target}, and the {AppPaths.PortableFolderName} folder is renamed (not deleted) so it is no longer used. NOXEL restarts.",
            "Move and restart");
        if (!ok) { _updating = true; PortableSwitch.IsOn = AppPaths.IsPortable; _updating = false; return; }
        try
        {
            _c.SaveNow();     // the copy must include the latest changes
            FreezeData();     // ...and nothing written after the copy may land in the old folder
            Directory.CreateDirectory(target);
            if (!toPortable && Directory.EnumerateFileSystemEntries(target).Any())
            {
                // Don't overwrite what's in the profile folder without a copy of it.
                Directory.CreateDirectory(Path.Combine(target, "backups"));
                BackupArchiveOf(target, Path.Combine(target, "backups", $"before-portable-off-{DateTime.Now:yyyyMMdd-HHmmss}{BackupArchive.Extension}"));
            }
            foreach (var name in new[] { "settings.json", "presets.json", "history.jsonl" })
            {
                var src = Path.Combine(AppPaths.Root, name);
                if (File.Exists(src)) File.Copy(src, Path.Combine(target, name), overwrite: true);
            }
            // The running NOXEL still has files open in the portable folder, so it is only marked here; the restarted
            // NOXEL ignores a marked folder and renames it once this one has exited.
            if (!toPortable) File.WriteAllText(Path.Combine(AppPaths.Root, AppPaths.PortableOffMarker), "Portable mode was turned off. NOXEL now keeps its settings in " + target);
            App.Current.RestartApp();
        }
        catch (Exception ex)
        {
            UnfreezeData();
            Log.Error("Portable move", ex);
            _c.Raise("Couldn't move settings", ex.Message + " NOXEL keeps using the current location.", NoticeKind.Error);
            _updating = true; PortableSwitch.IsOn = AppPaths.IsPortable; _updating = false;
        }
    }

    /// <summary>Zip of the data files in another folder (used before overwriting it).</summary>
    private static void BackupArchiveOf(string folder, string destination)
    {
        using var zip = System.IO.Compression.ZipFile.Open(destination, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var name in new[] { "settings.json", "presets.json", "history.jsonl" })
        {
            var p = Path.Combine(folder, name);
            if (File.Exists(p)) System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, p, name);
        }
    }

    // ---------------- recent changes ----------------

    private static readonly Regex ModeText = new(@"^(\d+)×(\d+) @ (\d+) Hz$");

    /// <summary>History is written from any thread (watchdog, emergency reset); redraw on the UI thread.</summary>
    private void OnHistoryChanged() => DispatcherQueue.TryEnqueue(RefreshHistory);

    private void RefreshHistory()
    {
        HistoryList.Children.Clear();
        var entries = ConfigHistory.Shared.Recent(12);
        HistoryEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var h in entries)
        {
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock { Text = h.Summary, Style = (Style)Application.Current.Resources["BodyText"], TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = h.Time.LocalDateTime.ToString("g"), Style = (Style)Application.Current.Resources["FaintText"] });
            g.Children.Add(text);
            // Kept display changes can be reverted, through the normal "Keep these settings?" confirmation.
            if (h.Kind == HistoryKind.DisplayKept && h.Before is { } before && ModeText.Match(before) is { Success: true } mm
                && _c.Monitors.FirstOrDefault(x => x.IsActive && x.StableId == h.MonitorId) is { } mon)
            {
                var mode = new DisplayMode(int.Parse(mm.Groups[1].Value), int.Parse(mm.Groups[2].Value), int.Parse(mm.Groups[3].Value));
                if (mon.Current != mode && mon.Supports(mode))
                {
                    var btn = new Button { Content = "Revert", VerticalAlignment = VerticalAlignment.Center };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, $"Revert {mon.FriendlyName} to {mode}");
                    btn.Click += async (_, _) => { var r = await _c.ApplyModeAsync(mon, mode); if (!r.Applied) _c.Raise("Revert", r.Message, NoticeKind.Warning); };
                    Grid.SetColumn(btn, 1);
                    g.Children.Add(btn);
                }
            }
            HistoryList.Children.Add(g);
        }
    }
}

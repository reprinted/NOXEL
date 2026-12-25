// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Noxel.Core.Color;
using Noxel.Core.Display;
using Noxel.Core.Games;
using Noxel.Core.Infrastructure;
using Noxel.Core.Presets;
using Noxel.Windows.DisplayApi;
using Noxel.Windows.SystemIntegration;

namespace Noxel.App.Services;

/// <summary>Game profiles and the next/previous preset shortcuts.</summary>
public sealed partial class NoxelController
{
    /// <summary>The look from before the first game of a session, put back when that game closes.</summary>
    private sealed record GameRestorePoint(Guid? ActivePresetId, bool Modified, ColorSettings Color,
        Noxel.Core.Color.Lut.LutSelection? Lut, bool ColorEnabled, string? MonitorId, DisplayMode? Mode);

    private ForegroundWatcher? _foreground;
    private readonly GameSession _gameSession = new();
    private readonly SemaphoreSlim _gameGate = new(1, 1);
    private GameRestorePoint? _gameRestore;
    private Guid? _gamePresetApplied;

    public GameProfileSettings Games => Settings.GameProfiles;
    /// <summary>The program in front (process name without ".exe") while game profiles are watching, or null.</summary>
    public string? ForegroundProcess { get; private set; }
    /// <summary>The game whose preset is on right now, or null.</summary>
    public GameProfile? ActiveGame => _gameSession.Active;
    public bool GameWatcherRunning => _foreground?.IsRunning == true;
    public event Action? GameChanged;

    private void StartGameProfiles()
    {
        try
        {
            _foreground = new ForegroundWatcher(Host);
            _foreground.ForegroundChanged += (name, pid) => Ui.TryEnqueue(() => _ = OnForegroundAsync(name, pid));
            _foreground.ProcessExited += pid => Ui.TryEnqueue(() => _ = OnGameExitedAsync(pid));
            if (!StartupSteps.TryRun("game profiles", UpdateGameWatcher)) RetryLater("game profiles", UpdateGameWatcher);
        }
        catch (Exception ex) { Log.Error("Game profiles", ex); }
    }

    /// <summary>Starts or stops watching after the game profile settings changed (UI thread).</summary>
    public void UpdateGameWatcher()
    {
        if (_foreground is null) return;
        bool want = !SafeMode && Games.Enabled && Games.Profiles.Any(p => p.Enabled);
        if (want && !_foreground.IsRunning) _foreground.Start();
        else if (!want && _foreground.IsRunning)
        {
            _foreground.Stop();
            ForegroundProcess = null;
            // Turning game profiles off keeps the current look; it just stops switching from now on.
            _gameSession.Reset();
            _gameRestore = null;
            _gamePresetApplied = null;
        }
        GameChanged?.Invoke();
        UpdateTray();
    }

    public void SaveGameProfiles()
    {
        Settings.GameProfiles = Games.Sanitized();
        SaveSoon();
        UpdateGameWatcher();
    }

    private async Task OnForegroundAsync(string process, int pid)
    {
        ForegroundProcess = process;
        // A game Windows wouldn't let NOXEL wait on: notice it closed the next time something else comes to the front.
        if (_gameSession.Active is not null && _gameSession.ActivePid != pid && !ForegroundWatcher.IsAlive(_gameSession.ActivePid))
            await OnGameExitedAsync(_gameSession.ActivePid);
        await _gameGate.WaitAsync();
        try
        {
            var action = _gameSession.OnForeground(Games, process, pid);
            if (action.Kind != GameActionKind.Apply || action.Profile is not { } game) return;
            if (Presets.Find(game.PresetId) is not { } preset)
            {
                Raise(game.Name, $"{game.Name} is set to a preset that no longer exists. Pick another one in Presets › Game profiles.", NoticeKind.Warning, fromHotkey: true);
                _gameSession.Reset();
                return;
            }
            if (action.SaveRestorePoint) _gameRestore = CaptureRestorePoint();
            _foreground?.WatchExit(pid);
            if (Settings.ActivePresetId == preset.Id && !ActivePresetModified)
            {
                _gamePresetApplied = preset.Id;
            }
            else
            {
                Log.Info($"Game profiles: {game.Name} ({process}) is in front, applying \"{preset.Name}\".");
                bool ok = await ApplyPresetAsync(preset.Id, fromHotkey: true);
                _gamePresetApplied = ok ? preset.Id : null;
            }
            ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.PresetApplied, Summary = $"{game.Name} started: preset \"{preset.Name}\"." });
        }
        catch (Exception ex) { Log.Error("Game profile apply", ex); }
        finally
        {
            _gameGate.Release();
            GameChanged?.Invoke();
            UpdateTray();
        }
    }

    private async Task OnGameExitedAsync(int pid)
    {
        await _gameGate.WaitAsync();
        try
        {
            var game = _gameSession.Active;
            var action = _gameSession.OnExited(Games, pid);
            if (game is null || _gameSession.Active is not null) return;
            var restore = _gameRestore;
            var applied = _gamePresetApplied;
            _gameRestore = null;
            _gamePresetApplied = null;
            if (action.Kind != GameActionKind.Restore || restore is null) return;
            // You picked something else while playing: keep your choice.
            if (applied is null || Settings.ActivePresetId != applied || ActivePresetModified) return;
            await RestoreAfterGameAsync(restore, game.Name);
        }
        catch (Exception ex) { Log.Error("Game profile restore", ex); }
        finally
        {
            _gameGate.Release();
            GameChanged?.Invoke();
            UpdateTray();
        }
    }

    private GameRestorePoint CaptureRestorePoint()
    {
        var m = SelectedMonitor;
        return new GameRestorePoint(Settings.ActivePresetId, ActivePresetModified, Settings.WorkingColor, Settings.WorkingLut,
            Settings.ColorEnabled, m?.StableId, m?.Current);
    }

    private async Task RestoreAfterGameAsync(GameRestorePoint r, string gameName)
    {
        // Display first: the mode you were using seconds before the game started is known to work.
        if (r.MonitorId is not null && r.Mode is { } mode && DisplayService.Match(Monitors, r.MonitorId, fallbackToPrimary: false) is { } mon && mon.Current != mode)
        {
            var outcome = await Changes.ApplyAsync(mon, mode, GpuScaling.DontChange, confirm: false, note: $"{gameName} closed");
            if (!outcome.Kept) Log.Info($"Game profiles: display not restored ({outcome.Message}).");
        }
        Settings.WorkingColor = WithoutBlocked(r.Color);
        Settings.WorkingLut = r.Lut;
        Settings.ColorEnabled = r.ColorEnabled && ColorBlockedReason is null;
        if (Settings.ColorEnabled) ApplyLook(Settings.WorkingColor); else LookOff();
        Settings.ActivePresetId = r.ActivePresetId;
        ActivePresetModified = r.Modified;
        ColorChanged?.Invoke();
        SaveSoon();
        UpdateTray();
        Raise(gameName, $"{gameName} closed, so your previous look is back.", NoticeKind.Info, quietWhenHidden: true);
        ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.PresetApplied, Summary = $"{gameName} closed: previous look restored." });
    }

    /// <summary>Programs with a window that could be added as a game, newest first (UI thread; takes a moment).</summary>
    public static IReadOnlyList<(string Process, string Title)> RunningApps()
    {
        var list = new List<(string, string)>();
        foreach (var p in System.Diagnostics.Process.GetProcesses())
        {
            try
            {
                using (p)
                {
                    if (p.Id == Environment.ProcessId || p.MainWindowHandle == IntPtr.Zero) continue;
                    var name = p.ProcessName;
                    if (GameProcess.IsSystem(name)) continue;
                    var title = string.IsNullOrWhiteSpace(p.MainWindowTitle) ? GameProcess.FriendlyName(name) : p.MainWindowTitle.Trim();
                    list.Add((GameProcess.Normalize(name), title));
                }
            }
            catch { }
        }
        return list.DistinctBy(x => x.Item1).OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ======================= Next / previous preset =======================

    /// <summary>The order the next/previous shortcuts walk through: favorites when there are two or more, else all presets.</summary>
    public IReadOnlyList<Guid> CycleOrder()
    {
        var favs = Presets.Favorites.Select(p => p.Id).ToList();
        return favs.Count >= 2 ? favs : Presets.All.Select(p => p.Id).ToList();
    }

    public async Task StepPresetAsync(int step, bool fromHotkey = false)
    {
        var next = PresetCycle.Step(CycleOrder(), Settings.ActivePresetId, step);
        if (next is null) { Raise("Presets", "There are no presets to switch between.", NoticeKind.Warning, fromHotkey); return; }
        await ApplyPresetAsync(next.Value, fromHotkey);
    }

    // ======================= Preset shortcuts on the desktop =======================

    public const string PresetSwitch = "--preset=";

    /// <summary>The preset id in "--preset=&lt;id&gt;" (or null).</summary>
    public static Guid? PresetFromArgs(IEnumerable<string> args)
    {
        var a = args.FirstOrDefault(x => x.StartsWith(PresetSwitch, StringComparison.OrdinalIgnoreCase));
        return a is not null && Guid.TryParse(a[PresetSwitch.Length..].Trim('"'), out var id) ? id : null;
    }

    /// <summary>Puts a shortcut on the desktop that applies the preset (starting NOXEL in the tray if needed).</summary>
    public string? CreatePresetShortcut(Preset p)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return "NOXEL couldn't find its own program file.";
        var safe = string.Concat(p.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch)).Trim();
        if (safe.Length == 0) safe = "Preset";
        var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), $"NOXEL - {safe}.lnk");
        return ShellShortcut.Create(link, exe, PresetSwitch + p.Id.ToString("D"), $"NOXEL: apply the preset \"{p.Name}\"",
            Path.Combine(AppContext.BaseDirectory, "Assets", "noxel.ico"));
    }
}

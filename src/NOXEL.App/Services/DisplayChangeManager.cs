// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

using Microsoft.UI.Dispatching;
using Noxel.Core.Display;
using Noxel.Core.Infrastructure;
using Noxel.Core.Settings;
using Noxel.Windows.DisplayApi;
using Noxel.Windows.NativeInterop;

namespace Noxel.App.Services;

public enum ChangeDecision { Keep, Revert, Timeout }

public sealed class PendingDisplayChange
{
    public required MonitorInfo Monitor { get; init; }
    public required DisplayMode NewMode { get; init; }
    public required DisplayMode OldMode { get; init; }
    public required DEVMODE Previous { get; init; }
    public GpuScaling Scaling { get; init; }
    public int SecondsLeft { get; set; }
    public string? Note { get; init; }
    internal TaskCompletionSource<ChangeDecision> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public event Action? Tick;
    internal void RaiseTick() => Tick?.Invoke();
}

public sealed record DisplayOutcome(bool Applied, bool Kept, string Message);

/// <summary>Journal of an unconfirmed display change (the registry still holds the previous mode).</summary>
public sealed class DisplayJournal
{
    public string DeviceName { get; set; } = "";
    public string MonitorId { get; set; } = "";
    public DateTimeOffset Written { get; set; } = DateTimeOffset.Now;
}

/// <summary>
/// Safe display changes: validate (CDS_TEST) → capture previous mode → apply dynamically (not saved) →
/// verify → ask "Keep these display settings?" with an auto-revert countdown → persist only on Keep.
/// Unconfirmed modes are never written to the registry, and a journal lets the next launch restore the
/// saved mode if NOXEL is killed mid-countdown.
/// </summary>
public sealed class DisplayChangeManager
{
    private readonly DisplayService _display;
    private readonly SettingsStore _settings;
    private readonly DispatcherQueue _ui;
    private DispatcherQueueTimer? _timer;

    public PendingDisplayChange? Pending { get; private set; }
    public event Action<PendingDisplayChange>? PendingStarted;
    public event Action<PendingDisplayChange, ChangeDecision>? PendingEnded;

    public static string JournalPath => Path.Combine(AppPaths.Root, "recovery-display.json");
    /// <summary>Left by the watchdog when it restored a mode itself, so a late "Keep" can't persist that change.</summary>
    public static string WatchdogRevertedPath => Path.Combine(AppPaths.Root, "recovery-display.reverted");
    public const string WatchdogSwitch = "--display-watchdog";
    /// <summary>Extra time after the countdown before the watchdog acts on an unresponsive NOXEL.</summary>
    private const int WatchdogGraceSeconds = 20;

    public DisplayChangeManager(DisplayService display, SettingsStore settings, DispatcherQueue ui)
    {
        _display = display; _settings = settings; _ui = ui;
    }

    /// <summary>Restores the saved mode if a previous session died while a change was unconfirmed.</summary>
    public static string? RecoverFromCrash(DisplayService display)
    {
        if (!File.Exists(JournalPath)) return null;
        try
        {
            var j = JsonFile.LoadOrDefault(JournalPath, () => new DisplayJournal());
            if (!string.IsNullOrEmpty(j.DeviceName))
            {
                int r = display.RestoreRegistryMode(j.DeviceName);
                Log.Warn($"Display journal found; restored registry mode on {j.DeviceName}: {r}");
                ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.DisplayRecovered, MonitorId = j.MonitorId, Monitor = j.DeviceName,
                    Summary = "Restored the saved display mode after NOXEL closed during a change." });
                return r == DisplayConst.DISP_CHANGE_SUCCESSFUL ? "NOXEL closed before a display change was confirmed, so your previous display mode was restored." : null;
            }
        }
        catch (Exception ex) { Log.Error("Display recovery", ex); }
        finally { try { File.Delete(JournalPath); } catch { } }
        return null;
    }

    public bool IsKnownGood(MonitorInfo m, DisplayMode mode) =>
        _settings.Current.KnownGoodModes.Contains(AppSettings.ModeKey(m.StableId, mode)) ||
        (m.NativeMode is { } n && n == mode) || m.Current == mode;

    /// <summary>
    /// Applies a mode. When <paramref name="confirm"/> is false the mode is applied and saved immediately
    /// (used for modes the user already confirmed once). Otherwise the confirmation flow runs.
    /// </summary>
    public async Task<DisplayOutcome> ApplyAsync(MonitorInfo m, DisplayMode mode, GpuScaling scaling, bool confirm, string? note = null)
    {
        if (!m.IsActive || string.IsNullOrEmpty(m.DeviceName))
            return new(false, false, $"{m.FriendlyName} isn't part of the desktop. Enable it in Windows display settings first.");
        if (!m.Supports(mode))
            return new(false, false, $"{mode} isn't a mode your driver exposes for {m.FriendlyName}.");
        if (Pending is not null)
            await ResolveAsync(ChangeDecision.Revert);

        var prev = _display.GetCurrentDevMode(m.DeviceName);
        if (prev is null) return new(false, false, "The monitor is no longer available.");
        var oldMode = new DisplayMode((int)prev.Value.dmPelsWidth, (int)prev.Value.dmPelsHeight, (int)prev.Value.dmDisplayFrequency);
        if (oldMode == mode && scaling == GpuScaling.DontChange) return new(true, true, $"{m.FriendlyName} is already at {mode}.");

        var test = _display.Test(m.DeviceName, mode, scaling);
        if (!test.Success) return new(false, false, test.Message);

        if (!confirm)
        {
            var direct = _display.Apply(m.DeviceName, mode, scaling, persist: true);
            return new(direct.Success, direct.Success, direct.Success ? $"{m.FriendlyName}: {direct.Actual}. {Trim(direct.Message)}" : direct.Message);
        }

        try { JsonFile.Save(JournalPath, new DisplayJournal { DeviceName = m.DeviceName, MonitorId = m.StableId }); }
        catch (Exception ex) { Log.Error("Display journal", ex); }
        try { File.Delete(WatchdogRevertedPath); } catch { }
        StartWatchdog(Math.Clamp(_settings.Current.ConfirmSeconds, 5, 60) + WatchdogGraceSeconds);

        var applied = _display.Apply(m.DeviceName, mode, scaling, persist: false);
        if (!applied.Success)
        {
            if (applied.Actual is not null) _display.Restore(m.DeviceName, prev.Value);
            DeleteJournal();
            return new(false, false, applied.Message);
        }

        var pending = new PendingDisplayChange
        {
            Monitor = m, NewMode = applied.Actual ?? mode, OldMode = oldMode, Previous = prev.Value, Scaling = scaling,
            SecondsLeft = Math.Clamp(_settings.Current.ConfirmSeconds, 5, 60),
            Note = applied.Message.StartsWith("Applied, but") ? applied.Message : note,
        };
        Pending = pending;
        StartTimer();
        PendingStarted?.Invoke(pending);
        var decision = await pending.Decision.Task;
        return decision == ChangeDecision.Keep
            ? new(true, true, $"Kept {pending.NewMode} on {m.FriendlyName}.")
            : new(false, false, decision == ChangeDecision.Timeout ? "No confirmation, so the previous display mode was restored." : "Reverted to the previous display mode.");
    }

    /// <summary>Completes the pending change. Keep persists it; Revert/Timeout restore the captured mode.</summary>
    public Task ResolveAsync(ChangeDecision decision)
    {
        var p = Pending;
        if (p is null) return Task.CompletedTask;
        Pending = null;
        _timer?.Stop();
        if (decision == ChangeDecision.Keep && File.Exists(WatchdogRevertedPath))
        {
            // NOXEL stopped responding during the countdown and the watchdog already put the old mode back.
            decision = ChangeDecision.Timeout;
            Log.Warn("Keep arrived after the watchdog restored the previous mode; treated as reverted.");
        }
        try { File.Delete(WatchdogRevertedPath); } catch { }
        if (decision == ChangeDecision.Keep)
        {
            var r = _display.Persist(p.Monitor.DeviceName, p.NewMode, p.Scaling);
            if (!r.Success) Log.Warn("Persist failed: " + r.Message);
            var key = AppSettings.ModeKey(p.Monitor.StableId, p.NewMode);
            var s = _settings.Current;
            s.KnownGoodModes.Remove(key);
            s.KnownGoodModes.Add(key);
            if (s.KnownGoodModes.Count > 200) s.KnownGoodModes.RemoveAt(0);
            TrySave();
        }
        else
        {
            var r = _display.Restore(p.Monitor.DeviceName, p.Previous);
            if (!r.Success) Log.Error("Revert failed: " + r.Message);
        }
        DeleteJournal();
        ConfigHistory.Shared.Add(new HistoryEntry
        {
            Kind = decision == ChangeDecision.Keep ? HistoryKind.DisplayKept : HistoryKind.DisplayReverted,
            MonitorId = p.Monitor.StableId, Monitor = p.Monitor.FriendlyName, Before = p.OldMode.ToString(), After = p.NewMode.ToString(),
            Summary = decision == ChangeDecision.Keep ? $"{p.Monitor.FriendlyName}: kept {p.NewMode} (was {p.OldMode})."
                : $"{p.Monitor.FriendlyName}: {p.NewMode} was not kept; back to {p.OldMode}.",
        });
        PendingEnded?.Invoke(p, decision);
        p.Decision.TrySetResult(decision);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Emergency reset: reverts an unconfirmed change immediately. Safe to call from any thread (the UI may be stuck);
    /// UI notifications are posted to the UI thread.
    /// </summary>
    public bool EmergencyRevert()
    {
        var p = Pending;
        if (p is null) return false;
        Pending = null;
        var r = _display.Restore(p.Monitor.DeviceName, p.Previous);
        if (!r.Success) Log.Error("Emergency revert failed: " + r.Message);
        DeleteJournal();
        _ui.TryEnqueue(() =>
        {
            _timer?.Stop();
            PendingEnded?.Invoke(p, ChangeDecision.Revert);
            p.Decision.TrySetResult(ChangeDecision.Revert);
        });
        return true;
    }

    /// <summary>
    /// Starts a small watchdog process for the countdown. If NOXEL exits or stops answering past the deadline while
    /// the change is still unconfirmed, it restores the saved mode on its own. It ends as soon as the journal is gone.
    /// </summary>
    private static void StartWatchdog(int deadlineSeconds)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(deadlineSeconds).ToUnixTimeMilliseconds();
            var psi = new System.Diagnostics.ProcessStartInfo(exe, $"{WatchdogSwitch} --pid {Environment.ProcessId} --deadline {deadline}")
            { UseShellExecute = false, CreateNoWindow = true };
            if (Environment.GetEnvironmentVariable("NOXEL_TEST_DATA_DIR") is { Length: > 0 } t) psi.Environment["NOXEL_TEST_DATA_DIR"] = t;
            System.Diagnostics.Process.Start(psi)?.Dispose();
        }
        catch (Exception ex) { Log.Error("Display watchdog start", ex); }   // the journal still covers the next launch
    }

    /// <summary>The watchdog process (no UI, no instance lock). Returns when the change is resolved or restored.</summary>
    public static int RunWatchdog(string[] args)
    {
        int pid = 0; long deadline = 0;
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--pid") int.TryParse(args[i + 1], out pid);
            if (args[i] == "--deadline") long.TryParse(args[i + 1], out deadline);
        }
        if (pid <= 0 || deadline <= 0) return 2;
        System.Diagnostics.Process? parent = null;
        try { parent = System.Diagnostics.Process.GetProcessById(pid); } catch { }
        var hardStop = DateTimeOffset.UtcNow.AddMinutes(5);
        while (DateTimeOffset.UtcNow < hardStop)
        {
            if (!File.Exists(JournalPath)) return 0;                         // resolved normally
            bool parentGone = parent is null || parent.HasExited;
            bool late = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() > deadline;
            if (parentGone || late)
            {
                var j = JsonFile.LoadOrDefault(JournalPath, () => new DisplayJournal());
                if (!string.IsNullOrEmpty(j.DeviceName))
                {
                    int r = new DisplayService().RestoreRegistryMode(j.DeviceName);
                    try { File.WriteAllText(WatchdogRevertedPath, DateTimeOffset.Now.ToString("o")); } catch { }
                    Log.Warn($"Display watchdog: NOXEL {(parentGone ? "exited" : "stopped answering")} during a change; restoring the saved mode on {j.DeviceName} returned {r}");
                    var what = parentGone ? "NOXEL closed during a display change" : "NOXEL stopped responding during a display change";
                    ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.DisplayRecovered, MonitorId = j.MonitorId, Monitor = j.DeviceName,
                        Summary = r == 0 ? $"{what}; the previous mode was restored."
                                         : $"{what}; Windows refused to restore the previous mode (code {r}). Use the emergency reset or Windows display settings." });
                }
                try { File.Delete(JournalPath); } catch { }
                return 0;
            }
            Thread.Sleep(250);
        }
        return 0;
    }

    private void StartTimer()
    {
        _timer ??= CreateTimer();
        _timer.Start();
    }

    private DispatcherQueueTimer CreateTimer()
    {
        var t = _ui.CreateTimer();
        t.Interval = TimeSpan.FromSeconds(1);
        t.IsRepeating = true;
        t.Tick += (_, _) =>
        {
            var p = Pending;
            if (p is null) { t.Stop(); return; }
            p.SecondsLeft--;
            p.RaiseTick();
            if (p.SecondsLeft <= 0) _ = ResolveAsync(ChangeDecision.Timeout);
        };
        return t;
    }

    /// <summary>On exit: an unconfirmed change is reverted.</summary>
    public void RevertPendingOnExit()
    {
        if (Pending is not null) ResolveAsync(ChangeDecision.Revert);
    }

    private void TrySave() { try { _settings.Save(); } catch { } }
    private static void DeleteJournal() { try { File.Delete(JournalPath); } catch { } }
    private static string Trim(string s) => s == "Applied." ? "" : s;
}

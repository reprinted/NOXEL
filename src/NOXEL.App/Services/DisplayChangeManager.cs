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
    /// <summary>Layout before a "keep aspect ratio" change (that scaling lives in the display configuration, not the mode).</summary>
    internal Noxel.Windows.DisplayApi.DisplayTopology.Snapshot? LayoutBefore { get; init; }
    public int SecondsLeft { get; set; }
    public string? Note { get; init; }
    /// <summary>
    /// Set by an in-window prompt (a ContentDialog in NOXEL's window). Changing the mode back while it was open and
    /// hiding it afterwards crashed WinUI (0xC000027B), so every revert closes it first: see <see cref="ClosePromptAsync"/>.
    /// </summary>
    public bool PromptClosesFirst { get; set; }
    /// <summary>Asks the in-window prompt to close. Raised from any thread.</summary>
    public event Action? CloseRequested;
    /// <summary>Completed by the in-window prompt once it has closed.</summary>
    public TaskCompletionSource PromptClosed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>The longest a revert waits for the prompt. Getting the old mode back matters more than the crash risk.</summary>
    internal static readonly TimeSpan PromptCloseWait = TimeSpan.FromMilliseconds(1500);

    private bool NeedsPromptClosed => PromptClosesFirst && !PromptClosed.Task.IsCompleted;

    private void RequestClose()
    {
        try { CloseRequested?.Invoke(); }
        catch (Exception ex) { Log.Error("Closing the display prompt", ex); }   // never blocks the revert
    }

    /// <summary>On the UI thread: closes the prompt and waits for it (at most <see cref="PromptCloseWait"/>). Never throws.</summary>
    internal async Task ClosePromptAsync()
    {
        if (!NeedsPromptClosed) return;
        RequestClose();
        await Task.WhenAny(PromptClosed.Task, Task.Delay(PromptCloseWait));
    }

    /// <summary>Off the UI thread (emergency reset): the same, blocking. Never throws.</summary>
    internal void ClosePromptBlocking()
    {
        if (!NeedsPromptClosed) return;
        RequestClose();
        try { PromptClosed.Task.Wait(PromptCloseWait); } catch { }
    }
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

    private PendingDisplayChange? _pending;
    /// <summary>The unconfirmed change. Resolving claims it atomically (<see cref="Take"/>), so a timeout, a button and an
    /// emergency reset arriving together restore and record it only once.</summary>
    public PendingDisplayChange? Pending { get => Volatile.Read(ref _pending); private set => Volatile.Write(ref _pending, value); }
    private PendingDisplayChange? Take() => Interlocked.Exchange(ref _pending, null);
    /// <summary>Claims <paramref name="expected"/> only if it is still the pending change (a stale timer or prompt can't touch a newer one).</summary>
    private bool TryTake(PendingDisplayChange expected) => ReferenceEquals(Interlocked.CompareExchange(ref _pending, null, expected), expected);
    public event Action<PendingDisplayChange>? PendingStarted;
    public event Action<PendingDisplayChange, ChangeDecision>? PendingEnded;

    public static string JournalPath => Path.Combine(AppPaths.Root, "recovery-display.json");
    /// <summary>Left by the watchdog when it restored a mode itself, so a late "Keep" can't persist that change.</summary>
    public static string WatchdogRevertedPath => Path.Combine(AppPaths.Root, "recovery-display.reverted");
    public const string WatchdogSwitch = "--display-watchdog";
    /// <summary>Extra time after the countdown before the watchdog acts on an unresponsive NOXEL.</summary>
    internal const int WatchdogGraceSeconds = 20;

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

        // Keep-aspect scaling changes the display configuration too, so it always goes through the confirmation.
        if (scaling == GpuScaling.KeepAspect) confirm = true;
        if (!confirm)
        {
            var direct = _display.Apply(m.DeviceName, mode, scaling, persist: true);
            return new(direct.Success, direct.Success, direct.Success ? $"{m.FriendlyName}: {direct.Actual}. {Trim(direct.Message)}" : direct.Message);
        }

        try { JsonFile.Save(JournalPath, new DisplayJournal { DeviceName = m.DeviceName, MonitorId = m.StableId }); }
        catch (Exception ex) { Log.Error("Display journal", ex); }
        try { File.Delete(WatchdogRevertedPath); } catch { }
        StartWatchdog(Math.Clamp(_settings.Current.ConfirmSeconds, 5, 60) + WatchdogGraceSeconds);

        Noxel.Windows.DisplayApi.DisplayTopology.Snapshot? layoutBefore = null;
        if (scaling == GpuScaling.KeepAspect)
        {
            // The layout (with its scaling) is journaled like a Monitor Control change and watched the same way.
            try
            {
                layoutBefore = Noxel.Windows.DisplayApi.DisplayTopology.Capture();
                Directory.CreateDirectory(Path.GetDirectoryName(MonitorControlService.PendingLayoutFile)!);
                File.WriteAllBytes(MonitorControlService.PendingLayoutFile, layoutBefore.ToBytes());
            }
            catch (Exception ex) { DeleteJournal(); return new(false, false, "NOXEL couldn't save a recovery copy of the display layout, so it changed nothing: " + ex.Message); }
            StartWatchdog(Math.Clamp(_settings.Current.ConfirmSeconds, 5, 60) + WatchdogGraceSeconds, journal: "layout");
        }

        var applied = _display.Apply(m.DeviceName, mode, scaling, persist: false);
        if (applied.Success && layoutBefore is not null)
        {
            var sc = Noxel.Windows.DisplayApi.DisplayTopology.SetScaling(m, Noxel.Windows.DisplayApi.DisplayTopology.ScalingKeepAspect, save: false);
            if (!sc.Success) applied = new DisplayChangeResult(false, sc.Message.Replace("set the scaling", "keep the aspect ratio") + " The previous mode was restored.", applied.Actual);
        }
        if (!applied.Success)
        {
            if (applied.Actual is not null) _display.Restore(m.DeviceName, prev.Value);
            if (layoutBefore is not null) { Noxel.Windows.DisplayApi.DisplayTopology.Restore(layoutBefore); DeleteLayoutJournal(); }
            DeleteJournal();
            return new(false, false, applied.Message);
        }

        var pending = new PendingDisplayChange
        {
            Monitor = m, NewMode = applied.Actual ?? mode, OldMode = oldMode, Previous = prev.Value, Scaling = scaling, LayoutBefore = layoutBefore,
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
    /// <param name="closePrompt">False only on exit: the window is going away and the restore must run before this returns.</param>
    /// <param name="expected">When given, only that change is resolved; if another one is pending by now, nothing happens.</param>
    public async Task ResolveAsync(ChangeDecision decision, bool closePrompt = true, PendingDisplayChange? expected = null)
    {
        PendingDisplayChange? p;
        if (expected is null) p = Take();
        else p = TryTake(expected) ? expected : null;
        if (p is null) return;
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
            if (p.LayoutBefore is not null)
            {
                // Saving the mode can reset the configuration scaling, so it is set again and saved.
                var sc = Noxel.Windows.DisplayApi.DisplayTopology.SetScaling(p.Monitor, Noxel.Windows.DisplayApi.DisplayTopology.ScalingKeepAspect, save: true);
                if (!sc.Success) Log.Warn("Keep-aspect save failed: " + sc.Message);
                DeleteLayoutJournal();
            }
            var key = AppSettings.ModeKey(p.Monitor.StableId, p.NewMode);
            var s = _settings.Current;
            s.KnownGoodModes.Remove(key);
            s.KnownGoodModes.Add(key);
            if (s.KnownGoodModes.Count > 200) s.KnownGoodModes.RemoveAt(0);
            TrySave();
        }
        else
        {
            if (closePrompt) await p.ClosePromptAsync();
            var r = _display.Restore(p.Monitor.DeviceName, p.Previous);
            if (!r.Success) Log.Error("Revert failed: " + r.Message);
            RestoreLayout(p);
        }
        DeleteJournal();
        ConfigHistory.Shared.Add(new HistoryEntry
        {
            Kind = decision == ChangeDecision.Keep ? HistoryKind.DisplayKept : HistoryKind.DisplayReverted,
            MonitorId = p.Monitor.StableId, Monitor = p.Monitor.FriendlyName, Before = p.OldMode.ToString(), After = p.NewMode.ToString(),
            Summary = p.NewMode == p.OldMode && p.Scaling != GpuScaling.DontChange
                ? (decision == ChangeDecision.Keep ? $"{p.Monitor.FriendlyName}: kept {ScalingText(p.Scaling)} scaling at {p.NewMode}."
                                                   : $"{p.Monitor.FriendlyName}: {ScalingText(p.Scaling)} scaling at {p.NewMode} was not kept; previous scaling restored.")
                : decision == ChangeDecision.Keep ? $"{p.Monitor.FriendlyName}: kept {p.NewMode} (was {p.OldMode})."
                : $"{p.Monitor.FriendlyName}: {p.NewMode} was not kept; back to {p.OldMode}.",
        });
        PendingEnded?.Invoke(p, decision);
        p.Decision.TrySetResult(decision);
    }

    private static void RestoreLayout(PendingDisplayChange p)
    {
        if (p.LayoutBefore is null) return;
        var r = Noxel.Windows.DisplayApi.DisplayTopology.Restore(p.LayoutBefore);
        if (r.Success) DeleteLayoutJournal(); else Log.Error("Layout revert failed: " + r.Message);
    }

    private static string ScalingText(GpuScaling s) => s switch
    {
        GpuScaling.KeepAspect => "keep-aspect-ratio",
        GpuScaling.Stretch => "stretch",
        GpuScaling.Center => "centered",
        _ => "default",
    };

    private static void DeleteLayoutJournal() { try { File.Delete(MonitorControlService.PendingLayoutFile); } catch { } }

    /// <summary>
    /// Emergency reset: reverts an unconfirmed change immediately. Safe to call from any thread (the UI may be stuck);
    /// UI notifications are posted to the UI thread.
    /// </summary>
    public bool EmergencyRevert()
    {
        var p = Take();
        if (p is null) return false;
        // Close an in-window prompt first (bounded wait; see PromptClosesFirst). On the UI thread it can't close while
        // we block it, so the restore goes ahead directly.
        if (!_ui.HasThreadAccess) p.ClosePromptBlocking();
        var r = _display.Restore(p.Monitor.DeviceName, p.Previous);
        if (!r.Success) Log.Error("Emergency revert failed: " + r.Message);
        RestoreLayout(p);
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
    /// <param name="journal">Which pending change to guard: "mode" (display mode), "layout" (desktop layout) or "hdr".</param>
    internal static void StartWatchdog(int deadlineSeconds, string journal = "mode")
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is null) return;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(deadlineSeconds).ToUnixTimeMilliseconds();
            var psi = new System.Diagnostics.ProcessStartInfo(exe, $"{WatchdogSwitch} --pid {Environment.ProcessId} --deadline {deadline}{(journal == "mode" ? "" : " --journal " + journal)}")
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
        int ji = Array.IndexOf(args, "--journal");
        switch (ji >= 0 && ji + 1 < args.Length ? args[ji + 1] : "mode")
        {
            case "layout": return RunJournalWatchdog(pid, deadline, MonitorControlService.PendingLayoutFile, MonitorControlService.RecoverPendingLayout, "display layout");
            case "hdr": return RunJournalWatchdog(pid, deadline, HdrService.JournalPath, HdrService.RecoverPending, "HDR");
            case "mode": break;
            default: return 2;
        }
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

    /// <summary>
    /// Watchdog for journaled changes other than display modes (desktop layout, HDR): if NOXEL exits or misses the
    /// deadline while the journal still exists, the recorded state is put back. Ends as soon as the journal is gone.
    /// </summary>
    private static int RunJournalWatchdog(int pid, long deadline, string journal, Func<MonitorControlResult?> recover, string what)
    {
        System.Diagnostics.Process? parent = null;
        try { parent = System.Diagnostics.Process.GetProcessById(pid); } catch { }
        var hardStop = DateTimeOffset.UtcNow.AddMinutes(5);
        while (DateTimeOffset.UtcNow < hardStop)
        {
            if (!File.Exists(journal)) return 0;      // kept or undone normally
            bool parentGone = parent is null || parent.HasExited;
            if (parentGone || DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() > deadline)
            {
                var r = recover();
                if (r is not null)
                {
                    Log.Warn($"Watchdog: NOXEL {(parentGone ? "exited" : "stopped answering")} during a {what} change: {r.Message}");
                    var why = parentGone ? $"NOXEL closed during a {what} change" : $"NOXEL stopped responding during a {what} change";
                    ConfigHistory.Shared.Add(new HistoryEntry { Kind = HistoryKind.DisplayRecovered,
                        Summary = r.Success ? $"{why}; the previous {what} was restored." : $"{why}; restoring the previous {what} failed: {r.Message}" });
                }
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
            if (p.SecondsLeft <= 0) _ = ResolveAsync(ChangeDecision.Timeout, expected: p);
        };
        return t;
    }

    /// <summary>On exit: an unconfirmed change is reverted.</summary>
    public void RevertPendingOnExit()
    {
        if (Pending is not null) _ = ResolveAsync(ChangeDecision.Revert, closePrompt: false);   // completes synchronously
    }

    private void TrySave() { try { _settings.Save(); } catch { } }
    private static void DeleteJournal() { try { File.Delete(JournalPath); } catch { } }
    private static string Trim(string s) => s == "Applied." ? "" : s;
}

// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Windows.SystemIntegration;

/// <summary>
/// One NOXEL per user session. A second launch signals the first (which brings its window forward) and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\NOXEL.SingleInstance.7f3c2a91";
    private const string EventName = @"Local\NOXEL.Activate.7f3c2a91";
    private const string EmergencyEventName = @"Local\NOXEL.EmergencyReset.7f3c2a91";
    private const string PresetEventName = @"Local\NOXEL.ApplyPreset.7f3c2a91";
    // Set by NOXEL-Setup.exe (installer/NOXEL.iss) when someone runs Setup while NOXEL is open: NOXEL exits cleanly.
    private const string ExitEventName = @"Local\NOXEL.Exit.7f3c2a91";
    private EventWaitHandle? _exit;
    private RegisteredWaitHandle? _exitWait;
    private EventWaitHandle? _preset;
    private RegisteredWaitHandle? _presetWait;
    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _activate;
    private EventWaitHandle? _emergency;
    private RegisteredWaitHandle? _wait, _emergencyWait;
    private readonly string _scope;

    public bool IsFirst { get; }

    /// <param name="scope">Empty for normal use. Isolated test copies (NOXEL_TEST_DATA_DIR) pass a scope so they can
    /// run next to a real NOXEL; the installer only waits for the unscoped name.</param>
    public SingleInstance(string scope = "")
    {
        _scope = scope;
        _mutex = new Mutex(true, MutexName + scope, out bool created);
        IsFirst = created;
        if (!created)
        {
            try { _mutex.WaitOne(0); } catch (AbandonedMutexException) { IsFirst = true; } // previous instance crashed
        }
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName + scope);
    }

    /// <summary>Called by a second instance.</summary>
    public void SignalFirstInstance() => _activate?.Set();

    /// <summary>Called by the first instance; the callback runs on a thread-pool thread.</summary>
    public void ListenForActivation(Action onActivate)
    {
        if (_activate is null) return;
        _wait = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>
    /// The running NOXEL listens for an emergency reset request (from "NOXEL.exe --emergency-reset", e.g. a desktop
    /// shortcut). The callback runs on a thread-pool thread, so it works even when the window is unresponsive.
    /// </summary>
    public void ListenForEmergencyReset(Action onReset)
    {
        _emergency ??= new EventWaitHandle(false, EventResetMode.AutoReset, EmergencyEventName + _scope);
        _emergencyWait = ThreadPool.RegisterWaitForSingleObject(_emergency, (_, _) => onReset(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Asks a running NOXEL to do an emergency reset. False when no NOXEL is listening.</summary>
    public static bool SignalEmergencyReset(string scope = "")
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(EmergencyEventName + scope, out var e)) return false;
            using (e) e.Set();
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// The running NOXEL listens for Setup asking it to close (restoring colours and saving first), so installing
    /// over a running copy needs no trip to the tray icon. The callback runs on a thread-pool thread.
    /// </summary>
    public void ListenForExitRequest(Action onExit)
    {
        _exit ??= new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName + _scope);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exit, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    private static string PresetRequestFile => Path.Combine(Noxel.Core.Infrastructure.AppPaths.Root, "preset-request.txt");

    /// <summary>
    /// The running NOXEL listens for "NOXEL.exe --preset=&lt;id&gt;" (a preset's desktop shortcut). The second launch writes
    /// the id to a small file in NOXEL's data folder and signals; the callback runs on a thread-pool thread.
    /// </summary>
    public void ListenForPresetRequest(Action<Guid> onPreset)
    {
        _preset ??= new EventWaitHandle(false, EventResetMode.AutoReset, PresetEventName + _scope);
        _presetWait = ThreadPool.RegisterWaitForSingleObject(_preset, (_, _) =>
        {
            try
            {
                var text = File.ReadAllText(PresetRequestFile).Trim();
                File.Delete(PresetRequestFile);
                if (Guid.TryParse(text, out var id)) onPreset(id);
            }
            catch { }
        }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Asks the running NOXEL to apply a preset. False when no NOXEL is listening.</summary>
    public static bool SignalPreset(Guid id, string scope = "")
    {
        try
        {
            if (!EventWaitHandle.TryOpenExisting(PresetEventName + scope, out var e)) return false;
            Directory.CreateDirectory(Noxel.Core.Infrastructure.AppPaths.Root);
            File.WriteAllText(PresetRequestFile, id.ToString("D"));
            using (e) e.Set();
            return true;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        _exitWait?.Unregister(null);
        _exit?.Dispose();
        _presetWait?.Unregister(null);
        _preset?.Dispose();
        _wait?.Unregister(null);
        _emergencyWait?.Unregister(null);
        _emergency?.Dispose();
        _activate?.Dispose();
        if (IsFirst) { try { _mutex.ReleaseMutex(); } catch { } }
        _mutex.Dispose();
    }
}

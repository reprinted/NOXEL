// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Infrastructure;

/// <summary>
/// Startup work that waits on NOXEL's native host thread (tray icon, hotkeys, Windows' color effect). Right after
/// Windows starts, the taskbar and the desktop compositor can keep that thread busy for many seconds, so a step that
/// times out is put off and retried instead of stopping NOXEL from opening ("Native host did not respond").
/// Any other error still counts as a real failure. Kept here (not in the app) so it can be tested.
/// </summary>
public static class StartupSteps
{
    /// <summary>Runs a step; false (logged) when it timed out and should be retried later.</summary>
    public static bool TryRun(string name, Action step)
    {
        try { step(); return true; }
        catch (TimeoutException ex)
        {
            Log.Info($"Startup: {name} put off, Windows is still busy ({ex.Message})");
            return false;
        }
    }

    /// <summary>Runs a step that returns a value; <paramref name="ifTimedOut"/> when it timed out.</summary>
    public static T TryRun<T>(string name, Func<T> step, T ifTimedOut, out bool timedOut)
    {
        try { var v = step(); timedOut = false; return v; }
        catch (TimeoutException ex)
        {
            Log.Info($"Startup: {name} put off, Windows is still busy ({ex.Message})");
            timedOut = true;
            return ifTimedOut;
        }
    }

    /// <summary>Waits between retries of a put-off step: quick at first, then every 10 s, for about three minutes.</summary>
    public static IReadOnlyList<TimeSpan> RetryDelays { get; } =
        new[] { 2, 3, 5, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10, 10 }
            .Select(s => TimeSpan.FromSeconds(s)).ToArray();

    /// <summary>The message shown in Color Studio when Windows' color effect didn't answer in time.</summary>
    public const string ColorEffectBusy =
        "Windows' full-screen color effect didn't answer while NOXEL was starting, which can happen right after Windows starts. NOXEL will try again by itself, or press Retry.";
}

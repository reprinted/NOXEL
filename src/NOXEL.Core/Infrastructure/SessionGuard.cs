// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 reprinted

namespace Noxel.Core.Infrastructure;

/// <summary>
/// Detects sessions that ended without a clean exit (crash, kill, power loss). A small marker file exists while
/// NOXEL runs and is removed on a clean exit. Two unclean ends within 10 minutes start the next session in
/// safe mode: nothing is re-applied automatically (look on startup), so a setting that crashes NOXEL can't loop.
/// No background work: one small file write at start and one delete at exit.
/// </summary>
public sealed class SessionGuard
{
    private sealed class Marker
    {
        public int Pid { get; set; }
        public DateTimeOffset Started { get; set; }
        /// <summary>Recent unclean ends (newest last), kept to decide on safe mode.</summary>
        public List<DateTimeOffset> Crashes { get; set; } = new();
    }

    private readonly string _path;
    public bool PreviousEndedUnclean { get; private set; }
    public bool SafeMode { get; private set; }

    public SessionGuard(string path) { _path = path; }

    /// <param name="forceSafeMode">--safe-mode on the command line.</param>
    public void Begin(bool forceSafeMode)
    {
        var crashes = new List<DateTimeOffset>();
        if (File.Exists(_path))
        {
            var old = JsonFile.LoadOrDefault(_path, () => new Marker());
            PreviousEndedUnclean = true;
            crashes = old.Crashes.Where(c => DateTimeOffset.Now - c < TimeSpan.FromMinutes(10)).ToList();
            crashes.Add(old.Started == default ? DateTimeOffset.Now : old.Started);
        }
        SafeMode = forceSafeMode || crashes.Count >= 2;
        if (SafeMode) crashes.Clear();   // safe mode resets the count, so the next normal start is normal
        try { JsonFile.Save(_path, new Marker { Pid = Environment.ProcessId, Started = DateTimeOffset.Now, Crashes = crashes }); }
        catch (Exception ex) { Log.Error("Session marker", ex); }
    }

    /// <summary>Clean exit: remove the marker (and the crash count with it).</summary>
    public void End()
    {
        try { File.Delete(_path); File.Delete(_path + ".bak"); } catch { }
    }
}
